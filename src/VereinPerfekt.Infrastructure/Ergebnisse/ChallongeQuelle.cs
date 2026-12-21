using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Fremdergebnisse;
using VereinPerfekt.Domain.Fremdergebnisse;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Infrastructure.Ergebnisse;

/// <summary>
/// Adapter zu Challonge (FA-1102), nach der Dokumentation der API v2.1 gebaut und noch nicht mit einem echten Konto geprüft ⚑. Liest nur; ein Abruf braucht zwei Anfragen je
/// hundert Mannschaften bzw. Spiele.
/// </summary>
public sealed partial class ChallongeQuelle(HttpClient http, string schluessel, ILogger<ChallongeQuelle> log) : IErgebnisquelle
{
    private const int JeSeite = 100, Seiten = 3;

    private static readonly Uri Basis = new("https://api.challonge.com/v2.1/");

    public Ergebnisquelle Art => Ergebnisquelle.Challonge;

    public string Name => "Challonge";

    [GeneratedRegex(@"^(?:https?://(?:www\.)?challonge\.com/(?:[a-z]{2}(?:_[A-Z]{2})?/)?)?([A-Za-z0-9_-]{3,60})/?$")]
    private static partial Regex Muster();

    /// <summary>„https://challonge.com/de/auentalcup“ oder nur „auentalcup“.</summary>
    public static string? KennungLesen(string eingabe) => Muster().Match(eingabe?.Trim() ?? "") is { Success: true } m ? m.Groups[1].Value : null;

    public string? Kennung(string eingabe) => KennungLesen(eingabe);

    public async Task<Quellenstand> LadenAsync(string kennung, CancellationToken abbruch = default)
    {
        var id = KennungLesen(kennung) ?? throw new ArgumentException("Keine Challonge-Kennung", nameof(kennung));
        try
        {
            var teilnehmer = await AlleAsync($"tournaments/{id}/participants.json", abbruch);
            return Lesen(teilnehmer, await AlleAsync($"tournaments/{id}/matches.json", abbruch));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException || (e is TaskCanceledException && !abbruch.IsCancellationRequested))
        {
            Gescheitert(log, e);
            throw new FachlicherFehler("QUELLE_GESTOERT", "Challonge ist gerade nicht erreichbar oder antwortet anders als erwartet. Der alte Stand bleibt sichtbar.");
        }
    }

    private async Task<List<JsonElement>> AlleAsync(string pfad, CancellationToken abbruch)
    {
        var alle = new List<JsonElement>();
        for (var seite = 1; seite <= Seiten; seite++)
        {
            using var anfrage = new HttpRequestMessage(HttpMethod.Get, new Uri(Basis, $"{pfad}?page={seite}&per_page={JeSeite}"));
            anfrage.Headers.Add("Authorization-Type", "v1");
            anfrage.Headers.TryAddWithoutValidation("Authorization", schluessel);
            anfrage.Headers.Accept.ParseAdd("application/json");
            anfrage.Content = new ByteArrayContent([]);
            anfrage.Content.Headers.ContentType = new("application/vnd.api+json");
            using var antwort = await http.SendAsync(anfrage, abbruch);
            if (!antwort.IsSuccessStatusCode)
            {
                Abgelehnt(log, (int)antwort.StatusCode);
                throw antwort.StatusCode switch
                {
                    HttpStatusCode.NotFound => new FachlicherFehler("QUELLE_UNBEKANNT", "Dieses Turnier kennt Challonge nicht. Bitte den Link prüfen."),
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new FachlicherFehler("QUELLE_VERWEIGERT", "Challonge gibt dieses Turnier nicht frei. Der Veranstalter muss es öffentlich stellen, oder der Schlüssel gilt nicht."),
                    HttpStatusCode.TooManyRequests => new FachlicherFehler("QUELLE_KONTINGENT", "Das Kontingent bei Challonge ist aufgebraucht. Bitte später oder von Hand einfügen."),
                    _ => new HttpRequestException($"Status {(int)antwort.StatusCode}"),
                };
            }

            using var dokument = JsonDocument.Parse(await antwort.Content.ReadAsStringAsync(abbruch));
            var daten = dokument.RootElement.GetProperty("data").EnumerateArray().Select(d => d.Clone()).ToList();
            alle.AddRange(daten);
            if (daten.Count < JeSeite)
            {
                break;
            }
        }

        return alle;
    }

