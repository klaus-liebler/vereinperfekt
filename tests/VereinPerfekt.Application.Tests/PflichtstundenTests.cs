using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Pflichtstunden und Ersatzbetrag (UC-1403, FA-1403). Demodaten: 8 Stunden ab 16, ab 65 keine, 12 € je Stunde, Familie gemeinsam.</summary>
public class PflichtstundenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private async Task<(StundenkontoDienst S, BeitragsDienst B, Guid Ich)> AlsAsync(PostgresDatenbank db, string kennung)
    {
        var ich = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(ich), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)));
        return (new(db, wer, zeit, t.Auswaerts(db, ich, zeit.GetUtcNow())), new(db, wer, zeit, new ZahlungsDienst(db, wer, zeit, new Postausgang(db, wer, zeit))), ich);
    }

    [Fact]
    public async Task Befreiung_Gutschrift_Familie_und_Rechte()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (kasse, vorstand, jonas, lena) = (await AlsAsync(db, "bernd.albers"), await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "lena.kemper"));
        await using var transaktion = await db.Database.BeginTransactionAsync(A);   // wird nicht übernommen

        // Jonas 5 von 8, Anna 4 von 8; Lena fertig; Ute befreit und deshalb ohne Soll
        var konten = (await kasse.S.UebersichtAsync(2025, A)).Konten;
        var meins = konten.Single(z => z.Konto.PersonId == jonas.Ich).Konto;
        (meins.Soll, meins.Geleistet, meins.Fehlend, meins.ErsatzCent).ShouldBe((480, 300, 180, 3600L));
        konten.Single(z => z.Konto.PersonId == lena.Ich).Konto.Fehlend.ShouldBe(0);
        konten.ShouldNotContain(z => z.Konto.PersonId == vorstand.Ich);
        konten.Select(z => z.Name).ShouldBe(konten.Select(z => z.Name).OrderBy(n => n, StringComparer.CurrentCulture));

        // Vorstand sieht die Regel, aber keine Konten und keine Befreiung; andere sehen nur sich und ihre Kinder
        (await vorstand.S.UebersichtAsync(2025, A)).ShouldSatisfyAllConditions(u => u.Regeln.ShouldHaveSingleItem(), u => u.Konten.ShouldBeEmpty());
        (await GrundcodeAsync(() => vorstand.S.PersonAsync(lena.Ich, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => lena.S.UebersichtAsync(2025, A))).ShouldBe("KEINE_KASSE");
        (await GrundcodeAsync(() => lena.S.GutschreibenAsync(lena.Ich, Heute, 60, "selbst", A))).ShouldBe("NICHT_KASSENWART");
        (await lena.S.MeineAsync(2025, A)).Zeilen.ShouldHaveSingleItem().Konto.PersonId.ShouldBe(lena.Ich);

        // Hilft Mats (unter 16, ohne Soll), zählt das für die Familie
        var mats = await db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == "Mats").Select(n => n.PersonId).SingleAsync(A);
        var fehlt = konten.Where(z => z.Name.StartsWith("Brinkmann", StringComparison.Ordinal)).Sum(z => z.Konto.Fehlend);
        (await GrundcodeAsync(() => kasse.S.GutschreibenAsync(mats, Heute.AddDays(1), 60, "Aufbau", A))).ShouldBe("DATUM_UNGUELTIG");
        (await GrundcodeAsync(() => kasse.S.GutschreibenAsync(mats, Heute, 0, "Aufbau", A))).ShouldBe("ZEIT_UNGUELTIG");
        await kasse.S.GutschreibenAsync(mats, new(2025, 6, 1), 90, "Aufbau", A);
        (await kasse.S.UebersichtAsync(2025, A)).Konten.Where(z => z.Name.StartsWith("Brinkmann", StringComparison.Ordinal)).Sum(z => z.Konto.Fehlend).ShouldBe(fehlt - 90);
        await kasse.S.GutschriftStreichenAsync((await kasse.S.PersonAsync(mats, A)).Gutschriften.ShouldHaveSingleItem().Id, A);

        // Befreit vom 15. März bis Ende Juni: vier Monate zählen nicht
        await kasse.S.BefreienAsync(lena.Ich, Befreiungsgrund.Persoenlich, new(2025, 3, 15), new(2025, 6, 30), A);
        (await lena.S.MeineAsync(2025, A)).Zeilen[0].Konto.Soll.ShouldBe(320);
        await kasse.S.BefreienAsync(lena.Ich, null, new(2025, 1, 1), null, A);
        (await lena.S.MeineAsync(2025, A)).Zeilen[0].Konto.Soll.ShouldBe(480);

        // Neue Regel gilt erst ab ihrem Jahr
        await kasse.S.SatzSetzenAsync(2027, Mitgliedsstatus.Aktiv, 16, 600, A);
        await kasse.S.RegelSetzenAsync(2027, 1500, false, A);
        (await lena.S.MeineAsync(2026, A)).ErsatzCentJeStunde.ShouldBe(1200);
        (await lena.S.MeineAsync(2027, A)).ShouldSatisfyAllConditions(m => m.ErsatzCentJeStunde.ShouldBe(1500), m => m.Zeilen[0].Konto.Soll.ShouldBe(600));
        (await GrundcodeAsync(() => kasse.S.RegelSetzenAsync(2024, 1500, false, A))).ShouldBe("JAHR_UNGUELTIG");
    }

    [Fact]
    public async Task Ersatzbetrag_mit_zweiter_Freigabe_getrennt_vom_Beitrag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (kasse, vorstand, jonas) = (await AlsAsync(db, "bernd.albers"), await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "jonas.brinkmann"));
        var faellig = Heute.AddDays(40);
        (await GrundcodeAsync(() => kasse.B.PflichtstundenVorschauAsync(2026, A))).ShouldBe("JAHR_LAEUFT");
        (await GrundcodeAsync(() => kasse.B.PflichtstundenVorschauAsync(2020, A))).ShouldBe("KEINE_REGEL");
        (await GrundcodeAsync(() => vorstand.B.PflichtstundenVorlegenAsync(2025, faellig, A))).ShouldBe("NICHT_KASSENWART");
        var beitragVorher = (await kasse.B.VorschauAsync(new(2025, 1, 1), A)).Pruefwert;

        var (id, _) = await kasse.B.PflichtstundenVorlegenAsync(2025, faellig, A);
        var v = (await vorstand.B.LaufAsync(id, A))!.Vorschau!;
        // Jonas zahlt für sich und Anna: zusammen fehlen 7 Stunden
        var posten = v.Zahler.Single(z => z.PersonId == jonas.Ich);
        (posten.SummeCent, posten.Posten[0].Posten.Text).ShouldBe((8400, "Pflichtstunden 2025: 3 Stunden nicht geleistet"));
        v.Zahler.SelectMany(z => z.Posten).ShouldAllBe(p => p.Posten.Art == Positionsart.Pflichtstunden);
        (await GrundcodeAsync(() => kasse.B.FreigebenAsync(id, v.Pruefwert, A))).ShouldBe("VIER_AUGEN");
        await vorstand.B.FreigebenAsync(id, v.Pruefwert, A);

        var lauf = (await kasse.B.LaufAsync(id, A))!;
        (lauf.Lauf.Zeitraum, lauf.Lauf.SummeCent).ShouldBe(("Pflichtstunden 2025", v.SummeCent));
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == jonas.Ich && p.Betreff.EndsWith("Ersatzbetrag Pflichtstunden 2025") && p.Text.Contains("84,00 €"), A)).ShouldBe(1);
        // Der Beitrag desselben Zeitraums bleibt davon unberührt, und niemand zahlt zweimal
        (await kasse.B.VorschauAsync(new(2025, 1, 1), A)).Pruefwert.ShouldBe(beitragVorher);
        (await kasse.B.PflichtstundenVorschauAsync(2025, A)).Zahler.ShouldBeEmpty();
        (await GrundcodeAsync(() => kasse.B.PflichtstundenVorlegenAsync(2025, faellig, A))).ShouldBe("NICHTS_ZU_FORDERN");

        // Späte Gutschrift weist auf die fertige Forderung hin; nach dem Storno rechnet der Nachlauf neu
        var gut = await kasse.S.GutschreibenAsync(jonas.Ich, new(2025, 12, 1), 60, "Nachgemeldet", A);
        gut.Meldung.ShouldContain("schon abgerechnet");
        foreach (var f in lauf.Forderungen)
        {
            (await kasse.B.StornierenAsync(f.Id, "Test", A)).Schritte[0].Adresse.ShouldBe("/finanzen/pflichtstunden");
        }

        (await kasse.B.PflichtstundenVorschauAsync(2025, A)).Zahler.Single(z => z.PersonId == jonas.Ich).SummeCent.ShouldBe(7200);
        await kasse.S.GutschriftStreichenAsync((await kasse.S.PersonAsync(jonas.Ich, A)).Gutschriften.Single(g => g.Taetigkeit == "Nachgemeldet").Id, A);
    }

    [Fact]
    public async Task Gezahlter_Ersatz_ist_eigene_Einnahme_und_keine_Zuwendung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var transaktion = await db.Database.BeginTransactionAsync(A);   // wird nicht übernommen
        var kasse = await AlsAsync(db, "bernd.albers");
        var (wer, zeit) = (new FesteAusfuehrung(kasse.Ich), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)));
        var vorgang = db.NeuerVorgang("Test", wer, zeit);
        var verein = await db.Gueltig<Gemeinnuetzigkeit>(Heute).SingleAsync(A);
        db.Anwenden(Zeitachse.Setzen([verein], new Gemeinnuetzigkeit
        {
            EinheitId = verein.EinheitId, Bescheid = verein.Bescheid, Finanzamt = verein.Finanzamt, Steuernummer = verein.Steuernummer, BescheidVom = verein.BescheidVom,
            Veranlagungszeitraum = verein.Veranlagungszeitraum, Zwecke = verein.Zwecke, BeitraegeAbziehbar = true,
        }, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        var kassenId = await db.Q<Barkasse>().Select(b => b.Id).FirstAsync(A);
        var nummer = 936_000;
        foreach (var (art, cent) in new[] { (Laufart.Beitrag, 5000), (Laufart.Pflichtstunden, 2400) })
        {
            var lauf = new Beitragslauf { Art = art, Von = new(2019, 1, 1), Bis = new(2019, 12, 31), Faellig = Heute, FreigegebenDurch = vorgang, FreigegebenDurchId = vorgang.Id };
            lauf.AngelegtVon(vorgang);
            var f = new Forderung { Nummer = ++nummer, ZahlerPersonId = kasse.Ich, Faellig = Heute, BeitragslaufId = lauf.Id };
            f.Durch(vorgang);
            var z = new Zahlung { ForderungId = f.Id, Art = Zahlungsart.Bar, BarkasseId = kassenId, BetragCent = cent, Buchungstag = new(2019, 5, 1) };
            z.Durch(vorgang);
            db.AddRange(lauf, f, new Forderungsposition { ForderungId = f.Id, PersonId = kasse.Ich, Art = art == Laufart.Beitrag ? Positionsart.Grundbeitrag : Positionsart.Pflichtstunden, BetragCent = cent, Text = "x" }, z);
        }

        await db.SaveChangesAsync(A);
        var buch = new BuchhaltungsDienst(db, wer, zeit);
        (await buch.JahrAsync(2019, A)).Zeilen.Select(z => (z.Kategorie, z.EinnahmenCent)).ShouldBe([("Mitgliedsbeiträge", 5000L), ("Ersatzbeträge für Pflichtstunden", 2400L)]);
        var spenden = new SpendenDienst(db, wer, zeit, new Postausgang(db, wer, zeit), new PdfErzeuger());
        (await spenden.AnsichtAsync(2019, A)).Offen.Sum(o => o.BeitraegeCent).ShouldBe(5000);
    }
}
