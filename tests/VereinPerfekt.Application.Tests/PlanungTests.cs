using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Persistenz;
using CorePerfect.Planung;

namespace VereinPerfekt.Application.Tests;

/// <summary>Jahresplan, Vormerkungen und Finanzcockpit (FA-305, FA-319, FA-320) im sonst leeren Jahr 2035. Petra leitet die Abteilung Inklusionssport.</summary>
public class PlanungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly FesteZeit Zeit = new(new DateTimeOffset(2035, 6, 30, 10, 0, 0, TimeSpan.Zero));

    private static readonly Dictionary<string, string> Ohne = [];

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private sealed class Quelle(Guid? kategorie, Guid gruppe) : IVormerkungsquelle
    {
        public Task<IReadOnlyList<OffenerBetrag>> OffeneBetraegeAsync(DateOnly von, DateOnly bis, CancellationToken abbruch = default) => Task.FromResult<IReadOnlyList<OffenerBetrag>>(
            [new(Geldseite.Ausgabe, 12_00, von.AddDays(40), "Leibchen", "Auslage", null, new Dictionary<string, string> { [PlanungsDienst.Abteilung] = gruppe.ToString(), [PlanungsDienst.Kategorie] = kategorie?.ToString() ?? "" })]);
    }

    private static async Task<(PlanungsDienst Planung, BuchhaltungsDienst Buch, BeschlussDienst Beschluesse)> AlsAsync(PostgresDatenbank db, string kennung, params IVormerkungsquelle[] quellen)
    {
        var wer = new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A));
        var beschluesse = new BeschlussDienst(db, wer, Zeit, new Postausgang(db, wer, Zeit));
        return (new(db, wer, Zeit, beschluesse, quellen), new(db, wer, Zeit), beschluesse);
    }

    private static async Task<(Guid Abteilung, Guid Gruppe, Guid Andere, Guid Vorstand)> EinheitenAsync(PostgresDatenbank db)
    {
        var heute = Vereinszeit.Heute(Zeit);
        var petra = await db.Q<Zugang>().Where(z => z.Kennung == "petra.lohmann").Select(z => z.PersonId).SingleAsync(A);
        var abteilung = await db.Gueltig<Funktion>(heute).Where(f => f.PersonId == petra && f.Rolle == Rolle.Abteilungsleitung).Select(f => f.EinheitId).SingleAsync(A);
        var angaben = await db.Gueltig<Einheitsangaben>(heute).ToListAsync(A);
        return (abteilung, angaben.First(e => e.UebergeordneteEinheitId == abteilung).EinheitId, angaben.Single(e => e.Name == "Tischtennis").EinheitId, angaben.First(e => e.Art == Einheitsart.Gremium).EinheitId);
    }

    private static async Task<Guid> BuchenAsync(BuchhaltungsDienst buch, Guid kasse, DateOnly tag, long cent, Guid kategorie, Guid? einheit) => (await buch.BarBuchenAsync(kasse, tag, cent, new(kategorie, einheit), "Test", A)).BuchungId;

    private static async Task<Guid> KasseAsync(BuchhaltungsDienst buch)
    {
        await buch.KasseAnlegenAsync("Plankasse", A);
        return (await buch.KassenAsync(A)).Single(k => k.Name == "Plankasse").Id;
    }

    private static Jahresposten Zeile(Planansicht a, Postenschluessel s) => a.Zeilen.Single(z => z.Posten == s);

    [Fact]
    public async Task Plan_entsteht_aus_dem_Vorjahr_wird_beschlossen_und_aendert_sich_nur_im_Nachtrag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (abteilung, gruppe, _, vorstand) = await EinheitenAsync(db);
        var (kasse, buch, _) = await AlsAsync(db, "bernd.albers");
        var (petra, _, _) = await AlsAsync(db, "petra.lohmann");
        var (_, _, ute) = await AlsAsync(db, "ute.hoffmann");
        var kategorien = await buch.KategorienAsync(false, A);
        Guid K(string name) => kategorien.Single(k => k.Name == name).Id;
        var bar = await KasseAsync(buch);
        await BuchenAsync(buch, bar, new(2034, 2, 1), 500_40, K("Eintritte"), null);
        await BuchenAsync(buch, bar, new(2034, 3, 1), -120_60, K("Geräte, Instrumente und Material"), gruppe);   // zählt zur Abteilung

        (await kasse.PlanAsync(2035, null, A)).ShouldSatisfyAllConditions(p => p.Gezeigt.ShouldBeNull(), p => p.Anlegen.Erlaubt.ShouldBeTrue());
        (await GrundcodeAsync(() => petra.EntwurfAnlegenAsync(2035, Planvorlage.Leer, A))).ShouldBe("NICHT_FUER_VEREIN");
        (await GrundcodeAsync(() => kasse.EntwurfAnlegenAsync(2034, Planvorlage.Leer, A))).ShouldBe("JAHR_VORBEI");
        (await GrundcodeAsync(() => kasse.EntwurfAnlegenAsync(2035, Planvorlage.PlanDesVorjahres, A))).ShouldBe("KEIN_VORJAHRESPLAN");
        await kasse.EntwurfAnlegenAsync(2035, Planvorlage.ZahlenDesVorjahres, A);
        (await GrundcodeAsync(() => kasse.EntwurfAnlegenAsync(2035, Planvorlage.Leer, A))).ShouldBe("ENTWURF_VORHANDEN");

        var eintritte = new Postenschluessel(Geldseite.Einnahme, K("Eintritte"), null, null);
        var material = new Postenschluessel(Geldseite.Ausgabe, K("Geräte, Instrumente und Material"), null, abteilung);
        var plan = await kasse.PlanAsync(2035, null, A);
        plan.Gezeigt!.Entwurf.ShouldBeTrue();
        Zeile(plan, eintritte).ShouldSatisfyAllConditions(z => z.BetragCent.ShouldBe(500_00), z => z.VorjahrCent.ShouldBe(500_40));
        Zeile(plan, material).BetragCent.ShouldBe(121_00);

        // Die Abteilungsleitung sieht und ändert nur ihre Posten
        var entwurf = plan.Gezeigt.Id;
        var ihre = await petra.PlanAsync(2035, null, A);
        ihre.Zeilen.ShouldHaveSingleItem().Posten.ShouldBe(material);
        ihre.Festlegen.Erlaubt.ShouldBeFalse();
        await petra.PostenSetzenAsync(entwurf, material, 200_00, "Zwei Bälle mit Klingel", A);
        (await GrundcodeAsync(() => petra.PostenSetzenAsync(entwurf, eintritte, 1_00, null, A))).ShouldBe("NICHT_ZUSTAENDIG");
        (await GrundcodeAsync(() => petra.PostenSetzenAsync(entwurf, material with { EinheitId = gruppe }, 1_00, null, A))).ShouldBe("NICHT_ZUSTAENDIG");
        (await GrundcodeAsync(() => kasse.PostenSetzenAsync(entwurf, material with { EinheitId = gruppe }, 1_00, null, A))).ShouldBe("KOSTENSTELLE_UNBEKANNT");
        (await GrundcodeAsync(() => kasse.PostenSetzenAsync(entwurf, eintritte, 0, null, A))).ShouldBe("BETRAG_UNGUELTIG");
        (await GrundcodeAsync(() => kasse.PostenSetzenAsync(entwurf, new(Geldseite.Ausgabe, null, Zahlungsquelle.Mitgliedsbeitraege, null), 1_00, null, A))).ShouldBe("KATEGORIE_FEHLT");
        var beitraege = new Postenschluessel(Geldseite.Einnahme, null, Zahlungsquelle.Mitgliedsbeitraege, null);
        await kasse.PostenSetzenAsync(entwurf, beitraege, 9000_00, null, A);
        (await GrundcodeAsync(async () => await petra.PostenStreichenAsync(Zeile(await kasse.PlanAsync(2035, null, A), beitraege).Id, A))).ShouldBe("NICHT_ZUSTAENDIG");

        // Festlegen nur mit Beschluss
        (await GrundcodeAsync(() => kasse.FestlegenAsync(entwurf, Guid.NewGuid(), A))).ShouldBe("BESCHLUSS_FEHLT");
        await ute.NachtragenAsync(vorstand, new(2035, 6, 1), "Der Haushaltsplan 2035 gilt.", null, A);
        var beschluss = (await kasse.BeschluesseAsync(A)).Single(b => b.Text.StartsWith("Der Haushaltsplan", StringComparison.Ordinal)).Id;
        (await GrundcodeAsync(() => petra.FestlegenAsync(entwurf, beschluss, A))).ShouldBe("NICHT_FUER_VEREIN");
        await kasse.FestlegenAsync(entwurf, beschluss, A);
        (await GrundcodeAsync(() => petra.PostenSetzenAsync(entwurf, material, 300_00, null, A))).ShouldBe("KEIN_ENTWURF");
        (await GrundcodeAsync(() => kasse.VerwerfenAsync(entwurf, A))).ShouldBe("KEIN_ENTWURF");

        // Verworfener Nachtrag zählt nicht, der nächste vergleicht mit dem Plan
        await kasse.EntwurfAnlegenAsync(2035, Planvorlage.Leer, A);
        await kasse.VerwerfenAsync((await kasse.PlanAsync(2035, null, A)).Gezeigt!.Id, A);
        await kasse.EntwurfAnlegenAsync(2035, Planvorlage.Leer, A);
        plan = await kasse.PlanAsync(2035, null, A);
        plan.Gezeigt!.Name.ShouldBe("1. Nachtrag");
        plan.Davor.ShouldBe("Jahresplan");
        Zeile(plan, material).Text.ShouldBe("Zwei Bälle mit Klingel");
        await kasse.PostenSetzenAsync(plan.Gezeigt.Id, material, 250_00, null, A);
        await kasse.PostenStreichenAsync(Zeile(plan, eintritte).Id, A);
        plan = await kasse.PlanAsync(2035, null, A);
        Zeile(plan, material).ShouldSatisfyAllConditions(z => z.BetragCent.ShouldBe(250_00), z => z.BisherCent.ShouldBe(200_00));
        plan.Weggefallen.ShouldHaveSingleItem().Posten.ShouldBe(eintritte);
        plan.Fassungen.Select(f => (f.Name, f.Gilt, f.Entwurf)).ShouldBe([("1. Nachtrag", false, true), ("Jahresplan", true, false)]);
        plan.Fassungen[1].Beschluss!.ShouldContain("Der Haushaltsplan 2035 gilt.");

        // Bis dahin rechnet das Cockpit mit dem festgelegten Plan
        var cockpit = await kasse.CockpitAsync(2035, A);
        cockpit.Plan!.Name.ShouldBe("Jahresplan");
        cockpit.Fakten.Where(f => f.Art == Geldart.Plan && f.Seite == Geldseite.Ausgabe).Sum(f => f.BetragCent).ShouldBe(200_00);
    }

    [Fact]
    public async Task Cockpit_und_Jahresuebersicht_rechnen_mit_denselben_Zahlen_und_die_Abteilung_sieht_nur_ihre()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (abteilung, gruppe, andere, _) = await EinheitenAsync(db);
        var (_, buch, _) = await AlsAsync(db, "bernd.albers");
        var kategorien = await buch.KategorienAsync(false, A);
        Guid K(string name) => kategorien.Single(k => k.Name == name).Id;
        var quelle = new Quelle(null, gruppe);
        var (kasse, _, _) = await AlsAsync(db, "bernd.albers", quelle);
        var (petra, _, _) = await AlsAsync(db, "petra.lohmann", quelle);
        var (lena, _, _) = await AlsAsync(db, "lena.kemper", quelle);
        var bar = await KasseAsync(buch);
        await BuchenAsync(buch, bar, new(2035, 1, 5), 1000_00, K("Eintritte"), null);
        await BuchenAsync(buch, bar, new(2035, 1, 6), -30_00, K("Geräte, Instrumente und Material"), gruppe);
        await BuchenAsync(buch, bar, new(2035, 1, 7), -50_00, K("Geräte, Instrumente und Material"), andere);
        var falsch = await BuchenAsync(buch, bar, new(2035, 1, 8), -7_00, K("Geräte, Instrumente und Material"), abteilung);
        await buch.StornierenAsync(falsch, "Doppelt", A);

        (await GrundcodeAsync(() => lena.CockpitAsync(2035, A))).ShouldBe("KEINE_PLANUNG");
        var alles = await kasse.CockpitAsync(2035, A);
        alles.Fakten.Where(f => f.Art == Geldart.Ist).Sum(f => f.Seite == Geldseite.Einnahme ? f.BetragCent : -f.BetragCent).ShouldBe((await buch.JahrAsync(2035, A)).Ergebnis());
        alles.Merkmale[0].Id.ShouldBe(PlanungsDienst.Abteilung);

        var ihre = await petra.CockpitAsync(2035, A);
        ihre.NurAbteilungen.ShouldNotBeNullOrEmpty();
        ihre.Fakten.ShouldAllBe(f => f.Merkmale[PlanungsDienst.Abteilung] == abteilung.ToString());
        ihre.Fakten.Where(f => f.Art == Geldart.Ist).Sum(f => f.BetragCent).ShouldBe(30_00);          // das Storno hebt sich auf derselben Seite auf
        ihre.Fakten.Where(f => f.Art == Geldart.Vorgemerkt && f.Seite == Geldseite.Ausgabe).Sum(f => f.BetragCent).ShouldBe(12_00);     // aus dem Anschluss, von der Gruppe zur Abteilung
        (await petra.BewegungenAsync(2035, Geldart.Ist, null, Ohne, A)).Count.ShouldBe(3);
        (await petra.BewegungenAsync(2035, Geldart.Ist, null, Ohne, A)).ShouldAllBe(z => z.Adresse == null);
        (await kasse.BewegungenAsync(2035, Geldart.Ist, Geldseite.Ausgabe, new Dictionary<string, string> { [PlanungsDienst.Abteilung] = andere.ToString() }, A)).ShouldHaveSingleItem().BetragCent.ShouldBe(-50_00);
        (await kasse.BewegungenAsync(2035, Geldart.Vorgemerkt, null, new Dictionary<string, string> { [PlanungsDienst.Kategorie] = "" }, A)).ShouldHaveSingleItem().Herkunft.ShouldBe("Auslage");
    }

    [Fact]
    public async Task Jedes_Jahr_der_Demodaten_ergibt_hinter_jeder_Zahl_dieselbe_Summe()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (kasse, buch, _) = await AlsAsync(db, "bernd.albers");
        var jahre = await db.Q<Zahlung>().Select(z => z.Buchungstag.Year).Union(db.Q<Buchung>().Select(b => b.Tag.Year)).ToListAsync(A);
        jahre.ShouldNotBeEmpty();
        foreach (var jahr in jahre)
        {
            var c = await kasse.CockpitAsync(jahr, A);
            var ergebnis = (await buch.JahrAsync(jahr, A)).Ergebnis();
            c.Fakten.Where(f => f.Art == Geldart.Ist).Sum(f => f.Seite == Geldseite.Einnahme ? f.BetragCent : -f.BetragCent).ShouldBe(ergebnis);
            (await kasse.BewegungenAsync(jahr, Geldart.Ist, null, Ohne, A)).Sum(z => z.BetragCent).ShouldBe(ergebnis);
        }
    }

    [Fact]
    public async Task Vormerkung_bis_zur_Buchung_und_nach_deren_Storno_wieder_offen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (abteilung, _, andere, _) = await EinheitenAsync(db);
        var (kasse, buch, _) = await AlsAsync(db, "bernd.albers");
        var (petra, _, _) = await AlsAsync(db, "petra.lohmann");
        var kategorien = await buch.KategorienAsync(false, A);
        var material = kategorien.Single(k => k.Name == "Geräte, Instrumente und Material").Id;
        var angabe = new Vormerkungsangabe("Sportrollstuhl", Geldseite.Ausgabe, 900_00, new(2035, 9, 1), material, abteilung);
        async Task<IReadOnlyList<Bewegungszeile>> Offen() => await petra.BewegungenAsync(2035, Geldart.Vorgemerkt, Geldseite.Ausgabe, Ohne, A);   // der überfällige Zuschuss der Demodaten ist eine Einnahme

        (await GrundcodeAsync(() => petra.VormerkenAsync(null, angabe with { EinheitId = andere }, A))).ShouldBe("NICHT_ZUSTAENDIG");
        (await GrundcodeAsync(() => petra.VormerkenAsync(null, angabe with { Bezeichnung = " " }, A))).ShouldBe("ANGABE_FEHLT");
        await petra.VormerkenAsync(null, angabe, A);
        var id = (await Offen()).ShouldHaveSingleItem().Id!.Value;
        await petra.VormerkenAsync(id, angabe with { BetragCent = 850_00 }, A);
        (await Offen()).ShouldHaveSingleItem().BetragCent.ShouldBe(-850_00);

        var bar = await KasseAsync(buch);
        await BuchenAsync(buch, bar, new(2035, 1, 5), 1000_00, kategorien.Single(k => k.Name == "Eintritte").Id, null);
        var fremd = await BuchenAsync(buch, bar, new(2035, 2, 1), -10_00, material, andere);
        var bezahlt = await BuchenAsync(buch, bar, new(2035, 6, 1), -845_00, material, abteilung);
        (await petra.PassendeBuchungenAsync(id, A)).ShouldHaveSingleItem().Id.ShouldBe(bezahlt);
        (await GrundcodeAsync(() => petra.VormerkungGebuchtAsync(id, fremd, A))).ShouldBe("BUCHUNG_PASST_NICHT");
        await petra.VormerkungGebuchtAsync(id, bezahlt, A);
        (await Offen()).ShouldBeEmpty();
        (await GrundcodeAsync(() => petra.VormerkungEntfaelltAsync(id, A))).ShouldBe("VORMERKUNG_UNBEKANNT");

        await buch.StornierenAsync(bezahlt, "Falscher Betrag", A);
        (await Offen()).ShouldHaveSingleItem();
        // Überfällig aus dem Vorjahr: zählt im laufenden Jahr weiter, nicht im vergangenen
        var v = await db.Q<Vormerkung>().SingleAsync(x => x.Id == id, A);
        v.Faellig = new(2034, 12, 1);
        db.Update(v);
        await db.SaveChangesAsync(A);
        (await Offen()).ShouldHaveSingleItem();
        (await petra.BewegungenAsync(2034, Geldart.Vorgemerkt, null, Ohne, A)).ShouldBeEmpty();
        await kasse.VormerkungEntfaelltAsync(id, A);
        (await Offen()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Freigegebene_Auslage_ist_vorgemerkt_bis_sie_gebucht_ist()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var heute = Testdatenbank.Turniertag;
        var zeit = new FesteZeit(new DateTimeOffset(heute.ToDateTime(new(9, 0)), TimeSpan.Zero));
        var quelle = new Auslagenvormerkung(db, zeit);
        var (von, bis) = (new DateOnly(heute.Year, 1, 1), new DateOnly(heute.Year + 1, 1, 1));
        var offen = (await quelle.OffeneBetraegeAsync(von, bis, A)).ShouldHaveSingleItem();   // die beiden nicht freigegebenen fehlen
        (offen.BetragCent, offen.Text).ShouldBe((34_80, "Weiche Bälle für die Halle"));
        (await quelle.OffeneBetraegeAsync(von.AddYears(1), bis.AddYears(1), A)).ShouldBeEmpty();

        var petra = await db.Q<Zugang>().Where(z => z.Kennung == "petra.lohmann").Select(z => z.PersonId).SingleAsync(A);
        var (inklusion, _, _, _) = await EinheitenAsync(db);
        var wer = new FesteAusfuehrung(petra);
        var dienst = new PlanungsDienst(db, wer, zeit, new BeschlussDienst(db, wer, zeit, new Postausgang(db, wer, zeit)), [quelle]);
        (await dienst.CockpitAsync(heute.Year, A)).Fakten.Where(f => f.Art == Geldart.Vorgemerkt && f.Seite == Geldseite.Ausgabe).ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(f => f.BetragCent.ShouldBe(34_80), f => f.Merkmale[PlanungsDienst.Abteilung].ShouldBe(inklusion.ToString()));

        var bernd = new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == "bernd.albers").Select(z => z.PersonId).SingleAsync(A));
        var buch = new BuchhaltungsDienst(db, bernd, zeit);
        var auslage = await db.Q<Auslage>().SingleAsync(a => a.FreigegebenDurchId != null && a.VerzichtDurchId == null, A);
        auslage.BuchungId = await BuchenAsync(buch, (await buch.KassenAsync(A))[0].Id, heute, -34_80, (await buch.KategorienAsync(false, A)).First(k => k.Name.StartsWith("Geräte", StringComparison.Ordinal)).Id, inklusion);
        db.Update(auslage);
        await db.SaveChangesAsync(A);
        (await quelle.OffeneBetraegeAsync(von, bis, A)).ShouldBeEmpty();
        await buch.StornierenAsync(auslage.BuchungId.Value, "Falsche Kasse", A);
        (await quelle.OffeneBetraegeAsync(von, bis, A)).ShouldHaveSingleItem();
    }

    /// <summary>Budget je Veranstaltung (FA-321): eigener Posten, Geld ohne eigenen Posten, Vorjahr über das Vorbild, Rechte.</summary>
    [Fact]
    public async Task Veranstaltung_hat_eigene_Posten_und_uebernimmt_sie_von_ihrem_Vorbild()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (abteilung, gruppe, andere, _) = await EinheitenAsync(db);
        var (kasse, buch, _) = await AlsAsync(db, "bernd.albers");
        var (petra, _, _) = await AlsAsync(db, "petra.lohmann");
        var (lena, _, _) = await AlsAsync(db, "lena.kemper");
        var kategorien = await buch.KategorienAsync(false, A);
        Guid K(string name) => kategorien.Single(k => k.Name == name).Id;
        var verein = await db.Gueltig<Einheitsangaben>(Vereinszeit.Heute(Zeit)).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), Zeit);
        Guid Fest(string name, DateOnly tag, Guid einheit, Guid? vorbild = null)
        {
            var v = new Veranstaltung { Name = name, Ort = "Platz", ErsterTag = tag, EinheitId = einheit, VorbildveranstaltungId = vorbild };
            v.AngelegtVon(vorgang);
            db.Add(v);
            return v.Id;
        }

        var alt = Fest("Hoffest", new(2034, 8, 1), verein);
        var ohneFolge = Fest("Jubiläum", new(2034, 9, 1), verein);
        var neu = Fest("Hoffest", new(2035, 8, 1), verein, alt);
        var fremd = Fest("Tischtennis-Turnier", new(2035, 9, 1), andere);
        var eigen = Fest("Miniturnier", new(2035, 10, 1), gruppe);
        await db.SaveChangesAsync(A);
        var bar = await KasseAsync(buch);
        async Task<Guid> Bar(DateOnly tag, long cent, string kategorie, Guid? fest) => (await buch.BarBuchenAsync(bar, tag, cent, new(K(kategorie), null, fest), "Test", A)).BuchungId;
        await Bar(new(2034, 8, 1), 800_00, "Speisen und Getränke", alt);
        await Bar(new(2034, 9, 1), 200_00, "Speisen und Getränke", ohneFolge);
        (await GrundcodeAsync(() => Bar(new(2034, 9, 2), 1_00, "Spenden", Guid.NewGuid()))).ShouldBe("VERANSTALTUNG_UNBEKANNT");

        await kasse.EntwurfAnlegenAsync(2035, Planvorlage.ZahlenDesVorjahres, A);
        var plan = await kasse.PlanAsync(2035, null, A);
        var allgemein = new Postenschluessel(Geldseite.Einnahme, K("Speisen und Getränke"), null, null);
        Zeile(plan, allgemein with { VeranstaltungId = neu }).ShouldSatisfyAllConditions(z => (z.BetragCent, z.VorjahrCent).ShouldBe((800_00, 800_00)), z => z.Veranstaltung.ShouldBe("Hoffest (01.08.2035)"));
        Zeile(plan, allgemein).ShouldSatisfyAllConditions(z => (z.BetragCent, z.VorjahrCent).ShouldBe((200_00, 200_00)));

        // Die Abteilungsleitung plant für Feste des Vereins und der eigenen Gruppen, nicht für die anderer Abteilungen
        var wahl = (await petra.AuswahlAsync(2035, A)).Veranstaltungen.Select(v => v.Id).ToList();
        (wahl.Contains(neu), wahl.Contains(eigen), wahl.Contains(fremd)).ShouldBe((true, true, false));
        var material = new Postenschluessel(Geldseite.Ausgabe, K("Geräte, Instrumente und Material"), null, abteilung, eigen);
        await petra.PostenSetzenAsync(plan.Gezeigt!.Id, material, 50_00, null, A);
        await petra.PostenSetzenAsync(plan.Gezeigt.Id, material with { VeranstaltungId = null }, 70_00, null, A);
        (await GrundcodeAsync(() => petra.PostenSetzenAsync(plan.Gezeigt.Id, material with { VeranstaltungId = fremd }, 1_00, null, A))).ShouldBe("VERANSTALTUNG_UNBEKANNT");

        await Bar(new(2035, 1, 5), 300_00, "Speisen und Getränke", neu);       // gegen den eigenen Posten
        await Bar(new(2035, 1, 6), 60_00, "Speisen und Getränke", eigen);      // ohne eigenen Posten: gegen den allgemeinen
        var falsch = await Bar(new(2035, 1, 7), -20_00, "Veranstaltungskosten", neu);
        await buch.StornierenAsync(falsch, "Falsches Fest", A);
        await kasse.VormerkenAsync(null, new("Zelt", Geldseite.Ausgabe, 90_00, new(2035, 7, 1), K("Veranstaltungskosten"), null, neu), A);
        var c = await kasse.CockpitAsync(2035, A);
        c.Merkmale[^1].Id.ShouldBe(PlanungsDienst.Veranstaltung);
        var fest = Planrechner.Rechnen(Planrechner.Filtern(c.Fakten, new Dictionary<string, string> { [PlanungsDienst.Veranstaltung] = neu.ToString() }), c.Merkmale[0], false);
        (fest.Einnahmen.PlanCent, fest.IstCent, fest.Ausgaben.IstCent, fest.Ausgaben.VorgemerktCent).ShouldBe((800_00, 300_00, 0, 90_00));
        Planrechner.Rechnen(Planrechner.Filtern(c.Fakten, new Dictionary<string, string> { [PlanungsDienst.Kategorie] = K("Speisen und Getränke").ToString() }), c.Merkmale[0], false).Einnahmen.VoraussichtCent.ShouldBe(1000_00);   // 800 + 200, das Miniturnier kommt nicht obendrauf
        (await kasse.BewegungenAsync(2035, Geldart.Vorgemerkt, null, new Dictionary<string, string> { [PlanungsDienst.Veranstaltung] = neu.ToString() }, A)).ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(z => z.Veranstaltung.ShouldBe("Hoffest (01.08.2035)"), z => z.Vormerkung!.VeranstaltungId.ShouldBe(neu));
        (await buch.BuchungenAsync(2035, A)).Count(b => b.Veranstaltung == "Hoffest (01.08.2035)").ShouldBe(3);   // auch das Storno

        (await kasse.VeranstaltungsgeldAsync(neu, A))!.ShouldSatisfyAllConditions(g => g.Jahre.ShouldBe([2035]), g => g.Einnahmen.IstCent.ShouldBe(300_00));
        (await petra.VeranstaltungsgeldAsync(eigen, A))!.Ausgaben.PlanCent.ShouldBe(50_00);
        (await lena.VeranstaltungsgeldAsync(neu, A)).ShouldBeNull();
        (await kasse.VeranstaltungsgeldAsync(fremd, A)).ShouldBeNull();   // nichts geplant, nichts geflossen
        await Bar(new(2035, 1, 8), 10_00, "Speisen und Getränke", ohneFolge);   // Nachzügler im Jahr danach
        (await kasse.VeranstaltungsgeldAsync(ohneFolge, A))!.ShouldSatisfyAllConditions(g => g.Jahre.ShouldBe([2034, 2035]), g => g.Einnahmen.IstCent.ShouldBe(210_00));

        // Der Plan des Vorjahres geht ohne Folgeveranstaltung im allgemeinen Posten auf
        var zahl = plan.Zeilen.Count;
        await db.Q<Planfassung>().Where(f => f.Id == plan.Gezeigt.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.FestgelegtDurchId, vorgang.Id).SetProperty(f => f.BeschlussId, db.Q<Beschluss>().Select(b => (Guid?)b.Id).First()), A);
        await kasse.EntwurfAnlegenAsync(2036, Planvorlage.PlanDesVorjahres, A);
        var folgejahr = await kasse.PlanAsync(2036, null, A);
        folgejahr.Zeilen.ShouldAllBe(z => z.Veranstaltung == null);
        Zeile(folgejahr, allgemein).BetragCent.ShouldBe(1000_00);
        Zeile(folgejahr, material with { VeranstaltungId = null }).BetragCent.ShouldBe(120_00);
        zahl.ShouldBeGreaterThan(1);
    }

    [Fact]
    public async Task Startgeld_zaehlt_zur_Veranstaltung_und_zu_der_Abteilung_die_sie_ausrichtet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var heute = Testdatenbank.Turniertag;
        var (forderung, turnier) = await (from p in db.Q<Forderungsposition>()
                                          join m in db.Q<Turniermannschaft>() on p.TurniermannschaftId equals m.Id
                                          join x in db.Q<Turnier>() on m.TurnierId equals x.Id
                                          select new ValueTuple<Forderungsposition, Turnier>(p, x)).FirstAsync(A);
        var zahlung = new Zahlung { ForderungId = forderung.ForderungId, BetragCent = forderung.BetragCent, Buchungstag = heute, Art = Zahlungsart.Ueberweisung };
        zahlung.Durch(db.NeuerVorgang("Test", new FesteAusfuehrung(null), Zeit));
        db.Add(zahlung);
        await db.SaveChangesAsync(A);

        var bewegung = (await Geldfluss.LadenAsync(db, heute, heute.AddDays(1), A)).Single(b => b.VeranstaltungId == turnier.VeranstaltungId);
        var veranstaltung = await db.Q<Veranstaltung>().SingleAsync(v => v.Id == turnier.VeranstaltungId, A);
        (bewegung.BetragCent, bewegung.Quelle, bewegung.EinheitId).ShouldBe((forderung.BetragCent, Zahlungsquelle.Startgelder, veranstaltung.EinheitId));
    }

    [Fact]
    public void Zahlung_verteilt_sich_auf_den_Cent_genau()
    {
        var (a, b) = (Guid.Parse("00000000-0000-0000-0000-000000000001"), Guid.Parse("00000000-0000-0000-0000-000000000002"));
        Geldfluss.Aufteilen<Guid?>(100, [(null, 100), (a, 100), (b, 100)], null).ShouldBe([(null, 33), (a, 34), (b, 33)]);
        Geldfluss.Aufteilen<Guid?>(-100, [(null, 100), (a, 300)], null).ShouldBe([(null, -25), (a, -75)]);
        Geldfluss.Aufteilen<Guid?>(80, [(null, 100), (a, 100), (null, -40)], null).Sum(x => x.BetragCent).ShouldBe(80);
        Geldfluss.Aufteilen<Guid?>(50, [], null).ShouldBe([(null, 50)]);
    }
}
