using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Adapters.Mocks;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Shop;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Vereinsshop (Modul 25): Bestand, Bestellung, Zahlung, Ausgabe, Sammelbestellung.</summary>
public class ShopTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly DateTimeOffset Jetzt = new(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero);

    private readonly MockZahlungsanbieter anbieter = new();

    private sealed record Dienste(ShopDienst S, ShopkaufDienst K, ShopausgabeDienst A, OnlinezahlungsDienst O, ZahlungsDienst Z, BuchhaltungsDienst B, BestellDienst D);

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
        var s = new ShopDienst(db, wer, zeit);
        var k = new ShopkaufDienst(db, wer, zeit, d, z, o, new Infrastructure.Dokumente.PdfErzeuger());
        return new(s, k, new(db, wer, zeit, s, k, post, adresse), o, z, new(db, wer, zeit), d);
    }

    private static Uri Zurueck(Guid id) => new($"https://verein.example.org/shop/bestellung/x?zahlung={id}");

    private static Shopbestellung Kauf(string mail, Zahlweg weg, params Warenwunsch[] waren) => new("Mara Beispiel", $"{mail}@verein.example.org", weg, waren);

    private static string Code(string seite) => seite.Split('/')[^1];

    private static async Task<List<Postausgangseintrag>> MailsAsync(PostgresDatenbank db, string mail) =>
        await db.Q<Postausgangseintrag>().AsNoTracking().Where(p => p.Adresse == $"{mail}@verein.example.org").OrderBy(p => p.Vorgang.Zeitpunkt).ThenBy(p => p.Id).ToListAsync(A);

    /// <summary>Geöffneter Shop mit eigener Kasse und Kategorie.</summary>
    private async Task EinrichtenAsync(PostgresDatenbank db)
    {
        var bernd = await AlsAsync(db, "bernd.albers");
        var kategorie = await db.Q<Buchungskategorie>().FirstOrDefaultAsync(k => k.Name == "Fanartikel (Test)", A);
        var kasse = await db.Q<Barkasse>().FirstOrDefaultAsync(k => k.Name == "Shopkasse (Test)", A);
        if (kategorie is null || kasse is null)
        {
            var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), new FesteZeit(Jetzt));
            (kategorie, kasse) = (new() { Name = "Fanartikel (Test)", Sphaere = Sphaere.Wirtschaftlich }, new() { Name = "Shopkasse (Test)" });
            kategorie.AngelegtVon(vorgang);
            kasse.AngelegtVon(vorgang);
            db.AddRange(kategorie, kasse);
            await db.SaveChangesAsync(A);
        }

        await bernd.S.EinstellenAsync(new(true, "dienstags 18 Uhr in der Geschäftsstelle", "Rückgabe ungetragen innerhalb von 14 Tagen.", kategorie.Id, kasse.Id), A);
    }

    private async Task<(Guid Id, Dictionary<string, Guid> V)> ArtikelAsync(PostgresDatenbank db, string name, int bestand, DateOnly? bis = null, bool aufdruck = false)
    {
        var s = (await AlsAsync(db, "bernd.albers")).S;
        var id = (await s.SpeichernAsync(null, new(name, "Breite 50 cm", aufdruck, bis, null, [new(null, "M", 2000, 1500, 2), new(null, "L", 2000, 1500)]), A)).Id;
        await s.VeroeffentlichenAsync(id, true, A);
        var v = await db.Q<Artikelvariante>().Where(x => x.ArtikelId == id).ToDictionaryAsync(x => x.Name, x => x.Id, A);
        if (bestand > 0)
        {
            await s.BuchenAsync(v["M"], Bewegungsart.Eingang, bestand, null, abbruch: A);
            await s.BuchenAsync(v["L"], Bewegungsart.Eingang, bestand, null, abbruch: A);
        }

        return (id, v);
    }

    private async Task<int> BestandAsync(PostgresDatenbank db, Guid artikel, string variante) =>
        (await (await AlsAsync(db, "bernd.albers")).S.AnsichtAsync(A)).Artikel.Single(a => a.Id == artikel).Varianten.Single(v => v.Name == variante).Bestand;

    private async Task<TeambestellungDienst> TeamAsync(PostgresDatenbank db, string kennung, DateTimeOffset? um = null)
    {
        var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(um ?? Jetzt));
        return new(db, wer, zeit, (await AlsAsync(db, kennung, um)).K, t.Turniere(db, person), new(db, wer, zeit), new("https://verein.example.org"));
    }

    [Fact]
    public async Task Teambestellung_bestaetigen_die_Familien_und_den_Zuschuss_sieht_nur_der_Shop()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await EinrichtenAsync(db);
        var (artikel, v) = await ArtikelAsync(db, "Trainingsjacke Team", 0, Heute.AddDays(20), aufdruck: true);
        var (lena, anna, bernd) = (await TeamAsync(db, "lena.kemper"), await TeamAsync(db, "anna.brinkmann"), await TeamAsync(db, "bernd.albers"));
        var gruppe = (await lena.AuswahlAsync(A)).Gruppen.Single(g => g.Name == "Tischtennis").Id;   // Anna spielt selbst mit
        (await GrundcodeAsync(() => anna.AnlegenAsync(gruppe, artikel, Heute.AddDays(10), null, A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        (await GrundcodeAsync(() => lena.AnlegenAsync(gruppe, artikel, Heute.AddDays(21), null, A))).ShouldBe("FRIST");
        var id = (await lena.AnlegenAsync(gruppe, artikel, Heute.AddDays(10), "Bitte eine Nummer größer.", A)).Wert;
        (await GrundcodeAsync(() => lena.AnlegenAsync(gruppe, artikel, Heute.AddDays(10), null, A))).ShouldBe("SCHON_OFFEN");
        (await db.Q<Postausgangseintrag>().AsNoTracking().Where(p => p.Anlass == "Teambestellung").ToListAsync(A)).ShouldNotBeEmpty();

        // Zuschuss: für alle 5 €, für ein Kind ganz; die Trainerin sieht davon nichts.
        (await GrundcodeAsync(() => lena.ZuschussAsync(id, null, 500, A))).ShouldBe("NICHT_SHOP");
        await bernd.ZuschussAsync(id, null, 500, A);
        var kind = (await anna.VorschlaegeAsync(A)).Single(x => x.Id == id);
        (kind.ZuschussCent, kind.Preise.Single(p => p.VarianteId == v["M"]).Cent).ShouldBe((500, 1000L));   // Mitgliederpreis 15 €
        var sicht = await lena.AnsichtAsync(id, A);
        (sicht.ZuschussCent, sicht.Kinder.All(k => k.ZuschussCent is null && !k.Eigener), sicht.Kinder.All(k => k.Stand == Teamstand.Offen)).ShouldBe((null, true, true));
        (await bernd.AnsichtAsync(id, A)).Kinder.ShouldAllBe(k => k.ZuschussCent == 500);

        await anna.KeinBedarfAsync(id, kind.PersonId, true, A);
        (await lena.AnsichtAsync(id, A)).Kinder.Single(k => k.PersonId == kind.PersonId).Stand.ShouldBe(Teamstand.KeinBedarf);
        await anna.KeinBedarfAsync(id, kind.PersonId, false, A);
        (await GrundcodeAsync(() => lena.BestaetigenAsync(id, kind.PersonId, v["M"], null, null, A))).ShouldBe("NICHT_BEFUGT");
        await anna.BestaetigenAsync(id, kind.PersonId, v["M"], "MATS", 10, A);
        (await GrundcodeAsync(() => anna.BestaetigenAsync(id, kind.PersonId, v["L"], null, null, A))).ShouldBe("SCHON_BESTELLT");
        var zeile = (await lena.AnsichtAsync(id, A)).Kinder.Single(k => k.PersonId == kind.PersonId);
        (zeile.Stand, zeile.Ware!.Contains("MATS", StringComparison.Ordinal), zeile.ZuschussCent).ShouldBe((Teamstand.Bestellt, true, null));
        var shop = (await AlsAsync(db, "anna.brinkmann")).K;
        var bestellt = (await shop.MeineAsync(A))[0];
        bestellt.Posten.Single().SummeCent.ShouldBe(1000);
        (await db.Q<Forderungsposition>().Where(p => p.ArtikelpostenId == bestellt.Posten[0].Id).SumAsync(p => p.BetragCent, A)).ShouldBe(1000);

        // Abbestellt fehlt die Antwort wieder; ganz bezuschusst entsteht keine Forderung.
        await shop.AbbestellenAsync(bestellt.Id, A);
        await bernd.ZuschussAsync(id, kind.PersonId, 1500, A);
        (await lena.AnsichtAsync(id, A)).Kinder.Single(k => k.PersonId == kind.PersonId).Stand.ShouldBe(Teamstand.Offen);
        await anna.BestaetigenAsync(id, kind.PersonId, v["L"], null, null, A);
        var gratis = (await shop.MeineAsync(A)).SelectMany(b => b.Posten).Single(p => p.VarianteId == v["L"]);
        (gratis.SummeCent, await db.Q<Forderungsposition>().AnyAsync(p => p.ArtikelpostenId == gratis.Id, A)).ShouldBe((0L, false));

        await lena.ErinnernAsync(id, A);
        (await GrundcodeAsync(() => lena.ErinnernAsync(id, A))).ShouldBe("SCHON_ERINNERT");
        (await GrundcodeAsync(async () => await (await TeamAsync(db, "anna.brinkmann", Jetzt.AddDays(11))).KeinBedarfAsync(id, kind.PersonId, true, A))).ShouldBe("FRIST_VORBEI");
        await lena.ZurueckziehenAsync(id, A);
        (await anna.VorschlaegeAsync(A)).ShouldNotContain(x => x.Id == id);
    }

    [Fact]
    public async Task Gast_zahlt_online_und_der_Bestand_folgt_der_Bestellung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await EinrichtenAsync(db);
        var (id, v) = await ArtikelAsync(db, "Schal Online", 3);
        await (await AlsAsync(db, "bernd.albers")).O.SchaltenAsync(Zahlungszweck.Shop, Onlinezahlart.PayPal, anbieter.Name, true, A);
        var vorher = (await (await AlsAsync(db, "bernd.albers")).B.JahrAsync(Heute.Year, A)).Zeilen;
        var gast = await AlsAsync(db, null);
        (await gast.K.AngebotAsync(A))!.Fuer.ShouldBeEmpty();
        (await GrundcodeAsync(() => gast.K.BestellenAsync(Kauf("shop1", Zahlweg.Online, new Warenwunsch(v["M"], 4)), A))).ShouldBe("AUSVERKAUFT");
        (await GrundcodeAsync(() => gast.K.BestellenAsync(Kauf("shop1", Zahlweg.Beitragskonto, new Warenwunsch(v["M"], 1)), A))).ShouldBe("NICHT_MITGLIED");
        (await GrundcodeAsync(() => gast.K.BestellenAsync(Kauf("shop1", Zahlweg.Online, new Warenwunsch(v["M"], 1, "MARA")), A))).ShouldBe("AUFDRUCK");

        var code = Code((await gast.K.BestellenAsync(Kauf("shop1", Zahlweg.Online, new Warenwunsch(v["M"], 2), new Warenwunsch(v["L"], 1)), A)).Wert);
        (await BestandAsync(db, id, "M"), await BestandAsync(db, id, "L")).ShouldBe((1, 2));
        (await MailsAsync(db, "shop1")).ShouldBeEmpty();
        var m = (await gast.K.MeineAsync(code, A))!;
        (m.Offen.Single().Forderung.OffenCent, m.FreiAb, m.Abbestellen.Erlaubt).ShouldBe((6000, Jetzt.AddMinutes(15), true));

        var referenz = (await gast.K.BezahlenAsync(code, Onlinezahlart.PayPal, Zurueck, A)).Segments[^1];
        (await GrundcodeAsync(() => gast.K.AbbestellenAsync(code, A))).ShouldBe("ZAHLUNG_LAEUFT");
        anbieter.Setzen(referenz, Anbieterstand.Bezahlt);
        m = (await gast.K.MeineAsync(code, A))!;
        (m.Offen.Count, m.FreiAb, m.Abbestellen.Grundcode).ShouldBe((0, null, "BEZAHLT"));
        await gast.K.AbgleichenAsync(A);
        (await MailsAsync(db, "shop1")).ShouldHaveSingleItem().Text.ShouldNotContain("Mara");

        // Im Jahresergebnis steht der Verkauf beim Shop und nicht bei den Beiträgen.
        var nachher = (await (await AlsAsync(db, "bernd.albers")).B.JahrAsync(Heute.Year, A)).Zeilen;
        long Summe(IEnumerable<Jahreszeile> z, bool shop) => z.Where(x => x.Kategorie == "Fanartikel (Test)" == shop).Sum(x => x.EinnahmenCent);
        (Summe(nachher, true) - Summe(vorher, true), Summe(nachher, false) - Summe(vorher, false)).ShouldBe((6000, 0));

        // Ausgabe, Umtausch, Rückgabe gegen Bargeld
        var bernd = await AlsAsync(db, "bernd.albers");
        var zeile = (await bernd.A.AnsichtAsync(abbruch: A)).Bestellungen.Single(b => b.Mail == "shop1@verein.example.org");
        await bernd.A.AusgebenAsync(zeile.Id, null, abbruch: A);
        (await GrundcodeAsync(() => bernd.A.AusgebenAsync(zeile.Id, null, abbruch: A))).ShouldBe("NICHTS_DA");
        var ein = zeile.Posten.Single(p => p.Variante == "L");
        await bernd.A.UmtauschenAsync(zeile.Id, ein.Id, v["M"], A);
        (await BestandAsync(db, id, "M"), await BestandAsync(db, id, "L")).ShouldBe((0, 3));
        zeile = (await bernd.A.AnsichtAsync(true, A)).Bestellungen.Single(b => b.Id == zeile.Id);
        (zeile.OffenCent, zeile.ZuErstattenCent, zeile.Posten.Count(p => !p.Ungueltig)).ShouldBe((0, 0, 2));
        (await GrundcodeAsync(() => bernd.A.ZuruecknehmenAsync(zeile.Id, [zeile.Posten.Single(p => !p.Ungueltig && p.Menge == 1).Id], "passt nicht", true, A))).ShouldBe("KASSE_LEER");
        await bernd.A.VerkaufenAsync(new([new(v["L"], 2)], Zahlungsart.Bar, GegebenCent: 5000), A);
        (await bernd.A.ZuruecknehmenAsync(zeile.Id, [zeile.Posten.Single(p => !p.Ungueltig && p.Menge == 1).Id], "passt nicht", true, A)).Meldung.ShouldContain("20,00");
        (await BestandAsync(db, id, "M"), await BestandAsync(db, id, "L")).ShouldBe((1, 1));
        zeile = (await bernd.A.AnsichtAsync(true, A)).Bestellungen.Single(b => b.Id == zeile.Id);
        (zeile.OffenCent, zeile.ZuErstattenCent).ShouldBe((0, 0));
    }

    [Fact]
    public async Task Unbezahlte_Ware_wird_frei_und_lebt_mit_spaeter_Zahlung_wieder_auf()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await EinrichtenAsync(db);
        var (id, v) = await ArtikelAsync(db, "Schal Frist", 2);
        var gast = await AlsAsync(db, null);
        var a = Code((await gast.K.BestellenAsync(Kauf("frist1", Zahlweg.Ueberweisung, new Warenwunsch(v["M"], 2)), A)).Wert);
        (await MailsAsync(db, "frist1")).ShouldHaveSingleItem().Text.ShouldContain("dienstags 18 Uhr");
        await (await AlsAsync(db, null, Jetzt.AddDays(7))).K.AbgleichenAsync(A);
        (await BestandAsync(db, id, "M")).ShouldBe(0);
        await (await AlsAsync(db, null, Jetzt.AddDays(9))).K.AbgleichenAsync(A);
        (await BestandAsync(db, id, "M")).ShouldBe(2);
        (await gast.K.MeineAsync(a, A))!.Posten.ShouldAllBe(p => p.Ungueltig);
        (await MailsAsync(db, "frist1")).Count.ShouldBe(2);

        // Vor Ort: erst bei der Abholung bezahlt
        var b = Code((await gast.K.BestellenAsync(Kauf("frist2", Zahlweg.VorOrt, new Warenwunsch(v["M"], 1)), A)).Wert);
        var bernd = await AlsAsync(db, "bernd.albers");
        var zeile = (await bernd.A.AnsichtAsync(abbruch: A)).Bestellungen.Single(x => x.Mail == "frist2@verein.example.org");
        (await GrundcodeAsync(() => bernd.A.AusgebenAsync(zeile.Id, null, abbruch: A))).ShouldBe("NICHT_BEZAHLT");
        (await GrundcodeAsync(() => bernd.S.StreichenAsync(id, A))).ShouldBe("NOCH_OFFEN");
        await bernd.A.AusgebenAsync(zeile.Id, Zahlungsart.Karte, abbruch: A);
        (await gast.K.MeineAsync(b, A))!.Posten.Single().Ausgegeben.ShouldBeTrue();
        await (await AlsAsync(db, null, Jetzt.AddDays(40))).K.AbgleichenAsync(A);
        (await BestandAsync(db, id, "M")).ShouldBe(1);

        // Selbst abbestellt
        var c = Code((await gast.K.BestellenAsync(Kauf("frist3", Zahlweg.VorOrt, new Warenwunsch(v["M"], 1)), A)).Wert);
        await gast.K.AbbestellenAsync(c, A);
        (await BestandAsync(db, id, "M")).ShouldBe(1);

        // Nach der Löschfrist sind Name und Adresse weg, Umsatz und Forderung bleiben.
        await (await AlsAsync(db, null, Jetzt.AddYears(3))).D.AlteLoeschenAsync(A);
        (await db.Q<Bestellung>().CountAsync(x => x.Mail != null && x.Mail.StartsWith("frist"), A)).ShouldBe(0);
        (await bernd.S.AbsatzAsync(Heute.Year, A)).Single(z => z.Artikel == "Schal Frist").ShouldBe(new("Schal Frist", "M", 1, 2000));
    }

    [Fact]
    public async Task Mitglied_bestellt_fuer_sich_und_Kind_zum_Mitgliederpreis_und_zahlt_wie_den_Beitrag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await EinrichtenAsync(db);
        var (id, v) = await ArtikelAsync(db, "Schal Mitglied", 5);
        var anna = await AlsAsync(db, "anna.brinkmann");
        var fuer = (await anna.K.AngebotAsync(A))!.Fuer;
        fuer.Count.ShouldBeGreaterThan(0);
        var fremd = await db.Q<Zugang>().Where(z => z.Kennung == "lena.kemper").Select(z => z.PersonId).SingleAsync(A);
        (await GrundcodeAsync(() => anna.K.BestellenAsync(new(null, null, Zahlweg.Beitragskonto, [new(v["M"], 1, FuerPersonId: fremd)]), A))).ShouldBe("NICHT_MITGLIED");
        await anna.K.BestellenAsync(new(null, null, Zahlweg.Beitragskonto, [new(v["M"], 2, FuerPersonId: fuer[^1].Id)]), A);
        var meine = (await anna.K.MeineAsync(A)).First();
        (meine.Posten.Single().SummeCent, meine.Posten.Single().Fuer, meine.Abbestellen.Erlaubt).ShouldBe((3000, fuer[^1].Name, true));
        var beitrag = (await anna.Z.MeineAsync(A)).First(b => b.Positionen.Any(p => p.Text.Contains("Schal Mitglied", StringComparison.Ordinal)));
        beitrag.Forderung.OffenCent.ShouldBe(3000);

        // Eine fremde Bestellung ist für andere unsichtbar, und nur der Shop gibt aus.
        var lena = await AlsAsync(db, "lena.kemper");
        (await GrundcodeAsync(() => lena.K.AbbestellenAsync(meine.Id, A))).ShouldBe("BESTELLUNG_UNBEKANNT");
        (await GrundcodeAsync(() => lena.A.AnsichtAsync(abbruch: A))).ShouldBe("NICHT_SHOP");

        // Ein Posten zurück, bevor Geld floss: Die Forderung passt sich an.
        var bernd = await AlsAsync(db, "bernd.albers");
        await bernd.A.AusgebenAsync(meine.Id, null, abbruch: A);   // Mitglieder auch unbezahlt
        await bernd.A.ZuruecknehmenAsync(meine.Id, [meine.Posten.Single().Id], "doch nicht", false, A);
        (await anna.Z.MeineAsync(A)).ShouldNotContain(b => b.Positionen.Any(p => p.Text.Contains("Schal Mitglied", StringComparison.Ordinal)) && b.Forderung.OffenCent > 0);
        (await BestandAsync(db, id, "M")).ShouldBe(5);
    }

    [Fact]
    public async Task Sammelbestellung_mit_Aufdruck_Liste_und_Lieferung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await EinrichtenAsync(db);
        var (id, v) = await ArtikelAsync(db, "Trikot Sammel", 0, Heute.AddDays(5), aufdruck: true);
        var gast = await AlsAsync(db, null);
        (await GrundcodeAsync(() => gast.K.BestellenAsync(Kauf("sammel1", Zahlweg.VorOrt, new Warenwunsch(v["M"], 1)), A))).ShouldBe("ZAHLWEG");
        var code = Code((await gast.K.BestellenAsync(Kauf("sammel1", Zahlweg.Ueberweisung, new Warenwunsch(v["M"], 1, "=MARA", 7), new Warenwunsch(v["M"], 1, "BEN", 7), new Warenwunsch(v["L"], 3)), A)).Wert);
        var bernd = await AlsAsync(db, "bernd.albers");
        (await bernd.S.DoppelteNummernAsync(id, A)).ShouldBe([7]);
        var liste = Encoding.UTF8.GetString(await bernd.S.LieferantenlisteAsync(id, A));
        liste.ShouldContain("Trikot Sammel;M;1;'=MARA;7");
        liste.ShouldContain("Trikot Sammel;L;3;;");
        (await GrundcodeAsync(() => bernd.S.EingetroffenAsync(id, abbruch: A))).ShouldBe("NICHT_OFFEN");
        (await GrundcodeAsync(() => bernd.S.BuchenAsync(v["M"], Bewegungsart.Eingang, 1, null, abbruch: A))).ShouldBe("SAMMELBESTELLUNG");

        // Die Überweisung kommt, dann die Lieferung
        var bestellung = await db.Q<Bestellung>().Where(b => b.Mail == "sammel1@verein.example.org").Select(b => b.Id).SingleAsync(A);
        await bernd.Z.ZahlungEintragenAsync((await gast.K.MeineAsync(code, A))!.Offen.Single().Forderung.Id, Zahlungsart.Ueberweisung, 10_000, Heute, null, A);
        (await GrundcodeAsync(() => bernd.A.AusgebenAsync(bestellung, null, abbruch: A))).ShouldBe("NICHTS_DA");
        var spaeter = await AlsAsync(db, "bernd.albers", Jetzt.AddDays(7));
        await spaeter.K.AbgleichenAsync(A);
        (await GrundcodeAsync(() => spaeter.K.BestellenAsync(Kauf("sammel2", Zahlweg.Ueberweisung, new Warenwunsch(v["L"], 1)), A))).ShouldBe("BESTELLUNG_VORBEI");
        await spaeter.S.EingetroffenAsync(id, abbruch: A);
        (await BestandAsync(db, id, "M"), await BestandAsync(db, id, "L")).ShouldBe((0, 0));
        (await spaeter.A.BenachrichtigenAsync(A)).Meldung.ShouldContain("unterwegs");
        (await MailsAsync(db, "sammel1"))[^1].Betreff.ShouldContain("zum Abholen bereit");
        await spaeter.A.BenachrichtigenAsync(A);
        (await MailsAsync(db, "sammel1")).Count.ShouldBe(3);   // bestellt, bezahlt, bereit
        await spaeter.A.AusgebenAsync(bestellung, null, abbruch: A);
    }

    [Fact]
    public async Task Inventur_Abgabe_und_neuer_Preis()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await EinrichtenAsync(db);
        var (id, v) = await ArtikelAsync(db, "Schal Inventur", 10);
        var gast = await AlsAsync(db, null);
        var code = Code((await gast.K.BestellenAsync(Kauf("inventur", Zahlweg.VorOrt, new Warenwunsch(v["M"], 2)), A)).Wert);
        var bernd = await AlsAsync(db, "bernd.albers");
        (await GrundcodeAsync(() => bernd.S.BuchenAsync(v["M"], Bewegungsart.Schwund, 1, null, abbruch: A))).ShouldBe("GRUND_FEHLT");
        (await GrundcodeAsync(() => bernd.S.BuchenAsync(v["M"], Bewegungsart.Abgabe, 9, "Helfende", abbruch: A))).ShouldBe("ZU_WENIG");
        await bernd.S.BuchenAsync(v["M"], Bewegungsart.Abgabe, 1, "Helfende", abbruch: A);
        await bernd.S.BuchenAsync(v["M"], Bewegungsart.Inventur, 8, null, abbruch: A);   // im Regal 8, davon 2 zurückgelegt; erwartet waren 9
        (await BestandAsync(db, id, "M")).ShouldBe(6);
        (await bernd.S.BewegungenAsync(id, A)).First().Menge.ShouldBe(-1);

        var zeile = (await bernd.S.AnsichtAsync(A)).Artikel.Single(a => a.Id == id);
        await bernd.S.SpeichernAsync(id, new(zeile.Name, zeile.Text, false, null, null, [.. zeile.Varianten.Select(x => new Variantenangabe(x.Id, x.Name, 2500, null, 6))]), A);
        (await gast.K.MeineAsync(code, A))!.Posten.Single().EinzelCent.ShouldBe(2000);   // bestellt bleibt zum alten Preis
        zeile = (await bernd.S.AnsichtAsync(A)).Artikel.Single(a => a.Id == id);
        (zeile.Varianten[0].PreisCent, zeile.Varianten[0].MitgliedCent, zeile.Varianten[0].Knapp).ShouldBe((2500, null, true));
        (await GrundcodeAsync(() => bernd.S.BildSetzenAsync(id, Encoding.UTF8.GetBytes("<svg onload=x>"), "Schal", A))).ShouldBe("BILD");
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper")).S.AnsichtAsync(A))).ShouldBe("NICHT_SHOP");
    }
}
