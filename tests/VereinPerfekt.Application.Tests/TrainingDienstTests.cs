using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Training, Ausfall, Räume und Belegung. Jeder Test läuft in einer Transaktion, die er nicht abschließt, damit andere nicht stören.</summary>
public class TrainingDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;
    private static readonly DateOnly Ausfalltag = Heute.AddDays(3);   // aus den Demodaten: E-Jugend abgesagt, Inklusionsteam findet statt

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private static Task<Guid> RaumAsync(PostgresDatenbank db, string name) => db.Gueltig<Raumangaben>(Heute).Where(r => r.Name == name).Select(r => r.RaumId).SingleAsync(A);

    private async Task<TrainingDienst> TrainingAsync(PostgresDatenbank db, string kennung)
    {
        var person = await PersonAsync(db, kennung);
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, ausfuehrung, Zeit, t.Turniere(db, person),
            new NachrichtenDienst(db, ausfuehrung, Zeit, t.Turniere(db, person), new Postausgang(db, ausfuehrung, Zeit)), t.Auswaerts(db, person), new Postausgang(db, ausfuehrung, Zeit));
    }

    private async Task<RaumDienst> RaeumeAsync(PostgresDatenbank db, string kennung)
    {
        var person = await PersonAsync(db, kennung);
        return new(db, new FesteAusfuehrung(person), Zeit);
    }

    private async Task<HeuteAnsicht> HeuteAsync(PostgresDatenbank db, string kennung)
    {
        var person = await PersonAsync(db, kennung);
        var ausfuehrung = new FesteAusfuehrung(person);
        return await new HeuteDienst(db, ausfuehrung, Zeit, t.Auswaerts(db, person), t.Dienst(db, person, Heute),
            new(db, ausfuehrung, Zeit, new Application.Turniere.Turnierereignisse()),
            new(db, ausfuehrung, Zeit, new(db, ausfuehrung, Zeit, t.Turniere(db, person), new(db, ausfuehrung, Zeit)), new(db, ausfuehrung, Zeit)), new(db, ausfuehrung, Zeit, new(db, ausfuehrung, Zeit)), new(db, ausfuehrung, Zeit)).AnsichtAsync(A);
    }

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public async Task Familie_sieht_Training_und_Ausfall_mit_Grund_auf_Heute_Fremde_nur_dass_es_ausfaellt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var termin = (await HeuteAsync(db, "kerstin.overbeck")).Termine.Single(x => x.Art == Terminart.Training && x.Datum == Ausfalltag);
        (termin.Titel, termin.Ausfall, termin.Ende).ShouldBe(("Training", "Halle wegen Schulaufführung belegt", new TimeOnly(18, 30)));
        termin.Personen.ShouldHaveSingleItem().Vorname.ShouldBe("Noah");
        (await HeuteAsync(db, "kerstin.overbeck")).Termine.Count(x => x.Art == Terminart.Training).ShouldBe(2);   // zwei Wochen voraus

        var eJugend = await EinheitAsync(db, "Fußball E-Jugend");
        var fremd = (await (await TrainingAsync(db, "lena.kemper")).AnsichtAsync(eJugend, A)).Termine.First(x => x.Datum == Ausfalltag);
        (fremd.FaelltAus, fremd.Ausfallgrund).ShouldBe((true, null));
    }

    [Fact]
    public async Task Ausfall_benachrichtigt_auch_die_Eltern_und_laesst_sich_aufheben_Fremde_duerfen_nicht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var leitung = await TrainingAsync(db, "jonas.brinkmann");
        var eJugend = await EinheitAsync(db, "Fußball E-Jugend");
        var termin = (await leitung.AnsichtAsync(eJugend, A)).Termine.First(x => x.Datum == Ausfalltag.AddDays(7)).Schluessel;

        (await GrundcodeAsync(async () => await (await TrainingAsync(db, "kerstin.overbeck")).AusfallenAsync(termin, "weil", abbruch: A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        (await GrundcodeAsync(() => leitung.AusfallenAsync(termin, "  ", abbruch: A))).ShouldBe("GRUND_FEHLT");

        (await leitung.AusfallenAsync(termin, "Halle gesperrt", abbruch: A)).Meldung.ShouldContain("benachrichtigt");
        var nachricht = await db.Q<Gruppennachricht>().Where(n => n.Betreff.StartsWith("Training am")).OrderByDescending(n => n.Id).FirstAsync(A);
        (nachricht.Betreff.Contains("fällt aus", StringComparison.Ordinal), nachricht.Text.Contains("Halle gesperrt", StringComparison.Ordinal)).ShouldBe((true, true));
        var kerstin = await PersonAsync(db, "kerstin.overbeck");
        (await db.Q<Nachrichtenempfaenger>().AnyAsync(e => e.GruppennachrichtId == nachricht.Id && e.PersonId == kerstin, A)).ShouldBeTrue();
        (await leitung.TerminAsync(termin, A)).Termin.Ausfallgrund.ShouldBe("Halle gesperrt");

        var anzahl = await db.Q<Gruppennachricht>().CountAsync(A);
        (await leitung.AusfallenAsync(termin, "noch einmal", abbruch: A)).Meldung.ShouldContain("schon abgesagt");
        (await db.Q<Gruppennachricht>().CountAsync(A)).ShouldBe(anzahl);

        await leitung.StattfindenAsync(termin, informieren: false, abbruch: A);
        (await leitung.TerminAsync(termin, A)).Termin.FaelltAus.ShouldBeFalse();
        (await db.Q<Gruppentermin>().CountAsync(g => g.RegelterminId == termin.Id && g.Datum == termin.Plantag, A)).ShouldBe(1);
    }

    [Fact]
    public async Task Belegter_Raum_wird_erkannt_auch_als_Teil_der_Halle_und_nur_mit_Einverstaendnis_geteilt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var leitung = await TrainingAsync(db, "jonas.brinkmann");
        var eJugend = await EinheitAsync(db, "Fußball E-Jugend");
        var halle = await RaumAsync(db, "Sporthalle Lindenweg");
        var vorher = await db.Q<Gruppentermin>().CountAsync(A);

        // Inklusionsteam belegt Drittel B von 17:30 bis 19 Uhr; die ganze Halle überschneidet sich damit
        var fehler = await Should.ThrowAsync<FachlicherFehler>(() => leitung.ZusatzterminAsync(eJugend, Ausfalltag, new(18, 0), new(19, 0), halle, null, abbruch: A));
        (fehler.Grundcode, fehler.Message.Contains("Inklusionsteam", StringComparison.Ordinal)).ShouldBe(("RAUM_BELEGT", true));
        (await db.Q<Gruppentermin>().CountAsync(A)).ShouldBe(vorher);

        // Drittel A ist frei, weil das eigene Training an dem Tag abgesagt ist
        await leitung.ZusatzterminAsync(eJugend, Ausfalltag, new(17, 0), new(18, 0), await RaumAsync(db, "Drittel A"), null, abbruch: A);
        // Das abgesagte Training kann damit nicht einfach wieder stattfinden
        var abgesagt = (await leitung.AnsichtAsync(eJugend, A)).Termine.Single(x => x.Datum == Ausfalltag && x.FaelltAus).Schluessel;
        (await GrundcodeAsync(() => leitung.StattfindenAsync(abgesagt, informieren: false, abbruch: A))).ShouldBe("RAUM_BELEGT");

        (await leitung.ZusatzterminAsync(eJugend, Ausfalltag, new(18, 0), new(19, 0), halle, null, true, A)).Wert.Plantag.ShouldBeNull();
        var plan = await (await RaeumeAsync(db, "lena.kemper")).BelegungAsync(Heute, abbruch: A);
        CorePerfect.Ressourcen.Belegungsregeln.Konflikte(plan.Eintraege, plan.Baum).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Regeltermin_aendert_sich_nur_fuer_die_Zukunft_auch_befristet_und_endet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var leitung = await TrainingAsync(db, "jonas.brinkmann");
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var platz = await RaumAsync(db, "Kunstrasenplatz");
        var tag = Terminplan.Tag(Heute);
        RegelterminEntwurf Entwurf(int von, DateOnly ab, DateOnly? bis = null) => new(tag, new(von, 0), new(von + 1, 0), platz, false, ab, bis);

        (await GrundcodeAsync(() => leitung.AnlegenAsync(gruppe, Entwurf(8, Heute.AddDays(-1)), A))).ShouldBe("NUR_ZUKUNFT");
        var id = (await leitung.AnlegenAsync(gruppe, Entwurf(8, Heute), A)).Wert;
        await leitung.AendernAsync(id, Entwurf(9, Heute.AddDays(7), Heute.AddDays(13)), A);
        await leitung.BeendenAsync(id, Heute.AddDays(21), A);

        (await leitung.AnsichtAsync(gruppe, A)).Termine.Where(x => x.Schluessel.Id == id).Select(x => (x.Datum, x.Beginn.Hour))
            .ShouldBe([(Heute, 8), (Heute.AddDays(7), 9), (Heute.AddDays(14), 8)]);
    }

    [Fact]
    public async Task Ferien_lassen_Termine_ausfallen_und_Raeume_erben_Angaben_ohne_Kreis()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (leitung, raeume) = (await TrainingAsync(db, "jonas.brinkmann"), await RaeumeAsync(db, "jonas.brinkmann"));
        var gruppe = await EinheitAsync(db, "Inklusionsteam Fußball");
        var verein = await EinheitAsync(db, "SC26 Greven");
        var jonas = await PersonAsync(db, "jonas.brinkmann");

        (await Ferien(db, jonas).EintragenAsync(verein, "Herbstferien", Heute.AddDays(8), Heute.AddDays(14), A)).Meldung.ShouldContain("Inklusionsteam Fußball (1×)");
        (await leitung.AnsichtAsync(gruppe, A)).Termine.Single(x => x.Datum == Ausfalltag.AddDays(7)).Ausfallgrund.ShouldBe("Herbstferien");
        (await GrundcodeAsync(async () => await Ferien(db, await PersonAsync(db, "lena.kemper")).EintragenAsync(verein, "x", Heute, Heute, A))).ShouldBe("KEINE_GRUPPENLEITUNG");

        var (halle, teil) = (await RaumAsync(db, "Sporthalle Lindenweg"), await RaumAsync(db, "Drittel A"));
        var a = (await raeume.ListeAsync(A)).Single(r => r.Id == teil);
        (a.Pfad, a.Adresse, a.Stufenlos, a.Ebene).ShouldBe(("Sporthalle Lindenweg, Drittel A", "Lindenweg 20, Greven", true, 1));
        (await GrundcodeAsync(() => raeume.SpeichernAsync(halle, new("Halle", Raumart.Halle, teil, null, null, null, null), A))).ShouldBe("RAUM_KREIS");
        (await GrundcodeAsync(async () => await (await RaeumeAsync(db, "lena.kemper")).SpeichernAsync(null, new("Neu", Raumart.Halle, null, null, null, null, null), A)))
            .ShouldBe("KEINE_RAUMPFLEGE");

        // Raumsperren sind etwas anderes als Ferien: Raum statt Einheit, gepflegt von der Raumpflege
        (await GrundcodeAsync(async () => await (await RaeumeAsync(db, "lena.kemper")).SperrenAsync(halle, "x", Heute, Heute, abbruch: A))).ShouldBe("KEINE_RAUMPFLEGE");
        await raeume.SperrenAsync(halle, "Boden wird erneuert", Heute, Heute.AddDays(2), abbruch: A);
        var sperre = (await raeume.SperrenAsync(A)).Single(s => s.RaumId == halle);
        (await Ferien(db, jonas).ListeAsync(A)).ShouldNotContain(f => f.Bezeichnung == sperre.Bezeichnung);
        await raeume.AufhebenAsync(sperre.Id, A);
        (await raeume.SperrenAsync(A)).ShouldNotContain(s => s.Id == sperre.Id);
    }

    private FerienDienst Ferien(PostgresDatenbank db, Guid person) => new(db, new FesteAusfuehrung(person), Zeit, t.Turniere(db, person));

    private static byte[] Kalender(params (string Name, DateOnly Von, DateOnly Nach)[] zeiten) => System.Text.Encoding.UTF8.GetBytes("BEGIN:VCALENDAR\r\n"
        + string.Concat(zeiten.Select(z => $"BEGIN:VEVENT\r\nUID:{z.Name}@example.org\r\nDTSTART;VALUE=DATE:{z.Von:yyyyMMdd}\r\nDTEND;VALUE=DATE:{z.Nach:yyyyMMdd}\r\nSUMMARY:{z.Name}\r\nEND:VEVENT\r\n")) + "END:VCALENDAR");

    [Fact]
    public async Task Ferienimport_zeigt_erst_die_Vorschau_und_traegt_beim_zweiten_Mal_nichts_doppelt_ein()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var dienst = Ferien(db, await PersonAsync(db, "jonas.brinkmann"));
        var verein = await EinheitAsync(db, "SC26 Greven");
        var vorher = await db.Q<Ferienzeit>().CountAsync(A);
        var datei = Kalender(("Vorbei", Heute.AddDays(-30), Heute.AddDays(-20)), ("Osterferien", Heute.AddDays(8), Heute.AddDays(15)), ("Pfingstferien", Heute.AddDays(50), Heute.AddDays(55)));

        (await GrundcodeAsync(async () => await Ferien(db, await PersonAsync(db, "lena.kemper")).VorschauAsync(verein, datei, A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        var v = await dienst.VorschauAsync(verein, datei, A);
        (v.Vergangen, v.Zeilen.Count, v.Zeilen[0].Stand, v.Zeilen[0].Betroffen).ShouldBe((1, 2, Ferienstand.Neu, 3));   // drei Gruppen mit je einem Termin
        (await db.Q<Ferienzeit>().CountAsync(A)).ShouldBe(vorher);

        var auswahl = v.Zeilen.Where(z => z.Vorausgewaehlt).Select(z => z.Zeit).ToList();
        await dienst.UebernehmenAsync(verein, auswahl, A);
        (await dienst.UebernehmenAsync(verein, auswahl, A)).Meldung.ShouldContain("schon eingetragen");
        (await db.Q<Ferienzeit>().CountAsync(A)).ShouldBe(vorher + 2);
        (await dienst.VorschauAsync(verein, datei, A)).Zeilen.ShouldAllBe(z => z.Stand == Ferienstand.Vorhanden && z.Betroffen == 0);

        // Berichtigte Datei ändert den Eintrag, ein aufgehobener kommt nicht von selbst wieder
        var pfingsten = await db.Q<Ferienzeit>().SingleAsync(s => s.Bezeichnung == "Pfingstferien", A);
        await dienst.AufhebenAsync(pfingsten.Id, A);
        v = await dienst.VorschauAsync(verein, Kalender(("Osterferien", Heute.AddDays(8), Heute.AddDays(16)), ("Pfingstferien", Heute.AddDays(50), Heute.AddDays(55))), A);
        v.Zeilen.Select(z => (z.Stand, z.Vorausgewaehlt)).ShouldBe([(Ferienstand.Geaendert, true), (Ferienstand.Aufgehoben, false)]);
        await dienst.UebernehmenAsync(verein, [v.Zeilen[0].Zeit], A);
        (await db.Q<Ferienzeit>().SingleAsync(s => s.Bezeichnung == "Osterferien", A)).Bis.ShouldBe(Heute.AddDays(15));

        // Die Kennung der Datei erkennt den Eintrag auch ohne überschneidenden Zeitraum wieder
        v = await dienst.VorschauAsync(verein, Kalender(("Osterferien", Heute.AddDays(40), Heute.AddDays(45))), A);
        (v.Zeilen.Single().Stand, v.Zeilen.Single().Bisher!.Bis).ShouldBe((Ferienstand.Geaendert, Heute.AddDays(15)));
        (await GrundcodeAsync(() => dienst.VorschauAsync(verein, "<html>"u8.ToArray(), A))).ShouldBe("KEINE_KALENDERDATEI");
    }

    [Fact]
    public async Task Feiertag_steht_am_Termin_sagt_ihn_aber_nicht_ab()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var training = await TrainingAsync(db, "jonas.brinkmann");
        var eJugend = await EinheitAsync(db, "Fußball E-Jugend");
        var feiertag = Enumerable.Range(1, 400).Select(Heute.AddDays).First(d => d is { Month: 10, Day: 3 });
        var s = (await training.ZusatzterminAsync(eJugend, feiertag, new(10, 0), new(11, 0), null, null, abbruch: A)).Wert;
        var z = (await training.TerminAsync(s, A)).Termin;
        (z.Feiertag, z.FaelltAus).ShouldBe(("Tag der Deutschen Einheit", false));
    }

    [Fact]
    public async Task Verlegen_meldet_der_Gruppe_den_neuen_Tag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var leitung = await TrainingAsync(db, "nina.rolfes");
        var gruppe = await EinheitAsync(db, "Inklusionsteam Fußball");
        var termin = (await leitung.AnsichtAsync(gruppe, A)).Termine.First(x => x.Datum == Ausfalltag).Schluessel;
        var platz = await RaumAsync(db, "Kunstrasenplatz");

        await leitung.VerlegenAsync(termin, Heute.AddDays(1), new(16, 0), new(17, 0), platz, "Bitte warm anziehen", abbruch: A);   // vorverlegt
        var neu = await leitung.TerminAsync(termin, A);
        (neu.Termin.Datum, neu.Plantag, neu.Termin.Raum!.Id, neu.Termin.Hinweis).ShouldBe((Heute.AddDays(1), Ausfalltag, platz, "Bitte warm anziehen"));
        (await db.Q<Gruppennachricht>().Where(n => n.Betreff.StartsWith("Training am")).OrderByDescending(n => n.Id).FirstAsync(A)).Text.ShouldContain("Kunstrasenplatz");

        await leitung.VerlegenAsync(termin, Ausfalltag, new(17, 30), new(19, 0), await RaumAsync(db, "Drittel B"), null, informieren: false, abbruch: A);
        (await leitung.TerminAsync(termin, A)).Termin.Verlegt.ShouldBeFalse();
    }
}
