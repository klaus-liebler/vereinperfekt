using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Sponsoring;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Sponsoren, Spendenaktionen, Fördermittel (Modul 24). Geldflüsse im sonst leeren Jahr 2041.</summary>
public class SponsoringTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2041, 3, 10);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private sealed record Dienste(SponsorDienst Firmen, SponsoringDienst Vertraege, KampagnenDienst Aktionen, FoerderDienst Foerderung, BuchhaltungsDienst Buch, ZahlungsDienst Zahlungen, SpendenDienst Spenden,
        AufgabenDienst Aufgaben, BeitragsDienst Beitraege);

    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string kennung, DateOnly? tag = null)
    {
        var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(new DateTimeOffset((tag ?? Heute).ToDateTime(new(10, 0)), TimeSpan.Zero)));
        var (post, pdf) = (new Postausgang(db, wer, zeit), new PdfErzeuger());
        var aufgaben = new AufgabenDienst(db, wer, zeit, new VeranstaltungsDienst(db, wer, zeit, t.Turniere(db, person), post), post);
        var vertraege = new SponsoringDienst(db, wer, zeit, pdf);
        var zahlungen = new ZahlungsDienst(db, wer, zeit, post);
        return new(new(db, wer, zeit, aufgaben, vertraege), vertraege, new(db, wer, zeit), new(db, wer, zeit, aufgaben), new(db, wer, zeit), zahlungen, new(db, wer, zeit, post, pdf), aufgaben,
            new(db, wer, zeit, zahlungen));
    }

    private static async Task<Paketentwurf> PaketAsync(Dienste d, string name, int? kontingent, int steuer = 19) =>
        new(name, null, 120000, kontingent, (await d.Vertraege.KategorienAsync(A)).Single(k => k.Name == "Werbung und Sponsoring").Id, steuer, [new(Leistungsart.Bande, "Bande 3 m"), new(Leistungsart.Monitor, "Logo auf dem Monitor")]);

    [Fact]
    public async Task Firma_Kontakt_und_Wiedervorlage()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ute, anna) = (await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "anna.brinkmann"));
        (await GrundcodeAsync(() => anna.Firmen.ListeAsync(A))).ShouldBe("NICHT_SPONSORING");
        var id = (await ute.Firmen.AufnehmenAsync("Testhaus Sponsor", A)).Wert;
        (await ute.Firmen.AufnehmenAsync("testhaus sponsor", A)).Wert.ShouldBe(id);   // dieselbe Organisation
        await ute.Firmen.AnsprechpartnerAsync(id, "Tina", "Test", "Marketing", "02571 1", "tina@verein.example.org", A);
        await ute.Firmen.KontaktAsync(id, Heute, Kontaktanlass.Telefonat, "will ein Angebot", "Angebot schicken", Heute.AddDays(3), A);
        var x = await ute.Firmen.AnsichtAsync(id, A);
        (x.Ansprechpartner.Single().Name, x.Ansprechpartner[0].Mail, x.Kontakte.Single().Anlass).ShouldBe(("Tina Test", "tina@verein.example.org", Kontaktanlass.Telefonat));
        x.Aufgaben.Single().Ziel.ShouldBe(new Sprungziel("Testhaus Sponsor", $"sponsoren/{id}"));
        (await ute.Aufgaben.HeuteAsync(A)).ShouldContain(a => a.Angaben.Text == "Angebot schicken");
        (await ute.Firmen.ListeAsync(A)).Single(z => z.Id == id).LetzterKontakt.ShouldBe(Heute);
        (await GrundcodeAsync(() => ute.Firmen.AendernAsync(id, new("Bäckerei Ährengold", null, null, null, null), A))).ShouldBe("SCHON_VORHANDEN");
    }

    [Fact]
    public async Task Vertrag_Rechnung_Kontingent_und_Verlaengerung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ute, bernd) = (await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "bernd.albers"));
        var entwurf = await PaketAsync(ute, "Testpaket", 1);
        (await GrundcodeAsync(() => ute.Vertraege.PaketSpeichernAsync(null, entwurf with { Leistungen = [] }, A))).ShouldBe("LEISTUNG_FEHLT");
        var spenden = await db.Q<Buchungskategorie>().Where(k => k.FuerSpenden).Select(k => k.Id).FirstAsync(A);
        (await GrundcodeAsync(() => ute.Vertraege.PaketSpeichernAsync(null, entwurf with { BuchungskategorieId = spenden }, A))).ShouldBe("KATEGORIE_PASST_NICHT");
        var paket = (await ute.Vertraege.PaketSpeichernAsync(null, entwurf, A)).Wert;
        var (firma, zweite) = ((await ute.Firmen.AufnehmenAsync("Vertragshaus", A)).Wert, (await ute.Firmen.AufnehmenAsync("Wartehaus", A)).Wert);
        var ab = new DateOnly(2041, 3, 1);
        var id = (await ute.Vertraege.VertragAnlegenAsync(firma, paket, ab, 12, 120000, Zahlungsrhythmus.Halbjaehrlich, A)).Wert;
        (await GrundcodeAsync(() => ute.Vertraege.VertragAnlegenAsync(zweite, paket, ab.AddMonths(11), 12, 120000, Zahlungsrhythmus.Jaehrlich, A))).ShouldBe("KONTINGENT_ERREICHT");
        (await GrundcodeAsync(() => ute.Vertraege.PaketSpeichernAsync(paket, entwurf with { Kontingent = 0 }, A))).ShouldBe("PAKET_UNGUELTIG");

        // Rechnung: erst mit Anschrift, nur fällige Zeiträume, je Zeitraum eine
        (await GrundcodeAsync(() => ute.Vertraege.RechnungAsync(id, ab, A))).ShouldBe("ANSCHRIFT_FEHLT");
        await ute.Firmen.AendernAsync(firma, new("Vertragshaus", "Weg 1", "48268", "Greven", null), A);
        (await GrundcodeAsync(() => ute.Vertraege.RechnungAsync(id, ab.AddMonths(6), A))).ShouldBe("NICHT_BERECHENBAR");
        await ute.Vertraege.RechnungAsync(id, ab, A);
        (await GrundcodeAsync(() => ute.Vertraege.RechnungAsync(id, ab, A))).ShouldBe("NICHT_BERECHENBAR");
        var rate = (await ute.Vertraege.VertragAsync(id, A)).Raten[0];
        (rate.Rate.NettoCent, rate.Bezahlt).ShouldBe((60000, false));
        Encoding.ASCII.GetString((await ute.Vertraege.RechnungLadenAsync(rate.ForderungId!.Value, A)).Inhalt[..4]).ShouldBe("%PDF");
        var offen = (await bernd.Zahlungen.ForderungenAsync(false, A)).Single(f => f.Id == rate.ForderungId);
        (offen.Zahler, offen.OffenCent, offen.ZahlerPersonId).ShouldBe(("Vertragshaus", 71400, null));

        // Bezahlt zählt sie in der Kategorie des Pakets, nicht bei den Beiträgen
        await bernd.Zahlungen.ZahlungEintragenAsync(offen.Id, Zahlungsart.Ueberweisung, 71400, Heute, null, A);
        var jahr = (await bernd.Buch.JahrAsync(2041, A)).Zeilen;
        jahr.Single(z => z.Kategorie == "Werbung und Sponsoring").EinnahmenCent.ShouldBe(71400);
        jahr.ShouldNotContain(z => z.Kategorie == "Mitgliedsbeiträge");
        (await ute.Vertraege.AuswertungAsync(2041, A)).Quellen.Single(q => q.Name == "Sponsoring").Cent.ShouldBe(71400);
        (await ute.Vertraege.VertragAsync(id, A)).Raten[0].Bezahlt.ShouldBeTrue();

        // Nachweis, Verlängerung mit neuem Betrag, vorzeitiges Ende gibt das Kontingent frei
        var leistung = (await ute.Vertraege.VertragAsync(id, A)).Leistungen[0];
        await ute.Vertraege.NachweisAsync(leistung.Id, Heute, "hängt", abbruch: A);
        (await ute.Vertraege.VertragAsync(id, A)).Zeile.LeistungenOffen.ShouldBe(1);
        await ute.Vertraege.VerlaengernAsync(id, 12, 150000, Zahlungsrhythmus.Jaehrlich, A);
        (await ute.Vertraege.VertragAsync(id, A)).Raten.Select(r => r.Rate.NettoCent).ShouldBe([60000, 60000, 150000]);
        (await GrundcodeAsync(() => ute.Vertraege.BeendenAsync(id, ab.AddDays(-1), "Umzug", A))).ShouldBe("ENDE_UNGUELTIG");
        await ute.Vertraege.BeendenAsync(id, new(2041, 12, 31), "Umzug", A);
        var danach = await ute.Vertraege.VertragAsync(id, A);
        (danach.Zeile.LetzterTag, danach.Raten.Sum(r => r.Rate.NettoCent)).ShouldBe((new(2041, 12, 31), 100000));
        await ute.Vertraege.VertragAnlegenAsync(zweite, paket, new(2042, 1, 1), 12, 120000, Zahlungsrhythmus.Jaehrlich, A);
        (await (await AlsAsync(db, "ute.hoffmann", new(2042, 2, 1))).Vertraege.AuswertungAsync(2041, A)).ShouldSatisfyAllConditions(x => x.Auslaufend.ShouldBeGreaterThan(0), x => x.Verlaengert.ShouldBe(0));
    }

    [Fact]
    public async Task Stornierte_Rechnung_laesst_sich_neu_schreiben()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var bernd = await AlsAsync(db, "bernd.albers");
        var paket = (await bernd.Vertraege.PaketSpeichernAsync(null, await PaketAsync(bernd, "Stornopaket", null, 0), A)).Wert;
        var firma = (await bernd.Firmen.AufnehmenAsync("Stornohaus", A)).Wert;
        await bernd.Firmen.AendernAsync(firma, new("Stornohaus", "Weg 2", "48268", "Greven", null), A);
        var id = (await bernd.Vertraege.VertragAnlegenAsync(firma, paket, Heute, 12, 50000, Zahlungsrhythmus.Jaehrlich, A)).Wert;
        await bernd.Vertraege.RechnungAsync(id, Heute, A);
        var erste = (await bernd.Vertraege.VertragAsync(id, A)).Raten[0];
        (await GrundcodeAsync(() => bernd.Vertraege.BeendenAsync(id, Heute.AddDays(-1), "x", A))).ShouldBe("ENDE_UNGUELTIG");
        await bernd.Beitraege.StornierenAsync(erste.ForderungId!.Value, "falscher Betrag", A);
        (await bernd.Vertraege.VertragAsync(id, A)).Raten[0].Berechenbar.ShouldBeTrue();
        await bernd.Vertraege.RechnungAsync(id, Heute, A);
        (await bernd.Vertraege.VertragAsync(id, A)).Raten[0].Nummer.ShouldNotBe(erste.Nummer);
        (await bernd.Vertraege.PaketBeendenAsync(paket, A)).Meldung.ShouldStartWith("Ab morgen");
        (await (await AlsAsync(db, "bernd.albers", Heute.AddDays(1))).Vertraege.VertragAsync(id, A)).Zeile.Paket.ShouldBe("Stornopaket");
    }

    [Fact]
    public async Task Spendenaktion_rechnet_den_Fortschritt_und_nennt_nur_mit_Einwilligung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = await AlsAsync(db, "bernd.albers");
        var entwurf = new Kampagnenentwurf("Flutlicht", "Licht für alle", 100000, Heute.AddDays(-5), null, "flut-licht");
        var id = (await d.Aktionen.SpeichernAsync(null, entwurf, A)).Wert;
        (await GrundcodeAsync(() => d.Aktionen.SpeichernAsync(null, entwurf with { Kennwort = "flutlicht" }, A))).ShouldBe("KENNWORT_VERGEBEN");
        (await GrundcodeAsync(() => d.Aktionen.SpeichernAsync(id, entwurf with { Kennwort = "anderes" }, A))).ShouldBe("KENNWORT_FEST");
        await d.Buch.KasseAnlegenAsync("Aktionskasse", A);
        var kasse = (await d.Buch.KassenAsync(A)).Single(k => k.Name == "Aktionskasse").Id;
        var spenden = new Kontierung((await d.Buch.KategorienAsync(false, A)).Single(k => k.Name == "Spenden").Id);
        await d.Buch.BarBuchenAsync(kasse, Heute.AddDays(-6), 5000, spenden, "flutlicht, zu früh", A);
        var (mitWort, _) = await d.Buch.BarBuchenAsync(kasse, Heute, 30000, spenden, "Spende FLUT LICHT", A);
        var (ohneWort, _) = await d.Buch.BarBuchenAsync(kasse, Heute, 20000, spenden, "Spende Sommerfest", A);
        var (storno, _) = await d.Buch.BarBuchenAsync(kasse, Heute, 7000, spenden, "flutlicht", A);
        await d.Buch.StornierenAsync(storno, "vertippt", A);
        (await d.Aktionen.ListeAsync(A)).Single(k => k.Id == id).ShouldSatisfyAllConditions(k => k.StandCent.ShouldBe(30000), k => k.Prozent.ShouldBe(30));

        var grete = await d.Spenden.AnlegenAsync(new(null, "Gerda", "Geberin", "Weg 1", "48268", "Greven", null), A);
        var firma = await d.Spenden.AnlegenAsync(new("Stille GmbH", null, null, "Weg 2", "48268", "Greven", null), A);
        await d.Spenden.ZuordnenAsync(ohneWort, grete, null, true, A);
        await d.Spenden.ZuordnenAsync(mitWort, firma, null, false, A);
        await d.Aktionen.ZuordnenAsync((await db.Q<Spende>().SingleAsync(s => s.BuchungId == ohneWort, A)).Id, id, A);
        var seite = (await d.Aktionen.SeiteAsync("flut-licht", 5000, A))!;
        (seite.Kampagne.StandCent, seite.Namen.Single(), seite.Ueberweisung!.Verwendungszweck).ShouldBe((50000, "Gerda Geberin", "Spende flut-licht"));
        seite.Ueberweisung.GiroCode.ShouldContain("EUR50.00");
        await d.Aktionen.BeendenAsync(id, A);
        (await d.Aktionen.SeiteAsync("flut-licht", 5000, A)).ShouldBeNull();
    }

    [Fact]
    public async Task Foerderung_vom_Antrag_bis_zum_Nachweis()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (d, ute) = (await AlsAsync(db, "bernd.albers"), await AlsAsync(db, "ute.hoffmann"));
        var id = (await ute.Foerderung.AnlegenAsync("Teststiftung", "Neue Geräte", null, null, Heute.AddDays(-10), 500000, A)).Wert;
        (await GrundcodeAsync(() => ute.Foerderung.SchrittAsync(id, Foerderschrittart.Abgerufen, Heute, 100, null, A))).ShouldBe("SCHRITT_PASST_NICHT");
        (await GrundcodeAsync(() => ute.Foerderung.SchrittAsync(id, Foerderschrittart.Bewilligt, Heute.AddDays(-20), 400000, null, A))).ShouldBe("TAG_UNGUELTIG");
        await ute.Foerderung.SchrittAsync(id, Foerderschrittart.Bewilligt, Heute, 400000, Heute.AddDays(90), A);
        (await GrundcodeAsync(() => ute.Foerderung.SchrittAsync(id, Foerderschrittart.Abgerufen, Heute, 400001, null, A))).ShouldBe("MEHR_ALS_BEWILLIGT");
        var zeile = (await ute.Foerderung.ListeAsync(A)).Single(z => z.Id == id);
        (zeile.Stand, zeile.BewilligtCent, zeile.NaechsteFrist).ShouldBe((Foerderschrittart.Bewilligt, 400000, Heute.AddDays(90)));

        var kategorien = await d.Buch.KategorienAsync(false, A);
        await d.Buch.KasseAnlegenAsync("Förderkasse", A);
        var kasse = (await d.Buch.KassenAsync(A)).Single(k => k.Name == "Förderkasse").Id;
        var (ein, _) = await d.Buch.BarBuchenAsync(kasse, Heute, 400000, new(kategorien.Single(k => k.Name == "Zuschüsse").Id), "Zuschuss Teststiftung", A);
        var (aus, _) = await d.Buch.BarBuchenAsync(kasse, Heute, -150000, new(kategorien.Single(k => k.Name == "Geräte, Instrumente und Material").Id), "Barren Teststiftung", A);
        (await d.Foerderung.VorschlaegeAsync(id, "teststiftung", A)).Count.ShouldBe(2);
        await d.Foerderung.ZuordnenAsync(id, ein, A);
        await d.Foerderung.ZuordnenAsync(id, aus, A);
        var anderer = (await ute.Foerderung.AnlegenAsync("Teststiftung", "Noch mehr", null, null, Heute, 100, A)).Wert;
        (await GrundcodeAsync(() => d.Foerderung.ZuordnenAsync(anderer, aus, A))).ShouldBe("SCHON_GEFOERDERT");
        (await GrundcodeAsync(() => ute.Foerderung.VerwerfenAsync(id, A))).ShouldBe("HAT_BUCHUNGEN");
        var x = await ute.Foerderung.AnsichtAsync(id, A);
        (x.ErhaltenCent, x.VerwendetCent, x.Fristen.Single().Angaben.Text).ShouldBe((400000, 150000, "Verwendungsnachweis einreichen"));
        Encoding.UTF8.GetString(await d.Foerderung.NachweisAsync(id, A)).ShouldContain("Summe;;;;4000,00;1500,00;");
        (await ute.Vertraege.AuswertungAsync(2041, A)).Quellen.Single(q => q.Name == "Fördermittel").Cent.ShouldBe(400000);
        await d.Buch.StornierenAsync(aus, "doppelt", A);
        (await ute.Foerderung.AnsichtAsync(id, A)).VerwendetCent.ShouldBe(0);
    }

    [Fact]
    public async Task Einblendungen_zaehlen_am_Turniertag_und_stehen_im_Bericht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var heute = Testdatenbank.Turniertag;
        var turnier = await (from x in db.Q<Domain.Turniere.Turnier>() join v in db.Q<Domain.Veranstaltungen.Veranstaltung>() on x.VeranstaltungId equals v.Id where v.ErsterTag == heute select x.Id).FirstAsync(A);
        var spaeter = await (from x in db.Q<Domain.Turniere.Turnier>() join v in db.Q<Domain.Veranstaltungen.Veranstaltung>() on x.VeranstaltungId equals v.Id where v.ErsterTag > heute select x.Id).FirstAsync(A);
        var firmen = (await SponsoringDienst.LogosAsync(db, heute, Leistungsart.Monitor, A)).Select(s => s.OrganisationId).ToList();
        var zaehler = new Einblendungszaehler();
        var dienst = new EinblendungsDienst(db, new FesteZeit(new DateTimeOffset(heute.ToDateTime(new(10, 0)), TimeSpan.Zero)), zaehler);
        (await dienst.SchreibenAsync(A)).ShouldBe(0);
        Parallel.For(0, 40, _ => zaehler.Zaehlen(turnier, firmen));
        zaehler.Zaehlen(spaeter, firmen);   // Probelauf vor dem Turniertag zählt nicht
        (await dienst.SchreibenAsync(A)).ShouldBe(2);
        (await dienst.SchreibenAsync(A)).ShouldBe(0);
        zaehler.Zaehlen(turnier, [firmen[0]]);
        await dienst.SchreibenAsync(A);

        var ute = await AlsAsync(db, "ute.hoffmann", heute);
        var vertrag = await db.Q<Sponsoringvertrag>().Where(v => v.OrganisationId == firmen[0]).Select(v => v.Id).FirstAsync(A);
        (await ute.Vertraege.VertragAsync(vertrag, A)).Einblendungen.ShouldBe(new Einblendungen(41, 1));

        // Website: nur mit dieser Gegenleistung
        (await ute.Vertraege.WebsiteAsync(A)).Select(s => s.Name).ShouldBe(["Bäckerei Ährengold"]);
        (await SponsoringDienst.BilderAsync(db, heute, Leistungsart.Programmheft, A)).ShouldHaveSingleItem().Logo.ShouldNotBeNull();
    }

    [Fact]
    public async Task Monitor_zeigt_Sponsoren_mit_laufendem_Vertrag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var heute = Testdatenbank.Turniertag;
        (await SponsoringDienst.LogosAsync(db, heute, Leistungsart.Monitor, A)).Select(s => (s.Name, s.MitLogo)).ShouldBe([("Bäckerei Ährengold", true), ("Elektro Funkenflug", true)]);
        (await SponsoringDienst.LogosAsync(db, heute.AddYears(3), Leistungsart.Monitor, A)).ShouldBeEmpty();
        var firma = (await SponsoringDienst.LogosAsync(db, heute, Leistungsart.Monitor, A))[0].OrganisationId;
        (await (await AlsAsync(db, "anna.brinkmann", heute)).Vertraege.LogoAsync(firma, A)).ShouldNotBeNull();
        (await (await AlsAsync(db, "anna.brinkmann", heute.AddYears(3))).Vertraege.LogoAsync(firma, A)).ShouldBeNull();
    }

    [Fact]
    public async Task Antragszahlen_nennen_keine_kleinen_Gruppen()
    {
        FoerderDienst.Verdecken([("a", 12), ("b", 3), ("c", 7), ("d", 0)]).Select(g => g.Anzahl).ShouldBe([12, null, null, 0]);
        FoerderDienst.Verdecken([("a", 12), ("b", 3), ("c", 1)]).Select(g => g.Anzahl).ShouldBe([12, null, null]);
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var heute = Testdatenbank.Turniertag;
        var zahlen = await (await AlsAsync(db, "ute.hoffmann", heute)).Foerderung.ZahlenAsync(heute, A);
        zahlen.Alter.Concat(zahlen.Abteilungen).ShouldAllBe(g => g.Anzahl == null || g.Anzahl == 0 || g.Anzahl >= Sponsoringregeln.KleinsteGruppe);
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "anna.brinkmann", heute)).Foerderung.ZahlenAsync(heute, A))).ShouldBe("NICHT_SPONSORING");
    }
}
