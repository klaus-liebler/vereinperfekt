using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Erinnerungen an Umläufe, Nachweise, Pflichtstunden und Auswärtsfahrten: rechtzeitig, einmal und nur an die Richtigen.</summary>
public class FristerinnerungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static FesteZeit Um(DateOnly tag, int stunde = 10) => new(new DateTimeOffset(tag.ToDateTime(new(stunde, 0)), TimeSpan.Zero));

    private static FristerinnerungsDienst Dienst(PostgresDatenbank db, DateOnly tag, int stunde = 10) => new(db, Um(tag, stunde), new(db, new FesteAusfuehrung(null), Um(tag, stunde)));

    private static Task<List<Guid?>> PostAsync(PostgresDatenbank db, string betreff) =>
        db.Q<Postausgangseintrag>().Where(p => p.Betreff == betreff && p.Weg == Zustellweg.Mail).Select(p => p.EmpfaengerPersonId).ToListAsync(A);

    [Fact]
    public async Task Umlauf_erinnert_kurz_vor_Schluss_nur_wer_noch_nicht_abgestimmt_hat()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var tag = Testdatenbank.Turniertag;
        var vorstand = await db.Gueltig<Einheitsangaben>(tag).Where(e => e.Name == "Vorstand").Select(e => e.EinheitId).SingleAsync(A);
        var (ute, bernd) = (await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "bernd.albers"));
        BeschlussDienst Als(Guid wer) => new(db, new FesteAusfuehrung(wer), Um(tag), new(db, new FesteAusfuehrung(wer), Um(tag)));
        await Als(ute).UmlaufStartenAsync(vorstand, "Geheimer Kauf", null, tag.AddDays(7), null, A);
        await Als(ute).UmlaufAbstimmenAsync((await Als(ute).LageAsync(abbruch: A)).Umlaeufe.Single(u => u.Text == "Geheimer Kauf").Id, Optionsart.Ja, A);
        await Als(ute).UmlaufStartenAsync(vorstand, "Eilig", null, tag.AddDays(1), null, A);

        (await Dienst(db, tag).UmlaeufeAsync(A)).ShouldBe(0);                 // am Tag des Starts nie
        (await Dienst(db, tag.AddDays(5), 5).UmlaeufeAsync(A)).ShouldBe(0);   // nachts nicht
        (await Dienst(db, tag.AddDays(4)).UmlaeufeAsync(A)).ShouldBe(0);      // der eilige ist vorbei, der andere noch zu früh
        (await Dienst(db, tag.AddDays(5)).UmlaeufeAsync(A)).ShouldBe(1);
        (await Dienst(db, tag.AddDays(6)).UmlaeufeAsync(A)).ShouldBe(0);
        (await PostAsync(db, "Umlaufbeschluss: Ihre Stimme fehlt noch")).ShouldBe([bernd]);
        (await db.Q<Postausgangseintrag>().AnyAsync(p => p.Text != null && p.Text.Contains("Geheimer Kauf"), A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Nachweis_erinnert_einmal_vor_dem_Ablauf_und_nicht_nach_der_Verlaengerung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        DateOnly heute = new(2027, 3, 1);
        var (kasse, lena, mats) = (await PersonAsync(db, "bernd.albers"), await PersonAsync(db, "lena.kemper"), await db.Gueltig<Personenname>(heute).Where(n => n.Vorname == "Mats").Select(n => n.PersonId).SingleAsync(A));
        BeitragsDienst Beitrag(Guid wer, DateOnly tag) => new(db, new FesteAusfuehrung(wer), Um(tag), new(db, new FesteAusfuehrung(wer), Um(tag), new(db, new FesteAusfuehrung(wer), Um(tag))));
        await Beitrag(kasse, heute).ErmaessigungSetzenAsync(lena, Ermaessigungsart.Ausbildung, null, heute, new(2027, 5, 31), A);
        await Beitrag(kasse, heute).ErmaessigungSetzenAsync(mats, Ermaessigungsart.Haertefall, 50, heute, new(2027, 5, 31), A);

        (await Dienst(db, new(2027, 4, 30)).NachweiseAsync(A)).ShouldBe(0);
        (await Beitrag(kasse, new(2027, 4, 30)).AblaufendeNachweiseAsync(A)).Select(n => (n.PersonId, n.Bis, n.ErinnertAm)).ShouldBe([(lena, new(2027, 5, 31), null), (mats, new(2027, 5, 31), null)], ignoreOrder: true);
        (await Beitrag(lena, new(2027, 4, 30)).AblaufendeNachweiseAsync(A)).ShouldBeEmpty();   // Q-26

        // Mats ist verlängert; Lena bekommt einmal Post, ohne den Grund im Betreff
        await Beitrag(kasse, new(2027, 4, 30)).ErmaessigungSetzenAsync(mats, Ermaessigungsart.Haertefall, 50, new(2027, 6, 1), new(2028, 5, 31), A);
        (await Dienst(db, new(2027, 5, 1)).NachweiseAsync(A)).ShouldBe(1);
        (await Dienst(db, new(2027, 5, 2)).NachweiseAsync(A)).ShouldBe(0);
        (await PostAsync(db, "Ihr Vereinsbeitrag: bitte melden")).ShouldBe([lena]);
        (await Beitrag(kasse, new(2027, 5, 2)).AblaufendeNachweiseAsync(A)).ShouldHaveSingleItem().ErinnertAm.ShouldNotBeNull();

        // Der Vermerk verschwindet mit der Frist für Nachrichten
        (await Dienst(db, new(2028, 5, 30)).AlteLoeschenAsync(A)).ShouldBe(0);
        (await Dienst(db, new(2028, 6, 1)).AlteLoeschenAsync(A)).ShouldBe(1);
    }

    [Fact]
    public async Task Pflichtstunden_erinnern_im_Herbst_einmal_im_Jahr()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        DateOnly herbst = new(2028, 10, 2);
        var stand = await Stundenrechnung.RechnenAsync(db, 2028, herbst, A);
        var erwartet = stand.Konten.Values.Count(k => k.Fehlend > 0 && !stand.Unbestaetigt.Contains(k.PersonId));
        erwartet.ShouldBeGreaterThan(0);

        (await Dienst(db, new(2028, 9, 30)).PflichtstundenAsync(A)).ShouldBe(0);
        (await Dienst(db, herbst).PflichtstundenAsync(A)).ShouldBe(erwartet);
        (await Dienst(db, herbst.AddDays(1)).PflichtstundenAsync(A)).ShouldBe(0);
        (await PostAsync(db, "Arbeitseinsätze 2028")).ShouldNotBeEmpty();
        (await Dienst(db, new(2028, 12, 1)).PflichtstundenAsync(A)).ShouldBe(0);
        (await Dienst(db, new(2029, 10, 2)).PflichtstundenAsync(A)).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Auswaertsfahrt_erinnert_am_Vortag_mit_Mitfahrt_und_nach_dem_Verlegen_neu()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna, kerstin) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "anna.brinkmann"), await PersonAsync(db, "kerstin.overbeck"));
        var leitung = t.Auswaerts(db, jonas);
        var gruppe = (await leitung.MannschaftenZumLeitenAsync(A)).Single(e => e.Name == "Fußball E-Jugend").EinheitId;
        var tag = Testdatenbank.Turniertag.AddDays(23);
        var (id, _) = await leitung.AnlegenAsync(new AuswaertsEntwurf(gruppe, "Herbstcup", "FC Wiesenau", "Wiesenau", tag, new TimeOnly(10, 0), "Vereinsheim 8:15 Uhr", null, null, true), A);
        await t.Zusagen(db, jonas).EinladenAsync(gruppe, [$"a{id:N}"], null, tag.AddDays(-5), abbruch: A);
        var noah = (await t.Auswaerts(db, kerstin).AnsichtAsync(id, A)).Teilnehmer.Single().PersonId;
        await t.Antworten(db, kerstin).AngemeldetAsync(id, noah, Antwort.Zusage, abbruch: A);
        await t.Auswaerts(db, anna).AnbietenAsync(id, Fahrtrichtung.HinUndZurueck, 2, 0, false, "Marktplatz 8 Uhr", A);
        await t.Einwilligungen(db, kerstin).SetzenAsync(noah, null, true, A);
        await t.Auswaerts(db, kerstin).SuchenAsync(id, noah, Fahrtrichtung.HinUndZurueck, 1, false, false, abbruch: A);
        var v = (await t.Auswaerts(db, anna).AnsichtAsync(id, A)).Vorschlag.ShouldHaveSingleItem();
        await t.Auswaerts(db, anna).ZuordnenAsync(v.GesuchId, v.AngebotId, A);

        (await Dienst(db, tag.AddDays(-2)).FahrtenAsync(A)).ShouldBe(0);
        (await Dienst(db, tag.AddDays(-1)).FahrtenAsync(A)).ShouldBeGreaterThanOrEqualTo(2);
        (await Dienst(db, tag.AddDays(-1), 11).FahrtenAsync(A)).ShouldBe(0);
        var text = await db.Q<Postausgangseintrag>().Where(p => p.Betreff == "Morgen: Herbstcup" && p.EmpfaengerPersonId == kerstin && p.Weg == Zustellweg.Mail).Select(p => p.Text).SingleAsync(A);
        text.ShouldNotBeNull().ShouldSatisfyAllConditions(x => x.ShouldContain("Treffpunkt: Vereinsheim 8:15 Uhr."), x => x.ShouldContain("bei Anna Brinkmann, Abfahrt: Marktplatz 8 Uhr."));
        (await db.Q<Postausgangseintrag>().Where(p => p.Betreff == "Morgen fahren Sie: Herbstcup" && p.Weg == Zustellweg.Mail).Select(p => p.Text).SingleAsync(A)).ShouldNotBeNull().ShouldContain("fährt 1 Person mit");

        // Um eine Woche verlegt: am neuen Vortag noch einmal
        var teilnahme = await db.Q<Auswaertsteilnahme>().SingleAsync(x => x.Id == id, A);
        await db.Q<Veranstaltung>().Where(x => x.Id == teilnahme.VeranstaltungId).ExecuteUpdateAsync(x => x.SetProperty(y => y.ErsterTag, tag.AddDays(7)), A);
        db.ChangeTracker.Clear();
        (await Dienst(db, tag.AddDays(6)).FahrtenAsync(A)).ShouldBeGreaterThan(0);
    }
}
