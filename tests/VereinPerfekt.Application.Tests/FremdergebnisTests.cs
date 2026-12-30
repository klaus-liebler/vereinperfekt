using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VereinPerfekt.Adapters.Mocks;
using VereinPerfekt.Application.Fremdergebnisse;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Fremdergebnisse;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Infrastructure.Ergebnisse;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Fremdergebnisse: einfügen, zuordnen, abrufen, Störung der Quelle, Kalender (UC-1101, UC-1102, FA-1101 bis FA-1105).</summary>
public class FremdergebnisTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private async Task<(FremdergebnisDienst D, Guid Ich)> AlsAsync(PostgresDatenbank db, string kennung, int tage = 0, int minuten = 0)
    {
        var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var jetzt = new DateTimeOffset(Testdatenbank.Turniertag.AddDays(tage).ToDateTime(new(9, 0)), TimeSpan.Zero).AddMinutes(minuten);
        return (new(db, new FesteAusfuehrung(person), new FesteZeit(jetzt), t.Turniere(db, person), t.Auswaerts(db, person, jetzt), [new MockErgebnisquelle()], new(db, new FesteAusfuehrung(person), new FesteZeit(jetzt), Testdatenbank.Feldschutz)), person);
    }

    private static Wettbewerbsentwurf Entwurf(string? kennung = null) =>
        new("Probeliga", "SC26 Greven", null, kennung is null ? Ergebnisquelle.Einfuegen : Ergebnisquelle.Challonge, kennung);

    private static Task<Guid> LigaAsync(PostgresDatenbank db) => db.Q<Fremdwettbewerb>().Where(w => w.Bezeichnung == "Hallenkreisliga E-Jugend").Select(w => w.Id).SingleAsync(A);

    [Fact]
    public async Task Einfuegen_ergaenzt_Ergebnisse_und_loescht_nichts()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin) = ((await AlsAsync(db, "jonas.brinkmann")).D, (await AlsAsync(db, "kerstin.overbeck")).D);
        var id = await LigaAsync(db);
        (await kerstin.AnsichtAsync(id, A)).ShouldSatisfyAllConditions(a => a.Leiten.ShouldBeFalse(), a => a.Spiele.Count.ShouldBe(6), a => a.Tabelle.Single(z => z.Eigene).Platz.ShouldBe(2));
        (await GrundcodeAsync(() => kerstin.EinfuegenAsync(id, Einfuegeart.Spiele, "1.1.2027 A - B 1:0", abbruch: A))).ShouldBe("KEINE_TURNIERLEITUNG");
        (await GrundcodeAsync(() => jonas.EinfuegenAsync(id, Einfuegeart.Spiele, "nichts", abbruch: A))).ShouldBe("NICHTS_GELESEN");

        var offen = (await jonas.AnsichtAsync(id, A)).Spiele.Single(s => s.Eigenes && s.PunkteHeim is null);
        await jonas.EinfuegenAsync(id, Einfuegeart.Spiele, $"{offen.Tag:dd.MM.yyyy} SC26 Greven - SG Brückenhain 3:1", abbruch: A);
        await jonas.EinfuegenAsync(id, Einfuegeart.Tabelle, "1. SC26 Greven 3 7\n2. SG Brückenhain 3 4", abbruch: A);
        var a = await jonas.AnsichtAsync(id, A);
        a.Spiele.Count.ShouldBe(6);
        a.Spiele.Single(s => s.Id == offen.Id).ShouldSatisfyAllConditions(s => (s.PunkteHeim, s.PunkteGast).ShouldBe((3, 1)), s => s.Beginn.ShouldBe(offen.Beginn));
        a.Tabelle.Select(z => (z.Platz, z.Mannschaft, z.Wertung)).ShouldBe([(1, "SC26 Greven", "7"), (2, "SG Brückenhain", "4")]);
        (await jonas.ListeAsync(A)).Single(z => z.Id == id).ShouldSatisfyAllConditions(z => z.Platz.ShouldBe(1), z => z.Letztes!.Id.ShouldBe(offen.Id), z => z.Naechstes.ShouldBeNull());
    }

    [Fact]
    public async Task Von_Hand_Spiel_Platz_und_Bericht_ohne_Namen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin) = ((await AlsAsync(db, "jonas.brinkmann")).D, (await AlsAsync(db, "kerstin.overbeck")).D);
        var cup = await (from x in db.Q<Auswaertsteilnahme>() join v in db.Q<Domain.Veranstaltungen.Veranstaltung>() on x.VeranstaltungId equals v.Id where v.Name == "Auental-Cup E-Jugend" select x.Id).SingleAsync(A);
        var (id, _) = await jonas.FuerAuswaertsAsync(cup, new(null, "SC26 Greven", null, Ergebnisquelle.Einfuegen, null), A);
        (await jonas.AnsichtAsync(id, A)).Bericht.ShouldBeNull();
        (await GrundcodeAsync(() => kerstin.SpielEintragenAsync(id, new(null, null, "SC26 Greven", "SV Auental", 3, 1), A))).ShouldBe("KEINE_TURNIERLEITUNG");
        (await GrundcodeAsync(() => jonas.SpielEintragenAsync(id, new(null, null, "SC26 Greven", "SV Auental", 3, null), A))).ShouldBe("SPIEL_UNVOLLSTAENDIG");
        await jonas.SpielEintragenAsync(id, new(null, null, "SC26 Greven", "SV Auental", null, null), A);
        await jonas.SpielEintragenAsync(id, new(null, null, "SC26 Greven", "SV Auental", 3, 1), A);   // dasselbe Spiel, jetzt mit Ergebnis
        await jonas.SpielEintragenAsync(id, new(null, null, "FC Wiesenau", "SC26 Greven", 2, 0), A);
        (await GrundcodeAsync(() => jonas.EndplatzSetzenAsync(id, 5, 4, A))).ShouldBe("PLATZ");
        await jonas.EndplatzSetzenAsync(id, 3, 8, A);
        var a = await jonas.AnsichtAsync(id, A);
        a.Spiele.Count.ShouldBe(2);
        a.Bericht.ShouldNotBeNull().ShouldSatisfyAllConditions(b => b.ShouldStartWith("Fußball E-Jugend: Platz 3 von 8 beim Turnier „Auental-Cup E-Jugend“"), b => b.ShouldContain("ein Sieg, eine Niederlage (3:3)"), b => b.ShouldNotContain("Mats"));
        (await kerstin.AnsichtAsync(id, A)).Bericht.ShouldBeNull();
        (await jonas.AnsichtAsync(await LigaAsync(db), A)).Bericht.ShouldNotBeNull().ShouldContain("Das nächste Spiel: SC26 Greven gegen SG Brückenhain");
    }

    [Fact]
    public async Task Wertungszahlen_sehen_nur_Person_Familie_und_Leitung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        async Task<(WertungszahlDienst D, Guid Ich)> Als(string kennung)
        {
            var person = (await AlsAsync(db, kennung)).Ich;
            return (new(db, new FesteAusfuehrung(person), new FesteZeit(new(Testdatenbank.Turniertag.ToDateTime(new(9, 0)), TimeSpan.Zero)), t.Turniere(db, person), t.Auswaerts(db, person)), person);
        }

        var (lena, anna, kerstin) = (await Als("lena.kemper"), await Als("anna.brinkmann"), await Als("kerstin.overbeck"));
        var tag = Testdatenbank.Turniertag;
        await anna.D.EintragenAsync(anna.Ich, Wertungsart.Leistungsklasse, 18.5m, tag.AddDays(-30), A);
        await anna.D.EintragenAsync(anna.Ich, Wertungsart.Leistungsklasse, 17.9m, tag, A);
        (await GrundcodeAsync(() => anna.D.EintragenAsync(anna.Ich, Wertungsart.Leistungsklasse, 26, tag, A))).ShouldBe("WERTUNGSZAHL");
        (await GrundcodeAsync(() => anna.D.EintragenAsync(anna.Ich, Wertungsart.Dwz, 1500, tag.AddDays(1), A))).ShouldBe("STAND");
        (await GrundcodeAsync(() => kerstin.D.EintragenAsync(anna.Ich, Wertungsart.Dwz, 1500, tag, A))).ShouldBe("FREMD");
        var zeile = (await lena.D.ListeAsync(A)).Single(z => z.PersonId == anna.Ich && z.Art == Wertungsart.Leistungsklasse);
        (zeile.Wert, zeile.Vorher).ShouldBe((17.9m, 18.5m));
        (await kerstin.D.ListeAsync(A)).ShouldNotContain(z => z.PersonId == anna.Ich);
        await lena.D.EntfernenAsync(zeile.Id, A);
        (await anna.D.ListeAsync(A)).Single(z => z.Art == Wertungsart.Leistungsklasse).Wert.ShouldBe(18.5m);
    }

    [Fact]
    public async Task Einzelwertung_speichert_nur_bestaetigte_eigene_Personen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin, anna) = ((await AlsAsync(db, "jonas.brinkmann")).D, (await AlsAsync(db, "kerstin.overbeck")).D, (await AlsAsync(db, "anna.brinkmann")).D);
        var id = await LigaAsync(db);
        var team = (await jonas.VorschauAsync(id, Einfuegeart.Einzelwertung, "1. Niemand Bekanntes 5", A)).Personen;
        var (mats, noah) = (team.Single(p => p.Name.StartsWith("Mats", StringComparison.Ordinal)), team.Single(p => p.Name.StartsWith("Noah", StringComparison.Ordinal)));
        var text = $"1. Fremder Mensch 5\n2. {mats.Name} 4,5\n3. {string.Join(", ", noah.Name.Split(' ').Reverse())} 4";
        var v = await jonas.VorschauAsync(id, Einfuegeart.Einzelwertung, text, A);
        v.Personen.Where(p => p.Zeile is not null).ToDictionary(p => p.PersonId, p => p.Zeile!.Value).ShouldBe(new Dictionary<Guid, int> { [mats.PersonId] = 1, [noah.PersonId] = 2 }, ignoreOrder: true);
        (await GrundcodeAsync(() => jonas.EinfuegenAsync(id, Einfuegeart.Einzelwertung, text, new Dictionary<Guid, int>(), A))).ShouldBe("ZUORDNUNG");
        (await GrundcodeAsync(() => jonas.EinfuegenAsync(id, Einfuegeart.Einzelwertung, text, new Dictionary<Guid, int> { [mats.PersonId] = 1, [noah.PersonId] = 1 }, A))).ShouldBe("ZUORDNUNG");
        (await GrundcodeAsync(() => jonas.EinfuegenAsync(id, Einfuegeart.Einzelwertung, text, new Dictionary<Guid, int> { [Guid.NewGuid()] = 1 }, A))).ShouldBe("ZUORDNUNG");
        Dictionary<Guid, int> wahl = new() { [mats.PersonId] = 1, [noah.PersonId] = 2 };
        await jonas.EinfuegenAsync(id, Einfuegeart.Einzelwertung, text, wahl, A);
        await jonas.EinfuegenAsync(id, Einfuegeart.Einzelwertung, text, wahl, A);   // noch einmal: ersetzt, nicht doppelt

        (await jonas.AnsichtAsync(id, A)).Einzel.Select(e => (e.PersonId, e.Platz, e.Wertung)).ShouldBe([(mats.PersonId, 2, "4,5"), (noah.PersonId, 3, "4")]);
        (await kerstin.AnsichtAsync(id, A)).Einzel.Select(e => e.PersonId).ShouldBe([noah.PersonId]);
        (await anna.AnsichtAsync(id, A)).Einzel.Select(e => e.PersonId).ShouldBe([mats.PersonId]);
        (await db.Q<Fremdtabellenzeile>().AnyAsync(z => z.Mannschaft.Contains("Fremder"), A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Abrufen_mit_Pause_Kontingent_und_Stoerung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, _) = await AlsAsync(db, "jonas.brinkmann");
        var gruppe = await db.Q<Fremdwettbewerb>().Where(w => w.EinheitId != null).Select(w => w.EinheitId!.Value).FirstAsync(A);
        (await GrundcodeAsync(() => jonas.AnlegenAsync(gruppe, Entwurf("x"), A))).ShouldBe("KENNUNG");
        var id = (await jonas.AnlegenAsync(gruppe, Entwurf("https://challonge.com/de/probe"), A)).Wert;
        await jonas.AbrufenAsync(id, A);
        var a = await jonas.AnsichtAsync(id, A);
        (a.Angaben.Kennung, a.Spiele.Count, a.Tabelle.Count, a.Stoerung).ShouldBe(("probe", 6, 4, null));
        (await GrundcodeAsync(() => jonas.AbrufenAsync(id, A))).ShouldBe("ZU_FRUEH");

        // Zweiter Abruf ohne Änderung: gleiche Spiele, keine zweite Tabelle
        await (await AlsAsync(db, "jonas.brinkmann", minuten: 11)).D.AbrufenAsync(id, A);
        (await jonas.AnsichtAsync(id, A)).Spiele.Select(s => s.Id).ShouldBe(a.Spiele.Select(s => s.Id));
        (await db.Q<Fremdtabellenzeile>().CountAsync(z => db.Q<Fremdstand>().Any(s => s.Id == z.FremdstandId && s.FremdwettbewerbId == id), A)).ShouldBe(4);

        // Störung: alter Stand bleibt, die Automatik läuft weiter
        await jonas.AendernAsync(id, Entwurf(MockErgebnisquelle.Gestoert), A);
        var morgen = (await AlsAsync(db, "jonas.brinkmann", tage: 1)).D;
        (await morgen.FaelligeAbrufenAsync(A)).ShouldBe(1);
        (await morgen.FaelligeAbrufenAsync(A)).ShouldBe(0);
        (await morgen.AnsichtAsync(id, A)).ShouldSatisfyAllConditions(x => x.Stoerung.ShouldNotBeNull(), x => x.Spiele.Count.ShouldBe(6), x => x.StandVom.ShouldNotBeNull());

        for (var i = 1; i < FremdergebnisDienst.AbrufeJeTag; i++)
        {
            await (await AlsAsync(db, "jonas.brinkmann", tage: 1, minuten: 11 * i)).D.AbrufenAsync(id, A);
        }

        (await GrundcodeAsync(async () => await (await AlsAsync(db, "jonas.brinkmann", tage: 1, minuten: 90)).D.AbrufenAsync(id, A))).ShouldBe("KONTINGENT");
    }

    [Fact]
    public async Task Auswaertsturnier_und_Kalender()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, _) = await AlsAsync(db, "jonas.brinkmann");
        var turnier = await db.Q<Auswaertsteilnahme>().Select(x => x.Id).FirstAsync(A);
        var id = (await jonas.FuerAuswaertsAsync(turnier, Entwurf(), A)).Wert;
        (await GrundcodeAsync(() => jonas.FuerAuswaertsAsync(turnier, Entwurf(), A))).ShouldBe("SCHON_ANGELEGT");
        await jonas.EinfuegenAsync(id, Einfuegeart.Spiele, "SC26 Greven - SV Auental 2:0", abbruch: A);
        (await jonas.AnsichtAsync(id, A)).ShouldSatisfyAllConditions(a => a.AuswaertsId.ShouldBe(turnier), a => a.Bezeichnung.ShouldStartWith("Auental-Cup"), a => a.Spiele.Single().Eigenes.ShouldBeTrue());

        // Ligaspiele der Mannschaft des Kindes stehen im Kalender, fremde Spiele nicht
        var (_, kerstin) = await AlsAsync(db, "kerstin.overbeck");
        var (wer, zeit) = (new FesteAusfuehrung(kerstin), new FesteZeit(new DateTimeOffset(Testdatenbank.Turniertag.ToDateTime(new(9, 0)), TimeSpan.Zero)));
        var heute = new HeuteDienst(db, wer, zeit, t.Auswaerts(db, kerstin), t.Dienst(db, kerstin, Testdatenbank.Turniertag), null!, null!, null!, new(db, wer, zeit));
        (await heute.TermineAsync(kerstin, Testdatenbank.Turniertag, Testdatenbank.Turniertag.AddDays(20), A)).Where(x => x.Art == Terminart.Ligaspiel)
            .Select(x => (x.Titel, x.AntwortFehlt)).ShouldBe([("SC26 Greven – SG Brückenhain", true)]);   // in den Vorführdaten ist zum Ligaspiel eingeladen
        await jonas.EntfernenAsync(await LigaAsync(db), A);
        // Wer eingeladen war, sieht noch, dass es ausfällt
        (await heute.TermineAsync(kerstin, Testdatenbank.Turniertag, Testdatenbank.Turniertag.AddDays(20), A)).Single(x => x.Art == Terminart.Ligaspiel).Ausfall.ShouldBe("Das Spiel steht nicht mehr im Spielplan.");
    }

    [Fact]
    public async Task Challonge_liest_Namen_Saetze_und_Plaetze()
    {
        List<string> pfade = [];
        using var http = new HttpClient(new Antworten(anfrage =>
        {
            pfade.Add(anfrage.RequestUri!.PathAndQuery);
            anfrage.Headers.GetValues("Authorization").Single().ShouldBe("geheim");
            return anfrage.RequestUri.AbsolutePath.EndsWith("participants.json", StringComparison.Ordinal)
                ? """{"data":[{"id":"1","type":"participant","attributes":{"name":" Eins ","final_rank":2}},{"id":"2","type":"participant","attributes":{"name":"Zwei","final_rank":1}}]}"""
                : """
                  {"data":[
                   {"id":"9","attributes":{"state":"complete","points_by_participant":[{"participant_id":1,"scores":[6,3,4]},{"participant_id":2,"scores":[4,6,6]}]},"relationships":{"player1":{"data":{"id":"1"}},"player2":{"data":{"id":"2"}}}},
                   {"id":"10","attributes":{"state":"complete","points_by_participant":[{"participant_id":2,"scores":[3]},{"participant_id":1,"scores":[1]}]},"relationships":{"player1":{"data":{"id":"2"}},"player2":{"data":{"id":"1"}}}},
                   {"id":"11","attributes":{"state":"open","points_by_participant":[]},"relationships":{"player1":{"data":{"id":"1"}},"player2":{"data":{"id":"2"}}}},
                   {"id":"12","attributes":{"state":"pending"},"relationships":{"player1":{"data":null},"player2":{"data":{"id":"2"}}}}]}
                  """;
        }));
        var stand = await new ChallongeQuelle(http, "geheim", NullLogger<ChallongeQuelle>.Instance).LadenAsync("probe", A);
        stand.Spiele.Select(s => (s.Heim, s.Gast, s.PunkteHeim, s.PunkteGast)).ShouldBe([("Eins", "Zwei", 1, 2), ("Zwei", "Eins", 3, 1), ("Eins", "Zwei", null, null)]);
        stand.Tabelle.Select(z => (z.Platz, z.Name)).ShouldBe([(1, "Zwei"), (2, "Eins")]);
        pfade.ShouldBe(["/v2.1/tournaments/probe/participants.json?page=1&per_page=100", "/v2.1/tournaments/probe/matches.json?page=1&per_page=100"]);

        using var kaputt = new HttpClient(new Antworten(_ => "{}"));
        (await GrundcodeAsync(() => new ChallongeQuelle(kaputt, "geheim", NullLogger<ChallongeQuelle>.Instance).LadenAsync("probe", A))).ShouldBe("QUELLE_GESTOERT");
        ChallongeQuelle.KennungLesen("https://challonge.com/de/auental-cup").ShouldBe("auental-cup");
        ChallongeQuelle.KennungLesen("https://boese.example/x/../y").ShouldBeNull();
    }

    private sealed class Antworten(Func<HttpRequestMessage, string> text) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text(request), Encoding.UTF8, "application/json") });
    }
}
