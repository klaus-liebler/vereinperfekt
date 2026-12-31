using Microsoft.EntityFrameworkCore;
using Shouldly;
using VereinPerfekt.Application.Karten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Veranstaltungen über mehrere Tage mit Teilen verschiedener Art (UC-1414, FA-1420): Jede Frist zählt ab dem Tag des Teils, Listen und Absagen ab dem letzten Tag.</summary>
public class MehrtaegigTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;
    private static readonly DateOnly Freitag = Heute.AddDays(62);
    private static readonly DateOnly Sonntag = Freitag.AddDays(2);

    private sealed record Dienste(Guid Ich, VeranstaltungsDienst V, VersammlungsDienst Sitzung, AufgabenDienst A, SchichtDienst S, AssistentDienst Assistent, DuplizierDienst D, LaufDienst L, KartenDienst K,
        TurnierDienst T, ReservierungsDienst R, GastserviceDienst G, SitzungsDienst Sitzungstag, FesteAusfuehrung Wer, FesteZeit Zeit);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> VereinAsync(PostgresDatenbank db) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);

    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string? kennung = "ute.hoffmann", DateOnly? tag = null, int stunde = 9)
    {
        Guid? person = kennung is null ? null : await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(new DateTimeOffset((tag ?? Heute).ToDateTime(new(stunde, 0)), TimeSpan.Zero)));
        var post = new Postausgang(db, wer, zeit);
        var turniere = new TurnierDienst(db, wer, zeit, new Turnierereignisse(), Testdatenbank.Feldschutz);
        var v = new VeranstaltungsDienst(db, wer, zeit, turniere, post);
        var sitzung = new VersammlungsDienst(db, wer, zeit, post, new PdfErzeuger());
        var schichten = new SchichtDienst(db, wer, zeit, v, t.Auswaerts(db, person, zeit.GetUtcNow()), post, Testdatenbank.Feldschutz, new("https://verein.example.org"));
        var (l, k, raeume) = (new LaufDienst(db, wer, zeit, v, new()), new KartenDienst(db, wer, zeit, v), new RaumDienst(db, wer, zeit));
        return new(person ?? Guid.Empty, v, sitzung, new(db, wer, zeit, v, post), schichten, new(db, wer, zeit, v, sitzung, schichten, new(db, wer, zeit, v), turniere, l, k),
            new(db, wer, zeit, v, Testdatenbank.Feldschutz), l, k, turniere, new(db, wer, zeit, raeume, new(db, wer, zeit, raeume), post, v), new(db, wer, zeit, v),
            new(db, wer, zeit, new Versammlungsereignisse(), new(db, Testdatenbank.Feldschutz)), wer, zeit);
    }

    /// <summary>Freitag Konzert, Samstag Turnier, Führung mit Anmeldung und Lauf, Sonntag Versammlung an einem anderen Ort.</summary>
    private static async Task<Guid> TagungAsync(PostgresDatenbank db, Dienste d, DateOnly? ab = null) =>
        (await d.Assistent.AnlegenAsync(new("mehrtaegig", new(await VereinAsync(db), "Vereinstage", "Stadion", ab ?? Freitag, new(17, 0), null, 3), Teile:
        [
            new(Teilart.Konzert, "Eröffnungskonzert", 0, new(19, 30), new(21, 30)), new(Teilart.Turnier, "Jubiläumsspiel", 1, new(11, 0)),
            new(Teilart.Fuehrung, "Technikführung", 1, new(15, 0), new(16, 30), "Haupttribüne", 20), new(Teilart.Lauf, "Stadionlauf", 1, null),
            new(Teilart.Versammlung, "Vereinsforum", 2, new(11, 0), null, "Vereinsheim"),
        ]), A)).Id;

    [Fact]
    public async Task Assistent_legt_alle_Teile_an_ihren_Tagen_an_und_nennt_was_noch_fehlt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        var id = await TagungAsync(db, ute);
        var a = await ute.V.AnsichtAsync(id, A);
        (a.Bis, a.Mehrtaegig).ShouldBe((Sonntag, true));
        a.Programmtage.Select(x => (x.Tag, string.Join(", ", x.Teile.Select(p => $"{p.Art}: {p.Titel}")))).ShouldBe(
        [
            (Freitag, "Konzert: Eröffnungskonzert"),
            (Freitag.AddDays(1), "Turnier: Jubiläumsspiel, Sonstiges: Technikführung, Kartenverkauf: Technikführung, Lauf: Stadionlauf"),
            (Sonntag, "Versammlung: Vereinsforum"),
        ], ignoreOrder: false);
        a.Programm.Single(p => p.Titel == "Vereinsforum").Ort.ShouldBe("Vereinsheim");
        a.Programm.Single(p => p.Titel == "Jubiläumsspiel").Ort.ShouldBeNull();

        // Auskunft und Bewirtung an jedem Tag, Aufbau am ersten, Abbau am letzten
        (await ute.S.PlanAsync(id, A)).Schichten.GroupBy(s => s.Angaben.Titel).ToDictionary(g => g.Key, g => string.Join(",", g.Select(s => s.Angaben.Tagversatz)))
            .ShouldBe(new Dictionary<string, string> { ["Aufbau"] = "0", ["Anmeldung und Auskunft"] = "0,1,2", ["Bewirtung"] = "0,1,2", ["Abbau"] = "2" }, ignoreOrder: true);

        // Schlägt ein Teil fehl, entsteht nichts
        var verein = await VereinAsync(db);
        (await GrundcodeAsync(() => ute.Assistent.AnlegenAsync(new("mehrtaegig", new(verein, "Halbes", "Stadion", Freitag, null, null, 2), Teile: [new(Teilart.Konzert, "Konzert", 0, null), new(Teilart.Vortrag, "Zu spät", 2, null)]), A))).ShouldBe("TAG_AUSSERHALB");
        (await db.Q<Veranstaltung>().AnyAsync(v => v.Name == "Halbes", A)).ShouldBeFalse();

        // Der Lauf öffnet nicht mit dem Platzhaltertext
        var lauf = await db.Q<Lauf>().Where(l => l.VeranstaltungId == id).Select(l => l.Id).SingleAsync(A);
        await ute.L.WettbewerbSpeichernAsync(lauf, null, new("5 km", new(9, 30), null, 1, 99, null, null, true, null, null, []), A);
        var angaben = (await ute.L.AnsichtAsync(lauf, A)).Angaben;
        (await GrundcodeAsync(() => ute.L.AendernAsync(lauf, angaben with { MeldungAb = ute.Zeit.GetUtcNow() }, A))).ShouldBe("AUSSCHREIBUNG_FEHLT");
        (await ute.V.AnsichtAsync(id, A)).Programm.Single(p => p.Titel == "Stadionlauf").Beginn.ShouldBe(new(9, 30));
    }

    [Fact]
    public async Task Versammlung_am_dritten_Tag_zaehlt_Fristen_und_Einlass_ab_ihrem_Tag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        var id = await TagungAsync(db, ute);
        var versammlung = await db.Q<Versammlung>().Where(s => s.VeranstaltungId == id).Select(s => s.Id).SingleAsync(A);
        var ansicht = await ute.Sitzung.AnsichtAsync(versammlung, A);
        (ansicht.Angaben.Datum, ansicht.Angaben.Name, ansicht.Angaben.Ort).ShouldBe((Sonntag, "Vereinsforum", "Vereinsheim"));

        // Dieselben Fristen wie eine eintägige Versammlung am Sonntag
        var (einzeln, _) = await ute.Sitzung.AnlegenAsync(new(await VereinAsync(db), "Zum Vergleich", Sonntag, new(11, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        var vergleich = await ute.Sitzung.AnsichtAsync(einzeln, A);
        (ansicht.LetzterEinladungstag, ansicht.LetzterAntragstag).ShouldBe((vergleich.LetzterEinladungstag, vergleich.LetzterAntragstag));

        // Am letzten Ladungstag des Sonntags noch rechtzeitig, einen Tag später nicht mehr
        await (await AlsAsync(db, tag: ansicht.LetzterEinladungstag)).Sitzung.EinladenAsync(versammlung, null, A);
        (await ute.Sitzung.AnsichtAsync(versammlung, A)).Einladungen.Single().Rechtzeitig.ShouldBeTrue();
        var zuSpaet = await AlsAsync(db, tag: ansicht.LetzterEinladungstag.AddDays(1));
        (await GrundcodeAsync(() => zuSpaet.Sitzung.EinladenAsync(versammlung, null, A))).ShouldBe("LADUNGSFRIST");
        await zuSpaet.Sitzung.EinladenAsync(einzeln, "Kurzfristig nötig", A);
        (await ute.Sitzung.AnsichtAsync(einzeln, A)).Einladungen.Single().Rechtzeitig.ShouldBeFalse();
        (await db.Q<Postausgangseintrag>().AsNoTracking().Where(p => p.Betreff != null && p.Betreff.Contains("Vereinsforum")).Select(p => p.Text).FirstAsync(A)).ShouldContain("Tag: Sonntag, 26. Juli 2026");

        (await GrundcodeAsync(async () => await (await AlsAsync(db, tag: Freitag)).Sitzungstag.EinlassOeffnenAsync(versammlung, A))).ShouldBe("NICHT_HEUTE");
        await (await AlsAsync(db, tag: Sonntag)).Sitzungstag.EinlassOeffnenAsync(versammlung, A);
    }

    [Fact]
    public async Task Verlegen_nimmt_Programm_und_Fristen_mit_und_verlangt_bei_der_Versammlung_einen_Nachtrag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        // Von Mitte Oktober ans Wochenende der Zeitumstellung (25.10.2026): Uhrzeiten bleiben Ortszeit
        var (alt, neu) = (new DateOnly(2026, 10, 16), new DateOnly(2026, 10, 24));
        var id = await TagungAsync(db, ute, alt);
        var karten = await db.Q<Kartenverkauf>().SingleAsync(k => k.VeranstaltungId == id, A);
        var lauf = await db.Q<Lauf>().SingleAsync(l => l.VeranstaltungId == id, A);
        Vereinszeit.Lokal(karten.VerkaufBis).ShouldBe(alt.AddDays(1).ToDateTime(new(15, 0)));
        await ute.Sitzung.EinladenAsync(await db.Q<Versammlung>().Where(s => s.VeranstaltungId == id).Select(s => s.Id).SingleAsync(A), null, A);

        ute = await AlsAsync(db, stunde: 10);
        var a = await ute.V.AnsichtAsync(id, A);
        var schritte = await ute.V.AendernAsync(id, a.Angaben with { Datum = neu }, A);
        schritte.Meldung.ShouldContain("24.–26.10.2026");
        schritte.Meldung.ShouldContain("Nachtrag");
        var danach = await ute.V.AnsichtAsync(id, A);
        danach.Programm.Select(p => (p.Titel, p.Tag.AddDays(-8), p.Beginn)).ShouldBe(a.Programm.Select(p => (p.Titel, p.Tag, p.Beginn)));
        await db.Entry(karten).ReloadAsync(A);
        await db.Entry(lauf).ReloadAsync(A);
        Vereinszeit.Lokal(karten.VerkaufBis).ShouldBe(neu.AddDays(1).ToDateTime(new(15, 0)));   // Sonntag nach der Umstellung, weiter 15 Uhr
        Vereinszeit.Lokal(lauf.Meldeschluss).ShouldBe(neu.ToDateTime(new(20, 0)));
        (await ute.Sitzung.AnsichtAsync(danach.Programm.Single(p => p.Titel == "Vereinsforum").Id, A)).Geaendert.ShouldBeTrue();

        // Nur ein Text ohne Folgen für die Versammlung: kein Nachtrag
        (await ute.V.AendernAsync(id, danach.Angaben with { Barrierefreiheit = "Aufzug am Eingang" }, A)).Meldung.ShouldNotContain("Nachtrag");
    }

    [Fact]
    public async Task Verkuerzen_geht_erst_wenn_der_wegfallende_Tag_leer_ist_und_sagt_was_dort_liegt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        var verein = await VereinAsync(db);
        var id = (await ute.V.AnlegenAsync(new(verein, "Kurztagung", "Stadion", Freitag, null, null, 3), A)).Id;
        await ute.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Sonstiges, "Ausklang", new(12, 0), null, null, 2), A);
        await ute.S.AnlegenAsync(id, new("Abbau", 2, new(14, 0), new(17, 0), null, 2, null, null, null), A);
        await ute.S.AnlegenAsync(id, new("Rückgabe der Zelte", 3, new(9, 0), new(10, 0), null, 1, null, null, null), A);   // am Tag danach
        var raum = await db.Gueltig<Raumangaben>(Heute).Where(r => r.Name == "Kunstrasenplatz").Select(r => r.RaumId).FirstAsync(A);
        await ute.R.ReservierenAsync(raum, Freitag.ToDateTime(new(8, 0)), Sonntag.ToDateTime(new(18, 0)), "Tagung", veranstaltung: id, abbruch: A);

        var angaben = (await ute.V.AnsichtAsync(id, A)).Angaben;
        var fehler = await Should.ThrowAsync<FachlicherFehler>(() => ute.V.AendernAsync(id, angaben with { Tage = 2 }, A));
        fehler.Grundcode.ShouldBe("TAGE_BELEGT");
        foreach (var was in new[] { "„Ausklang“", "Schicht „Abbau“", "ein reservierter Raum", $"{Sonntag:dd.MM.}" })
        {
            fehler.Message.ShouldContain(was);
        }

        fehler.Message.ShouldNotContain("Zelte");
        await ute.V.ProgrammpunktEntfernenAsync((await ute.V.AnsichtAsync(id, A)).Programm.Single().Id, A);
        await ute.S.StreichenAsync((await ute.S.PlanAsync(id, A)).Schichten.Single(s => s.Angaben.Titel == "Abbau").Id, A);
        await ute.R.AufhebenAsync(await db.Q<Raumreservierung>().Where(r => r.VeranstaltungId == id).Select(r => r.Id).SingleAsync(A), null, A);
        await ute.V.AendernAsync(id, angaben with { Tage = 2 }, A);
        (await ute.V.AnsichtAsync(id, A)).Bis.ShouldBe(Freitag.AddDays(1));

        (await GrundcodeAsync(() => ute.V.AendernAsync(id, angaben with { Tage = 0 }, A))).ShouldBe("DAUER_UNGUELTIG");
        (await GrundcodeAsync(() => ute.V.AendernAsync(id, angaben with { Tage = 32 }, A))).ShouldBe("DAUER_UNGUELTIG");
    }

    [Fact]
    public async Task Duplizieren_ueber_den_Jahreswechsel_behaelt_Tage_und_Uhrzeiten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        var id = await TagungAsync(db, ute);
        var start = new DateOnly(2026, 12, 30);
        var kopie = (await ute.D.DuplizierenAsync(id, "Neujahrstage", start, A)).Id;
        var a = await ute.V.AnsichtAsync(kopie, A);
        (a.Angaben.Tage, a.Bis).ShouldBe((3, new DateOnly(2027, 1, 1)));
        a.Programm.Single(p => p.Titel == "Technikführung" && p.Eigen is not null).ShouldSatisfyAllConditions(p => p.Tag.ShouldBe(new(2026, 12, 31)), p => p.Ort.ShouldBe("Haupttribüne"));
        var karten = await db.Q<Kartenverkauf>().AsNoTracking().SingleAsync(k => k.VeranstaltungId == kopie, A);
        Vereinszeit.Lokal(karten.VerkaufBis).ShouldBe(new(2026, 12, 31, 15, 0, 0));   // im Sommer angelegt, im Winter dieselbe Uhrzeit
        (await ute.S.PlanAsync(kopie, A)).Schichten.Max(s => DateOnly.FromDateTime(s.Von)).ShouldBe(new(2027, 1, 1));
        (await ute.V.ListeAsync(A)).Kommende.Single(z => z.Id == kopie).Zeitraum.ShouldBe("30.12.2026–01.01.2027");
    }

    [Fact]
    public async Task Bis_zum_letzten_Tag_ist_die_Veranstaltung_kommend_absagbar_und_im_Service()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        var id = await TagungAsync(db, ute);
        var sonntags = await AlsAsync(db, tag: Sonntag);
        (await sonntags.V.ListeAsync(A)).Kommende.ShouldContain(z => z.Id == id);
        (await sonntags.V.AnsichtAsync(id, A)).Absagen.Grundcode.ShouldBe("VERSAMMLUNG");   // nicht „vorbei“
        var schlicht = (await ute.V.AnlegenAsync(new(await VereinAsync(db), "Zeltlager", "Stadion", Freitag, null, null, 3), A)).Id;
        (await sonntags.V.AnsichtAsync(schlicht, A)).Absagen.Erlaubt.ShouldBeTrue();
        // Unterwegs lässt sich ändern, was nicht den Beginn verschiebt
        var angaben = (await sonntags.V.AnsichtAsync(id, A)).Angaben;
        await sonntags.V.AendernAsync(id, angaben with { Barrierefreiheit = "Ruheraum in der Geschäftsstelle" }, A);
        (await GrundcodeAsync(() => sonntags.V.AendernAsync(id, angaben with { Datum = Sonntag }, A))).ShouldBe("BEGONNEN");
        var montags = await AlsAsync(db, tag: Sonntag.AddDays(1));
        (await montags.V.ListeAsync(A)).Vergangene.ShouldContain(z => z.Id == id);
        (await montags.V.AnsichtAsync(id, A)).Absagen.Grundcode.ShouldBe("VORBEI");

        // Öffentlich: Programm ohne Versammlung, die Führung einmal und mit Verweis zur Anmeldung
        var code = LiveVerteiler.Code(id);
        var seite = (await (await AlsAsync(db, null, Sonntag)).G.SeiteAsync(code, A)).ShouldNotBeNull();
        seite.Programm.Select(p => p.Titel).ShouldBe(["Eröffnungskonzert", "Jubiläumsspiel", "Technikführung", "Stadionlauf"]);
        seite.Programm.Single(p => p.Titel == "Technikführung").Link.ShouldNotBeNull().ShouldStartWith("karten/");
        (await (await AlsAsync(db, null, Sonntag.AddDays(2))).G.SeiteAsync(code, A)).ShouldBeNull();
    }

    [Fact]
    public async Task Schicht_am_dritten_Tag_erinnert_am_Vortag_und_prueft_das_Alter_an_ihrem_Tag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        var id = (await ute.V.AnlegenAsync(new(await VereinAsync(db), "Helfertage", "Stadion", Freitag, null, null, 3), A)).Id;
        await ute.S.AnlegenAsync(id, new("Getränke am Sonntag", 2, new(10, 0), new(13, 0), null, 2, 18, null, null), A);
        var schicht = (await ute.S.PlanAsync(id, A)).Schichten.Single();
        DateOnly.FromDateTime(schicht.Von).ShouldBe(Sonntag);
        await ute.S.EintragenAsync(schicht.Id, ute.Ich, A);
        Task<int> ErinnertAsync() => db.Q<Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == ute.Ich && p.Text != null && p.Text.Contains("Getränke am Sonntag"), A);
        var vorher = await ErinnertAsync();
        await (await AlsAsync(db, tag: Freitag.AddDays(-1), stunde: 15)).S.ErinnernAsync(A);   // Vortag der Veranstaltung: noch nicht
        (await ErinnertAsync()).ShouldBe(vorher);
        await (await AlsAsync(db, tag: Sonntag.AddDays(-1), stunde: 15)).S.ErinnernAsync(A);
        (await ErinnertAsync()).ShouldBeGreaterThan(vorher);

        // Wer am Sonntag 18 wird, darf; einen Tag jünger nicht
        var anna = await AlsAsync(db, "anna.brinkmann");
        var kind = await db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == "Mats").Select(n => n.PersonId).FirstAsync(A);
        async Task GeborenAsync(DateOnly tag) => await db.Q<Personenkern>().Where(p => p.PersonId == kind).ExecuteUpdateAsync(s => s.SetProperty(p => p.Geburtsdatum, tag), A);
        await GeborenAsync(Sonntag.AddDays(1).AddYears(-18));
        (await GrundcodeAsync(() => anna.S.EintragenAsync(schicht.Id, kind, A))).ShouldBe("ZU_JUNG");
        await GeborenAsync(Sonntag.AddYears(-18));
        db.NeuBeginnen();
        await anna.S.EintragenAsync(schicht.Id, kind, A);
    }

    [Fact]
    public async Task Karten_Lauf_und_Aufgaben_rechnen_mit_dem_richtigen_Tag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        var id = await TagungAsync(db, ute);
        var samstag = Freitag.AddDays(1);
        var karten = await db.Q<Kartenverkauf>().Where(k => k.VeranstaltungId == id).Select(k => k.Id).SingleAsync(A);
        var k = await ute.K.AnsichtAsync(karten, A);
        (k.Datum, k.Ort, k.Angaben.Kontingent, k.Preise.Single().BetragCent).ShouldBe((samstag, "Haupttribüne", 20, 0));
        // Verkaufsende am Freitagabend geht, nach Beginn am Samstag nicht
        await ute.K.AendernAsync(karten, k.Angaben with { VerkaufAb = ute.Zeit.GetUtcNow(), VerkaufBis = Vereinszeit.Zeitpunkt(Freitag.ToDateTime(new(22, 0))) }, A);
        (await GrundcodeAsync(() => ute.K.AendernAsync(karten, k.Angaben with { VerkaufBis = Vereinszeit.Zeitpunkt(samstag.ToDateTime(new(15, 1))) }, A))).ShouldNotBeNullOrEmpty();

        var lauf = await db.Q<Lauf>().Where(l => l.VeranstaltungId == id).Select(l => l.Id).SingleAsync(A);
        var l = await ute.L.AnsichtAsync(lauf, A);
        l.Datum.ShouldBe(samstag);
        await ute.L.AendernAsync(lauf, l.Angaben with { Meldeschluss = Vereinszeit.Zeitpunkt(samstag.ToDateTime(new(8, 0))) }, A);
        (await GrundcodeAsync(() => ute.L.AendernAsync(lauf, l.Angaben with { Meldeschluss = Vereinszeit.Zeitpunkt(Sonntag.ToDateTime(new(8, 0))) }, A))).ShouldBe("MELDESCHLUSS");
        (await GrundcodeAsync(() => ute.L.AendernAsync(lauf, l.Angaben with { Tagversatz = 3 }, A))).ShouldBe("TAG_AUSSERHALB");

        // Checkliste zählt ab dem ersten Tag
        await ute.A.AnlegenAsync(new(id, null, Veranstaltungsebene.Organisation, "Schlüssel holen", -1, null, null, null), A);
        (await ute.A.ChecklisteAsync(id, A)).Zeilen.Single(z => z.Angaben.Text == "Schlüssel holen").Frist.ShouldBe(Freitag.AddDays(-1));

        // Turnier: Ansicht, Plan und Live am Samstag; auf den Sonntag verschieben
        var turnier = await db.Q<Domain.Turniere.Turnier>().Where(x => x.VeranstaltungId == id).Select(x => x.Id).SingleAsync(A);
        (await ute.T.AnsichtAsync(turnier, A)).ShouldNotBeNull().Datum.ShouldBe(samstag);
        await ute.T.PlanAendernAsync(turnier, (await ute.T.PlanAsync(turnier, A)) with { Tagversatz = 2 }, A);
        (await ute.T.AnsichtAsync(turnier, A)).ShouldNotBeNull().Datum.ShouldBe(Sonntag);
    }

    [Fact]
    public async Task Heute_zeigt_jeden_Teil_an_seinem_Tag_und_das_Kalenderabo_den_Zeitraum()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db);
        var id = await TagungAsync(db, ute);
        var versammlung = await db.Q<Versammlung>().Where(s => s.VeranstaltungId == id).Select(s => s.Id).SingleAsync(A);
        await ute.Sitzung.EinladenAsync(versammlung, null, A);
        var (sa, zeit) = (await AlsAsync(db, tag: Freitag.AddDays(1)), new FesteZeit(new DateTimeOffset(Freitag.AddDays(1).ToDateTime(new(9, 0)), TimeSpan.Zero)));
        var heute = new HeuteDienst(db, sa.Wer, zeit, t.Auswaerts(db, sa.Ich, zeit.GetUtcNow()), t.Dienst(db, sa.Ich, Freitag.AddDays(1)), new(db, sa.Wer, zeit, new Turnierereignisse()), sa.A, new(db, sa.Wer, zeit, new(db, sa.Wer, zeit)), new(db, sa.Wer, zeit));
        var termine = (await heute.AnsichtAsync(A)).Termine;
        termine.Single(x => x.Id == versammlung).Datum.ShouldBe(Sonntag);

        var abo = new KalenderaboDienst(db, sa.Wer, zeit, heute);
        var code = (await abo.ErzeugenAsync(A)).Wert;
        var datei = (await abo.DateiAsync(code, "https://verein.example.org", A)).ShouldNotBeNull();
        datei.ShouldContain("Vereinsforum");
    }
}
