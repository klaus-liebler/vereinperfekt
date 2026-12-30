using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Änderungsprotokoll über alle Tabellen und allgemeines Zurücknehmen (FA-216, FA-226).</summary>
public class AenderungsprotokollTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit(int minuten = 0) => new(new DateTimeOffset(Heute.ToDateTime(new(10, minuten)), TimeSpan.Zero));

    private static Aenderungsprotokoll Protokoll(PostgresDatenbank db, Guid wer, int minuten = 0) => new(db, new FesteAusfuehrung(wer), Zeit(minuten));

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string nachname, string vorname) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    private static Task<string> NachnameAsync(PostgresDatenbank db, Guid person) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.PersonId == person).Select(n => n.Nachname).SingleAsync(A);

    [Fact]
    public async Task Namensaenderung_zeigt_vorher_nachher_und_laesst_sich_zuruecknehmen_auch_die_Ruecknahme()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ida = await PersonAsync(db, "Brinkmann", "Ida");
        await t.Dienst(db, Jonas, Heute).NameAendernAsync(ida, "Ida", "Brinkmann-Tippfehler", Heute, Erfassungsart.Korrektur, "Schreibweise", A);
        db.ChangeTracker.Clear();
        var v = await db.Q<Vorgang>().Where(x => x.Grund == "Schreibweise").Select(x => x.Id).SingleAsync(A);

        var zeile = await Protokoll(db, Jonas).ZeileAsync(v, A);
        zeile.ShouldSatisfyAllConditions(z => z.Zuruecknehmen.Erlaubt.ShouldBeTrue(), z => z.Betroffen.ShouldContain("Personenname"), z => z.Wer.ShouldBe("Jonas Brinkmann"));
        (await Protokoll(db, Jonas).DetailAsync(v, A)).ShouldContain(d => d.Angabe == "Nachname" && d.Vorher == "Brinkmann" && d.Nachher == "Brinkmann-Tippfehler");

        (await Should.ThrowAsync<FachlicherFehler>(() => Protokoll(db, Jonas).ZuruecknehmenAsync(v, " ", A))).Grundcode.ShouldBe("GRUND_FEHLT");
        await Protokoll(db, Jonas, 1).ZuruecknehmenAsync(v, "Versehen", A);
        db.ChangeTracker.Clear();
        (await NachnameAsync(db, ida)).ShouldBe("Brinkmann");
        (await Protokoll(db, Jonas).ZeileAsync(v, A)).ShouldSatisfyAllConditions(z => z.Zuruecknehmen.Grundcode.ShouldBe("SCHON_ZURUECK"), z => z.Stand!.ShouldStartWith("zurückgenommen"));

        // Die Rücknahme ist selbst ein Vorgang und lässt sich zurücknehmen.
        var u = await db.Q<Vorgang>().Where(x => x.NimmtZurueckId == v).Select(x => x.Id).SingleAsync(A);
        await Protokoll(db, Jonas, 2).ZuruecknehmenAsync(u, "doch richtig", A);
        db.ChangeTracker.Clear();
        (await NachnameAsync(db, ida)).ShouldBe("Brinkmann-Tippfehler");
    }

    [Fact]
    public async Task Spaeter_geaendertes_Ereignisse_und_Rechte_werden_abgelehnt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ida, lena) = (await PersonAsync(db, "Brinkmann", "Ida"), await PersonAsync(db, "Kemper", "Lena"));
        await t.Dienst(db, Jonas, Heute).NameAendernAsync(ida, "Ida", "Erst", Heute, Erfassungsart.Korrektur, "erste", A);
        await t.Dienst(db, Jonas, Heute).NameAendernAsync(ida, "Ida", "Zweit", Heute, Erfassungsart.Korrektur, "zweite", A);
        db.ChangeTracker.Clear();
        var erste = await db.Q<Vorgang>().Where(x => x.Grund == "erste").Select(x => x.Id).SingleAsync(A);
        (await Protokoll(db, Jonas).ZuruecknehmbarAsync(erste, A)).Grundcode.ShouldBe("SPAETER_GEAENDERT");

        await new Application.Datenschutz.Ausgabeprotokoll(db, new FesteAusfuehrung(Jonas), Zeit()).FesthaltenAsync("Liste", "1 Zeile", A);
        var ausgabe = await db.Q<Vorgang>().Where(x => x.Art == Application.Datenschutz.Ausgabeprotokoll.Art).Select(x => x.Id).FirstAsync(A);
        (await Protokoll(db, Jonas).ZuruecknehmbarAsync(ausgabe, A)).Grundcode.ShouldBe("NICHTS_GEAENDERT");

        var ereignis = await db.Q<Domain.Fundbuero.Fundsache>().Select(f => f.AngelegtDurchId).FirstAsync(A);
        (await Protokoll(db, Jonas).ZuruecknehmbarAsync(ereignis, A)).Grundcode.ShouldBe("FACHLICH_ZURUECKNEHMEN");

        (await Protokoll(db, lena).ZuruecknehmbarAsync(erste, A)).Grundcode.ShouldBe("NICHT_VERWALTEND");
        (await Protokoll(db, Jonas).SeiteAsync(new(Anzahl: 500), A)).Zeilen.ShouldContain(z => z.Id == erste);
    }

    [Fact]
    public async Task Suche_Filter_Reihenfolge_und_Ausschnitt_kommen_aus_der_Datenbank()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var mats = await PersonAsync(db, "Brinkmann", "Mats");
        await t.Dienst(db, Jonas, Heute).NameAendernAsync(mats, "Mats", "Seitentest", Heute, Erfassungsart.Korrektur, "Prüfstein für die Suche", A);
        db.ChangeTracker.Clear();
        var v = await db.Q<Vorgang>().Where(x => x.Grund == "Prüfstein für die Suche").SingleAsync(A);
        var p = Protokoll(db, Jonas, 5);

        var auswahl = await p.AuswahlAsync(30, A);
        auswahl.ShouldSatisfyAllConditions(a => a.Alles.ShouldBeTrue(), a => a.Arten.ShouldContain(v.Art), a => a.Handelnde.ShouldContain("Jonas Brinkmann"));
        (await p.SeiteAsync(new(Suche: "prüfstein"), A)).Zeilen.ShouldHaveSingleItem().Id.ShouldBe(v.Id);
        (await p.SeiteAsync(new(Suche: "Jonas Brinkman", Anzahl: 500), A)).Zeilen.ShouldContain(z => z.Id == v.Id);   // Tippfehler
        (await p.SeiteAsync(new(Arten: [v.Art], Handelnde: ["Jonas Brinkmann"], Kanaele: [v.Kanal], Anzahl: 500), A)).Zeilen.ShouldAllBe(z => z.Art == v.Art && z.Wer == "Jonas Brinkmann");
        (await p.SeiteAsync(new(Handelnde: ["Niemand Hier"]), A)).Gesamt.ShouldBe(0);

        var alle = await p.SeiteAsync(new(Tage: 3660, Anzahl: int.MaxValue), A);
        alle.Zeilen.Count.ShouldBe(alle.Gesamt);
        alle.Zeilen.Select(z => z.Zeitpunkt).ShouldBeInOrder(SortDirection.Descending);
        (await p.SeiteAsync(new(Tage: 3660, Ab: 1, Anzahl: 2), A)).Zeilen.Select(z => z.Id).ShouldBe(alle.Zeilen.Skip(1).Take(2).Select(z => z.Id));
        foreach (var spalte in Enum.GetValues<Protokollspalte>())
        {
            (await p.SeiteAsync(new(Sortierung: spalte, Absteigend: false, Anzahl: 3), A)).Zeilen.ShouldNotBeEmpty();
        }

        (await p.SeiteAsync(new(NurZurueckgenommene: true, Anzahl: 500), A)).Zeilen.ShouldNotContain(z => z.Id == v.Id);
        await Protokoll(db, Jonas, 6).ZuruecknehmenAsync(v.Id, "Probe vorbei", A);
        db.ChangeTracker.Clear();
        (await p.SeiteAsync(new(NurZurueckgenommene: true, Anzahl: 500), A)).Zeilen.ShouldContain(z => z.Id == v.Id);
    }

    [Fact]
    public async Task Abteilungsleitung_sieht_nur_ihre_Personen_und_nimmt_nichts_zurueck()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var petra = await PersonAsync(db, "Lohmann", "Petra");
        var abteilung = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == petra && f.Rolle == Rolle.Abteilungsleitung).Select(f => f.EinheitId).SingleAsync(A);
        var fremd = await PersonAsync(db, "Albers", "Bernd");
        (await db.Gueltig<Mitgliedschaft>(Heute).AnyAsync(m => m.PersonId == fremd && m.EinheitId == abteilung, A)).ShouldBeFalse();
        await t.Dienst(db, Jonas, Heute).NameAendernAsync(petra, "Petra", "Lohmann-Eigen", Heute, Erfassungsart.Korrektur, "eigene", A);
        await t.Dienst(db, Jonas, Heute).NameAendernAsync(fremd, "Bernd", "Albers-Fremd", Heute, Erfassungsart.Korrektur, "fremde", A);
        db.ChangeTracker.Clear();
        var eigene = await db.Q<Vorgang>().Where(x => x.Grund == "eigene").Select(x => x.Id).SingleAsync(A);
        var andere = await db.Q<Vorgang>().Where(x => x.Grund == "fremde").Select(x => x.Id).SingleAsync(A);
        var p = Protokoll(db, petra, 5);

        (await p.AuswahlAsync(30, A)).Alles.ShouldBeFalse();
        var zeilen = (await p.SeiteAsync(new(Tage: 3660, Anzahl: int.MaxValue), A)).Zeilen;
        zeilen.Single(z => z.Id == eigene).Betroffen.ShouldBe("Petra Lohmann-Eigen (Personenname)");
        zeilen.ShouldNotContain(z => z.Id == andere);
        zeilen.ShouldAllBe(z => z.Betroffen.Length > 0 && !z.Zuruecknehmen.Erlaubt);
        (await p.SeiteAsync(new(Nur: [andere]), A)).Gesamt.ShouldBe(0);
        (await p.DetailAsync(eigene, A)).ShouldAllBe(d => d.Bereich == nameof(Personenname));
        (await p.DetailAsync(andere, A)).ShouldBeEmpty();
        (await Should.ThrowAsync<FachlicherFehler>(() => p.ZeileAsync(andere, A))).Grundcode.ShouldBe("VORGANG_UNBEKANNT");
        (await Should.ThrowAsync<FachlicherFehler>(() => p.ZuruecknehmenAsync(eigene, "nein", A))).Grundcode.ShouldBe("NUR_LESEN");
        (await p.HeuteAutomatischAsync(A)).ShouldBeNull();   // die Automatik betrifft den ganzen Verein
    }
}
