using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Einladung zum Fest mit Zu- und Absage (UC-1410, FA-1413).</summary>
public class EinladungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly LaufendeZeit Zeit = new();

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private async Task<(Guid Ich, VeranstaltungsDienst V, EinladungsDienst E)> AlsAsync(PostgresDatenbank db, string kennung)
    {
        var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var wer = new FesteAusfuehrung(person);
        var post = new Postausgang(db, wer, Zeit);
        var v = new VeranstaltungsDienst(db, wer, Zeit, t.Turniere(db, person), post);
        return (person, v, new(db, wer, Zeit, v, t.Auswaerts(db, person), post));
    }

    [Fact]
    public async Task Familie_antwortet_die_Leitung_zaehlt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"));
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        var ida = await db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == "Ida" && n.Nachname == "Brinkmann").Select(n => n.PersonId).SingleAsync(A);
        var id = (await jonas.V.AnlegenAsync(new(verein, "Weihnachtsfeier", "Vereinsheim", Heute.AddDays(200), new(17, 0), "stufenlos, Ruheraum"), A)).Id;

        (await GrundcodeAsync(() => anna.E.EinladenAsync(id, verein, "Kommt!", Heute.AddDays(150), A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        (await GrundcodeAsync(() => anna.E.AntwortenAsync(id, ida, Antwort.Zusage, abbruch: A))).ShouldBe("NICHT_EINGELADEN");
        (await GrundcodeAsync(() => jonas.E.EinladenAsync(id, verein, "Kommt!", Heute.AddDays(201), A))).ShouldBe("ANTWORTFRIST");
        await jonas.E.EinladenAsync(id, verein, "Kommt!", Heute.AddDays(150), A);
        (await GrundcodeAsync(() => jonas.E.EinladenAsync(id, verein, "Kommt!", Heute.AddDays(150), A))).ShouldBe("SCHON_EINGELADEN");
        var mail = await db.Q<Postausgangseintrag>().Where(p => p.Betreff == "Einladung: Weihnachtsfeier" && p.Weg == Zustellweg.Mail).ToListAsync(A);
        mail.ShouldContain(m => m.EmpfaengerPersonId == anna.Ich);   // für die Kinder
        mail.ShouldAllBe(m => m.Text.Contains("stufenlos, Ruheraum"));
        mail.Select(m => m.EmpfaengerPersonId).ShouldBeUnique();

        // „Heute“ zeigt die Einladung, obwohl das Fest weit weg ist.
        var wer = new FesteAusfuehrung(anna.Ich);
        var heute = new HeuteDienst(db, wer, Zeit, t.Auswaerts(db, anna.Ich), t.Dienst(db, anna.Ich, Heute), new(db, wer, Zeit, new Application.Turniere.Turnierereignisse()),
            new(db, wer, Zeit, anna.V, new(db, wer, Zeit)), new(db, wer, Zeit, new(db, wer, Zeit)), new(db, wer, Zeit));
        (await heute.AnsichtAsync(A)).Aufgaben.ShouldContain(x => x.Text.StartsWith("Einladung: Weihnachtsfeier"));

        await anna.E.AntwortenAsync(id, ida, Antwort.Zusage, 2, "ohne Nüsse", A);
        await anna.E.AntwortenAsync(id, ida, Antwort.Zusage, abbruch: A);   // die Schnellantwort behält Gäste und Hinweis
        (await GrundcodeAsync(() => anna.E.AntwortenAsync(id, ida, Antwort.Zusage, 6, null, A))).ShouldBe("ANTWORT_UNGUELTIG");
        (await GrundcodeAsync(() => anna.E.AntwortenAsync(id, jonas.Ich, Antwort.Zusage, abbruch: A))).ShouldBe("KEINE_BEFUGNIS");
        var ansicht = await anna.E.AnsichtAsync(id, A);
        ansicht.Alle.ShouldBeNull();   // Gästeliste und Hinweise sieht nur die Leitung
        ansicht.Meine.Single(m => m.PersonId == ida).ShouldSatisfyAllConditions(m => m.Mitgebracht.ShouldBe(2), m => m.Bemerkung.ShouldBe("ohne Nüsse"));
        (await jonas.E.AnsichtAsync(id, A)).Erwartet.ShouldBe(3);
        await anna.E.AntwortenAsync(id, ida, Antwort.Absage, abbruch: A);
        (await jonas.E.AnsichtAsync(id, A)).Erwartet.ShouldBe(0);
    }
}
