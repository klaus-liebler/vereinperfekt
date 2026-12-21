using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Vorlagen und Assistent (FA-1208, FA-1418), Versammlung nur als Programmpunkt (FA-1419), Filter der Liste (UC-1412).</summary>
public class AssistentTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;
    private static readonly FesteZeit Zeit = new(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero));

    private sealed record Dienste(VeranstaltungsDienst V, VersammlungsDienst Sitzung, AufgabenDienst A, SchichtDienst S, AssistentDienst Assistent);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string kennung)
    {
        var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var wer = new FesteAusfuehrung(person);
        var post = new Postausgang(db, wer, Zeit);
        var v = new VeranstaltungsDienst(db, wer, Zeit, t.Turniere(db, person), post);
        var sitzung = new VersammlungsDienst(db, wer, Zeit, post, new PdfErzeuger());
        var schichten = new SchichtDienst(db, wer, Zeit, v, t.Auswaerts(db, person, Zeit.GetUtcNow()), post);
        return new(v, sitzung, new(db, wer, Zeit, v, post), schichten, new(db, wer, Zeit, v, sitzung, schichten, new(db, wer, Zeit, v)));
    }

    [Fact]
    public async Task Hauptversammlung_mit_Wahlen_Fristen_und_Checkliste_in_einem_Schritt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ute, anna) = (await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "anna.brinkmann"));
        var (verein, tag) = (await EinheitAsync(db, "SC26 Greven"), Heute.AddDays(60));
        (await anna.Assistent.VorlagenAsync(A)).ShouldBeEmpty();
        (await ute.Assistent.VorlagenAsync(A))[0].Vorlage.Schluessel.ShouldBe("hauptversammlung");
        foreach (var regel in new[] { Satzungsregelart.AmtszeitVorstand, Satzungsregelart.AmtszeitKassenpruefung, Satzungsregelart.AmtszeitWeitereAemter })
        {
            await ute.Sitzung.RegelAendernAsync(verein, regel, 2, "§ 8 Abs. 3", Heute, A);
        }

        var vorschlag = await ute.Assistent.VorschlagAsync("hauptversammlung", verein, tag, A);
        vorschlag.AmtszeitFehlt.ShouldBeFalse();
        vorschlag.LetzterEinladungstag.ShouldBe(tag.AddDays(-15));
        vorschlag.Tagesordnung.Where(p => p.Gewaehlt).Select(p => p.Titel).Take(8).ShouldBe(Tagesordnungen.Mitgliederversammlung.Take(8).Select(p => p.Titel));
        var wahlen = vorschlag.Tagesordnung.Where(p => p is { Gewaehlt: true, Art: Punktart.Wahl }).Select(p => p.Titel).ToList();
        wahlen.ShouldContain("Wahl: Vorstand");
        wahlen.ShouldContain("Wahl: Kassenprüfung");
        wahlen.ShouldNotContain("Wahlen");
        vorschlag.Tagesordnung[^1].Art.ShouldBe(Punktart.Verschiedenes);

        (await GrundcodeAsync(() => ute.Assistent.AnlegenAsync(new("hauptversammlung", new(verein, "Leer", "Heim", tag, new(19, 0)), Tagesordnung: []), A))).ShouldBe("TAGESORDNUNG_LEER");
        var (id, _) = await ute.Assistent.AnlegenAsync(new("hauptversammlung", new(verein, "Generalversammlung Test", "Vereinsheim", tag, new(19, 0))), A);
        var teil = (await ute.V.AnsichtAsync(id, A)).Programm.ShouldHaveSingleItem();
        (teil.Art, teil.Stand).ShouldBe((Programmarten.Versammlung, Versammlungsstand.Vorbereitung));
        (await ute.Sitzung.AnsichtAsync(teil.Id, A)).Punkte.Select(p => p.Titel).ShouldBe(vorschlag.Tagesordnung.Where(p => p.Gewaehlt).Select(p => p.Titel));
        (await ute.A.ChecklisteAsync(id, A)).Zeilen.Count.ShouldBe(Checklistenvorschlaege.Alle.Single(c => c.Name == "Jahreshauptversammlung").Punkte.Count);

        // ein Eintrag, gefunden über das Programm; Mitglieder sehen ihn erst ab der Einladung
        var liste = (await ute.V.ListeAsync(A)).Kommende;
        new Veranstaltungsfilter(Programm: "versammlung").Anwenden(liste, Heute).Where(z => z.Name == "Generalversammlung Test").ShouldHaveSingleItem().Id.ShouldBe(id);
        (await anna.V.ListeAsync(A)).Kommende.ShouldNotContain(z => z.Id == id);

        // Mit der einzigen Versammlung fällt die ganze Veranstaltung aus und bleibt auffindbar
        await ute.Sitzung.AbsagenAsync(teil.Id, "Heizung defekt", A);
        var abgesagt = new Veranstaltungsfilter(Programm: "Versammlung", Status: Veranstaltungsstatus.Abgesagt).Anwenden((await ute.V.ListeAsync(A)).Kommende, Heute);
        abgesagt.ShouldContain(z => z.Id == id);
        (await anna.V.ListeAsync(A)).Kommende.ShouldNotContain(z => z.Id == id);
    }

    [Fact]
    public async Task Wiederwahl_beginnt_eine_neue_Amtszeit()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db, "ute.hoffmann");
        var verein = await EinheitAsync(db, "SC26 Greven");
        await ute.Sitzung.RegelAendernAsync(verein, Satzungsregelart.AmtszeitVorstand, 2, null, Heute, A);
        var kasse = await db.Gueltig<Funktion>(Heute).AsNoTracking().FirstAsync(f => f.Rolle == Rolle.Kassenwart, A);
        async Task<Punktvorschlag?> KasseAsync() => (await ute.Assistent.VorschlagAsync("hauptversammlung", verein, Heute.AddDays(60), A)).Tagesordnung.FirstOrDefault(p => p.Titel.StartsWith("Wahl: Kassenwart", StringComparison.Ordinal));
        (await KasseAsync())!.Gewaehlt.ShouldBeTrue();

        // die Funktion läuft seit Jahren weiter, die Wiederwahl steht nur in der Abstimmung
        var (id, _) = await ute.Sitzung.AnlegenAsync(new(verein, "Frühere Versammlung", Heute.AddDays(1), new(19, 0), "Heim", Versammlungsform.Praesenz, null), A);
        var vorgang = db.NeuerVorgang("Testwahl", new FesteAusfuehrung(kasse.PersonId), Zeit);
        var wahl = new Abstimmung { TagesordnungspunktId = await db.Q<Tagesordnungspunkt>().Where(p => p.VersammlungId == id).Select(p => p.Id).FirstAsync(A), Text = "Kasse", Sitze = 1, Rolle = Rolle.Kassenwart, EinheitId = kasse.EinheitId };
        wahl.AngelegtVon(vorgang);
        var option = new Abstimmungsoption { AbstimmungId = wahl.Id, Reihenfolge = 1, Art = Optionsart.Person, PersonId = kasse.PersonId, Stimmen = 10, Angenommen = true };
        option.AngelegtVon(vorgang);
        db.AddRange(wahl, option);
        await db.SaveChangesAsync(A);
        (await KasseAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task Fest_mit_Programm_Schichten_und_Versammlung_als_Programmpunkt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"));
        var verein = await EinheitAsync(db, "SC26 Greven");
        var (id, _) = await jonas.Assistent.AnlegenAsync(new("sommerfest", new(verein, "Sommerfest Assistent", "Festplatz", Heute.AddDays(90), new(14, 0)), Checkliste: false), A);
        (await jonas.V.AnsichtAsync(id, A)).Programm.Select(p => p.Beginn).ShouldBe([new TimeOnly(14, 0), new(15, 0), new(17, 0)]);
        var vorlage = Veranstaltungsvorlagen.Mitgeliefert.Single(v => v.Schluessel == "sommerfest");
        (await db.Q<Schicht>().Where(s => s.VeranstaltungId == id).Select(s => new { s.Titel, s.Beginn, s.Ende }).ToListAsync(A)).ShouldContain(s => s.Titel == "Aufbau" && s.Beginn == new TimeOnly(10, 0) && s.Ende == new TimeOnly(13, 0));
        (await db.Q<Schicht>().CountAsync(s => s.VeranstaltungId == id, A)).ShouldBe(vorlage.Schichten.Count);
        (await jonas.A.ChecklisteAsync(id, A)).Zeilen.ShouldBeEmpty();

        // Versammlung im Rahmen des Festes: Name, Tag und Einheit kommen vom Fest, eine zweite geht nicht
        Versammlungsentwurf Entwurf() => new(Guid.NewGuid(), "egal", Heute, new(18, 0), "Zelt", Versammlungsform.Praesenz, null);
        var (sitzung, _) = await jonas.Sitzung.AnlegenAsync(Entwurf(), null, id, A);
        (await jonas.Sitzung.AnsichtAsync(sitzung, A)).VeranstaltungId.ShouldBe(id);
        (await GrundcodeAsync(() => jonas.Sitzung.AnlegenAsync(Entwurf(), null, id, A))).ShouldBe("SCHON_VERSAMMLUNG");
        (await anna.V.AnsichtAsync(id, A)).Programm.ShouldNotContain(p => p.Art == Programmarten.Versammlung);   // das Fest sieht jeder, die Versammlung erst ab der Einladung
        await jonas.Sitzung.AbsagenAsync(sitzung, "Kein Bedarf", A);
        (await jonas.V.AnsichtAsync(id, A)).Abgesagt.ShouldBeFalse();
    }

    [Fact]
    public async Task Alle_Vorlagen_lassen_sich_anwenden()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await AlsAsync(db, "ute.hoffmann");
        foreach (var a in await ute.Assistent.VorlagenAsync(A))
        {
            var (id, _) = await ute.Assistent.AnlegenAsync(new(a.Vorlage.Schluessel, new(a.Einheiten[0].EinheitId, a.Vorlage.Name, "Heim", Heute.AddDays(a.Vorlage.VorlaufTage), a.Vorlage.Beginn)), A);
            var programm = (await ute.V.ListeAsync(A)).Kommende.Single(z => z.Id == id).Programm;
            programm.Contains(Programmarten.Versammlung).ShouldBe(a.Vorlage.Tagesordnung is not null, a.Vorlage.Name);
        }

        (await ute.Assistent.VorlagenAsync(A)).Count.ShouldBe(Veranstaltungsvorlagen.Mitgeliefert.Count);
        Veranstaltungsvorlagen.Mitgeliefert.Select(v => v.Checkliste).OfType<string>().ShouldAllBe(c => Checklistenvorschlaege.Alle.Any(x => x.Name == c));
    }

    [Fact]
    public void Filter_nach_Zeit_Programm_Einheit_Status_und_Text_mit_Tippfehler()
    {
        var (abteilung, verein) = (Guid.NewGuid(), Guid.NewGuid());
        Veranstaltungszeile Zeile(string name, int tage, Guid einheit, bool abgesagt, params string[] programm) => new(Guid.NewGuid(), name, einheit, "Tischtennis", Heute.AddDays(tage), null, "Vereinsheim", abgesagt, false, programm);
        Veranstaltungszeile[] alle = [Zeile("Hauptversammlung", 30, verein, false, "Versammlung"), Zeile("Sommerfest", 10, abteilung, false, "Geselliges", "Turnier"), Zeile("Altes Fest", -10, verein, false), Zeile("Sitzung", 5, verein, true, "Versammlung"), Zeile("Uralt", -900, verein, false)];
        string[] Namen(Veranstaltungsfilter f) => f.Anwenden(alle, Heute).Select(z => z.Name).ToArray();
        Namen(new()).ShouldBe(["Sitzung", "Sommerfest", "Hauptversammlung"]);
        Namen(new(Zeit: Zeitwahl.Vergangene)).ShouldBe(["Altes Fest", "Uralt"]);
        Namen(new(Zeit: Zeitwahl.Alle)).Length.ShouldBe(5);
        Namen(new(Von: Heute.AddDays(-20), Bis: Heute.AddDays(6))).ShouldBe(["Sitzung", "Altes Fest"]);
        Namen(new(Programm: "Versammlung", Status: Veranstaltungsstatus.Geplant)).ShouldBe(["Hauptversammlung"]);
        Namen(new(EinheitId: abteilung)).ShouldBe(["Sommerfest"]);
        Namen(new("Turneir")).ShouldBe(["Sommerfest"]);
        Namen(new("hauptversamlung")).ShouldBe(["Hauptversammlung"]);
        (new Veranstaltungsfilter("x").Aktiv, new Veranstaltungsfilter(Bis: Heute, Zeit: Zeitwahl.Alle, Programm: "Lauf").Aktiv).ShouldBe((0, 2));
    }
}
