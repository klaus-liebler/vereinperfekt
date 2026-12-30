using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Spenden zuordnen, danken, bestätigen; alles im sonst leeren Jahr 2036.</summary>
public class SpendenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static async Task<(SpendenDienst Spenden, BuchhaltungsDienst Buch)> DiensteAsync(PostgresDatenbank db, string kennung, int jahr = 2036)
    {
        var zeit = new FesteZeit(new DateTimeOffset(jahr, 6, 30, 10, 0, 0, TimeSpan.Zero));
        var wer = new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A));
        return (new(db, wer, zeit, new Postausgang(db, wer, zeit), new PdfErzeuger()), new(db, wer, zeit));
    }

    [Fact]
    public async Task Spende_zuordnen_danken_und_nur_einmal_bestaetigen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (dienst, buch) = await DiensteAsync(db, "bernd.albers");
        var (vorstand, _) = await DiensteAsync(db, "ute.hoffmann");
        var kategorien = await buch.KategorienAsync(false, A);
        var spenden = new Kontierung(kategorien.Single(k => k.Name == "Spenden").Id);
        await buch.KasseAnlegenAsync("Spendendose", A);
        var kasse = (await buch.KassenAsync(A)).Single(k => k.Name == "Spendendose").Id;
        var (erste, _) = await buch.BarBuchenAsync(kasse, new(2036, 1, 5), 15000, spenden, "Spende", A);
        var (zweite, _) = await buch.BarBuchenAsync(kasse, new(2036, 2, 5), 2150, spenden, "Spende", A);
        var (firma, _) = await buch.BarBuchenAsync(kasse, new(2036, 3, 5), 50000, spenden, "Spende", A);
        var (kuchen, _) = await buch.BarBuchenAsync(kasse, new(2036, 3, 6), 500, new(kategorien.Single(k => k.Name == "Speisen und Getränke").Id), "Kuchen", A);

        // Nichtmitglied und Firma anlegen, zuordnen
        (await GrundcodeAsync(() => vorstand.AnlegenAsync(new(null, "Grete", "Testspende", "Weg 1", "48268", "Greven", null), A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => dienst.AnlegenAsync(new(null, "Grete", "Testspende", "", "48268", "Greven", null), A))).ShouldBe("ANSCHRIFT_FEHLT");
        var grete = await dienst.AnlegenAsync(new(null, "Grete", "Testspende", "Weg 1", "48268", "Greven", "grete@verein.example.org"), A);
        var gmbh = await dienst.AnlegenAsync(new("Musterbau GmbH", null, null, "Ring 2", "48268", "Greven", null), A);
        (await dienst.AnlegenAsync(new("musterbau gmbh", null, null, "Ring 3", "48268", "Greven", null), A)).ShouldBe(gmbh);
        (await dienst.SuchenAsync("testsp", A)).ShouldHaveSingleItem().ShouldBe(new(grete, "Testspende, Grete", "Greven"));
        (await GrundcodeAsync(() => dienst.ZuordnenAsync(kuchen, grete, null, false, A))).ShouldBe("KEINE_SPENDE");
        (await GrundcodeAsync(() => dienst.ZuordnenAsync(erste, new(null, null), null, false, A))).ShouldBe("SPENDER_FEHLT");
        await dienst.ZuordnenAsync(erste, grete, "neue Platten {Betrag}", true, A);
        (await GrundcodeAsync(() => dienst.ZuordnenAsync(erste, gmbh, null, false, A))).ShouldBe("SCHON_ZUGEORDNET");
        await dienst.ZuordnenAsync(zweite, grete, null, false, A);
        await dienst.ZuordnenAsync(firma, gmbh, null, false, A);
        var ansicht = await vorstand.AnsichtAsync(2036, A);
        ansicht.Spenden.Count.ShouldBe(3);
        ansicht.DarfBestaetigen.Erlaubt.ShouldBeFalse();
        Guid Id(Guid buchung) => ansicht.Spenden.Single(s => s.BuchungId == buchung).SpendeId!.Value;

        // Dank: per Mail genau einmal, Firma nur als Brief; Platzhalter in den Angaben werden nicht ersetzt
        await dienst.DankenAsync(Id(erste), A);
        (await GrundcodeAsync(() => dienst.DankenAsync(Id(erste), A))).ShouldBe("SCHON_GEDANKT");
        var mail = await db.Q<Postausgangseintrag>().SingleAsync(e => e.Anlass == "Spendendank" && e.EmpfaengerPersonId == grete.PersonId, A);
        mail.Text.ShouldStartWith("Guten Tag Grete Testspende,");
        mail.Text.ShouldContain("über 150,00 € vom 05.01.2036 für „neue Platten {Betrag}“.");
        (await GrundcodeAsync(() => dienst.DankenAsync(Id(firma), A))).ShouldBe("KEINE_MAIL");
        (await GrundcodeAsync(() => dienst.DankvorlageAendernAsync("Danke", "Hallo {Vorname}", A))).ShouldBe("PLATZHALTER_UNBEKANNT");

        // Ohne gültigen Bescheid keine Bestätigung (Demodaten: Bescheid von 2025, fünf Jahre gültig)
        (await GrundcodeAsync(() => dienst.BestaetigenAsync(2036, grete, A))).ShouldBe("BESCHEID_ABGELAUFEN");
        await dienst.AngabenAendernAsync(new(Bescheidart.Satzungsfeststellung, "Steinfurt", "311/0000/0000", new(2033, 6, 30), null, "des Sports", false, "Platz 1", "48268", "Greven"), A);
        (await dienst.DarfBestaetigenAsync(A)).Erlaubt.ShouldBeTrue();   // letzter Tag
        (await GrundcodeAsync(() => dienst.AngabenAendernAsync(new(Bescheidart.Freistellung, "Steinfurt", "311/0000/0000", new(2036, 1, 2), null, "des Sports", false, "Platz 1", "48268", "Greven"), A)))
            .ShouldBe("ZEITRAUM_FEHLT");

        // Zwei Spenden ergeben eine Sammelbestätigung, danach ist nichts mehr offen
        (await vorstand.AnsichtAsync(2036, A)).Offen.Select(o => (o.Name, o.SpendenCent, o.BeitraegeCent)).ShouldBe([("Musterbau GmbH", 50000, 0), ("Testspende, Grete", 17150, 0)]);
        var (bestaetigung, _) = await dienst.BestaetigenAsync(2036, grete, A);
        var (name, inhalt) = await vorstand.DateiAsync(bestaetigung, A);
        name.ShouldStartWith("zuwendungsbestaetigung-z");
        Dateiformate.Erkennen(inhalt).ShouldBe(Dateiformat.Pdf);
        (await GrundcodeAsync(() => dienst.BestaetigenAsync(2036, grete, A))).ShouldBe("NICHTS_OFFEN");

        // Bestätigt: weder lösen noch stornieren, bis das Original zurück ist
        (await GrundcodeAsync(() => dienst.LoesenAsync(Id(erste), A))).ShouldBe("SCHON_BESTAETIGT");
        (await GrundcodeAsync(() => buch.StornierenAsync(erste, "falsch", A))).ShouldBe("SCHON_BESTAETIGT");
        (await GrundcodeAsync(() => dienst.ZuruecknehmenAsync(bestaetigung, false, "Betrag falsch", A))).ShouldBe("ORIGINAL_FEHLT");
        await dienst.ZuruecknehmenAsync(bestaetigung, true, "Betrag falsch", A);
        db.ChangeTracker.Clear();
        await buch.StornierenAsync(erste, "falsch", A);
        ansicht = await dienst.AnsichtAsync(2036, A);
        ansicht.Spenden.ShouldNotContain(s => s.BuchungId == erste);
        ansicht.Offen.Single(o => o.Spender == grete).SpendenCent.ShouldBe(2150);
        ansicht.Bestaetigungen.ShouldHaveSingleItem().ShouldSatisfyAllConditions(b => b.Zurueckgenommen.ShouldBeTrue(), b => b.BetragCent.ShouldBe(17150));
        (await dienst.DateiAsync(bestaetigung, A)).Inhalt.ShouldBe(inhalt);   // das Doppel bleibt
        await dienst.BestaetigenAsync(2036, grete, A);

        // Brief für die Firma gilt als Dank
        (await dienst.DankbriefAsync(Id(firma), A)).Length.ShouldBeGreaterThan(1000);
        (await dienst.AnsichtAsync(2036, A)).Spenden.Single(s => s.BuchungId == firma).Gedankt.ShouldBe(new(2036, 6, 30));
        var (fremd, _) = await DiensteAsync(db, "lena.kemper");
        (await GrundcodeAsync(() => fremd.AnsichtAsync(2036, A))).ShouldBe("KEINE_KASSE");
    }

    /// <summary>1×1 Pixel, gültiges PNG.</summary>
    private static readonly byte[] Bild = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public async Task Sachspende_mit_Nachweis_Dank_und_eigener_Bestaetigung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (dienst, _) = await DiensteAsync(db, "bernd.albers", 2039);
        var (vorstand, _) = await DiensteAsync(db, "ute.hoffmann", 2039);
        var angaben = new Spendenangaben(Bescheidart.Freistellung, "Steinfurt", "311/0000/0000", new(2039, 1, 2), "2035 bis 2037", "des Sports", false, "Platz 1", "48268", "Greven");
        await dienst.AngabenAendernAsync(angaben, A);
        var firma = await dienst.AnlegenAsync(new("Möbel Muster", null, null, "Ring 5", "48268", "Greven", null), A);
        var platte = new Sachspendenangabe(new(2039, 5, 4), "Tischtennisplatte", "3 Jahre, gut", 25000, "Rechnung", Sachherkunft.Betriebsvermoegen, null, false);
        (await GrundcodeAsync(() => vorstand.SachspendeErfassenAsync(firma, platte, [], A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => dienst.SachspendeErfassenAsync(firma, platte with { Wertermittlung = " " }, [], A))).ShouldBe("ANGABE_FEHLT");
        (await GrundcodeAsync(() => dienst.SachspendeErfassenAsync(firma, platte with { Tag = new(2039, 7, 1) }, [], A))).ShouldBe("TAG_UNGUELTIG");
        await dienst.SachspendeErfassenAsync(firma, platte, [], A);
        async Task<Sachspendenzeile> ZeileAsync() => (await dienst.SachspendenAsync(2039, A)).ShouldHaveSingleItem();
        var id = (await ZeileAsync()).Id;
        (await ZeileAsync()).Bestaetigen.Grundcode.ShouldBe("NACHWEIS_FEHLT");
        (await GrundcodeAsync(() => dienst.SachspendeBestaetigenAsync(id, A))).ShouldBe("NACHWEIS_FEHLT");
        await dienst.SachbelegeAblegenAsync(id, [new("rechnung.png", Bild)], A);
        await dienst.SachspendeAendernAsync(id, platte with { WertCent = 20000 }, A);
        (await dienst.SachbelegAsync((await ZeileAsync()).Belege.Single().Id, A)).Dateiname.ShouldBe("rechnung.png");

        // Dank nur als Brief, eigene Bestätigung; danach ist die Spende fest
        (await GrundcodeAsync(() => dienst.SachspendeDankenAsync(id, A))).ShouldBe("KEINE_MAIL");
        (await dienst.SachdankbriefAsync(id, A)).Length.ShouldBeGreaterThan(1000);
        (await ZeileAsync()).Gedankt.ShouldBe(new(2039, 6, 30));
        var (bestaetigung, _) = await dienst.SachspendeBestaetigenAsync(id, A);
        (await GrundcodeAsync(() => dienst.SachspendeBestaetigenAsync(id, A))).ShouldBe("SCHON_BESTAETIGT");
        (await GrundcodeAsync(() => dienst.SachspendeAendernAsync(id, platte, A))).ShouldBe("SCHON_BESTAETIGT");
        (await GrundcodeAsync(() => dienst.SachspendeBeendenAsync(id, "doppelt", A))).ShouldBe("SCHON_BESTAETIGT");
        (await dienst.AnsichtAsync(2039, A)).Bestaetigungen.ShouldHaveSingleItem().ShouldSatisfyAllConditions(b => b.BetragCent.ShouldBe(20000), b => b.Name.ShouldBe("Möbel Muster"));

        // Unterschrift: auf der Bestätigung erst mit der Anzeige beim Finanzamt
        (await GrundcodeAsync(() => vorstand.UnterschriftSetzenAsync(Bild, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => dienst.UnterschriftSetzenAsync([1, 2, 3], A))).ShouldBe("BILD_UNGUELTIG");
        await dienst.UnterschriftSetzenAsync(Bild, A);
        await dienst.UnterschriftSetzenAsync(Bild, A);
        await dienst.ZuruecknehmenAsync(bestaetigung, true, "Unterschrift", A);
        (await dienst.SachspendeBestaetigenAsync(id, A)).Schritte.Meldung.ShouldContain("unterschreiben");
        await dienst.ZuruecknehmenAsync((await dienst.AnsichtAsync(2039, A)).Bestaetigungen.Single(b => !b.Zurueckgenommen).Id, true, "Unterschrift", A);
        await dienst.AngabenAendernAsync(angaben with { MaschinellSeit = new(2039, 2, 1) }, A);
        var (mitBild, schritte) = await dienst.SachspendeBestaetigenAsync(id, A);
        schritte.Meldung.ShouldContain("mit Ihrer Unterschrift");
        (await GrundcodeAsync(() => dienst.SammeldateiAsync([bestaetigung], A))).ShouldBe("NICHTS_GEWAEHLT");   // zurückgenommen
        Dateiformate.Erkennen(await dienst.SammeldateiAsync([mitBild], A)).ShouldBe(Dateiformat.Pdf);
        await dienst.UnterschriftEntfernenAsync(A);
        (await dienst.UnterschriftAsync(A)).ShouldBeNull();
        (await db.Q<Unterschriftsbild>().Select(u => u.Bild.Length).ToListAsync(A)).ShouldAllBe(n => n == 0);
        await dienst.AngabenAendernAsync(angaben, A);
    }

    [Fact]
    public async Task Bestaetigter_Beitrag_geht_spaeter_zurueck()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (dienst, buch) = await DiensteAsync(db, "bernd.albers", 2041);
        var person = await db.Q<Zugang>().Where(z => z.Kennung == "jonas.brinkmann").Select(z => z.PersonId).SingleAsync(A);
        await buch.KasseAnlegenAsync("Rückläufer", A);
        var kasse = (await buch.KassenAsync(A)).Single(k => k.Name == "Rückläufer").Id;
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), TimeProvider.System);
        var f = new Forderung { Nummer = 941001, ZahlerPersonId = person, Faellig = new(2040, 11, 1) };
        f.Durch(vorgang);
        db.Add(f);
        async Task ZahlenAsync(long cent, DateOnly tag)
        {
            var z = new Zahlung { ForderungId = f.Id, Art = Zahlungsart.Bar, BarkasseId = kasse, BetragCent = cent, Buchungstag = tag };
            z.Durch(vorgang);
            db.Add(z);
            await db.SaveChangesAsync(A);
        }

        await ZahlenAsync(10000, new(2040, 11, 5));
        await dienst.AngabenAendernAsync(new(Bescheidart.Freistellung, "Steinfurt", "311/0000/0000", new(2041, 1, 2), "2037 bis 2039", "der Kultur", true, "Platz 1", "48268", "Greven"), A);
        var (erste, _) = await dienst.BestaetigenAsync(2040, new(person, null), A);
        async Task<Bestaetigungszeile> GueltigeAsync() => (await dienst.AnsichtAsync(2040, A)).Bestaetigungen.Single(b => !b.Zurueckgenommen);
        (await GueltigeAsync()).ZuVielCent.ShouldBe(0);

        await ZahlenAsync(-4000, new(2041, 1, 10));
        (await GueltigeAsync()).ZuVielCent.ShouldBe(4000);
        var wer = new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == "bernd.albers").Select(z => z.PersonId).SingleAsync(A));
        (await SpendenDienst.ZuTunAsync(db, wer, new(2041, 6, 30), A)).ShouldHaveSingleItem().Link.ShouldBe("finanzen/spenden?jahr=2040#bestaetigungen");
        await dienst.ZuruecknehmenAsync(erste, true, "Beitrag erstattet", A);
        await dienst.BestaetigenAsync(2040, new(person, null), A);
        (await GueltigeAsync()).ShouldSatisfyAllConditions(b => b.BetragCent.ShouldBe(6000), b => b.ZuVielCent.ShouldBe(0));
        (await dienst.AnsichtAsync(2041, A)).ShouldSatisfyAllConditions(x => x.Offen.ShouldBeEmpty(), x => x.Bestaetigungen.ShouldBeEmpty());
    }

    [Fact]
    public async Task Beitraege_nur_wenn_abziehbar()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (dienst, buch) = await DiensteAsync(db, "bernd.albers", 2037);
        var person = await db.Q<Zugang>().Where(z => z.Kennung == "jonas.brinkmann").Select(z => z.PersonId).SingleAsync(A);
        await buch.KasseAnlegenAsync("Beitragskasse", A);
        var kasse = (await buch.KassenAsync(A)).Single(k => k.Name == "Beitragskasse").Id;
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), TimeProvider.System);
        foreach (var (nummer, betraege) in new[] { (937001, new long[] { 6000 }), (937002, [3000, -3000]), (937003, [5000, -1000]) })
        {
            var f = new Forderung { Nummer = nummer, ZahlerPersonId = person, Faellig = new(2037, 1, 1) };
            f.Durch(vorgang);
            db.Add(f);
            foreach (var cent in betraege)
            {
                var z = new Zahlung { ForderungId = f.Id, Art = Zahlungsart.Bar, BarkasseId = kasse, BetragCent = cent, Buchungstag = new(2037, 2, 1) };
                z.Durch(vorgang);
                db.Add(z);
            }
        }

        await db.SaveChangesAsync(A);
        var angaben = new Spendenangaben(Bescheidart.Freistellung, "Steinfurt", "311/0000/0000", new(2037, 1, 2), "2033 bis 2035", "der Kultur", false, "Platz 1", "48268", "Greven");
        await dienst.AngabenAendernAsync(angaben, A);
        (await dienst.AnsichtAsync(2037, A)).Offen.ShouldBeEmpty();
        await dienst.AngabenAendernAsync(angaben with { BeitraegeAbziehbar = true }, A);
        (await dienst.AnsichtAsync(2037, A)).Offen.ShouldHaveSingleItem().BeitraegeCent.ShouldBe(10000);   // zurückgezahlte zählen nicht
        await dienst.BestaetigenAsync(2037, new(person, null), A);
        var danach = await dienst.AnsichtAsync(2037, A);
        danach.Offen.ShouldBeEmpty();
        danach.Bestaetigungen.ShouldHaveSingleItem().BetragCent.ShouldBe(10000);
    }
}
