using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Infrastructure.Zahlung;

/// <summary>
/// Adapter zu Mollie (FA-316), nach der Dokumentation der Payments API v2 gebaut und noch nicht gegen ein echtes Testkonto geprüft. Mit einem
/// Testschlüssel heißt der Anbieter „Mollie (Test)“: Seine Zahlarten werden getrennt eingeschaltet und nie mit echtem Geld verwechselt.
/// </summary>
public sealed partial class MollieAnbieter(HttpClient http, string schluessel, OeffentlicheAdresse adresse, ILogger<MollieAnbieter> log) : IZahlungsanbieter
{
    /// <summary>Dorthin meldet Mollie Änderungen; die Meldung nennt nur die Nummer der Zahlung.</summary>
    public const string Meldepfad = "/api/v1/zahlung/mollie";

    private static readonly Uri Basis = new("https://api.mollie.com/v2/");

    public static bool IstTest(string schluessel) => schluessel.StartsWith("test_", StringComparison.Ordinal);

    public string Name { get; } = IstTest(schluessel) ? "Mollie (Test)" : "Mollie";

    /// <summary>Google Pay bietet Mollie nur innerhalb der Kartenzahlung an. Welche Zahlarten wirklich gehen, entscheidet das Profil im Mollie-Konto.</summary>
    public IReadOnlySet<(Zahlungszweck Zweck, Onlinezahlart Zahlart)> Moeglich { get; } =
        new[] { Zahlungszweck.Beitrag, Zahlungszweck.Startgeld, Zahlungszweck.Ticket, Zahlungszweck.Shop }
            .SelectMany(z => new[] { Onlinezahlart.PayPal, Onlinezahlart.Karte, Onlinezahlart.ApplePay, Onlinezahlart.Wero }.Select(a => (z, a))).ToHashSet();

    [GeneratedRegex("^tr_[A-Za-z0-9]{1,60}$")]
    private static partial Regex Nummer();

    public static bool IstNummer(string? referenz) => referenz is not null && Nummer().IsMatch(referenz);

    public async Task<Anbieterzahlung> AnlegenAsync(Zahlungsauftrag auftrag, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(auftrag);
        var inhalt = new Dictionary<string, object>
        {
            ["amount"] = Betrag(auftrag.BetragCent),
            ["description"] = auftrag.Verwendungszweck,
            ["redirectUrl"] = auftrag.Rueckkehr.AbsoluteUri,
            ["locale"] = "de_DE",
            ["method"] = auftrag.Zahlart switch
            {
                Onlinezahlart.PayPal => "paypal",
                Onlinezahlart.Karte => "creditcard",
                Onlinezahlart.ApplePay => "applepay",
                Onlinezahlart.Wero => "wero",
                _ => throw new FachlicherFehler("ZAHLART_UNMOEGLICH", "Diese Zahlart ist dafür nicht eingerichtet."),
            },
        };
        // Eine Adresse, die Mollie nicht erreichen kann, lehnt es ab; dann findet der regelmäßige Abgleich die Zahlung.
        if (new Uri(adresse.Server) is { Scheme: "https", IsLoopback: false })
        {
            inhalt["webhookUrl"] = adresse.Server + Meldepfad;
        }

        return Lesen(await SendenAsync(HttpMethod.Post, "payments", inhalt, auftrag.Schluessel.ToString(), abbruch));
    }

    public async Task<Anbieterzahlung> StandAsync(string referenz, CancellationToken abbruch = default) =>
        Lesen(await SendenAsync(HttpMethod.Get, $"payments/{Geprueft(referenz)}?embed=refunds,chargebacks", null, null, abbruch));

    public async Task ErstattenAsync(string referenz, long betragCent, string schluessel, CancellationToken abbruch = default) =>
        await SendenAsync(HttpMethod.Post, $"payments/{Geprueft(referenz)}/refunds", new Dictionary<string, object> { ["amount"] = Betrag(betragCent) }, schluessel, abbruch);

    private static string Geprueft(string referenz) => IstNummer(referenz) ? referenz : throw new ArgumentException("Keine Mollie-Nummer", nameof(referenz));

    private static Dictionary<string, string> Betrag(long cent) => new() { ["currency"] = "EUR", ["value"] = (cent / 100m).ToString("0.00", CultureInfo.InvariantCulture) };

