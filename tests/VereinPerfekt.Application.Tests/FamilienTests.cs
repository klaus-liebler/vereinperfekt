using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Familie pflegen: Sorgerecht, Befugnisse, Sperren, Bezugspersonen (FA-229).</summary>
public class FamilienTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private FamilienDienst Dienst(PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), Zeit, t.Dienst(db, wer, Heute));

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string nachname, string vorname) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    private static async Task<IReadOnlyList<Befugnis>> WirksamAsync(PostgresDatenbank db, Guid kind, Guid person, DateOnly tag) =>
        (await Familienrechte.VertretungenAsync(db, tag, s => s.KindId == kind && s.PersonId == person, A)).SingleOrDefault()?.Befugnisse ?? [];

    [Fact]
    public async Task Sorge_Befugnisse_und_Sperre_wirken_ab_Datum_und_enden()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, Jonas);
        var kind = await PersonAsync(db, "Brinkmann", "Ida");
        var vater = await d.PersonAnlegenAsync("Tobias", "Brinkmann-Neu", null, "tobias@verein.example.org", null, A);
        (await d.PersonenAsync(A)).ShouldContain(p => p.Id == vater);

        (await Should.ThrowAsync<FachlicherFehler>(() => d.SorgeSetzenAsync(kind, kind, Sorgeart.GemeinsamesSorgerecht, Heute, null, A))).Grundcode.ShouldBe("DIESELBE_PERSON");
        var geboren = await db.Gueltig<Personenkern>(Heute).Where(k => k.PersonId == kind).Select(k => k.Geburtsdatum).SingleAsync(A);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.SorgeSetzenAsync(kind, vater, Sorgeart.GemeinsamesSorgerecht, geboren.AddDays(-1), null, A))).Grundcode.ShouldBe("SORGE_VOR_GEBURT");
        await d.SorgeSetzenAsync(kind, vater, Sorgeart.GemeinsamesSorgerecht, Heute, null, A);
        (await WirksamAsync(db, kind, vater, Heute)).ShouldContain(Befugnis.Zustellung);

        // Abweichung ab einem späteren Tag; gleich dem Standard heißt: keine Abweichung speichern
        var zeile = (await d.PflegeAsync(kind, A)).Sorge.Single(s => s.AnderePersonId == vater);
        await d.BefugnisSetzenAsync(zeile.Id, Befugnis.Zahlung, false, Heute.AddDays(5), A);
        await d.BefugnisSetzenAsync(zeile.Id, Befugnis.Auskunft, true, Heute, A);
        (await db.Q<Befugnisabweichung>().CountAsync(a => a.SorgebeziehungId == zeile.Id, A)).ShouldBe(1);
        (await WirksamAsync(db, kind, vater, Heute)).ShouldContain(Befugnis.Zahlung);
        (await WirksamAsync(db, kind, vater, Heute.AddDays(5))).ShouldNotContain(Befugnis.Zahlung);

        // Sorgeart ändert sich ab Datum, die alte bleibt davor
        await d.SorgeSetzenAsync(kind, vater, Sorgeart.ElternteilOhneSorgerecht, Heute.AddDays(10), "Beschluss", A);
        (await WirksamAsync(db, kind, vater, Heute.AddDays(9))).ShouldContain(Befugnis.Auskunft);
        (await WirksamAsync(db, kind, vater, Heute.AddDays(10))).ShouldNotContain(Befugnis.Zustellung);

        // Kontaktsperre nimmt alles, Abholverbot nur das Abholen
        await d.SperreSetzenAsync(kind, vater, Sperrart.Abholverbot, Heute, null, A);
        (await WirksamAsync(db, kind, vater, Heute)).ShouldNotContain(Befugnis.Abholung);
        (await WirksamAsync(db, kind, vater, Heute)).ShouldContain(Befugnis.Zustellung);
        await d.SperreSetzenAsync(kind, vater, Sperrart.Kontaktsperre, Heute.AddDays(2), "F 12/26", A);
        (await WirksamAsync(db, kind, vater, Heute.AddDays(2))).ShouldBeEmpty();
        await d.SperreBeendenAsync(kind, vater, Sperrart.Kontaktsperre, Heute.AddDays(3), A);
        (await WirksamAsync(db, kind, vater, Heute.AddDays(4))).ShouldContain(Befugnis.Zustellung);

        await d.SorgeBeendenAsync(zeile.Id, Heute.AddDays(20), "Umzug ins Ausland", A);
        (await WirksamAsync(db, kind, vater, Heute.AddDays(21))).ShouldBeEmpty();
        (await db.Q<Befugnisabweichung>().Where(a => a.SorgebeziehungId == zeile.Id && a.ErsetztDurchId == null).AllAsync(a => a.GueltigBis == Heute.AddDays(21), A)).ShouldBeTrue();
    }

    [Fact]
    public async Task In_den_Demodaten_beginnt_keine_Sorge_vor_der_Geburt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var zuFrueh = await (from v in db.Q<Sorgebeziehungsversion>()
                             join s in db.Q<Sorgebeziehung>() on v.SorgebeziehungId equals s.Id
                             join k in db.Q<Personenkern>() on s.KindId equals k.PersonId
                             where v.ErsetztDurchId == null && k.ErsetztDurchId == null && v.GueltigVon < k.Geburtsdatum
                             select s.KindId).CountAsync(A);
        zuFrueh.ShouldBe(0);
    }

    [Fact]
    public async Task Bezugspersonen_eintragen_und_beenden_nur_durch_die_Verwaltung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, Jonas);
        var kind = await PersonAsync(db, "Brinkmann", "Ida");
        var oma = await d.PersonAnlegenAsync("Gisela", "Brinkmann", new DateOnly(1950, 3, 1), null, "0170 000000", A);
        await d.BezugSetzenAsync(kind, oma, Bezugsfunktion.Notfallkontakt, 2, Heute, A);
        await d.BezugSetzenAsync(kind, oma, Bezugsfunktion.Notfallkontakt, 1, Heute.AddDays(1), A);
        var bezug = (await d.PflegeAsync(kind, A)).Bezug.Single(b => b.AnderePersonId == oma);
        bezug.Reihenfolge.ShouldBe(2);
        (await d.PflegeAsync(oma, A)).Bezug.Single().IstKind.ShouldBeTrue();
        await d.BezugBeendenAsync(kind, oma, Bezugsfunktion.Notfallkontakt, Heute.AddDays(5), A);
        (await db.Gueltig<Bezugsperson>(Heute.AddDays(6)).AnyAsync(b => b.PersonId == oma, A)).ShouldBeFalse();
        (await Should.ThrowAsync<FachlicherFehler>(() => d.BezugBeendenAsync(kind, oma, Bezugsfunktion.Notfallkontakt, Heute.AddDays(9), A))).Grundcode.ShouldBe("NICHT_GUELTIG");

        var lena = await PersonAsync(db, "Kemper", "Lena");
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).PflegeAsync(kind, A));
    }
}
