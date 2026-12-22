using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Datenschutz;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Teilhabe;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Doppelte Personen finden, zusammenführen, zurücknehmen (UC-207, FA-233).</summary>
public class DublettenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = DatenschutzTests.Heute;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private DublettenDienst Dienst(PostgresDatenbank db, Guid? wer = null) =>
        new(db, new FesteAusfuehrung(wer ?? Demodaten.Vorfuehrperson), Zeit, t.Dienst(db, wer ?? Demodaten.Vorfuehrperson, Heute), Testdatenbank.Feldschutz);

    private static Aenderungsprotokoll Protokoll(PostgresDatenbank db) =>
        new(db, new FesteAusfuehrung(Demodaten.Vorfuehrperson), Zeit, [new Personenruecknahme(db, Testdatenbank.Feldschutz)]);

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string vorname, string nachname) => DatenschutzTests.PersonAsync(db, vorname, nachname);

    private static Task<Guid> VorgangAsync(PostgresDatenbank db, Guid doppelt) =>
        db.Q<Dublettenentscheidung>().Where(d => d.PersonId == doppelt && d.Art == Dublettenart.Zusammengefuehrt && d.BeendetDurchId == null).Select(d => d.AngelegtDurchId).SingleAsync(A);

    /// <summary>Was heute zu einer Person gilt, zum Vergleichen vor und nach einer Rücknahme.</summary>
    private static async Task<List<string>> StandAsync(PostgresDatenbank db, Guid p)
    {
        db.ChangeTracker.Clear();
        return
        [
            .. (await db.Gueltig<Personenname>(Heute).Where(n => n.PersonId == p).ToListAsync(A)).Select(n => $"Name {n.Anzeigename} {n.GueltigVon} {n.GueltigBis}"),
            .. (await db.Gueltig<Personenkern>(Heute).Where(n => n.PersonId == p).ToListAsync(A)).Select(n => $"Kern {n.Geburtsdatum} {n.GueltigVon} {n.GueltigBis}"),
            .. (await db.Gueltig<Kontaktweg>(Heute).Where(n => n.PersonId == p).ToListAsync(A)).Select(n => $"Kontakt {n.Art} {n.Reihenfolge} {n.Wert}").Order(),
            .. (await db.Gueltig<Mitgliedschaft>(Heute).Where(n => n.PersonId == p).ToListAsync(A)).Select(n => $"Mitglied {n.EinheitId} {n.Status} {n.GueltigVon}").Order(),
            .. (await db.Gueltig<Bezugsperson>(Heute).Where(n => n.PersonId == p || n.KindId == p).ToListAsync(A)).Select(n => $"Bezug {n.KindId} {n.PersonId}").Order(),
            .. (await db.Q<Sorgebeziehung>().Where(s => s.KindId == p || s.PersonId == p).ToListAsync(A)).Select(s => $"Sorge {s.KindId} {s.PersonId}").Order(),
        ];
    }

    [Fact]
    public async Task Zusammenfuehren_ergaenzt_und_laesst_sich_zuruecknehmen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db);
        var (elif, doppelt) = (await PersonAsync(db, "Elif", "Demir"), await PersonAsync(db, "Elif", "Demir-Kaya"));
        var clara = await PersonAsync(db, "Clara", "Ahlers");
        var paar = (await d.ListeAsync(A)).Single(z => z.LinksId == elif || z.RechtsId == elif);
        new[] { paar.LinksId, paar.RechtsId }.ShouldBe([elif, doppelt], ignoreOrder: true);
        (await d.VergleichAsync(doppelt, elif, A)).Vorschlag.ShouldBe(elif);   // die mit Mitgliedschaft bleibt
        var (vorherE, vorherD) = (await StandAsync(db, elif), await StandAsync(db, doppelt));

        var v = await d.VorschauAsync(doppelt, elif, A);
        v.Uebernommen.ShouldContain(u => u.StartsWith("Telefon und E-Mail", StringComparison.Ordinal));
        (await StandAsync(db, elif)).ShouldBe(vorherE);   // die Vorschau speichert nichts
        (await StandAsync(db, doppelt)).ShouldBe(vorherD);

        await d.ZusammenfuehrenAsync(doppelt, elif, A);
        var danach = await StandAsync(db, elif);
        danach.ShouldContain(z => z.StartsWith("Name Elif Demir ", StringComparison.Ordinal));
        danach.ShouldContain(z => z.Contains("0171 0000004", StringComparison.Ordinal));
        danach.ShouldContain($"Bezug {clara} {elif}");
        danach.Count(z => z.StartsWith("Name", StringComparison.Ordinal)).ShouldBe(1);
        (await StandAsync(db, doppelt)).ShouldBeEmpty();
        (await d.ListeAsync(A)).ShouldNotContain(z => z.LinksId == elif || z.RechtsId == elif);
        (await d.BleibendAsync(doppelt, A)).ShouldBe(elif);
        (await Personenverbleib.NamenAsync(db, Heute, [doppelt], A))[doppelt].ShouldBe("Elif Demir");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.ZusammenfuehrenAsync(doppelt, clara, A))).Grundcode.ShouldBe("SCHON_ZUSAMMENGEFUEHRT");

        var vorgang = await VorgangAsync(db, doppelt);
        await Protokoll(db).ZuruecknehmenAsync(vorgang, "doch zwei Personen", A);
        (await StandAsync(db, elif)).ShouldBe(vorherE);
        (await StandAsync(db, doppelt)).ShouldBe(vorherD);
        (await d.BleibendAsync(doppelt, A)).ShouldBe(doppelt);
        await d.ZusammenfuehrenAsync(doppelt, elif, A);   // danach geht es wieder
    }

    [Fact]
    public async Task Verschiedene_Personen_erscheinen_nicht_mehr()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db);
        var (elif, doppelt) = (await PersonAsync(db, "Elif", "Demir"), await PersonAsync(db, "Elif", "Demir-Kaya"));
        await d.VerschiedenAsync(doppelt, elif, A);
        await d.VerschiedenAsync(elif, doppelt, A);   // zweimal schadet nicht
        (await db.Q<Dublettenentscheidung>().CountAsync(A)).ShouldBe(1);
        (await d.ListeAsync(A)).ShouldNotContain(z => z.LinksId == elif || z.RechtsId == elif);
        (await d.VergleichAsync(elif, doppelt, A)).Verschieden.ShouldBeTrue();

        // Wer es sich anders überlegt, führt trotzdem zusammen; nach der Rücknahme gilt wieder „verschieden“
        await d.ZusammenfuehrenAsync(doppelt, elif, A);
        await Protokoll(db).ZuruecknehmenAsync(await VorgangAsync(db, doppelt), "Irrtum", A);
        (await d.VergleichAsync(elif, doppelt, A)).Verschieden.ShouldBeTrue();
    }

    [Fact]
    public async Task Familie_und_Teilhabeprofil_ziehen_mit_um_und_bleiben_lesbar()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db);
        var (emir, noah, derya) = (await PersonAsync(db, "Emir", "Yilmaz"), await PersonAsync(db, "Noah", "Overbeck"), await PersonAsync(db, "Derya", "Yilmaz"));
        async Task<List<string>> TexteAsync(Guid p)
        {
            db.ChangeTracker.Clear();
            return [.. (await db.Q<Teilhabeangabe>().Where(a => a.PersonId == p).OrderBy(a => a.Id).ToListAsync(A)).Select(a => Testdatenbank.Feldschutz.Entschluesseln(a.Geheimtext, a.Bindung))];
        }

        var texte = await TexteAsync(emir);
        texte.ShouldNotBeEmpty();
        var (vorherE, vorherN) = (await StandAsync(db, emir), await StandAsync(db, noah));
        await d.ZusammenfuehrenAsync(emir, noah, A);
        (await TexteAsync(noah)).ShouldBe(texte);
        (await db.Q<Sorgebeziehung>().AnyAsync(s => s.KindId == noah && s.PersonId == derya, A)).ShouldBeTrue();

        await Protokoll(db).ZuruecknehmenAsync(await VorgangAsync(db, emir), "verwechselt", A);
        (await TexteAsync(emir)).ShouldBe(texte);
        (await TexteAsync(noah)).ShouldBeEmpty();
        (await StandAsync(db, emir)).ShouldBe(vorherE);
        (await StandAsync(db, noah)).ShouldBe(vorherN);
    }

    [Fact]
    public async Task Zweite_Anmeldung_wird_gesperrt_die_eigene_bleibt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db);
        var (olaf, bernd) = (await db.Q<Zugang>().Where(z => z.Kennung == "olaf.kortmann").Select(z => z.PersonId).SingleAsync(A), await PersonAsync(db, "Bernd", "Albers"));
        (await d.VorschauAsync(olaf, bernd, A)).Hinweise.ShouldContain(h => h.Contains("olaf.kortmann", StringComparison.Ordinal));
        await d.ZusammenfuehrenAsync(olaf, bernd, A);
        var zugaenge = await db.Q<Zugang>().ToDictionaryAsync(z => z.Kennung, z => z.Id, A);
        var gesperrt = await db.Gueltig<Zugangssperre>(Heute).Select(s => s.ZugangId).ToListAsync(A);
        gesperrt.ShouldContain(zugaenge["olaf.kortmann"]);
        gesperrt.ShouldNotContain(zugaenge["bernd.albers"]);
        await Protokoll(db).ZuruecknehmenAsync(await VorgangAsync(db, olaf), "verwechselt", A);
        (await db.Gueltig<Zugangssperre>(Heute).AnyAsync(s => s.ZugangId == zugaenge["olaf.kortmann"], A)).ShouldBeFalse();

        (await Should.ThrowAsync<FachlicherFehler>(() => d.ZusammenfuehrenAsync(Demodaten.Vorfuehrperson, bernd, A))).Grundcode.ShouldBe("EIGENER_EINTRAG");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.ZusammenfuehrenAsync(bernd, bernd, A))).Grundcode.ShouldBe("DIESELBE");
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, bernd).ListeAsync(A));
    }

    [Fact]
    public async Task Anonymisieren_erfasst_auch_den_aufgegangenen_Eintrag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db);
        var (olaf, doppelt) = (await db.Q<Zugang>().Where(z => z.Kennung == "olaf.kortmann").Select(z => z.PersonId).SingleAsync(A), await PersonAsync(db, "Elif", "Demir-Kaya"));
        await d.ZusammenfuehrenAsync(doppelt, olaf, A);
        var vorgang = await VorgangAsync(db, doppelt);
        var spaeter = new DateOnly(2040, 1, 2);   // nach allen Aufbewahrungsfristen
        var datenschutz = DatenschutzTests.Dienst(db, Demodaten.Vorfuehrperson, spaeter);
        await datenschutz.AnonymisierenAsync(olaf, A);
        db.ChangeTracker.Clear();
        (await db.Q<Personenname>().AnyAsync(n => n.PersonId == doppelt || n.Nachname == "Demir-Kaya", A)).ShouldBeFalse();
        (await db.Q<Personenkern>().AnyAsync(n => n.PersonId == doppelt, A)).ShouldBeFalse();
        (await db.Q<Kontaktweg>().AnyAsync(k => k.PersonId == doppelt || k.PersonId == olaf, A)).ShouldBeFalse();
        (await Should.ThrowAsync<FachlicherFehler>(() => Protokoll(db).ZuruecknehmenAsync(vorgang, "zu spät", A))).Grundcode.ShouldBe("ANONYMISIERT");
    }
}
