using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Regie;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Regie;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

public class RegieTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly byte[] Mp3 = [.. "ID3\u0004"u8, .. new byte[60]];
    private static readonly HashSet<int> AlleFelder = [];

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private sealed class Stelluhr : TimeProvider
    {
        public DateTimeOffset Jetzt { get; set; } = new(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Jetzt;
    }

    private sealed class OhneOrdner : IMedienordner
    {
        public string? Hinweis => null;

        public string? Pfad(string datei) => null;

        public void Nachsehen()
        {
        }
    }

    private sealed record Aufbau(Stelluhr Uhr, Turnierereignisse Ereignisse, Guid Turnier, TurnierDienst Leitung, RegieDienst Regie, TurnierDienst Anonym, RegieDienst Pult);

    private static (TurnierDienst, RegieDienst) Dienste(PostgresDatenbank db, Guid? person, Stelluhr uhr, Turnierereignisse e)
    {
        var wer = new FesteAusfuehrung(person);
        var turniere = new TurnierDienst(db, wer, uhr, e, Testdatenbank.Feldschutz);
        return (turniere, new(db, wer, uhr, turniere, new MonitorDienst(db, turniere, wer, uhr, e), e, new OhneOrdner(), Testdatenbank.Feldschutz));
    }

    private static async Task<Aufbau> AufbauenAsync(PostgresDatenbank db, string name)
    {
        var lena = await db.Q<Zugang>().Where(z => z.Kennung == "lena.kemper").Select(z => z.PersonId).SingleAsync(A);
        var (uhr, e) = (new Stelluhr(), new Turnierereignisse());
        var (leitung, regie) = Dienste(db, lena, uhr, e);
        var (anonym, pult) = Dienste(db, null, uhr, e);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).Single();
        var (id, _) = await leitung.AnlegenAsync(new TurnierEntwurf(name, einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(14, 0), "Turnhalle Lindenweg", Regelwerk.Saetze,
            Felder: 1, SpieldauerMinuten: 20, WechselzeitMinuten: 5, Gruppen: 1, SpielUmPlatzDrei: false), A);
        foreach (var m in new[] { "Rot", "Blau", "Gelb", "Grün" })
        {
            await leitung.MannschaftMeldenAsync(id, m, "SC26 Greven", abbruch: A);
        }

        await leitung.AuslosenAsync(id, 7, A);
        return new(uhr, e, id, leitung, regie, anonym, pult);
    }

    private static async Task<string> PultcodeAsync(Aufbau x) => (await x.Regie.PultLinkAsync(x.Turnier, A)).Wert["regie/".Length..];

    [Fact]
    public async Task Tor_am_Feld_kommt_einmal_frisch_bei_Pult_und_Monitor_an()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Regie Tor");
        var pult = await PultcodeAsync(x);
        var feld = await t.FeldcodeAsync(db, x.Turnier, 1, await db.Q<Zugang>().Where(z => z.Kennung == "lena.kemper").Select(z => z.PersonId).SingleAsync(A), A);
        var spiel = (await x.Leitung.AnsichtAsync(x.Turnier, A)).Spiele[0];

        await x.Anonym.AblaufPerFeldAsync(feld, spiel.Id, Ablaufart.Anpfiff, abbruch: A);
        (await x.Pult.PultAsync(pult, A)).Ereignisse.ShouldHaveSingleItem().Ereignis.Art.ShouldBe(Spielereignisart.Anpfiff);
        x.Uhr.Jetzt += TimeSpan.FromSeconds(20);
        await x.Anonym.ZwischenstandPerFeldAsync(feld, spiel.Id, 0, 1, abbruch: A);

        var tor = (await x.Pult.PultAsync(pult, A)).Ereignisse.ShouldHaveSingleItem();
        (tor.Ereignis.Art, tor.Mannschaft, tor.MannschaftId, tor.Feld).ShouldBe((Spielereignisart.Tor, spiel.GastText, spiel.Gast, 1));
        var a = await x.Anonym.AnsichtAsync(x.Turnier, A);
        (await x.Pult.EinblendungAsync(a, AlleFelder, A)).Tor!.Ereignis.Id.ShouldBe(tor.Ereignis.Id);
        (await x.Pult.EinblendungAsync(a, new HashSet<int> { 2 }, A)).Tor.ShouldBeNull();   // Monitor an einem anderen Feld

        x.Uhr.Jetzt += TimeSpan.FromSeconds(20);
        (await x.Pult.PultAsync(pult, A)).Ereignisse.ShouldBeEmpty();
        await x.Anonym.ZwischenstandPerFeldAsync(feld, spiel.Id, 0, 2, new(Guid.CreateVersion7(), TimeSpan.FromMinutes(12)), A);   // ohne Netz erfasst
        (await x.Pult.PultAsync(pult, A)).Ereignisse.ShouldBeEmpty();
    }

    [Fact]
    public async Task Einstellungen_gelten_fuer_Pult_und_Monitor_und_ruhige_Zeit_nimmt_die_Bewegung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Regie Ruhe");
        var pult = await PultcodeAsync(x);
        var vorgabe = (await x.Pult.PultAsync(pult, A)).Einstellung;
        vorgabe.ShouldBe(new(18, 600, 80, Jingleausloesung.Automatisch, null, null, Toranimation.Bewegt));

        var jetzt = TimeOnly.FromDateTime(Vereinszeit.Lokal(x.Uhr.Jetzt));
        var neu = vorgabe with { HoechstlautstaerkeProzent = 50, Ausloesung = Jingleausloesung.Vorschlagen, RuheVon = jetzt.AddMinutes(-5), RuheBis = jetzt.AddMinutes(5) };
        await x.Regie.EinstellenAsync(x.Turnier, neu, A);
        await x.Regie.EinstellenAsync(x.Turnier, neu, A);   // ein zweites Speichern ändert dieselbe Zeile

        var stand = await x.Pult.PultAsync(pult, A);
        stand.Einstellung.ShouldBe(neu);
        stand.RuheVon.ShouldBe(x.Uhr.Jetzt.AddMinutes(-5));
        var a = await x.Anonym.AnsichtAsync(x.Turnier, A);
        (await x.Pult.EinblendungAsync(a, AlleFelder, A)).Animation.ShouldBe(Toranimation.Ruhig);
        x.Uhr.Jetzt += TimeSpan.FromMinutes(6);
        (await x.Pult.EinblendungAsync(a, AlleFelder, A)).Animation.ShouldBe(Toranimation.Bewegt);

        (await Should.ThrowAsync<FachlicherFehler>(() => x.Regie.EinstellenAsync(x.Turnier, neu with { RuheBis = null }, A))).Grundcode.ShouldBe("RUHEZEIT");
        (await Should.ThrowAsync<FachlicherFehler>(() => x.Regie.EinstellenAsync(x.Turnier, neu with { AbsenkungDb = 0 }, A))).Grundcode.ShouldBe("EINSTELLUNG");
    }

    [Fact]
    public async Task Durchsage_steht_fuer_die_Lesezeit_auf_dem_Monitor()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Regie Durchsage");
        var pult = await PultcodeAsync(x);
        var a = await x.Anonym.AnsichtAsync(x.Turnier, A);

        await x.Pult.DurchsagenAsync(pult, " Der Kuchen ist da. ", A);

        (await x.Pult.EinblendungAsync(a, AlleFelder, A)).Durchsage.ShouldBe("Der Kuchen ist da.");
        x.Uhr.Jetzt += TimeSpan.FromSeconds(11);
        (await x.Pult.EinblendungAsync(a, AlleFelder, A)).Durchsage.ShouldBeNull();
        (await Should.ThrowAsync<FachlicherFehler>(() => x.Pult.DurchsagenAsync(pult, "  ", A))).Grundcode.ShouldBe("TEXT_UNGUELTIG");
    }

    [Fact]
    public async Task Eigener_Jingle_je_Mannschaft_und_Liste_der_gespielten_Stuecke()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Regie Jingle");
        var pult = await PultcodeAsync(x);
        var angaben = new Klangangaben("Torhymne Regietest", Klangart.Jingle, "Jugendabteilung", Musiklizenz.EigeneAufnahme, null, false);

        (await Should.ThrowAsync<FachlicherFehler>(() => x.Regie.HochladenAsync(x.Turnier, angaben, "<html>kein Ton</html>"u8.ToArray(), A))).Grundcode.ShouldBe("FORMAT_UNBEKANNT");
        (await Should.ThrowAsync<FachlicherFehler>(() => x.Regie.HochladenAsync(x.Turnier, angaben with { Lizenz = Musiklizenz.Gekauft }, Mp3, A))).Grundcode.ShouldBe("QUELLE_FEHLT");
        (await Should.ThrowAsync<FachlicherFehler>(() => x.Regie.HochladenAsync(x.Turnier, angaben with { Lizenz = Musiklizenz.Pixabay, Quelle = "Pixabay" }, Mp3, A))).Grundcode.ShouldBe("QUELLE_FEHLT");
        await x.Regie.HochladenAsync(x.Turnier, angaben, Mp3, A);
        var ansicht = await x.Regie.AnsichtAsync(x.Turnier, A);
        var klang = ansicht.Klaenge.Single(k => k.Bezeichnung == angaben.Bezeichnung);
        var rot = ansicht.Mannschaften.Single(m => m.Name == "Rot").Id;

        await x.Regie.ZuordnenAsync(x.Turnier, new(Spielereignisart.Tor, rot, klang.Id, null), A);
        await x.Regie.ZuordnenAsync(x.Turnier, new(Spielereignisart.Tor, null, null, Klangmuster.Hupe), A);
        (await Should.ThrowAsync<FachlicherFehler>(() => x.Regie.ZuordnenAsync(x.Turnier, new(Spielereignisart.Anpfiff, rot, klang.Id, null), A))).Grundcode.ShouldBe("MANNSCHAFT_UNGUELTIG");

        var jingles = (await x.Pult.PultAsync(pult, A)).Jingles;
        jingles.ShouldContain(new Jinglezeile(Spielereignisart.Tor, rot, klang.Id, null));
        jingles.ShouldContain(new Jinglezeile(Spielereignisart.Tor, null, null, Klangmuster.Hupe));
        jingles.ShouldContain(new Jinglezeile(Spielereignisart.Anpfiff, null, null, Klangmuster.Pfiff));   // Vorgabe
        (await x.Pult.DateiAsync(pult, klang.Id, A)).Inhalt.ShouldBe(Mp3);

        await x.Pult.GespieltAsync(pult, klang.Id, A);
        await x.Pult.GespieltAsync(pult, klang.Id, A);
        await x.Regie.EntfernenAsync(x.Turnier, klang.Id, A);

        // Musikfolge wie beim Konzert, nur mit dem, was zur GEMA gehört, je Einsatz eine Zeile
        (await Should.ThrowAsync<FachlicherFehler>(() => x.Regie.MusikfolgeAsync(x.Turnier, Application.Repertoire.Musikfolgenformat.Csv, A))).Grundcode.ShouldBe("KEINE_MUSIK");
        await x.Regie.HochladenAsync(x.Turnier, angaben with { Bezeichnung = "Einlaufmarsch Regietest", GemaPflichtig = true, Lizenz = Musiklizenz.Gekauft, Quelle = "CD", DauerSekunden = 95 }, Mp3, A);
        var marsch = (await x.Regie.AnsichtAsync(x.Turnier, A)).Klaenge.Single(k => k.Bezeichnung == "Einlaufmarsch Regietest");
        await x.Pult.GespieltAsync(pult, marsch.Id, A);
        await x.Pult.GespieltAsync(pult, marsch.Id, A);
        var datei = await x.Regie.MusikfolgeAsync(x.Turnier, Application.Repertoire.Musikfolgenformat.Csv, A);
        var csv = System.Text.Encoding.UTF8.GetString(datei.Inhalt).TrimEnd().Split("\r\n");
        (csv.Length, csv[1].Contains("1:35", StringComparison.Ordinal), csv[1].Contains("Tonträger", StringComparison.Ordinal), datei.Name.Contains("unvollstaendig", StringComparison.Ordinal)).ShouldBe((3, true, true, false));
        await Should.ThrowAsync<FachlicherFehler>(() => x.Pult.MusikfolgeAsync(x.Turnier, Application.Repertoire.Musikfolgenformat.Csv, A));

        ansicht = await x.Regie.AnsichtAsync(x.Turnier, A);
        ansicht.Klaenge.ShouldNotContain(k => k.Id == klang.Id);
        ansicht.Jingles.ShouldNotContain(j => j.MannschaftId == rot);
        ansicht.Nutzung.Select(n => (n.Klang.Bezeichnung, n.Einsaetze)).ShouldBe([("Einlaufmarsch Regietest", 2), ("Torhymne Regietest", 2)]);
    }

    [Fact]
    public async Task Einrichten_darf_nur_die_Turnierleitung_und_ein_neuer_Link_ersetzt_den_alten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Regie Rechte");

        (await Should.ThrowAsync<FachlicherFehler>(() => x.Pult.AnsichtAsync(x.Turnier, A))).Grundcode.ShouldBe("NICHT_ANGEMELDET");
        (await Should.ThrowAsync<FachlicherFehler>(() => x.Pult.PultLinkAsync(x.Turnier, A))).Grundcode.ShouldBe("NICHT_ANGEMELDET");
        var alt = await PultcodeAsync(x);
        var neu = await PultcodeAsync(x);

        (await Should.ThrowAsync<FachlicherFehler>(() => x.Pult.PultAsync(alt, A))).Grundcode.ShouldBe("LINK_UNGUELTIG");
        (await x.Pult.TurnierAsync(neu, A)).ShouldBe(x.Turnier);
        (await x.Regie.AnsichtAsync(x.Turnier, A)).Pultpfad.ShouldBe($"regie/{neu}");   // bleibt für die Leitung sichtbar
    }
}
