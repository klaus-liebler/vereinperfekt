using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Identitaet;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Zugänge anlegen und sperren, Ersteinrichtung einer leeren Datenbank (FA-228).</summary>
public class ZugangTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private ZugangDienst Dienst(PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), Zeit, t.Dienst(db, wer, Heute), new Application.Kommunikation.Postausgang(db, new FesteAusfuehrung(wer), Zeit));

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string nachname, string vorname) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    [Fact]
    public async Task Zugang_anlegen_prueft_Kennung_und_haelt_Sperren_bitemporal_fest()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, Jonas);
        var ida = await PersonAsync(db, "Brinkmann", "Ida");
        (await d.ZugangAsync(ida, A)).ShouldBeNull();
        (await d.VorschlagAsync(ida, A)).ShouldBe("ida.brinkmann");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.AnlegenAsync(ida, "Ida B!", A))).Grundcode.ShouldBe("KENNUNG_UNGUELTIG");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.AnlegenAsync(ida, "jonas.brinkmann", A))).Grundcode.ShouldBe("KENNUNG_VERGEBEN");
        var id = await d.AnlegenAsync(ida, "Ida.Brinkmann", A);
        (await d.ZugangAsync(ida, A)).ShouldBe(new Zugangsangaben(id, "ida.brinkmann", false));
        (await Should.ThrowAsync<FachlicherFehler>(() => d.AnlegenAsync(ida, "ida2", A))).Grundcode.ShouldBe("SCHON_ZUGANG");

        await d.SperreFesthaltenAsync(id, true, A);
        await d.SperreFesthaltenAsync(id, true, A);   // zweimal: keine zweite Version
        (await db.Q<Zugangssperre>().CountAsync(s => s.ZugangId == id, A)).ShouldBe(1);
        (await d.ZugangAsync(ida, A))!.Gesperrt.ShouldBeTrue();
        await d.SperreFesthaltenAsync(id, false, A);
        (await d.ZugangAsync(ida, A))!.Gesperrt.ShouldBeFalse();

        var lena = await PersonAsync(db, "Kemper", "Lena");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).AnlegenAsync(ida, "x.y.z", A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
    }

    [Fact]
    public async Task Vereinsname_gilt_ab_Datum_und_der_alte_bleibt_davor()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await PersonAsync(db, "Hoffmann", "Ute");
        var profil = new VereinsprofilDienst(db, new FesteAusfuehrung(ute), Zeit);
        (await Should.ThrowAsync<FachlicherFehler>(() => profil.NameAendernAsync("SC26 Greven", Heute, null, A))).Grundcode.ShouldBe("UNVERAENDERT");
        await profil.NameAendernAsync("SC 1926 Greven e. V.", Heute.AddDays(10), "Satzungsänderung", A);
        (await VereinsprofilDienst.VereinsnameAsync(db, Heute, A)).ShouldBe("SC26 Greven");
        (await VereinsprofilDienst.VereinsnameAsync(db, Heute.AddDays(10), A)).ShouldBe("SC 1926 Greven e. V.");
        var lena = await PersonAsync(db, "Kemper", "Lena");
        (await Should.ThrowAsync<FachlicherFehler>(() => new VereinsprofilDienst(db, new FesteAusfuehrung(lena), Zeit).NameAendernAsync("X Y", Heute, null, A))).Grundcode.ShouldBe("NICHT_VORSTAND");
    }

    [Fact]
    public async Task Einrichtung_nur_ohne_Verein_und_legt_Geschaeftsfuehrung_mit_Zugang_an()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var e = new EinrichtungsDienst(db, Zeit);
        var angaben = new Einrichtung("SV Neuanfang", Vereinsart.Musik, null, "Erika", "Muster", new(1970, 5, 1), "erika@verein.example.org", "erika.muster");
        (await e.NoetigAsync(A)).ShouldBeFalse();
        (await Should.ThrowAsync<FachlicherFehler>(() => e.EinrichtenAsync(angaben, A))).Grundcode.ShouldBe("SCHON_EINGERICHTET");

        // Leere Datenbank nachstellen: der Verein ist nicht mehr aktuell bekannt.
        var v = await db.Q<Vorgang>().Select(x => x.Id).FirstAsync(A);
        await db.Q<Einheitsangaben>().Where(x => x.Art == Einheitsart.Verein).ExecuteUpdateAsync(s => s.SetProperty(x => x.ErsetztDurchId, v), A);
        (await e.NoetigAsync(A)).ShouldBeTrue();
        (await Should.ThrowAsync<FachlicherFehler>(() => e.EinrichtenAsync(angaben with { Mail = "kein-at" }, A))).Grundcode.ShouldBe("ANGABEN_FEHLEN");
        var zugang = await e.EinrichtenAsync(angaben, A);
        db.ChangeTracker.Clear();
        var z = await db.Q<Zugang>().SingleAsync(x => x.Id == zugang, A);
        z.Kennung.ShouldBe("erika.muster");
        (await db.Gueltig<Funktion>(Heute).SingleAsync(f => f.PersonId == z.PersonId, A)).Rolle.ShouldBe(Rolle.Geschaeftsfuehrung);
        (await e.NoetigAsync(A)).ShouldBeFalse();
    }
}
