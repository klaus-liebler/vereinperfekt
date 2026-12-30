using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Checklisten-Vorlagen und „Duplizieren ohne Live-Daten“ (UC-1406, UC-1407, FA-1405 bis FA-1407, FA-1411, FA-1412).</summary>
public class DuplizierTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly FesteZeit Zeit = new(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero));

    private sealed record Dienste(Guid Ich, VeranstaltungsDienst V, AufgabenDienst A, SchichtDienst S, VorlagenDienst Vorlagen, DuplizierDienst D, TurnierDienst T, VersammlungsDienst Sitzung);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string kennung)
    {
        var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var wer = new FesteAusfuehrung(person);
        var (post, turniere) = (new Postausgang(db, wer, Zeit), t.Turniere(db, person));
        var v = new VeranstaltungsDienst(db, wer, Zeit, turniere, post);
        return new(person, v, new(db, wer, Zeit, v, post), new(db, wer, Zeit, v, t.Auswaerts(db, person, Zeit.GetUtcNow()), post, Testdatenbank.Feldschutz, new("https://verein.example.org")), new(db, wer, Zeit, v), new(db, wer, Zeit, v, Testdatenbank.Feldschutz), turniere, new(db, wer, Zeit, post, new PdfErzeuger()));
    }

    private static Aufgabenentwurf Aufgabe(Guid id, string text, int? tage = null, DateOnly? fest = null, Rolle? rolle = null, Guid? person = null, Guid? punkt = null) =>
        new(id, punkt, Veranstaltungsebene.Organisation, text, tage, fest, rolle, person);

    [Fact]
    public async Task Vergleich_mit_dem_letzten_Mal_zeigt_jeder_Rolle_nur_ihre_Zahlen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var fest = await db.Q<Veranstaltung>().SingleAsync(v => v.Name == "Sommerfest", A);
        async Task<Veranstaltungsvergleich?> Als(string kennung, Guid id)
        {
            var d = await AlsAsync(db, kennung);
            var wer = new FesteAusfuehrung(d.Ich);
            return await new VergleichsDienst(db, Zeit, d.V, new(db, wer, Zeit, new BeschlussDienst(db, wer, Zeit, new Postausgang(db, wer, Zeit)), [])).VergleichAsync(id, A);
        }

        var ute = (await Als("ute.hoffmann", fest.Id)).ShouldNotBeNull();   // Vorstand: Leitung und Finanzen
        ute.VeranstaltungId.ShouldBe(fest.VorbildveranstaltungId!.Value);
        ute.Vorbei.ShouldBeFalse();
        Vergleichszeile Z(Veranstaltungsvergleich v, string was) => v.Zeilen.Single(z => z.Was == was);
        Z(ute, "Helferinnen und Helfer").ShouldSatisfyAllConditions(z => (z.Diesmal, z.Zuletzt).ShouldBe((4, 4)), z => z.Unterschiedstext.ShouldBe("gleich"));
        Z(ute, "Bestätigte Helferstunden").ShouldSatisfyAllConditions(z => z.Text(z.Zuletzt).ShouldBe("21 Std."), z => z.Unterschied.ShouldBeNull());
        Z(ute, "Einnahmen").ShouldSatisfyAllConditions(z => (z.Plan, z.Diesmal, z.Zuletzt).ShouldBe((1400_00, 0, 1186_50)), z => z.Unterschied.ShouldBe(-1186_50));
        Z(ute, "Ausgaben").ShouldSatisfyAllConditions(z => (z.Plan, z.Zuletzt).ShouldBe((900_00, 487_20)));
        ute.Zeilen.ShouldNotContain(z => z.Was == "Verkaufte Karten");   // beide Male nichts

        (await Als("anna.brinkmann", fest.Id))!.Zeilen.ShouldAllBe(z => z.Art != Vergleichsart.Geld);   // leitet, sieht aber kein Geld
        (await Als("bernd.albers", fest.Id))!.Zeilen.ShouldAllBe(z => z.Art == Vergleichsart.Geld);
        (await Als("nina.rolfes", fest.Id)).ShouldBeNull();
        (await Als("ute.hoffmann", fest.VorbildveranstaltungId.Value)).ShouldBeNull();   // kein Vorbild
    }

    [Fact]
    public async Task Struktur_kommt_mit_Personen_nur_als_Vorschlag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna, lena) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"), await AlsAsync(db, "lena.kemper"));
        var tag = Heute.AddDays(40);
        var id = (await jonas.V.AnlegenAsync(new(await EinheitAsync(db, "SC26 Greven"), "Dorffest 2026", "Festplatz", tag, new(14, 0)), A)).Id;
        await jonas.V.LeitungBenennenAsync(id, anna.Ich, A);
        await jonas.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Konzert, "Band", new(18, 0), null, "Bühne"), A);
        await jonas.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Sonstiges, "Gestrichenes", null, null, null), A);
        var programm = (await jonas.V.AnsichtAsync(id, A)).Programm;
        await jonas.V.ProgrammpunktEntfernenAsync(programm.Single(p => p.Titel == "Gestrichenes").Id, A);
        await jonas.A.AnlegenAsync(Aufgabe(id, "Technik", -14, person: lena.Ich, punkt: programm.Single(p => p.Titel == "Band").Id), A);
        await jonas.A.AnlegenAsync(Aufgabe(id, "Genehmigung", fest: tag.AddDays(-30), rolle: Rolle.Geschaeftsfuehrung), A);
        await jonas.A.ErledigtAsync((await jonas.A.ChecklisteAsync(id, A)).Zeilen[1].Id, true, A);
        await jonas.S.AnlegenAsync(id, new("Grill", 0, new(14, 0), new(17, 0), null, 2, 16, Qualifikation.Hygienebelehrung, "Schürze"), A);
        await lena.S.EintragenAsync((await lena.S.PlanAsync(id, A)).Schichten[0].Id, lena.Ich, A);
        await jonas.Vorlagen.AusVeranstaltungAsync(id, null, "Dorffest Vorlage", A);

        (await GrundcodeAsync(() => lena.D.DuplizierenAsync(id, "Dorffest", tag.AddDays(364), A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        (await GrundcodeAsync(() => anna.D.DuplizierenAsync(id, "Dorffest", tag.AddDays(364), A))).ShouldBe("NICHT_ANLEGEN");   // leitet mit, darf aber nichts anlegen
        (await GrundcodeAsync(() => jonas.D.DuplizierenAsync(id, "Dorffest", Heute.AddDays(-1), A))).ShouldBe("TAG_UNGUELTIG");
        var neu = (await jonas.D.DuplizierenAsync(id, "Dorffest 2027", tag.AddDays(365), A)).Id;

        var a = await jonas.V.AnsichtAsync(neu, A);
        (a.Angaben.Name, a.Angaben.Ort, a.Angaben.Beginn, a.Angaben.Datum).ShouldBe(("Dorffest 2027", "Festplatz", new TimeOnly(14, 0), tag.AddDays(365)));
        a.Leitung.ShouldBeEmpty();
        var band = a.Programm.ShouldHaveSingleItem();
        (band.Titel, band.Ort).ShouldBe(("Band", "Bühne"));
        var liste = (await jonas.A.ChecklisteAsync(neu, A)).Zeilen;
        liste.Select(z => (z.Angaben.Text, z.Frist, z.Punkt, z.Angaben.PersonId, z.Erledigt)).ShouldBe(
            [("Technik", tag.AddDays(351), "Band", null, false), ("Genehmigung", tag.AddDays(335), null, null, false)]);
        var schicht = (await jonas.S.PlanAsync(neu, A)).Schichten.ShouldHaveSingleItem();
        (schicht.Besetzt, schicht.Angaben.Mindestalter, schicht.Angaben.Bemerkung).ShouldBe((0, 16, "Schürze"));
        (await db.Q<Schichtzusage>().CountAsync(z => z.SchichtId == schicht.Id, A)).ShouldBe(0);
        (await jonas.S.PlanAsync(id, A)).Schichten[0].Besetzt.ShouldBe(1);   // das Vorbild bleibt unberührt

        // Vorschläge „wie im Vorjahr“ gelten erst nach Bestätigung
        var vorjahr = (await jonas.D.VorjahrAsync(neu, A)).ShouldNotBeNull();
        vorjahr.Leitung.ShouldHaveSingleItem().Id.ShouldBe(anna.Ich);
        (vorjahr.Aufgaben.ShouldHaveSingleItem().Person.Id, vorjahr.Helfer).ShouldBe((lena.Ich, 1));
        vorjahr.Hinweise.ShouldContain(h => h.Text.Contains("liegt auf einem"));   // 365 Tage später ist ein anderer Wochentag
        (await jonas.D.VorjahrAsync(id, A)).ShouldBeNull();
        (await lena.D.VorjahrAsync(neu, A)).ShouldBeNull();
        (await lena.A.KorbAsync(A)).Meine.ShouldNotContain(z => z.Angaben.VeranstaltungId == neu);
        await jonas.A.ZuweisenAsync(vorjahr.Aufgaben[0].AufgabeId, lena.Ich, A);
        await jonas.S.AnfragenAsync(neu, null, A);
        (await GrundcodeAsync(() => jonas.S.AnfragenAsync(id, null, A))).ShouldBe("EINHEIT_UNGUELTIG");   // ohne Vorbild
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == lena.Ich && p.Betreff == "Helfer gesucht: Dorffest 2027", A)).ShouldBe(1);
        await lena.S.EintragenAsync(schicht.Id, lena.Ich, A);
        var danach = (await jonas.D.VorjahrAsync(neu, A))!;
        (danach.Aufgaben.Count, danach.Helfer).ShouldBe((0, 0));
        (await jonas.Vorlagen.AngewendetAsync(neu, A)).ShouldBeEmpty();   // die Vorlage entstand aus dem Fest, sie steckt nicht darin
    }

    [Fact]
    public async Task Turnier_behaelt_Format_ohne_Mannschaften_und_Versammlung_ihr_Geruest()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var tag = Heute.AddDays(30);
        var schluss = new DateTimeOffset(tag.AddDays(-5).ToDateTime(new(16, 0)), TimeSpan.Zero);   // 18 Uhr Sommerzeit
        var turnier = (await jonas.T.AnlegenAsync(new TurnierEntwurf("Kopiercup", await EinheitAsync(db, "Tischtennis"), tag, new(10, 0), "Halle", Regelwerk.Fussball, Felder: 3, Gruppen: 1,
            Kriterien: Losziehung.Varianten(Regelwerk.Fussball)[^1].Reihenfolge, Meldeschluss: schluss, Ausschreibung: new Kaderregeln(2015, 2017, 12, false, Kaderangabe.Namen)), A)).Wert;
        await jonas.T.MannschaftMeldenAsync(turnier, "Gast", "SV Auental", abbruch: A);
        var rahmen = await db.Q<Turnier>().Where(x => x.Id == turnier).Select(x => x.VeranstaltungId).SingleAsync(A);
        await jonas.A.AnlegenAsync(Aufgabe(rahmen, "Auslosen", -7, punkt: turnier), A);

        var winter = new DateOnly(2027, 1, 23);
        var neu = (await jonas.D.DuplizierenAsync(rahmen, "Kopiercup Winter", winter, A)).Id;
        var kopie = await db.Q<Turnier>().SingleAsync(x => x.VeranstaltungId == neu, A);
        (kopie.Felder, kopie.Gruppen, kopie.JahrgangAb, kopie.KaderHoechstzahl, kopie.GeaendertDurchId).ShouldBe((3, 1, 2015, 12, null));
        Vereinszeit.Lokal(kopie.Meldeschluss!.Value).ShouldBe(winter.AddDays(-5).ToDateTime(new(18, 0)));   // gleiche Uhrzeit trotz Winterzeit
        kopie.Monitorcode.ShouldNotBeNull().ShouldNotBe((await db.Q<Turnier>().SingleAsync(x => x.Id == turnier, A)).Monitorcode);
        (await db.Q<VereinPerfekt.Domain.Identitaet.Zugangslink>().CountAsync(z => z.TurnierId == kopie.Id && z.Feld != null, A)).ShouldBe(3);
        (await db.Q<Turniermannschaft>().AnyAsync(m => m.TurnierId == kopie.Id, A)).ShouldBeFalse();
        var alt = await db.Q<Turnierkriterium>().Where(k => k.TurnierId == turnier).OrderBy(k => k.Position).Select(k => k.Kriterium).ToListAsync(A);
        (await db.Q<Turnierkriterium>().Where(k => k.TurnierId == kopie.Id).OrderBy(k => k.Position).Select(k => k.Kriterium).ToListAsync(A)).ShouldBe(alt);
        (await db.Q<Aufgabe>().SingleAsync(a => a.TurnierId == kopie.Id, A)).Text.ShouldBe("Auslosen");
        (await jonas.D.VorjahrAsync(neu, A))!.Hinweise.ShouldContain(h => h.Text.Contains("2015 bis 2017"));

        // Versammlung: Gerüst ohne Persönliches; Vertagtes kommt einmal
        var ute = await AlsAsync(db, "ute.hoffmann");
        var sitzung = (await ute.Sitzung.AnlegenAsync(new(await EinheitAsync(db, "Tischtennis"), "Abteilungsabend", tag, new(19, 0), "Heim", Versammlungsform.Praesenz, null), A)).Id;
        foreach (var titel in new[] { "Neue Trikots", "Beitritt Firma X", "Hallenzeiten" })
        {
            await ute.Sitzung.PunktAnlegenAsync(sitzung, Punktart.Bericht, titel, "Erläuterung", A);
        }

        var punkte = await db.Q<Tagesordnungspunkt>().Where(p => p.VersammlungId == sitzung).ToListAsync(A);
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(ute.Ich), Zeit);
        var vertagt = punkte.Single(p => p.Titel == "Hallenzeiten");
        vertagt.Stand = Punktstand.Vertagt;
        vertagt.GeaendertVon(vorgang);
        foreach (var (titel, thema, person) in new[] { ("Beitritt Firma X", Vertraulichkeitsthema.Person, (Guid?)jonas.Ich), ("Neue Trikots", Vertraulichkeitsthema.Vertrag, null) })
        {
            var x = new Vertraulichkeit { TagesordnungspunktId = punkte.Single(p => p.Titel == titel).Id, Thema = thema, PersonId = person };
            x.AngelegtVon(vorgang);
            db.Add(x);
        }

        await db.SaveChangesAsync(A);
        var alterRahmen = await db.Q<Versammlung>().Where(x => x.Id == sitzung).Select(x => x.VeranstaltungId).SingleAsync(A);
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper")).D.DuplizierenAsync(alterRahmen, "Abteilungsabend", tag.AddDays(364), A))).ShouldBe("NICHT_EINBERUFEN");
        var neuerRahmen = (await ute.D.DuplizierenAsync(alterRahmen, "Abteilungsabend", tag.AddDays(364), A)).Id;
        var neue = await db.Q<Tagesordnungspunkt>().Where(p => db.Q<Versammlung>().Any(v => v.Id == p.VersammlungId && v.VeranstaltungId == neuerRahmen)).OrderBy(p => p.Reihenfolge).ToListAsync(A);
        neue.ShouldNotContain(p => p.Titel == "Beitritt Firma X");
        neue.Single(p => p.Titel == "Hallenzeiten").VertagterPunktId.ShouldBe(vertagt.Id);
        neue.ShouldAllBe(p => p.Stand == Punktstand.Offen);
        var trikots = neue.Single(p => p.Titel == "Neue Trikots");
        trikots.Text.ShouldBeNull();
        (await db.Q<Vertraulichkeit>().SingleAsync(x => x.TagesordnungspunktId == trikots.Id, A)).Thema.ShouldBe(Vertraulichkeitsthema.Vertrag);   // bleibt vertraulich
        (await ute.D.VorjahrAsync(neuerRahmen, A))!.Hinweise.ShouldContain(h => h.Text.Contains("Einladung zur Versammlung"));
    }

    [Fact]
    public async Task Vorlagen_sind_Kopien_mit_Fassungen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"));
        (await anna.Vorlagen.ListeAsync(A)).Pflegen.ShouldBeFalse();
        (await GrundcodeAsync(() => anna.Vorlagen.VorschlagUebernehmenAsync("Konzert", A))).ShouldBe("NICHT_ANLEGEN");
        await jonas.Vorlagen.VorschlagUebernehmenAsync("Konzert", A);
        (await GrundcodeAsync(() => jonas.Vorlagen.VorschlagUebernehmenAsync("Konzert", A))).ShouldBe("UNBEKANNT");
        var vorlage = (await jonas.Vorlagen.ListeAsync(A)).Vorlagen.Single(v => v.Name == "Konzert");

        var id = (await jonas.V.AnlegenAsync(new(await EinheitAsync(db, "SC26 Greven"), "Vorlagenkonzert", "Saal", Heute.AddDays(90), null), A)).Id;
        (await GrundcodeAsync(() => jonas.Vorlagen.AusVeranstaltungAsync(id, vorlage.Id, null, A))).ShouldBe("CHECKLISTE_LEER");
        (await GrundcodeAsync(() => anna.Vorlagen.AnwendenAsync(id, vorlage.Id, null, false, A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        await jonas.Vorlagen.AnwendenAsync(id, vorlage.Id, null, false, A);
        (await GrundcodeAsync(() => jonas.Vorlagen.AnwendenAsync(id, vorlage.Id, null, false, A))).ShouldBe("SCHON_ANGEWENDET");
        var zeilen = (await jonas.A.ChecklisteAsync(id, A)).Zeilen;
        zeilen.Count.ShouldBe(vorlage.Punkte.Count);
        zeilen.ShouldAllBe(z => z.Angaben.PersonId == null);

        // Überarbeitet zurückspeichern: neue Fassung ohne Personen, die alte bleibt
        await jonas.A.AnlegenAsync(Aufgabe(id, "Klavier stimmen", -3, person: jonas.Ich), A);
        (await GrundcodeAsync(() => jonas.Vorlagen.AusVeranstaltungAsync(id, null, "konzert", A))).ShouldBe("NAME_VERGEBEN");
        await jonas.Vorlagen.AusVeranstaltungAsync(id, vorlage.Id, null, A);
        var danach = (await jonas.Vorlagen.ListeAsync(A)).Vorlagen.Single(v => v.Id == vorlage.Id);
        (danach.Fassung, danach.Punkte.Count, danach.Benutzt).ShouldBe((2, vorlage.Punkte.Count + 1, 1));
        danach.Punkte[^1].ShouldBe(new(Veranstaltungsebene.Organisation, "Klavier stimmen", -3));
        (await jonas.Vorlagen.AngewendetAsync(id, A)).ShouldHaveSingleItem().Fassung.ShouldBe(1);

        await jonas.Vorlagen.EntfernenAsync(vorlage.Id, A);
        (await jonas.Vorlagen.ListeAsync(A)).Vorlagen.ShouldNotContain(v => v.Id == vorlage.Id);
        (await jonas.A.ChecklisteAsync(id, A)).Zeilen.Count.ShouldBe(vorlage.Punkte.Count + 1);
    }
}
