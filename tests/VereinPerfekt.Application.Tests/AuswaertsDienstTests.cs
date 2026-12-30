using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Kern;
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

    /// <summary>Ohne Einwilligung keine Mitfahrt bei anderen; Widerruf löst sie (UC-1004). Kilometer werden zur Auslage (UC-1005), die Ausschreibung liest nur die Mannschaft (FA-1001).</summary>
    [Fact]
    public async Task Einwilligung_Ausschreibung_und_Kilometer()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna, kerstin, lena) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "anna.brinkmann"), await PersonAsync(db, "kerstin.overbeck"), await PersonAsync(db, "lena.kemper"));
        var leitung = t.Auswaerts(db, jonas);
        var gruppe = (await leitung.MannschaftenZumLeitenAsync(A)).Single(e => e.Name == "Fußball E-Jugend").EinheitId;
        var tag = Testdatenbank.Turniertag.AddDays(20);
        var (id, _) = await leitung.AnlegenAsync(new AuswaertsEntwurf(gruppe, "Pfingstcup", "FC Wiesenau", "Wiesenau", tag, new TimeOnly(10, 0), null, null, null, true) { Uebernachtung = true }, A);
        await t.Zusagen(db, jonas).EinladenAsync(gruppe, [$"a{id:N}"], null, tag.AddDays(-5), abbruch: A);
        var noah = (await t.Auswaerts(db, kerstin).AnsichtAsync(id, A)).Teilnehmer.Single().PersonId;
        await t.Antworten(db, kerstin).AngemeldetAsync(id, noah, Antwort.Zusage, abbruch: A);
        await t.Auswaerts(db, anna).AnbietenAsync(id, Fahrtrichtung.HinUndZurueck, 2, 0, false, null, A);

        (await t.Einwilligungen(db, kerstin).MeineKinderAsync(A)).Single().Seit.ShouldNotBeNull();
        await t.Einwilligungen(db, kerstin).SetzenAsync(noah, null, false, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Einwilligungen(db, anna).SetzenAsync(noah, null, true, A))).Grundcode.ShouldBe("KEINE_BEFUGNIS");
        await t.Auswaerts(db, kerstin).SuchenAsync(id, noah, Fahrtrichtung.HinUndZurueck, 1, false, false, abbruch: A);
        var v = (await t.Auswaerts(db, anna).AnsichtAsync(id, A)).Vorschlag.ShouldHaveSingleItem();
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Auswaerts(db, anna).ZuordnenAsync(v.GesuchId, v.AngebotId, A))).Grundcode.ShouldBe("EINWILLIGUNG_FEHLT");

        // Die Leitung sieht, was fehlt, und fragt höchstens einmal am Tag
        var stand = (await t.Einwilligungen(db, jonas).StandAsync(await leitung.AnsichtAsync(id, A), A)).Single(e => e.KindId == noah);
        stand.ShouldSatisfyAllConditions(s => s.Fehlt.ShouldBeTrue(), s => s.MitfahrtNoetig.ShouldBeTrue(), s => s.UebernachtungNoetig.ShouldBeTrue(), s => s.DarfIch.ShouldBeFalse());
        await t.Einwilligungen(db, jonas).AnfragenAsync(id, A);
        (await db.Q<Postausgangseintrag>().Where(p => p.Betreff == "Einwilligung für Pfingstcup").Select(p => p.EmpfaengerPersonId).Distinct().ToListAsync(A)).ShouldBe([kerstin]);
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Einwilligungen(db, jonas).AnfragenAsync(id, A))).Grundcode.ShouldBe("SCHON_GEFRAGT");

        await t.Einwilligungen(db, kerstin).SetzenAsync(noah, null, true, A);
        await t.Einwilligungen(db, kerstin).SetzenAsync(noah, id, true, A);
        (await t.Einwilligungen(db, jonas).StandAsync(await leitung.AnsichtAsync(id, A), A)).Single(e => e.KindId == noah).Fehlt.ShouldBeFalse();
        await t.Auswaerts(db, anna).ZuordnenAsync(v.GesuchId, v.AngebotId, A);
        (await t.Einwilligungen(db, kerstin).SetzenAsync(noah, null, false, A)).Meldung.ShouldContain("Eine bestätigte Mitfahrt ist gelöst");
        (await leitung.AnsichtAsync(id, A)).Gesuche.Single().Fahrer.ShouldBeNull();
        await t.Einwilligungen(db, kerstin).SetzenAsync(noah, null, true, A);

        AusschreibungsDienst Dateien(Guid person) => new(db, new FesteAusfuehrung(person), new FesteZeit(new(tag.ToDateTime(new(9, 0)), TimeSpan.Zero)), t.Auswaerts(db, person));
        var pdf = new CorePerfect.Auslagen.Belegdatei("Ausschreibung.pdf", "%PDF-1.7 Probe"u8.ToArray());
        (await Should.ThrowAsync<FachlicherFehler>(() => Dateien(anna).AblegenAsync(id, pdf, A))).Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");
        await Dateien(jonas).AblegenAsync(id, pdf, A);
        var datei = (await Dateien(anna).ListeAsync(await t.Auswaerts(db, anna).AnsichtAsync(id, A), A)).Single();
        (await Dateien(anna).OeffnenAsync(datei.Id, A)).Dateiname.ShouldBe("Ausschreibung.pdf");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dateien(lena).OeffnenAsync(datei.Id, A))).Grundcode.ShouldBe("FREMD");
        await Dateien(jonas).EntfernenAsync(datei.Id, A);

        FahrtkostenDienst Kosten(Guid person, int tage) => new(db, new FesteAusfuehrung(person), new FesteZeit(new(tag.AddDays(tage).ToDateTime(new(9, 0)), TimeSpan.Zero)), t.Auswaerts(db, person));
        (await Kosten(kerstin, 1).FuerMichAsync(id, A)).ShouldBeNull();   // fährt nicht
        (await Should.ThrowAsync<FachlicherFehler>(() => Kosten(anna, -1).EinreichenAsync(id, 84, A))).Grundcode.ShouldBe("NOCH_NICHT");
        await Kosten(anna, 1).EinreichenAsync(id, 84, A);
        (await db.Q<Domain.Finanzen.Auslage>().SingleAsync(x => x.PersonId == anna && x.Kilometer != null, A)).BetragCent.ShouldBe(2520);
        (await Should.ThrowAsync<FachlicherFehler>(() => Kosten(anna, 2).EinreichenAsync(id, 84, A))).Grundcode.ShouldBe("SCHON_EINGEREICHT");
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
            new AuswaertsEntwurf(eJugend, "X", "Y", "Z", Testdatenbank.Turniertag.AddDays(5), null, null, null, null, true), A))).Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");

        var entwurf = new AuswaertsEntwurf(eJugend, "Wiesenau-Turnier", "FC Wiesenau", "Wiesenau", Testdatenbank.Turniertag.AddDays(10),
            new TimeOnly(10, 0), "Vereinsheim 9 Uhr", "Startgeld zahlt der Verein.", "Mail an jugend@verein.example.org", null);
        // Ob der Verein schon zugesagt hat, muss die Leitung ausdrücklich sagen (FA-725)
        (await Should.ThrowAsync<FachlicherFehler>(() => leitung.AnlegenAsync(entwurf, A))).Grundcode.ShouldBe("ZUSAGE_OFFEN");
        (await Should.ThrowAsync<FachlicherFehler>(() => leitung.AnlegenAsync(entwurf with { Zugesagt = false }, A))).Grundcode.ShouldBe("ZUSAGE_OFFEN");
        (await Should.ThrowAsync<FachlicherFehler>(() => leitung.AnlegenAsync(entwurf with { Zugesagt = false, EntscheidungBis = entwurf.Datum.AddDays(1) }, A))).Grundcode.ShouldBe("ENTSCHEIDUNGSFRIST");
        var (id, _) = await leitung.AnlegenAsync(entwurf with { Zugesagt = true }, A);

        // Einladen: Mats' Eltern bekommen je eine Mail; Kinder ohne Eltern werden genannt
        var weiter = await t.Zusagen(db, jonas).EinladenAsync(eJugend, [$"a{id:N}"], null, Testdatenbank.Turniertag.AddDays(3), abbruch: A);
        weiter.Meldung.ShouldContain("Lukas Feldkamp");
        var mails = await db.Q<Postausgangseintrag>().Where(p => p.Betreff.Contains("Wiesenau-Turnier")).ToListAsync(A);
        mails.Select(m => m.EmpfaengerPersonId).ShouldBe([jonas, anna, kerstin], ignoreOrder: true);
        mails.First(m => m.EmpfaengerPersonId == kerstin).Text.ShouldContain("Fester Termin: Wir haben dem Veranstalter zugesagt.");
        mails.First(m => m.EmpfaengerPersonId == kerstin).Text.ShouldContain("Vereinsheim 9 Uhr");

        // Eltern antworten nur für eigene Kinder; Mitfahrt
        var mats = (await t.Auswaerts(db, anna).AnsichtAsync(id, A)).Teilnehmer.Single().PersonId;
        var noah = (await t.Auswaerts(db, kerstin).AnsichtAsync(id, A)).Teilnehmer.Single().PersonId;
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Antworten(db, anna).AngemeldetAsync(id, noah, Antwort.Zusage, abbruch: A))).Grundcode.ShouldBe("NICHT_EINGELADEN");
        await t.Antworten(db, anna).AngemeldetAsync(id, mats, Antwort.Zusage, abbruch: A);
        await t.Antworten(db, kerstin).AngemeldetAsync(id, noah, Antwort.Zusage, "Sitzerhöhung", A);
        await t.Auswaerts(db, anna).AnbietenAsync(id, Fahrtrichtung.HinUndZurueck, 1, 0, false, "Am Sportplatz", A);
        await t.Auswaerts(db, kerstin).SuchenAsync(id, noah, Fahrtrichtung.HinUndZurueck, 1, true, false, abbruch: A);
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
        await t.Auswaerts(db, kerstin).SuchenAsync(id, noah, Fahrtrichtung.Hin, 1, true, false, abbruch: A);
        var neu = (await t.Auswaerts(db, anna).AnsichtAsync(id, A)).Vorschlag.ShouldHaveSingleItem();
        neu.AngebotId.ShouldBe(zweites);
        (await t.Auswaerts(db, anna).ZuordnenAsync(neu.GesuchId, zweites, A)).Meldung.ShouldBe("Noah Overbeck fährt bei Anna Brinkmann mit.");

        // Absage löscht das Gesuch samt Mitfahrt
        await t.Antworten(db, kerstin).AngemeldetAsync(id, noah, Antwort.Absage, abbruch: A);
        (await leitung.AnsichtAsync(id, A)).Gesuche.ShouldBeEmpty();
        await t.Antworten(db, kerstin).AngemeldetAsync(id, noah, Antwort.Zusage, abbruch: A);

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

        // Ändern geht bis zum Beginn, wie bei jedem anderen Termin
        var beginn = new DateTimeOffset(Testdatenbank.Turniertag.AddDays(10).ToDateTime(new TimeOnly(10, 0)), Vereinszeit.Zone.GetUtcOffset(Testdatenbank.Turniertag.AddDays(10).ToDateTime(new TimeOnly(10, 0))));
        await t.Antworten(db, anna, beginn.AddMinutes(-1)).AngemeldetAsync(id, mats, Antwort.Absage, "krank", A);
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Antworten(db, anna, beginn.AddMinutes(1)).AngemeldetAsync(id, mats, Antwort.Zusage, abbruch: A))).Grundcode.ShouldBe("BEGONNEN");
    }
}
