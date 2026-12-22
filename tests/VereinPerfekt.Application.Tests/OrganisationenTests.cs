using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Fremde Vereine und Firmen: Verwendung aus dem Modell, umbenennen (FA-232).</summary>
public class OrganisationenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private OrganisationenDienst Dienst(PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), Zeit, t.Dienst(db, wer, Heute));

    private static Task<Guid> OrgAsync(PostgresDatenbank db, string name) => db.Q<Organisation>().Where(o => o.Name == name).Select(o => o.Id).SingleAsync(A);

    [Theory]
    [InlineData("SV Auental", "Sportverein Auental e. V.", true)]
    [InlineData("Bäckerei Ährengold", "Baeckerei Aehrengold", true)]
    [InlineData("FC Wiesenau 1920", "FC Wiesenau", true)]
    [InlineData("SV Auental", "SV Auentahl", true)]
    [InlineData("SV Auental", "SC Auental 09", false)]
    [InlineData("Fußballverband Auenland", "Schachbund Auenland", false)]
    [InlineData("Stadt Auental", "SV Auental", false)]
    public void Doppel_erkennt_Abkuerzungen_und_Tippfehler(string a, string b, bool doppelt) =>
        OrganisationenDienst.Aehnlich(OrganisationenDienst.Kennwoerter(a), OrganisationenDienst.Kennwoerter(b)).ShouldBe(doppelt);

    [Fact]
    public async Task Zusammenfuehren_haengt_alles_um_und_laesst_sich_zuruecknehmen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var aussen = await db.Database.BeginTransactionAsync(A);
        var d = Dienst(db, Demodaten.Vorfuehrperson);
        var (lsb, fv) = (await OrgAsync(db, "Landessportbund Auenland"), await OrgAsync(db, "Fußballverband Auenland"));
        int Zahl(IReadOnlyList<Organisationszeile> l, Guid id) => l.Single(o => o.Id == id).Verwendung.Sum(v => int.Parse(v[(v.LastIndexOf('(') + 1)..^1], System.Globalization.CultureInfo.InvariantCulture));
        var vorher = await d.ListeAsync(A);
        var (nLsb, nFv) = (Zahl(vorher, lsb), Zahl(vorher, fv));
        nLsb.ShouldBeGreaterThan(2);   // Bestandsmeldung (Ereignis), Ehrungsregel (Arbeitsdaten), Verbandszugehörigkeit (bitemporal)

        var vorschau = await d.VorschauAsync(lsb, fv, A);
        vorschau.Uebernommen.ShouldContain(u => u.StartsWith("Bestandsmeldung", StringComparison.Ordinal));
        vorschau.Uebernommen.ShouldContain(u => u.StartsWith("Verbandszugehörigkeit", StringComparison.Ordinal));
        (await d.ListeAsync(A)).Count.ShouldBe(vorher.Count);   // Probe hat nichts gespeichert

        await d.ZusammenfuehrenAsync(lsb, fv, A);
        var danach = await d.ListeAsync(A);
        danach.ShouldNotContain(o => o.Id == lsb);
        Zahl(danach, fv).ShouldBe(nLsb + nFv);
        (await OrganisationsDienst.FindenOderAnlegenAsync(db, "landessportbund auenland", db.NeuerVorgang("Probe", new FesteAusfuehrung(null), Zeit), A)).Id.ShouldBe(fv);
        db.ChangeTracker.Clear();

        // Zurücknehmen über das Änderungsprotokoll
        var protokoll = new Aenderungsprotokoll(db, new FesteAusfuehrung(Demodaten.Vorfuehrperson), Zeit, [new Organisationsruecknahme(db)]);
        var vorgang = await db.Q<Organisation>().Where(o => o.Id == lsb).Select(o => o.BeendetDurchId!.Value).SingleAsync(A);
        (await protokoll.ZuruecknehmbarAsync(vorgang, A)).Erlaubt.ShouldBeTrue();
        await protokoll.ZuruecknehmenAsync(vorgang, "doch zwei Verbände", A);
        var zurueck = await d.ListeAsync(A);
        (Zahl(zurueck, lsb), Zahl(zurueck, fv)).ShouldBe((nLsb, nFv));
        (await protokoll.ZuruecknehmbarAsync(vorgang, A)).Grundcode.ShouldBe("SCHON_ZURUECK");
    }

    [Fact]
    public async Task Was_der_bleibende_schon_hat_bleibt_beim_doppelten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var d = Dienst(db, Demodaten.Vorfuehrperson);
        var (djk, fc) = (await OrgAsync(db, "DJK Lehmbeck"), await OrgAsync(db, "FC Wiesenau"));
        (await Should.ThrowAsync<FachlicherFehler>(() => d.ZusammenfuehrenAsync(djk, djk, A))).Grundcode.ShouldBe("DIESELBE");
        (await d.VorschauAsync(djk, fc, A)).Verbleibt.ShouldBe(["Vereinszeichen (1)"]);
        (await d.ZusammenfuehrenAsync(djk, fc, A)).Meldung.ShouldContain("Vereinszeichen");
        (await db.Q<VereinPerfekt.Domain.Turniere.Turniermannschaft>().AnyAsync(m => m.OrganisationId == djk, A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Verwendung_zaehlt_und_Umbenennen_bleibt_eindeutig()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var d = Dienst(db, Demodaten.Vorfuehrperson);
        var liste = await d.ListeAsync(A);
        liste.ShouldNotBeEmpty();
        liste.ShouldContain(o => o.Verwendung.Count > 0);
        var (a, b) = (liste[0], liste[1]);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.UmbenennenAsync(a.Id, b.Name.ToUpperInvariant(), null, A))).Grundcode.ShouldBe("SCHON_VORHANDEN");
        await d.UmbenennenAsync(a.Id, a.Name + " 1920 e. V.", "Auental", A);
        (await db.Q<Organisation>().SingleAsync(o => o.Id == a.Id, A)).Name.ShouldBe(a.Name + " 1920 e. V.");

        var lena = await db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == "Kemper" && n.Vorname == "Lena").Select(n => n.PersonId).SingleAsync(A);
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).ListeAsync(A));
    }
}
