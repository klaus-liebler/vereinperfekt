using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Abteilungen und Gruppen nennen ihre regelmäßigen Termine selbst (FA-235): Organigramm, Termine, Mails, Kalender-Abo, Menü.</summary>
public class TerminbegriffJeEinheitTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;
    private static readonly Terminbegriff Abend = new("Übungsabend", "Übungsabende", Wortartikel.Der);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit(int minuten = 0) => new(new DateTimeOffset(Heute.ToDateTime(new(9, minuten)), TimeSpan.Zero));

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private GliederungsDienst Gliederung(PostgresDatenbank db) => new(db, new FesteAusfuehrung(Jonas), Zeit(), t.Dienst(db, Jonas, Heute));

    private TrainingDienst Termine(PostgresDatenbank db, Guid wer)
    {
        var ich = new FesteAusfuehrung(wer);
        var post = new Postausgang(db, ich, Zeit());
        return new(db, ich, Zeit(), t.Turniere(db, wer), new NachrichtenDienst(db, ich, Zeit(), t.Turniere(db, wer), post), t.Auswaerts(db, wer), post);
    }

    [Fact]
    public async Task Ab_einem_Tag_geaendert_gilt_es_fuer_alles_darunter_und_laesst_sich_zuruecknehmen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (fussball, jugend) = (await EinheitAsync(db, "Fußball"), await EinheitAsync(db, "Fußball E-Jugend"));
        var ab = Heute.AddDays(14);
        async Task<Dictionary<bool, List<string>>> WorteAsync() => (await Termine(db, Jonas).AnsichtAsync(Heute, Heute.AddDays(27), jugend, abbruch: A)).Termine.GroupBy(x => x.Datum >= ab)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Bezeichnung).Distinct().ToList());

        (await Gliederung(db).AendernAsync(fussball, "Fußball", Einheitsart.Abteilung, ab, Abend, abbruch: A)).Meldung.ShouldBe($"Fußball: Regelmäßige Termine heißen ab {ab:dd.MM.yyyy} „der Übungsabend“.");
        db.ChangeTracker.Clear();
        (await WorteAsync()).ShouldSatisfyAllConditions(w => w[false].ShouldBe(["Training"]), w => w[true].ShouldBe(["Übungsabend"]));
        (await Gliederung(db).LadenAsync(A)).Zeilen.Single(z => z.Id == fussball).Hinweise.ShouldBe([$"Termine heißen ab {ab:dd.MM.yyyy} „der Übungsabend“"]);

        var vorgang = await db.Q<Einheitsangaben>().Where(e => e.EinheitId == fussball && e.GueltigVon == ab && e.ErsetztDurchId == null).Select(e => e.ErfasstDurchId).SingleAsync(A);
        var protokoll = new Aenderungsprotokoll(db, new FesteAusfuehrung(Jonas), Zeit(1));
        (await protokoll.DetailAsync(vorgang, A)).ShouldContain(d => d.Angabe == "Terminname" && d.Vorher == null && d.Nachher == "Übungsabend");
        await protokoll.ZuruecknehmenAsync(vorgang, "Versehen", A);
        db.ChangeTracker.Clear();
        (await WorteAsync())[true].ShouldBe(["Training"]);
    }

    [Fact]
    public async Task Umbenennen_und_Umhaengen_behalten_die_Bezeichnung_und_sie_ist_ganz_oder_gar_nicht_da()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (verein, schach) = (await EinheitAsync(db, "SC26 Greven"), await EinheitAsync(db, "Schach"));
        var dienst = Gliederung(db);
        var angelegt = await dienst.AnlegenAsync(Einheitsart.Gruppe, "Schach Jugend", schach, Heute, Abend, abbruch: A);
        angelegt.Folgeschritte.Schritte.ShouldContain(s => s.Text == "Übungsabend anlegen");
        var neu = angelegt.Wert;
        await dienst.UmhaengenAsync(neu, verein, Heute, A);
        (await db.Gueltig<Einheitsangaben>(Heute).SingleAsync(e => e.EinheitId == neu, A)).Termin.ShouldBe(Abend);
        await dienst.AendernAsync(neu, "Schach Jugend", Einheitsart.Gruppe, Heute, null, abbruch: A);
        (await db.Gueltig<Einheitsangaben>(Heute).SingleAsync(e => e.EinheitId == neu, A)).Termin.ShouldBeNull();

        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.AendernAsync(neu, "Schach Jugend", Einheitsart.Gruppe, Heute, new("Probe", "", Wortartikel.Die), abbruch: A))).Grundcode.ShouldBe("TERMINNAME");
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.AnlegenAsync(Einheitsart.Gremium, "Beirat", verein, Heute, Abend, abbruch: A))).Grundcode.ShouldBe("TERMINNAME");
        await Should.ThrowAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlAsync($"""UPDATE "Einheitsangaben" SET "Terminname" = 'Probe' WHERE "EinheitId" = {neu}""", A));

        // Der Verein selbst: Name und Bezeichnung ändern sich unabhängig, auch wenn eins davon schon geplant ist
        var profil = new VereinsprofilDienst(db, new FesteAusfuehrung(await PersonAsync(db, "ute.hoffmann")), Zeit());
        await profil.NameAendernAsync("SC26 Greven e. V.", Heute.AddDays(30), "Satzung", A);
        await profil.AendernAsync(Vereinsart.Sport, null, null, null, null, Heute.AddDays(10), termin: Abend, abbruch: A);
        db.ChangeTracker.Clear();
        async Task<(string, string)> StandAsync(int tage) => await profil.ProfilAsync(Heute.AddDays(tage), A) is var p ? (p.Vereinsname, p.Termin.Einzahl) : default;
        (await StandAsync(9), await StandAsync(10), await StandAsync(30)).ShouldBe((("SC26 Greven", "Training"), ("SC26 Greven", "Übungsabend"), ("SC26 Greven e. V.", "Übungsabend")));
    }

    /// <summary>FA-237: Im Sportverein haben Orchester Stimmen und Stücke, die Theatergruppe Rollen und Szenen, die E-Jugend Positionen und Übungen.</summary>
    [Fact]
    public async Task Besetzung_und_Zusagen_nennen_die_Woerter_der_Gruppe()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var besetzung = new BesetzungDienst(db, new FesteAusfuehrung(Jonas), Zeit(), t.Turniere(db, Jonas));
        async Task<(string, string, string)> WorteAsync(string gruppe) => (await besetzung.AnsichtAsync(await EinheitAsync(db, gruppe), A)).Begriffe is var b ? (b.Termin.Einzahl, b.Postenliste, b.Abschnitte) : default;
        (await WorteAsync("Blasorchester")).ShouldBe(("Probe", "Stimmen", "Stücke"));
        (await WorteAsync("Theatergruppe")).ShouldBe(("Probe", "Rollen", "Szenen"));
        (await WorteAsync("Fußball E-Jugend")).ShouldBe(("Training", "Positionen", "Übungen"));
        var orchester = await EinheitAsync(db, "Blasorchester");
        (await db.Gueltig<Einheitsangaben>(Heute).SingleAsync(e => e.EinheitId == orchester, A)).Termin.ShouldBeNull();
        var zusagen = t.Zusagen(db, Jonas, Zeit().GetUtcNow());
        var ansicht = await zusagen.AnsichtAsync(orchester, A);
        ansicht.Begriffe.Postenliste.ShouldBe("Stimmen");
        (await zusagen.TerminAsync(orchester, ansicht.Termine[0].Ziel.Schluesseltext, A)).Begriffe.Abschnitte.ShouldBe("Stücke");

        // Ab einem Tag eine Theater-AG in der E-Jugend: nur Wörter ändern sich; eine Bezeichnung, die schon in der Prägung steckt, wird nicht gespeichert
        var (jugend, dienst) = (await EinheitAsync(db, "Fußball E-Jugend"), Gliederung(db));
        var ab = Heute.AddDays(14);
        var probe = Profilvorlage.Fuer(Vereinsart.Theater).Termin;
        (await dienst.AendernAsync(jugend, "Fußball E-Jugend", Einheitsart.Gruppe, ab, probe, Vereinsart.Theater, A)).Meldung.ShouldBe($"Fußball E-Jugend: Ab {ab:dd.MM.yyyy} gelten die Wörter für Theater.");
        db.ChangeTracker.Clear();
        (await db.Gueltig<Einheitsangaben>(ab).SingleAsync(e => e.EinheitId == jugend, A)).ShouldSatisfyAllConditions(e => e.Praegung.ShouldBe(Vereinsart.Theater), e => e.Terminname.ShouldBeNull());
        (await WorteAsync("Fußball E-Jugend")).Item2.ShouldBe("Positionen");
        (await dienst.LadenAsync(A)).Zeilen.Single(z => z.Id == jugend).Hinweise.ShouldContain($"Wörter ab {ab:dd.MM.yyyy} für Theater");
        (await new VereinsprofilDienst(db, new FesteAusfuehrung(Jonas), Zeit()).ProfilAsync(ab, A)).Vorlage.Art.ShouldBe(Vereinsart.Sport);

        // Umhängen behält die Prägung; Gremium und Verein haben keine
        await dienst.UmhaengenAsync(orchester, await EinheitAsync(db, "Schach"), Heute, A);
        (await WorteAsync("Blasorchester")).Item2.ShouldBe("Stimmen");
        var verein = await EinheitAsync(db, "SC26 Greven");
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.AnlegenAsync(Einheitsart.Gremium, "Musikrat", verein, Heute, null, Vereinsart.Musik, A))).Grundcode.ShouldBe("PRAEGUNG");
        await Should.ThrowAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlAsync($"""UPDATE "Einheitsangaben" SET "Praegung" = 'Musik' WHERE "EinheitId" = {verein}""", A));
    }

    [Fact]
    public async Task Wer_in_zwei_Abteilungen_ist_bekommt_je_Termin_das_Wort_der_Gruppe()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (orchester, jugend, anna) = (await EinheitAsync(db, "Blasorchester"), await EinheitAsync(db, "Fußball E-Jugend"), await PersonAsync(db, "anna.brinkmann"));
        var dienst = Termine(db, anna);
        (await dienst.UebersichtsbegriffAsync(anna, A)).Einzahl.ShouldBe("Training");
        var vorgang = Vorgang.Neu("Orchester", Zeit().GetUtcNow(), Kanal.Verwaltung, Jonas);
        if (!await db.Gueltig<Mitgliedschaft>(Heute).AnyAsync(m => m.PersonId == anna && m.EinheitId == orchester, A))
        {
            db.Add(vorgang);
            db.Add(Zeitachse.Erfassen(new Mitgliedschaft { PersonId = anna, EinheitId = orchester, Status = Mitgliedsstatus.Aktiv }, Heute.AddDays(-1), null, vorgang));
            await db.SaveChangesAsync(A);
        }

        // Einladungen an beide Gruppen
        var zusagen = t.Zusagen(db, Jonas, Zeit().GetUtcNow());
        foreach (var (gruppe, wort) in new[] { (orchester, "Probe"), (jugend, "Training") })
        {
            var ziel = (await zusagen.AnsichtAsync(gruppe, A)).Termine.Select(z => z.Ziel).First(z => z.Art == Zielart.Probe && z.Ausfall is null && z.Datum > Heute.AddDays(2));
            ziel.Titel.ShouldBe(wort);
            await zusagen.EinladenAsync(gruppe, [ziel.Schluessel!.Value.ToString()], null, ziel.Datum.AddDays(-1), true, A);
            await Termine(db, Jonas).AusfallenAsync(ziel.Schluessel!.Value, "Raum gesperrt", true, A);
        }

        db.ChangeTracker.Clear();
        var post = await db.Q<Postausgangseintrag>().Where(p => p.EmpfaengerPersonId == anna && p.Weg == Zustellweg.Mail).ToListAsync(A);
        var orchesterpost = post.Where(p => $"{p.Betreff} {p.Text}".Contains("Blasorchester")).ToList();
        orchesterpost.ShouldContain(p => p.Betreff.Contains("Probe"));
        orchesterpost.ShouldAllBe(p => !p.Betreff.Contains("Training"));
        post.ShouldContain(p => p.Betreff.Contains("Training") && $"{p.Betreff} {p.Text}".Contains("Fußball E-Jugend"));

        // Kalender-Abo mit beiden Gruppen
        var ich = new FesteAusfuehrung(anna);
        var heute = new HeuteDienst(db, ich, Zeit(), t.Auswaerts(db, anna), t.Dienst(db, anna, Heute), null!, null!, null!, new(db, ich, Zeit()));
        var abo = new KalenderaboDienst(db, ich, Zeit(), heute);
        var datei = await abo.DateiAsync((await abo.ErzeugenAsync(A)).Wert, "https://verein.example.org", A);
        datei.ShouldNotBeNull().ShouldSatisfyAllConditions(d => d.ShouldContain("SUMMARY:Probe (Blasorchester)"), d => d.ShouldContain("SUMMARY:Training (Fußball E-Jugend)"), d => d.ShouldNotContain("SUMMARY:Training (Blasorchester)"));

        // Gemischt: das Menü zeigt das Wort des Vereins; heißt es in allen ihren Gruppen gleich, dieses; mit Amt im Verein immer das des Vereins
        (await dienst.UebersichtsbegriffAsync(anna, A)).Einzahl.ShouldBe("Training");
        foreach (var abteilung in new[] { "Fußball", "Tischtennis", "Schach", "Inklusionssport" })
        {
            await Gliederung(db).AendernAsync(await EinheitAsync(db, abteilung), abteilung, Einheitsart.Abteilung, Heute, Profilvorlage.Fuer(Vereinsart.Musik).Termin, abbruch: A);
        }

        (await dienst.UebersichtsbegriffAsync(anna, A)).Ueberschrift.ShouldBe("Proben");
        (await dienst.UebersichtsbegriffAsync(await PersonAsync(db, "bernd.albers"), A)).Einzahl.ShouldBe("Training");
    }
}
