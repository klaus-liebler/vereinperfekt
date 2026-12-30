using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Infrastructure.Zahlung;

namespace VereinPerfekt.Application.Tests;

/// <summary>Mollie-Adapter gegen nachgestellte Antworten nach der Dokumentation der Payments API v2. Ein echtes Testkonto steht noch aus.</summary>
public class MollieTests
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private sealed class Gegenstelle(HttpStatusCode status, string antwort) : HttpMessageHandler
    {
        public List<(HttpMethod Art, Uri Adresse, string? Idempotenz, JsonElement? Inhalt)> Aufrufe { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization!.ToString().ShouldBe("Bearer test_beispiel");
            Aufrufe.Add((request.Method, request.RequestUri!, request.Headers.TryGetValues("Idempotency-Key", out var k) ? k.Single() : null,
                request.Content is null ? null : JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)).RootElement));
            return new(status) { Content = new StringContent(antwort, Encoding.UTF8, "application/hal+json") };
        }
    }

    private static (MollieAnbieter Mollie, Gegenstelle Server) Neu(string antwort, HttpStatusCode status = HttpStatusCode.OK, string adresse = "https://verein.example.org")
    {
        var server = new Gegenstelle(status, antwort);
        return (new(new HttpClient(server), "test_beispiel", new(adresse), NullLogger<MollieAnbieter>.Instance), server);
    }

    private static string Antwort(string stand, string wert = "12.30") =>
        $$$"""{"resource":"payment","id":"tr_5B8cwPMGnU","mode":"test","status":"{{{stand}}}","amount":{"value":"{{{wert}}}","currency":"EUR" },"_links":{"checkout":{"href":"https://www.mollie.com/checkout/x","type":"text/html"} } }""";

    private static Zahlungsauftrag Auftrag(Onlinezahlart art = Onlinezahlart.PayPal) => new(Guid.Parse("0198c1f0-0000-7000-8000-000000000001"), 1230, "Bestellung RE-17", art, new("https://verein.example.org/karten/bestellung/abc"));

    [Fact]
    public async Task Anlegen_sendet_Betrag_Zahlart_und_Idempotenzschluessel()
    {
        var (mollie, server) = Neu(Antwort("open"), HttpStatusCode.Created);
        (await mollie.AnlegenAsync(Auftrag(), A)).ShouldBe(new("tr_5B8cwPMGnU", Anbieterstand.Offen, 1230, new("https://www.mollie.com/checkout/x")));
        var (art, adresse, idempotenz, inhalt) = server.Aufrufe.ShouldHaveSingleItem();
        (art, adresse.AbsoluteUri, idempotenz).ShouldBe((HttpMethod.Post, "https://api.mollie.com/v2/payments", "0198c1f0-0000-7000-8000-000000000001"));
        var i = inhalt!.Value;
        (i.GetProperty("amount").GetProperty("value").GetString(), i.GetProperty("amount").GetProperty("currency").GetString()).ShouldBe(("12.30", "EUR"));
        (i.GetProperty("method").GetString(), i.GetProperty("description").GetString()).ShouldBe(("paypal", "Bestellung RE-17"));
        i.GetProperty("webhookUrl").GetString().ShouldBe("https://verein.example.org/api/v1/zahlung/mollie");
        mollie.Name.ShouldBe("Mollie (Test)");
    }

    [Fact]
    public async Task Auf_dem_eigenen_Rechner_geht_es_ohne_Meldeadresse()
    {
        var (mollie, server) = Neu(Antwort("open"), adresse: "http://localhost:5310");
        await mollie.AnlegenAsync(Auftrag(Onlinezahlart.Wero), A);
        server.Aufrufe.Single().Inhalt!.Value.TryGetProperty("webhookUrl", out _).ShouldBeFalse();
        (await Should.ThrowAsync<FachlicherFehler>(() => mollie.AnlegenAsync(Auftrag(Onlinezahlart.GooglePay), A))).Grundcode.ShouldBe("ZAHLART_UNMOEGLICH");
    }

    [Theory]
    [InlineData("open", Anbieterstand.Offen)]
    [InlineData("pending", Anbieterstand.Offen)]
    [InlineData("authorized", Anbieterstand.Offen)]
    [InlineData("irgendwas_neues", Anbieterstand.Offen)]
    [InlineData("paid", Anbieterstand.Bezahlt)]
    [InlineData("canceled", Anbieterstand.Abgebrochen)]
    [InlineData("expired", Anbieterstand.Abgebrochen)]
    [InlineData("failed", Anbieterstand.Abgebrochen)]
    public async Task Stand_wird_uebersetzt(string status, Anbieterstand erwartet)
    {
        var z = await Neu(Antwort(status, "1017.05")).Mollie.StandAsync("tr_5B8cwPMGnU", A);
        (z.Stand, z.BetragCent, z.Weiterleitung is null).ShouldBe((erwartet, 101705, erwartet != Anbieterstand.Offen));
    }

    [Fact]
    public async Task Erstattungen_und_Rueckbuchungen_werden_einzeln_gezaehlt()
    {
        static string E(string stand, string wert) => $$$"""{"status":"{{{stand}}}","amount":{"value":"{{{wert}}}","currency":"EUR" } }""";
        static string R(string wert, string aufgehoben) => $$$"""{"amount":{"value":"{{{wert}}}","currency":"EUR" },"reversedAt":{{{aufgehoben}}} }""";
        var (mollie, server) = Neu(Antwort("paid")[..^1] + $$$""","_embedded":{"refunds":[{{{E("queued", "1.00")}}},{{{E("refunded", "2.05")}}},{{{E("failed", "4.00")}}},{{{E("canceled", "8.00")}}}],"chargebacks":[{{{R("3.00", "null")}}},{{{R("5.00", "\"2026-12-01T10:00:00+00:00\"")}}}]} }""");
        var z = await mollie.StandAsync("tr_5B8cwPMGnU", A);
        (z.Stand, z.BetragCent, z.ErstattetCent, z.ZurueckgebuchtCent).ShouldBe((Anbieterstand.Bezahlt, 1230, 305, 300));
        server.Aufrufe.Single().Adresse.PathAndQuery.ShouldBe("/v2/payments/tr_5B8cwPMGnU?embed=refunds,chargebacks");
    }

    [Fact]
    public async Task Erstattung_und_Fehler()
    {
        var (mollie, server) = Neu("""{"resource":"refund","id":"re_4qqhO89gsT","status":"queued"}""", HttpStatusCode.Created);
        await mollie.ErstattenAsync("tr_5B8cwPMGnU", 500, "x-1", A);
        var a = server.Aufrufe.Single();
        (a.Adresse.AbsolutePath, a.Idempotenz, a.Inhalt!.Value.GetProperty("amount").GetProperty("value").GetString()).ShouldBe(("/v2/payments/tr_5B8cwPMGnU/refunds", "x-1", "5.00"));

        async Task<string> CodeAsync(HttpStatusCode s) => (await Should.ThrowAsync<FachlicherFehler>(() => Neu("""{"status":0,"title":"x"}""", s).Mollie.StandAsync("tr_a", A))).Grundcode;
        (await CodeAsync(HttpStatusCode.UnprocessableEntity)).ShouldBe("ANBIETER_LEHNT_AB");
        (await CodeAsync(HttpStatusCode.NotFound)).ShouldBe("ANBIETER_FEHLT");   // nie als abgebrochen werten: Es könnte der falsche Schlüssel sein
        (await CodeAsync(HttpStatusCode.TooManyRequests)).ShouldBe("ANBIETER_FEHLT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Neu("<html>", HttpStatusCode.OK).Mollie.StandAsync("tr_a", A))).Grundcode.ShouldBe("ANBIETER_FEHLT");
        await Should.ThrowAsync<ArgumentException>(() => mollie.StandAsync("../methods", A));
    }

    [Fact]
    public void Schluessel_kommt_aus_der_Konfiguration_und_echte_nur_in_der_Produktion()
    {
        static ServiceCollection Dienste(string? schluessel, bool produktion)
        {
            var dienste = new ServiceCollection();
            dienste.AddMollie(new ConfigurationBuilder().AddInMemoryCollection([new("Zahlung:Mollie:Schluessel", schluessel)]).Build(), produktion);
            return dienste;
        }

        Dienste("", true).ShouldBeEmpty();
        Dienste("test_beispiel", false).Count.ShouldBe(1);
        Dienste("echt_beispiel", true).Count.ShouldBe(1);
        Should.Throw<InvalidOperationException>(() => Dienste("echt_beispiel", false));
    }
}
