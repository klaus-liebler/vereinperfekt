using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

public class PostausgangUndProfilTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));

    private sealed class Zustellung(bool gelingt) : IZustellung
    {
        public string Name => "Test";

        public IReadOnlyList<Zustellweg> Wege => [Zustellweg.Mail];

        public List<string> Adressen { get; } = [];

        public Task<Zustellergebnis> ZustellenAsync(Postausgangseintrag eintrag, Pushabo? geraet, CancellationToken abbruch = default)
        {
            Adressen.Add(eintrag.Adresse!);   // Mail hat immer eine Adresse (Prüfbedingung)
            return Task.FromResult(new Zustellergebnis(gelingt, gelingt ? null : "abgelehnt"));
        }
    }

    [Fact]
    public async Task Aufnahme_mit_Mail_stellt_Begruessung_ein_und_Versand_stellt_zu()
    {
        t.SicherstellenOderUeberspringen();
        Guid person;
        await using (var db = t.Neu())
        {
            var dienst = t.Dienst(db, Demodaten.Vorfuehrperson, Heute);
            (person, var schritte) = await dienst.AufnehmenAsync(new Aufnahme("Greta", "Postler", new(1990, 1, 1), Geschlecht.Weiblich, Heute,
                Mitgliedsstatus.Aktiv, [], "greta.postler@verein.example.org"), A);
            schritte.Meldung.ShouldContain("Postausgang");
        }

        await using (var db = t.Neu())
        {
            var eintrag = await db.Q<Postausgangseintrag>().SingleAsync(e => e.EmpfaengerPersonId == person, A);
            eintrag.Betreff.ShouldBe("Willkommen beim SC26 Greven");
            eintrag.Anlass.ShouldBe("Begrüßung");
            var p = new Postausgang(db, new FesteAusfuehrung(null, Kanal.Automatik), Zeit);
            var erste = new Zustellung(true);
            var zweite = new Zustellung(true);
            await p.VersendenAsync(erste, A);
            await p.VersendenAsync(zweite, A);
            // nichts doppelt (andere Tests stellen parallel eigene Post ein, deshalb nur Gretas Adresse zählen)
            erste.Adressen.Count(a => a == "greta.postler@verein.example.org").ShouldBe(1);
            zweite.Adressen.ShouldNotContain("greta.postler@verein.example.org");
        }

        await using (var db = t.Neu())
        {
            var zeilen = (await new Postausgang(db, new FesteAusfuehrung(Demodaten.Vorfuehrperson), Zeit).SeiteAsync(new(), A)).Zeilen;
            zeilen.Single(z => z.Adresse == "greta.postler@verein.example.org").Stand.ShouldBe(Zustellstand.Zugestellt);
        }
    }

    [Fact]
    public async Task Postausgang_filtert_sortiert_und_zaehlt_in_der_Datenbank()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var p = new Postausgang(db, new FesteAusfuehrung(Demodaten.Vorfuehrperson), Zeit);
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(Demodaten.Vorfuehrperson), Zeit);
        foreach (var i in Enumerable.Range(1, 3))
        {
            p.Einstellen(vorgang, Demodaten.Vorfuehrperson, Zustellweg.Mail, $"seite{i}@verein.example.org", $"Seitentest {i}", "Text", i == 3 ? "Seitentest B" : "Seitentest A");
        }

        await db.SaveChangesAsync(A);
        var eintraege = await db.Q<Postausgangseintrag>().Where(e => e.VorgangId == vorgang.Id).OrderBy(e => e.Betreff).ToListAsync(A);
        db.Add(new Zustellversuch { PostausgangseintragId = eintraege[0].Id, Zeitpunkt = Zeit.GetUtcNow(), Endgueltig = true, Kanal = "Test", Bemerkung = "Postfach unbekannt" });
        await db.SaveChangesAsync(A);

        var (zeilen, gesamt) = await p.SeiteAsync(new("seitentest BRINKMANN", Sortierung: [(Postausgangsspalte.Betreff, true)], Anzahl: 2), A);
        gesamt.ShouldBe(3);   // mehr, als der Ausschnitt zeigt
        zeilen.Select(z => z.Betreff).ShouldBe(["Seitentest 3", "Seitentest 2"]);
        (await p.SeiteAsync(new("seitentest", Sortierung: [(Postausgangsspalte.Anlass, true), (Postausgangsspalte.Betreff, false)], Ab: 1), A)).Zeilen.Select(z => z.Betreff).ShouldBe(["Seitentest 1", "Seitentest 2"]);
        (await p.SeiteAsync(new(Anlass: ["Seitentest A"], Stand: [Zustellstand.Fehlgeschlagen], Weg: [Zustellweg.Mail]), A)).Zeilen.ShouldHaveSingleItem().Bemerkung.ShouldBe("Postfach unbekannt");
        (await p.SeiteAsync(new(Anlass: ["Seitentest A"], Weg: [Zustellweg.Push]), A)).Gesamt.ShouldBe(0);
        (await p.SeiteAsync(new(Nur: [eintraege[1].Id]), A)).Zeilen.ShouldHaveSingleItem().Betreff.ShouldBe("Seitentest 2");
        foreach (var spalte in Enum.GetValues<Postausgangsspalte>())
        {
            (await p.SeiteAsync(new("seitentest", Sortierung: [(spalte, false)]), A)).Gesamt.ShouldBe(3);
        }

        (await p.AnlaesseAsync(A)).ShouldContain("Seitentest B");
    }

    [Fact]
    public async Task Postausgang_sieht_nur_die_Verwaltung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var lena = await db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == "Kemper").Select(n => n.PersonId).SingleAsync(A);
        (await new Postausgang(db, new FesteAusfuehrung(lena), Zeit).DarfEinsehenAsync(A)).Erlaubt.ShouldBeFalse();
    }

    [Fact]
    public async Task Vereinsprofil_aendert_der_Vorstand_ab_Datum()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == "Hoffmann").Select(n => n.PersonId).SingleAsync(A);
        (await new VereinsprofilDienst(db, new FesteAusfuehrung(Demodaten.Vorfuehrperson), Zeit).DarfAendernAsync(A)).Grundcode.ShouldBe("NICHT_VORSTAND");
        var dienst = new VereinsprofilDienst(db, new FesteAusfuehrung(ute), Zeit);
        await dienst.AendernAsync(Vereinsart.Sport, 14, null, null, null, new(2027, 7, 1), abbruch: A);
        (await dienst.ProfilAsync(Heute, A)).StimmrechtAb.ShouldBe(16);
        (await dienst.ProfilAsync(new(2027, 7, 1), A)).StimmrechtAb.ShouldBe(14);
    }

    [Fact]
    public async Task Aufbewahrungsfristen_aus_dem_Vereinsprofil_gelten_fuer_Kader_und_Fundbuero()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var tag = Testdatenbank.Turniertag;
        var zeit = new FesteZeit(new DateTimeOffset(tag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var ute = await db.Gueltig<Personenname>(tag).Where(n => n.Nachname == "Hoffmann").Select(n => n.PersonId).SingleAsync(A);
        var profil = new VereinsprofilDienst(db, new FesteAusfuehrung(ute), zeit);
        (await profil.ProfilAsync(tag, A)).Fristen.ShouldBe(new Aufbewahrungsfristen(90, 90, 14, 365, 365, 365, 90, 90, 365, 90, 365));
        (await Should.ThrowAsync<FachlicherFehler>(() => profil.AendernAsync(Vereinsart.Sport, 16, null, null, null, tag, new(0, 90, 14, 365, 365, 365, 90, 90, 365), abbruch: A)))
            .Grundcode.ShouldBe("FRIST_UNGUELTIG");

        await using var zuruecknehmen = await db.Database.BeginTransactionAsync(A);   // andere Tests rechnen mit der Vorgabe
        await profil.AendernAsync(Vereinsart.Sport, 16, null, null, null, tag, new(10, 5, 14, 365, 365, 365, 90, 90, 365), abbruch: A);
        var gespeichert = await db.Gueltig<Vereinseinstellung>(tag).SingleAsync(A);
        (await db.Gueltig<Aufbewahrungsfrist>(tag).Where(f => f.EinheitId == gespeichert.EinheitId).Select(f => new { f.Art, f.Tage }).ToListAsync(A))
            .Select(f => (f.Art, f.Tage)).ShouldBe([(Aufbewahrungsart.Kaderdaten, 10), (Aufbewahrungsart.Fundsachen, 5)], ignoreOrder: true);   // Wertsachen gleich der Vorgabe: folgt ihr

        var v = Vorgang.Neu("Testdaten", zeit.GetUtcNow().AddDays(-20), Kanal.Startdaten);
        var veranstaltung = new Domain.Veranstaltungen.Veranstaltung { EinheitId = gespeichert.EinheitId, Name = "Fristtest", Ort = "Halle", Datum = tag.AddDays(-11) };
        var turnier = new Domain.Turniere.Turnier { VeranstaltungId = veranstaltung.Id, Beginn = new(10, 0) };
        var mannschaft = new Domain.Turniere.Turniermannschaft { TurnierId = turnier.Id, Name = "Fristtest E1", Setzplatz = 1 };
        var kader = new Domain.Turniere.Kadereintrag { TurniermannschaftId = mannschaft.Id, Name = "Ada" };
        veranstaltung.AngelegtVon(v);
        turnier.AngelegtVon(v);
        mannschaft.AngelegtVon(v);
        kader.AngelegtVon(v);
        db.AddRange(v, veranstaltung, turnier, mannschaft, kader);
        await db.SaveChangesAsync(A);
        await t.Meldungen(db, null).KaderdatenLoeschenAsync(A);
        (await db.Q<Domain.Turniere.Kadereintrag>().AnyAsync(k => k.Id == kader.Id, A)).ShouldBeFalse();

        var fundbuero = new Application.Fundbuero.FundbueroDienst(db, new FesteAusfuehrung(ute), zeit, new Application.Turniere.Turnierereignisse());
        var vorSechsTagen = zeit.GetUtcNow().AddDays(-6);
        var schal = (await fundbuero.ErfassenAsync(new(Domain.Fundbuero.Fundkategorie.Kleidung, "Schal Fristtest", "Halle", vorSechsTagen, null, "Kiste"), A)).Wert;
        var kette = (await fundbuero.ErfassenAsync(new(Domain.Fundbuero.Fundkategorie.Schmuck, "Kette Fristtest", "Halle", vorSechsTagen, null, "Tresor"), A)).Wert;
        var offen = (await fundbuero.AnsichtAsync(A)).Offen;
        (offen.Single(f => f.Id == schal).AbgabeFaellig, offen.Single(f => f.Id == kette).AbgabeFaellig).ShouldBe((true, false));
        await fundbuero.AbgebenAsync(schal, Domain.Fundbuero.Fundverbleib.Gespendet, A);
    }
}