    /// <summary>Spiele mit feststehender Paarung; Plätze erst, wenn Challonge sie am Ende vergibt.</summary>
    public static Quellenstand Lesen(IReadOnlyList<JsonElement> teilnehmer, IReadOnlyList<JsonElement> spiele)
    {
        ArgumentNullException.ThrowIfNull(teilnehmer);
        ArgumentNullException.ThrowIfNull(spiele);
        var namen = teilnehmer.ToDictionary(Id, t => Kurz(t.GetProperty("attributes").GetProperty("name").GetString()));
        var tabelle = teilnehmer.Where(t => t.GetProperty("attributes").TryGetProperty("final_rank", out var r) && r.ValueKind == JsonValueKind.Number)
            .Select(t => new Gelesenezeile(t.GetProperty("attributes").GetProperty("final_rank").GetInt32(), namen[Id(t)], null, null)).OrderBy(z => z.Platz).ToList();
        return new(spiele.Select(s => Spiel(s, namen)).OfType<Gelesenesspiel>().ToList(), tabelle);
    }

    private static Gelesenesspiel? Spiel(JsonElement s, Dictionary<string, string> namen)
    {
        if (!s.TryGetProperty("relationships", out var r) || Seite(r, "player1") is not { } heim || Seite(r, "player2") is not { } gast || !namen.TryGetValue(heim, out var h) || !namen.TryGetValue(gast, out var g))
        {
            return null;
        }

        var a = s.GetProperty("attributes");
        var fertig = a.TryGetProperty("state", out var stand) && stand.GetString() == "complete";
        var punkte = fertig && a.TryGetProperty("points_by_participant", out var p) && p.ValueKind == JsonValueKind.Array
            ? p.EnumerateArray().ToDictionary(x => Text(x.GetProperty("participant_id")), x => x.GetProperty("scores").EnumerateArray().Select(n => n.GetInt32()).ToList()) : [];
        if (!punkte.TryGetValue(heim, out var ph) || !punkte.TryGetValue(gast, out var pg) || ph.Count != pg.Count || ph.Count == 0)
        {
            return new(null, null, h, g, null, null);
        }

        // Mehrere Sätze: gewonnene Sätze zählen, sonst das Ergebnis selbst
        return ph.Count == 1 ? new(null, null, h, g, ph[0], pg[0]) : new(null, null, h, g, ph.Zip(pg).Count(x => x.First > x.Second), ph.Zip(pg).Count(x => x.Second > x.First));
    }

    private static string? Seite(JsonElement beziehungen, string name) =>
        beziehungen.TryGetProperty(name, out var s) && s.ValueKind == JsonValueKind.Object && s.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? Id(d) : null;

    private static string Id(JsonElement e) => Text(e.GetProperty("id"));

    private static string Text(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetInt64().ToString(CultureInfo.InvariantCulture) : e.GetString() ?? "";

    private static string Kurz(string? name) => (name ?? "?").Trim() is { Length: > 100 } lang ? lang[..100] : (name ?? "?").Trim();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Challonge lehnt ab: {Status}")]
    private static partial void Abgelehnt(ILogger log, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Challonge: Abruf gescheitert")]
    private static partial void Gescheitert(ILogger log, Exception e);
}

public static class ChallongeRegistrierung
{
    /// <summary>Schaltet Challonge ein, sobald <c>Ergebnisse:Challonge:Schluessel</c> gesetzt ist (Umgebungsvariable oder Benutzergeheimnisse, nie im Repository).</summary>
    /// <returns>Ob ein Schlüssel da ist.</returns>
    public static bool AddChallonge(this IServiceCollection dienste, IConfiguration konfiguration)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        if (konfiguration["Ergebnisse:Challonge:Schluessel"]?.Trim() is not { Length: > 0 } schluessel)
        {
            return false;
        }

        dienste.AddSingleton<IErgebnisquelle>(s => new ChallongeQuelle(
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(15) }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 5_000_000 },
            schluessel, s.GetRequiredService<ILogger<ChallongeQuelle>>()));
        return true;
    }
}
