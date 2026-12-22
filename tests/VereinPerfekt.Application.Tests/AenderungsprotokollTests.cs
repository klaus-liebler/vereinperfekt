using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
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
        (await Protokoll(db, Jonas).ListeAsync(30, A)).ShouldContain(z => z.Id == erste);
    }
}
