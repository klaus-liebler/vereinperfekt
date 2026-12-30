using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Adapters.Mocks;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Karten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Shop;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Karten und Ware in einem Warenkorb (FA-1507), Gutscheine (FA-1506, FA-2512), Versand (FA-2506), Staffel- und Kinderpreise, Marge.</summary>
public class KorbTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly DateOnly Tag = Heute.AddDays(20);

    private static readonly DateTimeOffset Jetzt = new(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero);

    private readonly MockZahlungsanbieter anbieter = new();

    private sealed record Dienste(ShopDienst S, ShopkaufDienst W, ShopausgabeDienst A, KartenDienst V, KartenkaufDienst K, AbendkasseDienst Ab, KorbDienst Korb, GutscheinDienst G, OnlinezahlungsDienst O, ZahlungsDienst Z, BuchhaltungsDienst B,
        VeranstaltungsDienst Ve);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string? kennung, DateTimeOffset? um = null)
    {
        Guid? person = kennung is null ? null : await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(um ?? Jetzt));
        var post = new Postausgang(db, wer, zeit);
        var z = new ZahlungsDienst(db, wer, zeit, post);
        var o = new OnlinezahlungsDienst(db, wer, zeit, [anbieter]);
        var adresse = new OeffentlicheAdresse("https://verein.example.org");
        var d = new BestellDienst(db, zeit, post, o, adresse);
        var (s, w) = (new ShopDienst(db, wer, zeit), new ShopkaufDienst(db, wer, zeit, d, z, o, new PdfErzeuger()));
        var ve = new VeranstaltungsDienst(db, wer, zeit, t.Turniere(db, person), post);
        var k = new KartenkaufDienst(db, wer, zeit, d, z, o, new PdfErzeuger());
        var b = new BuchhaltungsDienst(db, wer, zeit);
        return new(s, w, new(db, wer, zeit, s, w, post, adresse), new(db, wer, zeit, ve), k, new(db, wer, zeit, ve, k, b), new(db, wer, zeit, d, k, w), new(db, wer, zeit, s, w), o, z, b, ve);
    }

    private sealed record Stand(string Verkauf, Guid VerkaufId, Guid Preis, Guid Schal, Guid SchalArtikel);

    /// <summary>Kartenverkauf zu 10 € bei freier Platzwahl, ein Schal zu 20 €, eigene Kasse und Kategorien je Test.</summary>
    private async Task<Stand> EinrichtenAsync(PostgresDatenbank db, string name, int? versand = null)
    {
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), new FesteZeit(Jetzt));
        var kasse = new Barkasse { Name = $"Kasse {name}" };
        var (eintritt, ware) = (new Buchungskategorie { Name = $"Eintritt {name}", Sphaere = Sphaere.Zweckbetrieb }, new Buchungskategorie { Name = $"Ware {name}", Sphaere = Sphaere.Wirtschaftlich });
        kasse.AngelegtVon(vorgang);
        eintritt.AngelegtVon(vorgang);
        ware.AngelegtVon(vorgang);
        db.AddRange(kasse, eintritt, ware);
        await db.SaveChangesAsync(A);
        var (jonas, bernd) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "bernd.albers"));
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == "SC26 Greven").Select(e => e.EinheitId).SingleAsync(A);
        var v = (await jonas.Ve.AnlegenAsync(new(verein, name, "Auentaler Bühne", Tag, new(19, 30)), A)).Id;
        var angaben = new Verkaufsangaben(name, new(19, 30), null, null, 10, null, Kartenregeln.Beginn(Tag, new(19, 30)).AddHours(-2), true, 30, eintritt.Id, kasse.Id, null, null);
        var id = (await jonas.V.AnlegenAsync(v, angaben, A)).Id;
        await jonas.V.PreiseSpeichernAsync(id, [new(null, Kartenart.Normal, "Eintritt", 1000)], A);
        await jonas.V.AendernAsync(id, angaben with { VerkaufAb = Jetzt.AddDays(-1) }, A);
        await bernd.S.EinstellenAsync(new(true, "dienstags 18 Uhr", "Rückgabe ungetragen.", ware.Id, kasse.Id, versand), A);
        var artikel = (await bernd.S.SpeichernAsync(null, new($"Schal {name}", null, false, null, null, [new(null, "", 2000, 1500, null, 1200, 5, 1600)]), A)).Id;
        await bernd.S.VeroeffentlichenAsync(artikel, true, A);
        var schal = await db.Q<Artikelvariante>().Where(x => x.ArtikelId == artikel).Select(x => x.Id).SingleAsync(A);
        await bernd.S.BuchenAsync(schal, Bewegungsart.Eingang, 10, null, 700, A);
        await bernd.O.SchaltenAsync(Zahlungszweck.Ticket, Onlinezahlart.PayPal, anbieter.Name, true, A);
        await bernd.O.SchaltenAsync(Zahlungszweck.Shop, Onlinezahlart.PayPal, anbieter.Name, true, A);
        return new(LiveVerteiler.Code(id), id, await db.Q<Kartenpreis>().Where(p => p.KartenverkaufId == id).Select(p => p.Id).SingleAsync(A), schal, artikel);
    }

    private static Korb Beides(Stand s, string mail, Zahlweg weg, int karten = 2, int schals = 1, string? gutschein = null) =>
        new("Mara Beispiel", $"{mail}@verein.example.org", weg, s.Verkauf, [.. Enumerable.Repeat(new Kartenwunsch(null, s.Preis), karten)], [new(s.Schal, schals)], gutschein);

    private static string Code(string seite) => seite.Split('/')[^1];

    private static Uri Zurueck(Guid id) => new($"https://verein.example.org/x?zahlung={id}");

    private static async Task<List<Postausgangseintrag>> MailsAsync(PostgresDatenbank db, string mail) =>
        await db.Q<Postausgangseintrag>().AsNoTracking().Where(p => p.Adresse == $"{mail}@verein.example.org").OrderBy(p => p.Id).ToListAsync(A);

    private async Task<string> GutscheinAsync(PostgresDatenbank db, int cent)
    {
        var bernd = await AlsAsync(db, "bernd.albers");
        await bernd.G.VerschenkenAsync(cent, 1, "Tombola", A);
        return (await bernd.G.ListeAsync(A)).First(g => g.Grund == "Tombola").Code;
    }

    private async Task<long> RestAsync(PostgresDatenbank db, string code) => (await (await AlsAsync(db, "bernd.albers")).G.ListeAsync(A)).Single(g => g.Code == code).RestCent;

    private async Task<int> BestandAsync(PostgresDatenbank db, Stand s) => (await (await AlsAsync(db, "bernd.albers")).S.AnsichtAsync(A)).Artikel.Single(a => a.Id == s.SchalArtikel).Varianten.Single().Bestand;

    [Fact]
    public async Task Online_wird_einmal_gezahlt_und_jedes_Geld_zaehlt_an_seiner_Stelle()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var s = await EinrichtenAsync(db, "Korb online");
        var gast = await AlsAsync(db, null);
        var code = Code((await gast.Korb.BestellenAsync(Beides(s, "korb1", Zahlweg.Online), A)).Wert);
        (await MailsAsync(db, "korb1")).ShouldBeEmpty();
        var k = (await gast.K.MeineAsync(code, A))!;
        var w = (await gast.W.MeineAsync(code, A))!;
        (k.Offen.Single().Forderung.OffenCent, k.MitWare, w.MitKarten).ShouldBe((4000, true, true));
        w.Offen.Single().Forderung.Id.ShouldBe(k.Offen.Single().Forderung.Id);

        anbieter.Setzen((await gast.W.BezahlenAsync(code, Onlinezahlart.PayPal, Zurueck, A)).Segments[^1], Anbieterstand.Bezahlt);
        (await gast.K.MeineAsync(code, A))!.Karten.ShouldAllBe(x => x.Code != null);
        (await gast.W.MeineAsync(code, A))!.Offen.ShouldBeEmpty();
        (await MailsAsync(db, "korb1")).Count.ShouldBe(2);   // die Karten und die Bestätigung der Ware

        var zeilen = (await (await AlsAsync(db, "bernd.albers")).B.JahrAsync(Heute.Year, A)).Zeilen;
        zeilen.Single(z => z.Kategorie == "Eintritt Korb online").EinnahmenCent.ShouldBe(2000);
        zeilen.Single(z => z.Kategorie == "Ware Korb online").EinnahmenCent.ShouldBe(2000);
        (await (await AlsAsync(db, "jonas.brinkmann")).V.AnsichtAsync(s.VerkaufId, A)).Stand.EingenommenCent.ShouldBe(2000);
        (await (await AlsAsync(db, "jonas.brinkmann")).V.BestellungenAsync(s.VerkaufId, A)).Single().ShouldSatisfyAllConditions(z => z.OffenCent.ShouldBe(0), z => z.ZuErstattenCent.ShouldBe(0));

        // Eine Karte gegen Bargeld zurück: Der Schal bleibt bezahlt.
        var bernd = await AlsAsync(db, "bernd.albers");
        await bernd.A.VerkaufenAsync(new([new(s.Schal, 3)], Zahlungsart.Bar), A);
        var karte = (await gast.K.MeineAsync(code, A))!.Karten[0];
        (await bernd.Ab.StornierenAsync(s.VerkaufId, karte.BestellungId, [karte.Id], "krank", true, A)).Meldung.ShouldContain("10,00");
        var zeile = (await bernd.A.AnsichtAsync(abbruch: A)).Bestellungen.Single(b => b.Id == karte.BestellungId);
        (zeile.OffenCent, zeile.ZuErstattenCent, zeile.Abholbereit).ShouldBe((0, 0, true));
        await bernd.A.AusgebenAsync(zeile.Id, abbruch: A);
    }

    [Fact]
    public async Task Ohne_Zahlung_wird_beides_frei_und_vor_Ort_hat_jedes_seine_Frist()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var s = await EinrichtenAsync(db, "Korb Frist");
        var gast = await AlsAsync(db, null);
        var code = Code((await gast.Korb.BestellenAsync(Beides(s, "frist1", Zahlweg.Ueberweisung), A)).Wert);
        (await BestandAsync(db, s)).ShouldBe(9);
        await (await AlsAsync(db, null, Jetzt.AddDays(9))).K.AbgleichenAsync(A);
        await (await AlsAsync(db, null, Jetzt.AddDays(9))).W.AbgleichenAsync(A);
        (await BestandAsync(db, s)).ShouldBe(10);
        (await gast.K.MeineAsync(code, A))!.Karten.ShouldAllBe(k => k.Ungueltig);
        (await MailsAsync(db, "frist1")).Count.ShouldBe(2);   // Bestellung und Verfall, nicht zwei Mal

        // Vor Ort: Die Ware verfällt nach 14 Tagen, die Karten erst kurz vor Beginn.
        code = Code((await gast.Korb.BestellenAsync(Beides(s, "frist2", Zahlweg.VorOrt), A)).Wert);
        (await gast.K.MeineAsync(code, A))!.Offen.Single().Forderung.OffenCent.ShouldBe(2000);
        (await gast.W.MeineAsync(code, A))!.Offen.Single().Forderung.OffenCent.ShouldBe(2000);
        await (await AlsAsync(db, null, Jetzt.AddDays(16))).W.AbgleichenAsync(A);
        await (await AlsAsync(db, null, Jetzt.AddDays(16))).K.AbgleichenAsync(A);
        (await gast.W.MeineAsync(code, A))!.Posten.ShouldAllBe(p => p.Ungueltig);
        (await gast.K.MeineAsync(code, A))!.Karten.ShouldAllBe(k => !k.Ungueltig);

        // Abbestellen der Ware lässt die Karten stehen, und umgekehrt.
        code = Code((await gast.Korb.BestellenAsync(Beides(s, "frist3", Zahlweg.Ueberweisung), A)).Wert);
        await gast.W.AbbestellenAsync(code, A);
        var k = (await gast.K.MeineAsync(code, A))!;
        (k.Offen.Single().Forderung.OffenCent, k.Karten.Count(x => !x.Ungueltig)).ShouldBe((2000, 2));
        (await GrundcodeAsync(() => gast.Korb.BestellenAsync(Beides(s, "frist4", Zahlweg.Beitragskonto), A))).ShouldBe("KARTEN_DIREKT");
    }

    [Fact]
    public async Task Gutschein_wird_gekauft_eingeloest_und_bei_Verfall_wieder_aufgefuellt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var s = await EinrichtenAsync(db, "Gutschein");
        var (gast, bernd) = (await AlsAsync(db, null), await AlsAsync(db, "bernd.albers"));
        (await GrundcodeAsync(() => bernd.S.SpeichernAsync(null, new("Gutschein mit Rabatt", null, false, null, null, [new(null, "", 2500, 2000)], true), A))).ShouldBe("GUTSCHEIN");
        var artikel = (await bernd.S.SpeichernAsync(null, new("Gutschein 25 €", null, false, null, null, [new(null, "", 2500)], true), A)).Id;
        await bernd.S.VeroeffentlichenAsync(artikel, true, A);
        var variante = await db.Q<Artikelvariante>().Where(x => x.ArtikelId == artikel).Select(x => x.Id).SingleAsync(A);
        (await GrundcodeAsync(() => bernd.S.BuchenAsync(variante, Bewegungsart.Eingang, 1, null, abbruch: A))).ShouldBe("GUTSCHEIN");

        // Kaufen: Der Code entsteht erst mit der Zahlung.
        var kauf = Code((await gast.Korb.BestellenAsync(new("Mara", "gut1@verein.example.org", Zahlweg.Online, null, [], [new(variante, 1)]), A)).Wert);
        (await gast.W.MeineAsync(kauf, A))!.Gutscheine.ShouldBeEmpty();
        anbieter.Setzen((await gast.W.BezahlenAsync(kauf, Onlinezahlart.PayPal, Zurueck, A)).Segments[^1], Anbieterstand.Bezahlt);
        var g = (await gast.W.MeineAsync(kauf, A))!.Gutscheine.Single();
        (g.NennwertCent, g.RestCent, g.GueltigBis).ShouldBe((2500, 2500, new DateOnly(Heute.Year + 3, 12, 31)));
        (await gast.W.GutscheinPdfAsync(kauf, A)).Length.ShouldBeGreaterThan(1000);
        (await MailsAsync(db, "gut1")).ShouldHaveSingleItem().Text.ShouldNotContain(g.Code);

        // Anzahlen: 40 € kosten Karten und Schal, 25 € trägt der Gutschein, der Rest verfällt, der Gutschein ist wieder voll.
        var code = Code((await gast.Korb.BestellenAsync(Beides(s, "gut2", Zahlweg.Online, gutschein: g.Code.Replace("-", " ", StringComparison.Ordinal).ToLowerInvariant()), A)).Wert);
        (await gast.K.MeineAsync(code, A))!.ShouldSatisfyAllConditions(m => m.Offen.Single().Forderung.OffenCent.ShouldBe(1500), m => m.GutscheinCent.ShouldBe(2500), m => m.Abbestellen.Erlaubt.ShouldBeTrue());
        (await RestAsync(db, g.Code)).ShouldBe(0);
        (await GrundcodeAsync(() => gast.Korb.BestellenAsync(Beides(s, "gut3", Zahlweg.Online, gutschein: g.Code), A))).ShouldBe("GUTSCHEIN_LEER");
        await gast.K.AbbestellenAsync(code, (await gast.K.MeineAsync(code, A))!.Karten[0].Id, A);
        (await gast.K.MeineAsync(code, A))!.Offen.Single().Forderung.OffenCent.ShouldBe(500);
        await (await AlsAsync(db, null, Jetzt.AddMinutes(16))).W.AbgleichenAsync(A);
        (await RestAsync(db, g.Code)).ShouldBe(2500);
        (await gast.K.MeineAsync(code, A))!.Karten.ShouldAllBe(k => k.Ungueltig);

        // Ganz bezahlt: Die Karten gelten sofort, die Einnahme zählte beim Kauf des Gutscheins.
        code = Code((await gast.Korb.BestellenAsync(new("Mara", "gut4@verein.example.org", Zahlweg.Online, s.Verkauf, [new(null, s.Preis)], [], g.Code), A)).Wert);
        (await gast.K.MeineAsync(code, A))!.ShouldSatisfyAllConditions(m => m.Karten.Single().Code.ShouldNotBeNull(), m => m.Abbestellen.Grundcode.ShouldBe("BEZAHLT"));
        (await RestAsync(db, g.Code)).ShouldBe(1500);
        var zeilen = (await bernd.B.JahrAsync(Heute.Year, A)).Zeilen;
        zeilen.Single(z => z.Kategorie == "Ware Gutschein").EinnahmenCent.ShouldBe(2500);
        (zeilen.FirstOrDefault(z => z.Kategorie == "Eintritt Gutschein")?.EinnahmenCent ?? 0).ShouldBe(0);

        // Storno an der Kasse füllt ihn auf; benutzt lässt er sich nicht zurückgeben.
        var karte = (await gast.K.MeineAsync(code, A))!.Karten.Single();
        var bestellung = (await bernd.A.AnsichtAsync(true, A)).Bestellungen.Single(b => b.Mail == "gut1@verein.example.org");
        (await GrundcodeAsync(() => bernd.A.ZuruecknehmenAsync(bestellung.Id, [bestellung.Posten.Single().Id], "Rückgabe", false, A))).ShouldBe("GUTSCHEIN_BENUTZT");
        (await bernd.Ab.StornierenAsync(s.VerkaufId, karte.BestellungId, [karte.Id], "krank", true, A)).Meldung.ShouldContain("Gutschein");
        (await RestAsync(db, g.Code)).ShouldBe(2500);
    }

    [Fact]
    public async Task Gutschein_am_Stand_gesperrt_abgelaufen_und_nie_fuer_Gutscheine()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var s = await EinrichtenAsync(db, "Stand");
        var bernd = await AlsAsync(db, "bernd.albers");
        var code = await GutscheinAsync(db, 500);
        (await bernd.A.VerkaufenAsync(new([new(s.Schal, 1)], Zahlungsart.Bar, GegebenCent: 2000, Gutschein: code), A)).Meldung.ShouldContain("Rückgeld 5,00");
        (await bernd.A.AnsichtAsync(abbruch: A)).BarCent.ShouldBeGreaterThanOrEqualTo(1500);
        code = await GutscheinAsync(db, 1500);
        var bon = await bernd.Ab.VerkaufenAsync(s.VerkaufId, new([new(null, s.Preis), new(null, s.Preis)], Zahlungsart.Bar, GegebenCent: 1000, Gutschein: code), A);
        (bon.SummeCent, bon.GutscheinCent, bon.RueckgeldCent).ShouldBe((2000, 1500, 500));

        code = await GutscheinAsync(db, 5000);
        var spaet = await AlsAsync(db, "bernd.albers", Jetzt.AddYears(4));
        (await GrundcodeAsync(() => spaet.A.VerkaufenAsync(new([new(s.Schal, 1)], Zahlungsart.Bar, Gutschein: code), A))).ShouldBe("GUTSCHEIN_ABGELAUFEN");
        var id = (await bernd.G.ListeAsync(A)).Single(x => x.Code == code).Id;
        (await GrundcodeAsync(() => bernd.G.VerlaengernAsync(id, Heute.AddDays(3), A))).ShouldBe("FRIST");
        await spaet.G.VerlaengernAsync(id, Heute.AddYears(5), A);
        await bernd.G.SperrenAsync(id, "verloren", A);
        (await GrundcodeAsync(() => bernd.A.VerkaufenAsync(new([new(s.Schal, 1)], Zahlungsart.Bar, Gutschein: code), A))).ShouldBe("GUTSCHEIN_UNGUELTIG");
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "anna.brinkmann")).G.ListeAsync(A))).ShouldNotBeNullOrEmpty();

        var artikel = (await bernd.S.SpeichernAsync(null, new("Gutschein 10 €", null, false, null, null, [new(null, "", 1000)], true), A)).Id;
        var variante = await db.Q<Artikelvariante>().Where(x => x.ArtikelId == artikel).Select(x => x.Id).SingleAsync(A);
        code = await GutscheinAsync(db, 5000);
        (await GrundcodeAsync(() => bernd.A.VerkaufenAsync(new([new(variante, 1)], Zahlungsart.Bar, Gutschein: code), A))).ShouldBe("GUTSCHEIN_GUTSCHEIN");
        (await bernd.A.VerkaufenAsync(new([new(variante, 2)], Zahlungsart.Bar), A)).Schritte[0].Adresse.ShouldContain("/shop/gutscheine/pdf/");
        (await bernd.G.ListeAsync(A)).Count(g => g is { Verkauft: true, NennwertCent: 1000 }).ShouldBe(2);
    }

    [Fact]
    public async Task Versand_kostet_extra_braucht_Vorkasse_und_die_Anschrift_verschwindet_nach_der_Frist()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var s = await EinrichtenAsync(db, "Versand", 490);
        var (gast, bernd) = (await AlsAsync(db, null), await AlsAsync(db, "bernd.albers"));
        var korb = new Korb("Mara", "paket@verein.example.org", Zahlweg.Online, null, [], [new(s.Schal, 1)], null, new("Feldweg 1", "48268", "Greven"));
        (await GrundcodeAsync(() => gast.Korb.BestellenAsync(korb with { Zahlweg = Zahlweg.VorOrt }, A))).ShouldBe("ZAHLWEG");
        (await GrundcodeAsync(() => gast.Korb.BestellenAsync(korb with { Versand = new("Feldweg 1", null, "Greven") }, A))).ShouldBe("PLZ");
        var code = Code((await gast.Korb.BestellenAsync(korb, A)).Wert);
        (await gast.W.MeineAsync(code, A))!.Offen.Single().Forderung.OffenCent.ShouldBe(2490);
        var zeile = (await bernd.A.AnsichtAsync(abbruch: A)).Bestellungen.Single(b => b.Mail == "paket@verein.example.org");
        (await GrundcodeAsync(() => bernd.A.VerschickenAsync(zeile.Id, null, A))).ShouldBe("NICHT_BEZAHLT");
        anbieter.Setzen((await gast.W.BezahlenAsync(code, Onlinezahlart.PayPal, Zurueck, A)).Segments[^1], Anbieterstand.Bezahlt);
        await gast.W.MeineAsync(code, A);
        await bernd.A.VerschickenAsync(zeile.Id, "Paketdienst 00123", A);
        (await MailsAsync(db, "paket"))[^1].Text.ShouldContain("Paketdienst 00123");
        (await GrundcodeAsync(() => bernd.A.VerschickenAsync(zeile.Id, null, A))).ShouldBe("NICHTS_DA");

        db.NeuBeginnen();
        var d = new BestellDienst(db, new FesteZeit(Jetzt.AddYears(2)), new Postausgang(db, new FesteAusfuehrung(null), new FesteZeit(Jetzt)), gast.O, new("https://verein.example.org"));
        await d.AlteLoeschenAsync(A);
        (await db.Q<Bestellung>().AsNoTracking().SingleAsync(b => b.Id == zeile.Id, A)).ShouldSatisfyAllConditions(b => b.Name.ShouldBeNull(), b => b.Strasse.ShouldBeNull(), b => b.Ort.ShouldBeNull());
    }

    [Fact]
    public async Task Der_guenstigste_passende_Preis_gilt_und_die_Marge_rechnet_mit_dem_Einkauf()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var s = await EinrichtenAsync(db, "Preise");
        var bernd = await AlsAsync(db, "bernd.albers");
        async Task<string> Preis(params Warenwunsch[] waren) => (await bernd.A.VerkaufenAsync(new(waren, Zahlungsart.Karte), A)).Meldung;
        (await Preis(new Warenwunsch(s.Schal, 1))).ShouldContain("20,00");
        (await Preis(new Warenwunsch(s.Schal, 1, Kind: true))).ShouldContain("12,00");
        (await Preis(new Warenwunsch(s.Schal, 5))).ShouldContain("80,00");   // Staffel ab 5
        var zeile = (await bernd.S.AbsatzAsync(Heute.Year, A)).Single(z => z.Artikel == "Schal Preise");
        (zeile.Menge, zeile.Umsatz, zeile.EinkaufCent, zeile.MargeCent).ShouldBe((7, 11200, 700m, 11200 - 4900));

        // Staffel geändert und gestrichen
        var v = (await bernd.S.AnsichtAsync(A)).Artikel.Single(a => a.Id == s.SchalArtikel).Varianten.Single();
        (v.KindCent, v.StaffelAb, v.StaffelCent).ShouldBe((1200, 5, 1600));
        await bernd.S.SpeichernAsync(s.SchalArtikel, new("Schal Preise", null, false, null, null, [new(v.Id, "", 2000, null, null, null, 3, 1600)]), A);
        (await Preis(new Warenwunsch(s.Schal, 3))).ShouldContain("48,00");
        await bernd.S.SpeichernAsync(s.SchalArtikel, new("Schal Preise", null, false, null, null, [new(v.Id, "", 2000)]), A);
        (await bernd.S.AnsichtAsync(A)).Artikel.Single(a => a.Id == s.SchalArtikel).Varianten.Single().StaffelAb.ShouldBeNull();
    }
}
