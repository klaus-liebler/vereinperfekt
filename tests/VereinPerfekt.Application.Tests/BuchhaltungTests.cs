using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Buchungen nach Sphären, Barkasse und Jahresübersicht; alles im sonst leeren Jahr 2035.</summary>
public class BuchhaltungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly FesteZeit Zeit = new(new DateTimeOffset(2035, 6, 30, 10, 0, 0, TimeSpan.Zero));

    private static readonly byte[] Pdf = "%PDF-1.7 Test"u8.ToArray();

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static async Task<(BuchhaltungsDienst Buch, ZahlungsDienst Zahlungen)> DiensteAsync(PostgresDatenbank db, string kennung)
    {
        var wer = new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A));
        return (new(db, wer, Zeit), new(db, wer, Zeit, new Postausgang(db, wer, Zeit)));
    }

    private static async Task<Guid> UmsatzAsync(PostgresDatenbank db, DateOnly tag, long cent, string zweck)
    {
        var auszug = new Kontoauszug { Iban = "DE00TEST", Kennung = zweck, Bis = tag };
        auszug.Durch(db.NeuerVorgang("Test", new FesteAusfuehrung(null), Zeit));
        var u = new Kontoumsatz { KontoauszugId = auszug.Id, Buchungstag = tag, BetragCent = cent, Verwendungszweck = zweck, Gegenname = "Stadt" };
        db.Add(auszug);
        db.Add(u);
        await db.SaveChangesAsync(A);
        return u.Id;
    }

    [Fact]
    public async Task Kategorie_und_Kasse_umbenennen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (buch, _) = await DiensteAsync(db, "bernd.albers");
        var kategorien = await buch.KategorienAsync(false, A);
        var miete = kategorien.Single(k => k.Name == "Hallen- und Raummiete");
        var gleich = kategorien.FirstOrDefault(k => k.Id != miete.Id && k.Sphaere == miete.Sphaere);
        if (gleich is not null)
        {
            (await GrundcodeAsync(() => buch.KategorieUmbenennenAsync(miete.Id, gleich.Name, A))).ShouldBe("KATEGORIE_VORHANDEN");
        }

        await buch.KategorieUmbenennenAsync(miete.Id, "Hallenmiete", A);
        (await buch.KategorienAsync(false, A)).Single(k => k.Id == miete.Id).ShouldSatisfyAllConditions(k => k.Name.ShouldBe("Hallenmiete"), k => k.Sphaere.ShouldBe(miete.Sphaere));

        await buch.KasseAnlegenAsync("Festkasse", A);
        await buch.KasseAnlegenAsync("Thekenkasse", A);
        var kasse = (await buch.KassenAsync(A)).Single(k => k.Name == "Festkasse").Id;
        (await GrundcodeAsync(() => buch.KasseAendernAsync(kasse, "Thekenkasse", null, A))).ShouldBe("KASSE_VORHANDEN");
        await buch.KasseAendernAsync(kasse, "Sommerfestkasse", null, A);
        (await buch.KasseAsync(kasse, A)).Kasse.Name.ShouldBe("Sommerfestkasse");
    }

    [Fact]
    public async Task Buchen_stornieren_und_Jahresuebersicht_nach_Sphaeren()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (buch, zahlungen) = await DiensteAsync(db, "bernd.albers");
        var (vorstand, _) = await DiensteAsync(db, "ute.hoffmann");
        var kategorien = await buch.KategorienAsync(false, A);
        Guid K(string name) => kategorien.Single(k => k.Name == name).Id;
        var abteilung = (await buch.KostenstellenAsync(A)).First(k => k.Name == "Tischtennis").EinheitId;

        // Kontoumsatz auf zwei Sphären aufgeteilt
        var miete = await UmsatzAsync(db, new(2035, 2, 1), -10000, "Miete Halle");
        (await GrundcodeAsync(() => vorstand.UmsatzBuchenAsync(miete, new(K("Hallen- und Raummiete")), null, null, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => buch.UmsatzBuchenAsync(miete, new(K("Hallen- und Raummiete")), 1, null, A))).ShouldBe("BETRAG_UNGUELTIG");
        await buch.UmsatzBuchenAsync(miete, new(K("Hallen- und Raummiete"), abteilung), -7000, null, A);
        (await buch.JahrAsync(2035, A)).OffeneUmsaetze.ShouldBe(1);
        await buch.UmsatzBuchenAsync(miete, new(K("Wareneinkauf")), null, "Anteil Fest", A);
        (await GrundcodeAsync(() => buch.UmsatzBuchenAsync(miete, new(K("Wareneinkauf")), null, null, A))).ShouldBe("UMSATZ_ERLEDIGT");

        // Barkasse: Geld vom Konto, Einnahme, Ausgabe, nie unter null, nur vorwärts
        (await GrundcodeAsync(() => buch.KasseAnlegenAsync(" ", A))).ShouldBe("ANGABE_FEHLT");
        await buch.KasseAnlegenAsync("Festkasse", A);
        var kasse = (await buch.KassenAsync(A)).Single(k => k.Name == "Festkasse").Id;
        (await GrundcodeAsync(() => buch.BarBuchenAsync(kasse, new(2035, 5, 1), -1, new(K("Wareneinkauf")), "Brot", A))).ShouldBe("KASSE_LEER");
        await buch.UmsatzAlsBargeldAsync(await UmsatzAsync(db, new(2035, 5, 1), -20000, "Abhebung"), kasse, A);
        await buch.BarBuchenAsync(kasse, new(2035, 5, 2), 35050, new(K("Speisen und Getränke")), "Grillstand", A);
        var (einkauf, _) = await buch.BarBuchenAsync(kasse, new(2035, 5, 2), -4050, new(K("Wareneinkauf")), "Brot", A);
        (await GrundcodeAsync(() => buch.BarBuchenAsync(kasse, new(2035, 5, 1), 100, new(K("Speisen und Getränke")), "zu spät", A))).ShouldBe("KASSENBUCH_VORWAERTS");
        (await GrundcodeAsync(() => buch.BarBuchenAsync(kasse, new(2035, 7, 1), 100, new(K("Speisen und Getränke")), "morgen", A))).ShouldBe("BETRAG_UNGUELTIG");

        // Bar gezahlter Beitrag liegt in derselben Kasse
        var person = await db.Q<Zugang>().Where(z => z.Kennung == "lena.kemper").Select(z => z.PersonId).SingleAsync(A);
        var f = new Forderung { Nummer = 935001, ZahlerPersonId = person, Faellig = new(2035, 5, 1) };
        f.Durch(db.NeuerVorgang("Test", new FesteAusfuehrung(null), Zeit));
        db.Add(f);
        db.Add(new Forderungsposition { ForderungId = f.Id, PersonId = person, Art = Positionsart.Grundbeitrag, BetragCent = 6000, Text = "Grundbeitrag" });
        await db.SaveChangesAsync(A);
        (await GrundcodeAsync(() => zahlungen.ZahlungEintragenAsync(f.Id, Zahlungsart.Bar, 6000, new(2035, 5, 3), null, A))).ShouldBe("KASSE_WAEHLEN");   // es gibt zwei
        await zahlungen.ZahlungEintragenAsync(f.Id, Zahlungsart.Bar, 6000, new(2035, 5, 3), kasse, A);

        var ansicht = await vorstand.KasseAsync(kasse, A);
        ansicht.Buch.Select(b => (b.Nummer, b.BetragCent, b.BestandCent)).ShouldBe([(1, 20000, 20000), (2, 35050, 55050), (3, -4050, 51000), (4, 6000, 57000)]);
        ansicht.Buch[0].Text.ShouldEndWith("Bargeld vom Konto in „Festkasse“");
        ansicht.Buch[3].Text.ShouldBe("Beitrag RE935001");

        // Storno: Gegenbuchung am letzten Tag des Kassenbuchs, nur einmal
        (await GrundcodeAsync(() => buch.StornierenAsync(einkauf, "", A))).ShouldBe("ANGABE_FEHLT");
        await buch.StornierenAsync(einkauf, "doppelt gebucht", A);
        (await GrundcodeAsync(() => buch.StornierenAsync(einkauf, "nochmal", A))).ShouldBe("SCHON_STORNIERT");
        (await buch.KasseAsync(kasse, A)).Buch[^1].ShouldSatisfyAllConditions(b => b.Tag.ShouldBe(new(2035, 5, 3)), b => b.BestandCent.ShouldBe(61050), b => b.Text.ShouldContain("Storno zu B"));

        // Kassensturz nennt die Differenz, bucht aber nichts
        (await buch.KassensturzAsync(kasse, new Dictionary<int, int> { [20000] = 3, [1000] = 1, [50] = 1 }, A)).DifferenzCent.ShouldBe(0);
        (await buch.KassensturzAsync(kasse, new Dictionary<int, int> { [20000] = 3 }, A)).DifferenzCent.ShouldBe(-1050);
        (await GrundcodeAsync(() => buch.KassensturzAsync(kasse, new Dictionary<int, int> { [3] = 1 }, A))).ShouldBe("ZAEHLUNG_UNGUELTIG");
        (await buch.KasseAsync(kasse, A)).Stuerze.Select(s => s.DifferenzCent).ShouldBe([-1050, 0], ignoreOrder: true);
        (await GrundcodeAsync(() => buch.KasseAufloesenAsync(kasse, A))).ShouldBe("KASSE_NICHT_LEER");

        // Belege: Format nach Inhalt, unveränderlich, auch für Lesende
        var zeilen = await vorstand.BuchungenAsync(2035, A);
        var hallenmiete = zeilen.Single(z => z.Wofuer == "Hallen- und Raummiete");
        (hallenmiete.Kostenstelle, hallenmiete.Text, hallenmiete.Ort).ShouldBe(("Tischtennis", "Stadt: Miete Halle", "Konto"));
        (await GrundcodeAsync(() => buch.BelegeHinzufuegenAsync(hallenmiete.Id, [new("x.pdf", "kein PDF"u8.ToArray())], A))).ShouldBe("BELEG_UNLESBAR");
        (await GrundcodeAsync(() => vorstand.BelegeHinzufuegenAsync(hallenmiete.Id, [new("x.pdf", Pdf)], A))).ShouldBe("NICHT_KASSENWART");
        await buch.BelegHinzufuegenAsync(hallenmiete.Id, "../rech\"nung.pdf", Pdf, A);
        var beleg = (await vorstand.BuchungenAsync(2035, A)).Single(z => z.Id == hallenmiete.Id).Belege.Single();
        beleg.Dateiname.ShouldBe("rechnung.pdf");
        (await vorstand.BelegAsync(beleg.Id, A)).Inhalt.ShouldBe(Pdf);

        // Jahr: Umbuchen zählt nicht, Storno mindert die Ausgaben, bar gezahlter Beitrag ist ideell
        var jahr = await vorstand.JahrAsync(2035, A);
        jahr.Zeilen.Select(z => (z.Sphaere, z.Kategorie, z.EinnahmenCent, z.AusgabenCent)).ShouldBe(
        [
            (Sphaere.Ideell, "Mitgliedsbeiträge", 6000, 0), (Sphaere.Zweckbetrieb, "Hallen- und Raummiete", 0, -7000),
            (Sphaere.Wirtschaftlich, "Speisen und Getränke", 35050, 0), (Sphaere.Wirtschaftlich, "Wareneinkauf", 0, -3000),
        ]);
        (jahr.Ergebnis(), jahr.Ergebnis(Sphaere.Wirtschaftlich)).ShouldBe((31050, 32050));
        (jahr.OffeneUmsaetze, jahr.ZahlungenOhneUmsatz, jahr.AusgabenOhneBeleg).ShouldBe((0, 0, 1));

        // Beendete Kategorie: alte Buchungen bleiben lesbar, neue gehen nicht
        await buch.KategorieAnlegenAsync("Tombola", Sphaere.Wirtschaftlich, false, A);
        (await GrundcodeAsync(() => buch.KategorieAnlegenAsync("Tombola", Sphaere.Wirtschaftlich, false, A))).ShouldBe("KATEGORIE_VORHANDEN");
        var tombola = (await buch.KategorienAsync(false, A)).Single(k => k.Name == "Tombola").Id;
        await buch.KategorieBeendenAsync(tombola, A);
        (await GrundcodeAsync(() => buch.BarBuchenAsync(kasse, new(2035, 5, 4), 100, new(tombola), "Los", A))).ShouldBe("KATEGORIE_UNBEKANNT");
        var (fremd, _) = await DiensteAsync(db, "lena.kemper");
        (await GrundcodeAsync(() => fremd.JahrAsync(2035, A))).ShouldBe("KEINE_KASSE");
    }

    [Fact]
    public async Task Abteilungskasse_sieht_und_fuehrt_nur_die_eigene()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (verein, _) = await DiensteAsync(db, "bernd.albers");
        var (petra, _) = await DiensteAsync(db, "petra.lohmann");
        var (lena, _) = await DiensteAsync(db, "lena.kemper");
        (await GrundcodeAsync(() => lena.KassenAsync(A))).ShouldBe("KEINE_KASSE");
        await verein.KasseAnlegenAsync("Fremdkasse", A);
        var fremd = (await verein.KassenAsync(A)).Single(k => k.Name == "Fremdkasse");
        var abteilung = (await petra.KassenAsync(A))[0].EinheitId;
        await verein.KasseAnlegenAsync("Inklusionskasse", abteilung, A);
        (await petra.KassenAsync(A)).ShouldAllBe(x => x.EinheitId == abteilung);
        var eigene = (await petra.KassenAsync(A)).Single(x => x.Name == "Inklusionskasse");
        eigene.Einheit.ShouldBe("Inklusionssport");
        (await petra.KasseAsync(eigene.Id, A)).DarfFuehren.ShouldBeTrue();
        (await GrundcodeAsync(() => petra.KasseAsync(fremd.Id, A))).ShouldBe("KASSE_UNBEKANNT");
        foreach (var verboten in new Func<Task>[]
                 {
                     () => petra.JahrAsync(2035, A), () => petra.BuchungenAsync(2035, A),
                 })
        {
            (await GrundcodeAsync(verboten)).ShouldBe("KEINE_KASSE");
        }

        var k = (await petra.KategorienAsync(false, A)).Single(x => x.Name == "Wareneinkauf").Id;
        var kostenstellen = await petra.KostenstellenAsync(A);
        kostenstellen.ShouldContain(x => x.EinheitId == eigene.EinheitId);
        kostenstellen.ShouldNotContain(x => x.Name == "Tischtennis");
        var tischtennis = (await verein.KostenstellenAsync(A)).Single(x => x.Name == "Tischtennis").EinheitId;
        (await GrundcodeAsync(() => petra.BarBuchenAsync(fremd.Id, new(2034, 5, 2), 100, new(k), "x", A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => petra.BarBuchenAsync(eigene.Id, new(2034, 5, 2), 100, new(k, tischtennis), "x", A))).ShouldBe("KOSTENSTELLE_FREMD");
        (await GrundcodeAsync(() => petra.KasseAnlegenAsync("Neue", eigene.EinheitId, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => petra.KassensturzAsync(fremd.Id, new Dictionary<int, int>(), A))).ShouldBe("NICHT_KASSENWART");

        // Ohne Angabe zählt die Abteilung der Kasse; der Beleg kommt gleich mit
        var (id, _) = await petra.BarBuchenAsync(eigene.Id, new(2034, 5, 2), 500, new(k), "Pfand", [new("bon.pdf", Pdf)], A);
        var buchung = (await petra.KasseAsync(eigene.Id, A)).Buch[^1].Buchung!;
        (buchung.Id, buchung.Kostenstelle, buchung.Belege.Count).ShouldBe((id, "Inklusionssport", 1));
        (await petra.BelegAsync(buchung.Belege[0].Id, A)).Inhalt.ShouldBe(Pdf);
        (await GrundcodeAsync(() => lena.BelegAsync(buchung.Belege[0].Id, A))).ShouldBe("KEINE_KASSE");
        var (andere, _) = await verein.BarBuchenAsync(fremd.Id, new(2034, 5, 2), 500, new(k), "Pfand", [new("bon.pdf", Pdf)], A);
        (await GrundcodeAsync(() => petra.StornierenAsync(andere, "x", A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => petra.BelegHinzufuegenAsync(andere, "x.pdf", Pdf, A))).ShouldBe("NICHT_KASSENWART");
        var beleg = (await verein.KasseAsync(fremd.Id, A)).Buch[^1].Buchung!.Belege[0].Id;
        (await GrundcodeAsync(() => petra.BelegAsync(beleg, A))).ShouldBe("KEINE_KASSE");
        await petra.StornierenAsync(id, "doppelt", A);
        (await petra.KasseAsync(eigene.Id, A)).Kasse.BestandCent.ShouldBe(eigene.BestandCent);
    }

    [Fact]
    public async Task Uebergabe_sperrt_die_Kasse_bis_zur_Gegenzeichnung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (bernd, _) = await DiensteAsync(db, "bernd.albers");
        var (petra, _) = await DiensteAsync(db, "petra.lohmann");
        async Task<Guid> PersonAsync(string kennung) => await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (berndId, petraId, lenaId) = (await PersonAsync("bernd.albers"), await PersonAsync("petra.lohmann"), await PersonAsync("lena.kemper"));
        await bernd.KasseAnlegenAsync("Übergabekasse", (await petra.KassenAsync(A))[0].EinheitId, A);
        var kasse = (await petra.KassenAsync(A)).Single(x => x.Name == "Übergabekasse");
        var k = (await petra.KategorienAsync(false, A)).Single(x => x.Name == "Wareneinkauf").Id;
        var geld = new Dictionary<int, int> { [1000] = 1 };
        (await petra.KasseAsync(kasse.Id, A)).Uebernehmende.Select(p => p.PersonId).ShouldBe([berndId]);
        (await GrundcodeAsync(() => petra.UebergebenAsync(kasse.Id, geld, petraId, A))).ShouldBe("KEINE_KASSENFUEHRUNG");
        (await GrundcodeAsync(() => petra.UebergebenAsync(kasse.Id, geld, lenaId, A))).ShouldBe("KEINE_KASSENFUEHRUNG");

        // Ablehnen macht wieder frei
        await petra.UebergebenAsync(kasse.Id, geld, berndId, A);
        (await GrundcodeAsync(() => petra.UebergebenAsync(kasse.Id, geld, berndId, A))).ShouldBe("KASSE_UEBERGABE");
        (await GrundcodeAsync(() => petra.BarBuchenAsync(kasse.Id, new(2034, 5, 2), 100, new(k), "x", A))).ShouldBe("KASSE_UEBERGABE");
        (await BuchhaltungsDienst.ZuTunAsync(db, berndId, A)).ShouldHaveSingleItem().Text.ShouldContain(kasse.Name);
        var offen = (await bernd.KasseAsync(kasse.Id, A)).Offene!;
        (offen.AnMich, offen.GezaehltCent, offen.SollCent).ShouldBe((true, 1000, kasse.BestandCent));
        (await GrundcodeAsync(() => petra.UebernahmeBestaetigenAsync(offen.Id, A))).ShouldBe("NICHT_UEBERNEHMEND");
        (await GrundcodeAsync(() => bernd.UebergabeBeendenAsync(offen.Id, " ", A))).ShouldBe("ANGABE_FEHLT");
        await bernd.UebergabeBeendenAsync(offen.Id, "Betrag stimmt nicht", A);
        await petra.BarBuchenAsync(kasse.Id, new(2034, 5, 2), 100, new(k), "x", A);

        await petra.UebergebenAsync(kasse.Id, geld, berndId, A);
        await bernd.UebernahmeBestaetigenAsync((await bernd.KasseAsync(kasse.Id, A)).Offene!.Id, A);
        var ansicht = await petra.KasseAsync(kasse.Id, A);
        ansicht.Offene.ShouldBeNull();
        ansicht.Zuletzt!.An.ShouldBe("Bernd Albers");
        ansicht.Uebergaben.Select(u => u.Beendet).ShouldBe([false, true]);
        (await BuchhaltungsDienst.ZuTunAsync(db, berndId, A)).ShouldBeEmpty();
        await petra.BarBuchenAsync(kasse.Id, new(2034, 5, 2), 100, new(k), "x", A);
    }
}