    private static Anbieterzahlung Lesen(JsonElement z)
    {
        var stand = z.GetProperty("status").GetString() switch
        {
            "paid" => Anbieterstand.Bezahlt,
            "canceled" or "expired" or "failed" => Anbieterstand.Abgebrochen,
            _ => Anbieterstand.Offen,   // open, pending, authorized und was noch dazukommt: nie voreilig buchen oder abbrechen
        };
        var seite = stand == Anbieterstand.Offen && z.TryGetProperty("_links", out var links) && links.TryGetProperty("checkout", out var c) && c.ValueKind == JsonValueKind.Object
            ? new Uri(c.GetProperty("href").GetString()!) : null;
        // Aus den einzelnen Erstattungen gerechnet: Ob „amountRefunded“ beauftragte und gescheiterte mitzählt, sagt die Dokumentation nicht ⚑ am Testkonto prüfen.
        return new(z.GetProperty("id").GetString()!, stand, Cent(z), seite,
            Eingebettet(z, "refunds").Where(e => e.GetProperty("status").GetString() is not ("failed" or "canceled")).Sum(Cent),
            Eingebettet(z, "chargebacks").Where(r => !r.TryGetProperty("reversedAt", out var am) || am.ValueKind == JsonValueKind.Null).Sum(Cent));
    }

    private static IEnumerable<JsonElement> Eingebettet(JsonElement z, string name) =>
        z.TryGetProperty("_embedded", out var e) && e.TryGetProperty(name, out var liste) ? liste.EnumerateArray() : [];

    private static long Cent(JsonElement z)
    {
        var betrag = z.GetProperty("amount");
        return betrag.GetProperty("currency").GetString() != "EUR" ? throw new FachlicherFehler("WAEHRUNG", "Die Zahlung ist nicht in Euro.")
            : (long)Math.Abs(decimal.Parse(betrag.GetProperty("value").GetString()!, CultureInfo.InvariantCulture) * 100);
    }

    private async Task<JsonElement> SendenAsync(HttpMethod art, string pfad, object? inhalt, string? idempotenz, CancellationToken abbruch)
    {
        using var anfrage = new HttpRequestMessage(art, new Uri(Basis, pfad));
        anfrage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", schluessel);
        if (idempotenz is not null)
        {
            anfrage.Headers.Add("Idempotency-Key", idempotenz);
        }

        if (inhalt is not null)
        {
            anfrage.Content = JsonContent.Create(inhalt);
        }

        try
        {
            using var antwort = await http.SendAsync(anfrage, abbruch);
            if (antwort.IsSuccessStatusCode)
            {
                return await antwort.Content.ReadFromJsonAsync<JsonElement>(abbruch);
            }

            Abgelehnt(log, (int)antwort.StatusCode, art.Method, await GrundAsync(antwort, abbruch));
            throw antwort.StatusCode == HttpStatusCode.UnprocessableEntity
                ? new FachlicherFehler("ANBIETER_LEHNT_AB", "Der Zahlungsanbieter nimmt das so nicht an. Bitte eine andere Zahlart wählen oder überweisen.")
                : NichtErreichbar();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is TaskCanceledException && !abbruch.IsCancellationRequested))
        {
            Unerreichbar(log, e);
            throw NichtErreichbar();
        }
    }

    private static FachlicherFehler NichtErreichbar() =>
        new("ANBIETER_FEHLT", "Die Online-Zahlung ist gerade nicht erreichbar. Bitte überweisen Sie oder versuchen Sie es später.");

    private static async Task<string> GrundAsync(HttpResponseMessage antwort, CancellationToken abbruch)
    {
        var text = await antwort.Content.ReadAsStringAsync(abbruch);
        return text.Length > 300 ? text[..300] : text;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mollie lehnt ab: {Status} auf {Art}: {Grund}")]
    private static partial void Abgelehnt(ILogger log, int status, string art, string grund);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mollie ist nicht erreichbar")]
    private static partial void Unerreichbar(ILogger log, Exception e);
}

public static class MollieRegistrierung
{
    /// <summary>
    /// Schaltet Mollie ein, sobald <c>Zahlung:Mollie:Schluessel</c> gesetzt ist (Umgebungsvariable oder Benutzergeheimnisse, nie im Repository). Echte
    /// Schlüssel nimmt nur die Produktion an, damit beim Entwickeln kein Geld fließt.
    /// </summary>
    public static IServiceCollection AddMollie(this IServiceCollection dienste, IConfiguration konfiguration, bool produktion)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        if (konfiguration["Zahlung:Mollie:Schluessel"]?.Trim() is not { Length: > 0 } schluessel)
        {
            return dienste;
        }

        if (!produktion && !MollieAnbieter.IstTest(schluessel))
        {
            throw new InvalidOperationException("Außerhalb der Produktion ist nur ein Mollie-Testschlüssel (test_…) erlaubt.");
        }

        return dienste.AddSingleton<IZahlungsanbieter>(s => new MollieAnbieter(
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(15) }) { Timeout = TimeSpan.FromSeconds(15) },
            schluessel, s.GetRequiredService<OeffentlicheAdresse>(), s.GetRequiredService<ILogger<MollieAnbieter>>()));
    }
}
