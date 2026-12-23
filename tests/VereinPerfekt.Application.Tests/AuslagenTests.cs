using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using CorePerfect.Auslagen;

namespace VereinPerfekt.Application.Tests;

/// <summary>Auslagen (FA-309): einreichen, vier Augen, bar oder in der Sammelüberweisung erstatten, Beleg an der Buchung.</summary>
public class AuslagenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly Belegdatei Bon = new("bon.pdf", Encoding.ASCII.GetBytes("%PDF-1.7 Bon"));

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static async Task<(AuslagenDienst A, AbrechnungsDienst D, BuchhaltungsDienst B)> AlsAsync(PostgresDatenbank db, string kennung)
    {
        var wer = new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A));
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero));
        var buch = new BuchhaltungsDienst(db, wer, zeit);
        return (new(db, wer, zeit, buch, new(db, wer, zeit)), new(db, wer, zeit, buch), buch);
    }

    private static async Task<Guid> EinreichenAsync(AuslagenDienst dienst, Guid ziel, string zweck, long cent)
    {
        await dienst.AuslageEinreichenAsync(new(Heute.AddDays(-2), zweck, cent, ziel, [Bon]), A);
        return (await dienst.MeineAuslagenAsync(A)).Zeilen.Single(z => z.Zweck == zweck).Id;
    }

    [Fact]
    public async Task Vier_Augen_und_nur_im_eigenen_Bereich()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (nina, petra, lena, ute) = (await AlsAsync(db, "nina.rolfes"), await AlsAsync(db, "petra.lohmann"), await AlsAsync(db, "lena.kemper"), await AlsAsync(db, "ute.hoffmann"));
        var team = await db.Q<Einheitsangaben>().Where(e => e.Name.Contains("Inklusion") && e.ErsetztDurchId == null && e.Art != Einheitsart.Gremium).Select(e => e.EinheitId).FirstAsync(A);
        var verein = await db.Q<Einheitsangaben>().Where(e => e.Art == Einheitsart.Verein && e.ErsetztDurchId == null).Select(e => e.EinheitId).FirstAsync(A);
        (await GrundcodeAsync(() => nina.A.AuslageEinreichenAsync(new(Heute, "ohne Beleg", 100, team, []), A))).ShouldBe("BELEG_FEHLT");
        (await GrundcodeAsync(() => nina.A.AuslageEinreichenAsync(new(Heute, "falsch", 100, Guid.NewGuid(), [Bon]), A))).ShouldBe("KOSTENSTELLE_UNBEKANNT");
        var baelle = await EinreichenAsync(nina.A, team, "Weiche Bälle", 2490);
        var kuchen = await EinreichenAsync(nina.A, verein, "Kuchen", 1200);
        var eigene = await EinreichenAsync(ute.A, verein, "Briefmarken", 850);

        var offen = (await petra.A.AuslagenZurFreigabeAsync(A)).Select(z => z.Id).ToList();
        (offen.Contains(baelle), offen.Contains(kuchen)).ShouldBe((true, false));
        (await ute.A.AuslagenZurFreigabeAsync(A)).ShouldNotContain(z => z.Id == eigene);
        (await lena.A.AuslagenZurFreigabeAsync(A)).ShouldBeEmpty();
        (await GrundcodeAsync(() => ute.A.AuslageFreigebenAsync(eigene, A))).ShouldBe("EIGENE_AUSLAGE");
        (await GrundcodeAsync(() => petra.A.AuslageFreigebenAsync(kuchen, A))).ShouldBe("KEINE_FREIGABE");
        (await GrundcodeAsync(() => lena.A.AuslageZurueckziehenAsync(baelle, A))).ShouldBe("AUSLAGE_UNBEKANNT");

        var beleg = (await nina.A.MeineAuslagenAsync(A)).Zeilen.Single(z => z.Id == baelle).Belege.Single().Id;
        (await petra.A.BelegAsync(beleg, A)).Format.ShouldBe(Dateiformat.Pdf);
        (await GrundcodeAsync(() => lena.A.BelegAsync(beleg, A))).ShouldBe("BELEG_UNBEKANNT");

        (await GrundcodeAsync(() => petra.A.AuslageZurueckgebenAsync(baelle, " ", A))).ShouldBe("GRUND_FEHLT");
        await petra.A.AuslageZurueckgebenAsync(baelle, "Der Beleg ist unscharf", A);
        var zurueck = (await nina.A.MeineAuslagenAsync(A)).Zeilen.Single(z => z.Id == baelle);
        (zurueck.Stand, zurueck.Grund).ShouldBe((Auslagenstand.Zurueckgegeben, "Der Beleg ist unscharf"));
        await nina.A.AuslageZurueckziehenAsync(kuchen, A);
        (await nina.A.MeineAuslagenAsync(A)).Zeilen.Single(z => z.Id == kuchen).Stand.ShouldBe(Auslagenstand.Zurueckgezogen);
        (await GrundcodeAsync(() => ute.A.AuslageFreigebenAsync(kuchen, A))).ShouldBe("SCHON_ENTSCHIEDEN");
        await ute.A.AuslageZurueckziehenAsync(eigene, A);
    }

    [Fact]
    public async Task Bar_oder_ueberwiesen_mit_dem_Beleg_an_der_Buchung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (nina, ute, bernd) = (await AlsAsync(db, "nina.rolfes"), await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "bernd.albers"));
        var verein = await db.Q<Einheitsangaben>().Where(e => e.Art == Einheitsart.Verein && e.ErsetztDurchId == null).Select(e => e.EinheitId).FirstAsync(A);
        var kategorie = (await bernd.B.KategorienAsync(abbruch: A))[0].Id;
        var kasse = (await bernd.B.KassenAsync(A)).MaxBy(k => k.BestandCent)!;
        var bar = await EinreichenAsync(nina.A, verein, "Kabelbinder", 500);
        (await GrundcodeAsync(() => bernd.A.BarErstattenAsync(bar, kasse.Id, kategorie, A))).ShouldBe("NICHT_FREIGEGEBEN");
        await ute.A.AuslageFreigebenAsync(bar, A);
        (await GrundcodeAsync(() => ute.A.BarErstattenAsync(bar, kasse.Id, kategorie, A))).ShouldBe("NICHT_KASSENWART");
        await bernd.A.BarErstattenAsync(bar, kasse.Id, kategorie, A);
        (await bernd.B.KassenAsync(A)).Single(k => k.Id == kasse.Id).BestandCent.ShouldBe(kasse.BestandCent - 500);
        var buchung = (await bernd.B.BuchungenAsync(Heute.Year, A)).Single(b => b.Text == "Auslage: Kabelbinder");
        buchung.Belege.ShouldHaveSingleItem();
        (await bernd.B.BelegAsync(buchung.Belege[0].Id, A)).Inhalt.ShouldBe(Bon.Inhalt);
        (await nina.A.MeineAuslagenAsync(A)).Zeilen.Single(z => z.Id == bar).Stand.ShouldBe(Auslagenstand.Erstattet);

        // Storno: wieder offen, dann in der Sammelüberweisung zusammen mit den Abrechnungen
        await bernd.B.StornierenAsync(buchung.Id, "falsche Kasse", A);
        (await nina.A.MeineAuslagenAsync(A)).Zeilen.Single(z => z.Id == bar).Stand.ShouldBe(Auslagenstand.Freigegeben);
        var ansicht = await bernd.D.AuszahlungenAsync(A);
        ansicht.Auslagen.ShouldContain(z => z.Id == bar);
        await bernd.D.AuszahlenAsync(Bankkalender.Ab(Heute.AddDays(1)), A);
        var lauf = (await bernd.D.AuszahlungenAsync(A)).Auszahlungen.First(z => !z.Verworfen && !z.Gebucht);
        lauf.Auslagen.ShouldContain(z => z.Id == bar);
        Encoding.UTF8.GetString((await bernd.D.DateiAsync(lauf.Id, A)).Inhalt).ShouldContain("Kabelbinder");
        (await GrundcodeAsync(() => nina.A.AuslageZurueckziehenAsync(bar, A))).ShouldBe("NICHT_MOEGLICH");

        await bernd.D.VerwerfenAsync(lauf.Id, A);
        await bernd.D.AuszahlenAsync(Bankkalender.Ab(Heute.AddDays(1)), A);
        lauf = (await bernd.D.AuszahlungenAsync(A)).Auszahlungen.First(z => !z.Verworfen && !z.Gebucht);
        var auszug = new Kontoauszug { Iban = "DE00TEST", Kennung = "auslagen-test", Bis = Heute };
        auszug.Durch(Vorgang.Neu("Test", new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero), Kanal.Automatik, regel: "Test", grund: "Test"));
        var umsatz = new Kontoumsatz { KontoauszugId = auszug.Id, Buchungstag = Heute, BetragCent = -lauf.SummeCent, Verwendungszweck = "Sammelüberweisung" };
        db.AddRange(auszug, umsatz);
        await db.SaveChangesAsync(A);
        (await GrundcodeAsync(() => bernd.D.BuchenAsync(lauf.Id, umsatz.Id, kategorie, new Dictionary<Guid, Guid>(), A))).ShouldBe("KATEGORIE_FEHLT");
        await bernd.D.BuchenAsync(lauf.Id, umsatz.Id, kategorie, lauf.Auslagen.ToDictionary(z => z.Id, _ => kategorie), A);
        var gebucht = (await bernd.B.BuchungenAsync(Heute.Year, A)).Single(b => b.Text == "Auslage: Kabelbinder" && b.Belege.Count > 0);
        gebucht.BetragCent.ShouldBe(-500);
        (await nina.A.MeineAuslagenAsync(A)).Zeilen.Single(z => z.Id == bar).Stand.ShouldBe(Auslagenstand.Erstattet);
    }
}
