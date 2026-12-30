using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Arbeitseinsätze: Bedarf, Zusagen, Ersatz, Nachweise, Erinnerung und Stunden (UC-1401, UC-1402, FA-1401, FA-1402).</summary>
public class SchichtTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static Task<Guid> KindAsync(PostgresDatenbank db, string vorname) => db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == vorname).Select(n => n.PersonId).FirstAsync(A);

    private async Task<(VeranstaltungsDienst V, SchichtDienst S, Guid Ich)> AlsAsync(PostgresDatenbank db, string kennung, int tage = 0, int stunde = 9)
    {
        var person = await PersonAsync(db, kennung);
        var jetzt = new DateTimeOffset(Heute.AddDays(tage).ToDateTime(new(stunde, 0)), TimeSpan.Zero);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(jetzt));
        var post = new Postausgang(db, wer, zeit);
        var v = new VeranstaltungsDienst(db, wer, zeit, t.Turniere(db, person), post);
        return (v, new(db, wer, zeit, v, t.Auswaerts(db, person, jetzt), post, Testdatenbank.Feldschutz, new("https://verein.example.org")), person);
    }

    private static Schichtentwurf Entwurf(string titel, int bedarf = 1, int versatz = 0, int von = 14, int bis = 17, int? alter = null, Qualifikation? q = null) =>
        new(titel, versatz, new(von, 0), new(bis, 0), null, bedarf, alter, q, null);

    private static async Task<Guid> FestAsync(PostgresDatenbank db, VeranstaltungsDienst v, string name) =>
        (await v.AnlegenAsync(new(await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A), name, "Festplatz", Heute.AddDays(50), null), A)).Id;

    private static Task<int> PostAsync(PostgresDatenbank db, Guid person, string betreff) => db.Q<Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == person && p.Betreff == betreff, A);

    [Fact]
    public async Task Anfrage_mit_Link_traegt_ohne_Anmeldung_ein_und_Dienstplan_wandert_auf_weitere_Vorstellungen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"));
        var (id, zweite) = (await FestAsync(db, jonas.V, "Linkfest"), await FestAsync(db, jonas.V, "Linkfest"));
        await jonas.S.AnlegenAsync(id, Entwurf("Einlass", von: 18, bis: 19), A);
        var plan = await jonas.S.PlanAsync(id, A);
        plan.Weitere.Single(w => w.Id == zweite).ShouldBe(new(zweite, "Linkfest", Heute.AddDays(50), 0, true));
        (await anna.S.PlanAsync(id, A)).Weitere.ShouldBeEmpty();
        (await GrundcodeAsync(() => anna.S.UebertragenAsync(id, [zweite], A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        await jonas.S.UebertragenAsync(id, [zweite], A);
        await jonas.S.UebertragenAsync(id, [zweite], A);   // zweimal legt nichts doppelt an
        (await jonas.S.PlanAsync(zweite, A)).Schichten.ShouldHaveSingleItem().Angaben.Titel.ShouldBe("Einlass");

        await jonas.S.AnfragenAsync(id, await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == "Fußball E-Jugend").Select(e => e.EinheitId).SingleAsync(A), A);
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero));
        var gast = new FesteAusfuehrung(null);
        var post = new Postausgang(db, gast, zeit, Testdatenbank.Feldschutz);
        var mail = await db.Q<Postausgangseintrag>().SingleAsync(e => e.EmpfaengerPersonId == anna.Ich && e.Betreff == "Helfer gesucht: Linkfest" && e.Weg == Zustellweg.Mail, A);
        mail.Text.ShouldContain("/helfen/{{antwort:");   // in der Datenbank steht der Code nie
        var text = (await post.WartendeAsync([Zustellweg.Mail], 5000, A)).Single(w => w.Id == mail.Id).Text;
        var code = text.Split("/helfen/")[1].Split('\n')[0];
        var s = new SchichtDienst(db, gast, zeit, new(db, gast, zeit, t.Turniere(db, null), post), t.Auswaerts(db, null, zeit.GetUtcNow()), post, Testdatenbank.Feldschutz, new("https://verein.example.org"));
        (await GrundcodeAsync(() => s.LinkseiteAsync("falsch", A))).ShouldBe("LINK_UNGUELTIG");
        var schicht = (await s.LinkseiteAsync(code, A)).Schichten.ShouldHaveSingleItem();
        schicht.Eintragbar.Select(p => p.Id).ShouldContain(anna.Ich);
        (await GrundcodeAsync(() => s.EintragenPerLinkAsync(code, schicht.Id, jonas.Ich, A))).ShouldBe("NICHT_FUER_ANDERE");
        var fremd = (await jonas.S.PlanAsync(zweite, A)).Schichten.Single().Id;
        (await GrundcodeAsync(() => s.EintragenPerLinkAsync(code, fremd, anna.Ich, A))).ShouldBe("LINK_UNGUELTIG");
        await s.EintragenPerLinkAsync(code, schicht.Id, anna.Ich, A);
        var zusage = await db.Q<Schichtzusage>().Include(z => z.AngelegtDurch).SingleAsync(z => z.SchichtId == schicht.Id && z.PersonId == anna.Ich && z.BeendetDurchId == null, A);
        zusage.AngelegtDurch.Kanal.ShouldBe(Kanal.Zugangslink);
        await s.AustragenPerLinkAsync(code, zusage.Id, A);
        (await s.LinkseiteAsync(code, A)).Schichten.Single().Helfer.ShouldBeEmpty();
    }

    [Fact]
    public async Task Eintragen_mit_Alter_Ueberschneidung_Familie_und_Ersatz()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna, lena, kerstin) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"), await AlsAsync(db, "lena.kemper"), await AlsAsync(db, "kerstin.overbeck"));
        var id = await FestAsync(db, jonas.V, "Schichtfest eins");
        (await GrundcodeAsync(() => lena.S.AnlegenAsync(id, Entwurf("Grill"), A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        (await GrundcodeAsync(() => jonas.S.AnlegenAsync(id, Entwurf("Grill", bedarf: 0), A))).ShouldBe("SCHICHT_UNVOLLSTAENDIG");
        await jonas.S.AnlegenAsync(id, Entwurf("Grill", alter: 16), A);
        await jonas.S.AnlegenAsync(id, Entwurf("Nachtwache", von: 22, bis: 2), A);
        await jonas.S.AnlegenAsync(id, Entwurf("Los verkaufen", von: 16, bis: 18), A);
        async Task<Schichtzeile> ZeileAsync(SchichtDienst s, string titel) => (await s.PlanAsync(id, A)).Schichten.Single(x => x.Angaben.Titel == titel);
        var (grill, lose) = ((await ZeileAsync(jonas.S, "Grill")).Id, (await ZeileAsync(jonas.S, "Los verkaufen")).Id);
        var nacht = await ZeileAsync(jonas.S, "Nachtwache");
        (nacht.Bis - nacht.Von).ShouldBe(TimeSpan.FromHours(4));   // über Mitternacht

        // Eltern tragen ihre Kinder ein, aber nicht in eine Schicht ab 16; fremde Kinder gar nicht
        var (mats, noah) = (await KindAsync(db, "Mats"), await KindAsync(db, "Noah"));
        (await ZeileAsync(anna.S, "Grill")).Eintragbar.Select(p => p.Id).ShouldBe([anna.Ich]);
        (await ZeileAsync(anna.S, "Los verkaufen")).Eintragbar.ShouldContain(p => p.Id == mats);
        (await GrundcodeAsync(() => anna.S.EintragenAsync(grill, mats, A))).ShouldBe("ZU_JUNG");
        (await GrundcodeAsync(() => anna.S.EintragenAsync(lose, noah, A))).ShouldBe("NICHT_FUER_ANDERE");
        await kerstin.S.EintragenAsync(lose, noah, A);   // Mutter ohne Mitgliedschaft

        await lena.S.EintragenAsync(grill, lena.Ich, A);
        (await GrundcodeAsync(() => lena.S.EintragenAsync(grill, lena.Ich, A))).ShouldBe("SCHON_DABEI");
        (await GrundcodeAsync(() => lena.S.EintragenAsync(lose, lena.Ich, A))).ShouldBe("UEBERSCHNEIDUNG");
        (await GrundcodeAsync(() => anna.S.EintragenAsync(grill, anna.Ich, A))).ShouldBe("SCHICHT_VOLL");
        (await ZeileAsync(anna.S, "Grill")).Helfer.ShouldBeEmpty();   // Namen sieht nur die Leitung
        var zusage = (await ZeileAsync(jonas.S, "Grill")).Helfer.ShouldHaveSingleItem();
        zusage.Name.ShouldBe("Lena Kemper");
        (await GrundcodeAsync(() => anna.S.AustragenAsync(zusage.ZusageId, A))).ShouldBe("UNBEKANNT");

        // Wer Ersatz sucht, bleibt eingetragen, bis jemand übernimmt
        await lena.S.ErsatzSuchenAsync(zusage.ZusageId, true, A);
        (await ZeileAsync(anna.S, "Grill")).ErsatzGesucht.ShouldBe(1);
        (await ZeileAsync(jonas.S, "Grill")).Besetzt.ShouldBe(1);
        await anna.S.EintragenAsync(grill, anna.Ich, A);
        (await ZeileAsync(jonas.S, "Grill")).Helfer.Select(h => h.PersonId).ShouldBe([anna.Ich]);
        (await GrundcodeAsync(() => lena.S.AustragenAsync(zusage.ZusageId, A))).ShouldBe("UNBEKANNT");

        // Verlegen informiert; nach dem Beginn geht nichts mehr
        var angaben = (await jonas.V.AnsichtAsync(id, A)).Angaben;
        await jonas.V.AendernAsync(id, angaben with { Datum = Heute.AddDays(51) }, A);
        (await PostAsync(db, anna.Ich, "Verlegt: Schichtfest eins")).ShouldBe(await PostAsync(db, kerstin.Ich, "Verlegt: Schichtfest eins"));
        DateOnly.FromDateTime((await ZeileAsync(jonas.S, "Grill")).Von).ShouldBe(Heute.AddDays(51));
        var spaeter = await AlsAsync(db, "lena.kemper", 51, 15);
        (await GrundcodeAsync(() => spaeter.S.EintragenAsync(grill, lena.Ich, A))).ShouldBe("SCHICHT_BEGONNEN");
    }

    [Fact]
    public async Task Anfragen_Nachweis_Erinnerung_und_Stunden()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, lena) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "lena.kemper"));
        var id = await FestAsync(db, jonas.V, "Schichtfest zwei");
        (await GrundcodeAsync(() => jonas.S.AnfragenAsync(id, Guid.CreateVersion7(), A))).ShouldBe("EINHEIT_UNGUELTIG");
        var tischtennis = (await jonas.S.PlanAsync(id, A)).Anfragbar.Single(e => e.Name == "Tischtennis").EinheitId;
        (await GrundcodeAsync(() => jonas.S.AnfragenAsync(id, tischtennis, A))).ShouldBe("ALLES_BESETZT");
        await jonas.S.AnlegenAsync(id, Entwurf("Küche", 2, q: Qualifikation.Hygienebelehrung), A);
        await jonas.S.AnlegenAsync(id, Entwurf("Aufbau", 1, versatz: -1, von: 10, bis: 12), A);
        await jonas.S.AnfragenAsync(id, tischtennis, A);
        (await GrundcodeAsync(() => jonas.S.AnfragenAsync(id, tischtennis, A))).ShouldBe("SCHON_GEFRAGT");
        (await jonas.S.PlanAsync(id, A)).LetzteAnfrage.ShouldNotBeNull();

        var plan = await jonas.S.PlanAsync(id, A);
        plan.Schichten.Select(s => s.Angaben.Titel).ShouldBe(["Aufbau", "Küche"]);
        var kueche = plan.Schichten[1].Id;
        (await lena.S.EintragenAsync(kueche, lena.Ich, A)).Meldung.ShouldContain("Hygienebelehrung");
        await jonas.S.EintragenAsync(plan.Schichten[0].Id, lena.Ich, A);   // telefonisch zugesagt
        var zusage = (await jonas.S.PlanAsync(id, A)).Schichten[1].Helfer.ShouldHaveSingleItem();
        zusage.NachweisFehlt.ShouldBeTrue();
        (await GrundcodeAsync(() => lena.S.NachweisEintragenAsync(zusage.ZusageId, Heute, null, A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        await jonas.S.NachweisEintragenAsync(zusage.ZusageId, Heute.AddDays(-10), Heute.AddDays(5), A);
        (await jonas.S.PlanAsync(id, A)).Schichten[1].Helfer[0].NachweisFehlt.ShouldBeTrue();   // läuft vor dem Fest ab
        await jonas.S.NachweisEintragenAsync(zusage.ZusageId, Heute.AddDays(-10), null, A);
        (await jonas.S.PlanAsync(id, A)).Schichten[1].Helfer[0].NachweisFehlt.ShouldBeFalse();

        // Offene Plätze stehen zwei Wochen vorher bei der Leitung
        (await SchichtDienst.UnterbesetztAsync(db, jonas.Ich, Heute.AddDays(40), A)).ShouldContain(x => x.V.Id == id && x.Frei == 1);
        (await SchichtDienst.UnterbesetztAsync(db, jonas.Ich, Heute, A)).ShouldNotContain(x => x.V.Id == id);

        // Erinnerung am Vortag, einmal und nur tagsüber
        (await (await AlsAsync(db, "jonas.brinkmann", 49, 3)).S.ErinnernAsync(A)).ShouldBe(0);
        await (await AlsAsync(db, "jonas.brinkmann", 49, 10)).S.ErinnernAsync(A);
        (await db.Q<Schichtzusage>().CountAsync(z => z.SchichtId == kueche && z.ErinnertDurchId != null, A)).ShouldBe(1);
        (await (await AlsAsync(db, "jonas.brinkmann", 49, 11)).S.ErinnernAsync(A)).ShouldBe(0);

        // Stunden: erst nach dem Einsatz, wie geplant oder einzeln
        (await GrundcodeAsync(() => jonas.S.ZeitBestaetigenAsync(zusage.ZusageId, 60, A))).ShouldBe("ZEIT_UNGUELTIG");
        var danach = await AlsAsync(db, "jonas.brinkmann", 51);
        await danach.S.AlleBestaetigenAsync(id, A);
        var jahr = Heute.AddDays(50).Year;
        async Task<bool> GeleistetAsync(int minuten)
        {
            var konto = new StundenkontoDienst(db, new FesteAusfuehrung(lena.Ich), new FesteZeit(new DateTimeOffset(Heute.AddDays(51).ToDateTime(new(9, 0)), TimeSpan.Zero)), t.Auswaerts(db, lena.Ich));
            return (await konto.MeineAsync(jahr, A)).Zeilen.Single(z => z.Konto.PersonId == lena.Ich).Konto.Geleistet == minuten;
        }

        (await GeleistetAsync(300)).ShouldBeTrue();
        await danach.S.ZeitBestaetigenAsync(zusage.ZusageId, 0, A);
        (await GeleistetAsync(120)).ShouldBeTrue();
    }
}
