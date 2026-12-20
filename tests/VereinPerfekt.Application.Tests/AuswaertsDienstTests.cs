using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

public class AuswaertsDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<Guid> DemoAsync(PostgresDatenbank db) =>
        await (from a in db.Q<Auswaertsteilnahme>() join v in db.Q<Domain.Veranstaltungen.Veranstaltung>() on a.VeranstaltungId equals v.Id
               where v.Name == "Auental-Cup E-Jugend" select a.Id).SingleAsync(A);

    [Fact]
    public async Task Demo_Trainer_sieht_alle_Rueckmeldungen_Eltern_nur_ihr_Kind_Fremde_nichts()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var id = await DemoAsync(db);

        var trainer = await t.Auswaerts(db, await PersonAsync(db, "jonas.brinkmann")).AnsichtAsync(id, A);
        trainer.Leitend.ShouldBeTrue();
        (trainer.Zusagen, trainer.Absagen).ShouldBe((2, 1));
        trainer.Kader.Select(k => (k.Name, k.Rolle)).ShouldBe([("Mats Brinkmann", Kaderrolle.Spieler), ("Noah Overbeck", Kaderrolle.Spieler), ("Jonas Brinkmann", Kaderrolle.Betreuer)],
            ignoreOrder: true);
        trainer.Vorschlag.ShouldHaveSingleItem();
        trainer.Meldeweg.ShouldNotBeNull();

        var kerstin = await t.Auswaerts(db, await PersonAsync(db, "kerstin.overbeck")).AnsichtAsync(id, A);
        kerstin.Teilnehmer.ShouldHaveSingleItem().Name.ShouldBe("Noah Overbeck");
        kerstin.Teilnehmer[0].DarfAntworten.ShouldBeTrue();
        kerstin.Meldeweg.ShouldBeNull();
        (await t.Auswaerts(db, await PersonAsync(db, "kerstin.overbeck")).ListeAsync(A)).Single(z => z.Name == "Auental-Cup E-Jugend").OffenBeiMir.ShouldBe(0);

        var lena = t.Auswaerts(db, await PersonAsync(db, "lena.kemper"));
        (await Should.ThrowAsync<FachlicherFehler>(() => lena.AnsichtAsync(id, A))).Grundcode.ShouldBe("FREMD");
    }

    [Fact]
    public async Task Einladung_weiterleiten_zusagen_mitfahren_Kader_anpassen_und_exportieren()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var anna = await PersonAsync(db, "anna.brinkmann");
        var kerstin = await PersonAsync(db, "kerstin.overbeck");
        var leitung = t.Auswaerts(db, jonas);
        var eJugend = (await leitung.MannschaftenZumLeitenAsync(A)).Single(e => e.Name == "Fußball E-Jugend").EinheitId;
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Auswaerts(db, anna).AnlegenAsync(
            new AuswaertsEntwurf(eJugend, "X", "Y", "Z", Testdatenbank.Turniertag.AddDays(5), null, null, null, null, null), A))).Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");

        var bis = new DateTimeOffset(Testdatenbank.Turniertag.AddDays(3).ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero);
        var (id, _) = await leitung.AnlegenAsync(new AuswaertsEntwurf(eJugend, "Wiesenau-Turnier", "FC Wiesenau", "Wiesenau", Testdatenbank.Turniertag.AddDays(10),
            new TimeOnly(10, 0), "Vereinsheim 9 Uhr", bis, "Startgeld zahlt der Verein.", "Mail an jugend@verein.example.org"), A);

        // Weiterleiten: Mats' Eltern bekommen je eine Mail; Kinder ohne Eltern werden genannt
        var weiter = await leitung.WeiterleitenAsync(id, A);
        weiter.Meldung.ShouldContain("Nicht erreichbar");
        weiter.Meldung.ShouldContain("Lukas Feldkamp");
        var mails = await db.Q<Postausgangseintrag>().Where(p => p.Betreff.Contains("Wiesenau-Turnier")).ToListAsync(A);
        mails.Select(m => m.EmpfaengerPersonId).ShouldBe([jonas, anna, kerstin], ignoreOrder: true);
        mails.First(m => m.EmpfaengerPersonId == kerstin).Text.ShouldContain("Kommt Noah mit?");

        // Eltern antworten nur für eigene Kinder; Mitfahrt
        var mats = (await t.Auswaerts(db, anna).AnsichtAsync(id, A)).Teilnehmer.Single().PersonId;
        var noah = (await t.Auswaerts(db, kerstin).AnsichtAsync(id, A)).Teilnehmer.Single().PersonId;
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Auswaerts(db, anna).AntwortenAsync(id, noah, Antwort.Zusage, null, A))).Grundcode.ShouldBe("KEINE_BEFUGNIS");
        await t.Auswaerts(db, anna).AntwortenAsync(id, mats, Antwort.Zusage, null, A);
        await t.Auswaerts(db, kerstin).AntwortenAsync(id, noah, Antwort.Zusage, "Sitzerhöhung", A);
        await t.Auswaerts(db, anna).AnbietenAsync(id, Fahrtrichtung.HinUndZurueck, 1, 0, false, "Am Sportplatz", A);
        await t.Auswaerts(db, kerstin).SuchenAsync(id, noah, Fahrtrichtung.HinUndZurueck, 1, true, false, A);
        var ansicht = await t.Auswaerts(db, kerstin).AnsichtAsync(id, A);
        ansicht.Vorschlag.ShouldBeEmpty(); // Kindersitz fehlt im Angebot
        var gesuch = ansicht.Gesuche.Single().Id;
        var angebot = ansicht.Angebote.Single().Id;
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Auswaerts(db, anna).ZuordnenAsync(gesuch, angebot, A))).Grundcode.ShouldBe("KINDERSITZ");
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Auswaerts(db, kerstin).ZuordnenAsync(gesuch, angebot, A))).Grundcode.ShouldBe("NUR_FAHRER");
        await t.Auswaerts(db, anna).AnbietenAsync(id, Fahrtrichtung.Hin, 2, 1, false, null, A);
        var zweites = (await t.Auswaerts(db, anna).AnsichtAsync(id, A)).Angebote.Single(o => o.Richtung == Fahrtrichtung.Hin).Id;
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Auswaerts(db, anna).ZuordnenAsync(gesuch, zweites, A))).Grundcode.ShouldBe("RICHTUNG");
        await t.Auswaerts(db, kerstin).ZurueckziehenAsync(null, gesuch, A);
        await t.Auswaerts(db, kerstin).SuchenAsync(id, noah, Fahrtrichtung.Hin, 1, true, false, A);
        var neu = (await t.Auswaerts(db, anna).AnsichtAsync(id, A)).Vorschlag.ShouldHaveSingleItem();
        neu.AngebotId.ShouldBe(zweites);
        (await t.Auswaerts(db, anna).ZuordnenAsync(neu.GesuchId, zweites, A)).Meldung.ShouldBe("Noah Overbeck fährt bei Anna Brinkmann mit.");

        // Absage löscht das Gesuch samt Mitfahrt
        (await t.Auswaerts(db, kerstin).AntwortenAsync(id, noah, Antwort.Absage, null, A)).Meldung.ShouldContain("Mitfahrgesuch");
        (await leitung.AnsichtAsync(id, A)).Gesuche.ShouldBeEmpty();
        await t.Auswaerts(db, kerstin).AntwortenAsync(id, noah, Antwort.Zusage, null, A);

        // Kader: Trainer nimmt Mia ohne Antwort auf, gibt Nummern; Export
        var mia = (await leitung.AnsichtAsync(id, A)).Teilnehmer.Single(p => p.Name == "Mia Hölscher").PersonId;
        await leitung.KaderSetzenAsync(id, mia, true, Kaderrolle.Spieler, 10, "Tor", A);
        await leitung.KaderSetzenAsync(id, mats, true, Kaderrolle.Spieler, 7, null, A);
        await leitung.KaderSetzenAsync(id, jonas, true, Kaderrolle.Betreuer, abbruch: A);
        var csv = await leitung.ExportAsync(id, Kaderformat.Tabelle, false, A);
        csv.Split(Environment.NewLine).Take(5).ShouldBe(
            ["Nr.\tNachname\tVorname\tJahrgang\tPosition\tRolle", "7\tBrinkmann\tMats\t2016\t\tSpieler/in", "10\tHölscher\tMia\t2016\tTor\tSpieler/in",
                "\tOverbeck\tNoah\t2016\t\tSpieler/in", "\tBrinkmann\tJonas\t\t\tBetreuer/in"]);
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Auswaerts(db, anna).ExportAsync(id, Kaderformat.Csv, false, A))).Grundcode.ShouldBe("KEINE_LEITUNG");

        // Nach der Frist ändern nur noch die Trainer
        var spaeter = t.Auswaerts(db, anna, bis.AddMinutes(1));
        (await Should.ThrowAsync<FachlicherFehler>(() => spaeter.AntwortenAsync(id, mats, Antwort.Absage, null, A))).Grundcode.ShouldBe("FRIST_VORBEI");
        await t.Auswaerts(db, jonas, bis.AddMinutes(1)).AntwortenAsync(id, mats, Antwort.Absage, "krank", A);
    }
}
