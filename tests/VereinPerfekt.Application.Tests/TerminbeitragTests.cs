using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>
/// Beitrag je besuchtem Termin (UC-311, FA-311). Demodaten: Tischtennis 1,50 € ab 16, höchstens 5 € im Monat, Ute befreit; im 1. Quartal 2026 war Anna am
/// 4., 11. und 18. März da, Elif am 25. Februar, 4., 18. und 25. März.
/// </summary>
public class TerminbeitragTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;
    private static readonly DateOnly Quartal = new(2026, 1, 1);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private sealed record Wer(TerminbeitragsDienst T, BeitragsDienst B, AnwesenheitDienst An, Guid Ich);

    private async Task<Wer> AlsAsync(PostgresDatenbank db, string kennung, DateOnly? tag = null)
    {
        var ich = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(ich), new FesteZeit(new DateTimeOffset((tag ?? Heute).ToDateTime(new(10, 0)), TimeSpan.Zero)));
        var post = new Postausgang(db, wer, zeit);
        var familie = t.Auswaerts(db, ich, zeit.GetUtcNow());
        return new(new(db, wer, zeit, familie), new(db, wer, zeit, new ZahlungsDienst(db, wer, zeit, post)), new(db, wer, zeit, t.Turniere(db, ich), familie, post), ich);
    }

    private static Task<Guid> VornameAsync(PostgresDatenbank db, string vorname) => db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == vorname && n.Nachname != "Demir-Kaya").Select(n => n.PersonId).SingleAsync(A);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    [Fact]
    public async Task Abrechnung_mit_zweiter_Freigabe_Nachtrag_und_Storno()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (kasse, vorstand, jonas) = (await AlsAsync(db, "bernd.albers"), await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "jonas.brinkmann"));
        var (anna, elif) = (await VornameAsync(db, "Anna"), await VornameAsync(db, "Elif"));
        var faellig = Heute.AddDays(40);
        (await GrundcodeAsync(() => kasse.B.TermineVorschauAsync(Heute, A))).ShouldBe("QUARTAL_LAEUFT");
        (await GrundcodeAsync(() => kasse.B.TermineVorschauAsync(new(2024, 1, 1), A))).ShouldBe("KEINE_REGEL");
        (await GrundcodeAsync(() => vorstand.B.TermineVorlegenAsync(Quartal, faellig, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper")).T.UebersichtAsync(Quartal, A))).ShouldBe("KEINE_KASSE");
        var beitragVorher = (await kasse.B.VorschauAsync(Quartal, A)).Pruefwert;

        // Jonas zahlt für Anna; Ute ist befreit und fehlt ohne Hinweis
        var (id, _) = await kasse.B.TermineVorlegenAsync(Quartal, faellig, A);
        var v = (await vorstand.B.LaufAsync(id, A))!.Vorschau!;
        v.Zahler.Select(z => (z.PersonId, z.SummeCent)).ShouldBe([(jonas.Ich, 450L), (elif, 600L)], ignoreOrder: true);
        v.Zahler.Single(z => z.PersonId == jonas.Ich).Posten.Single().Posten.ShouldSatisfyAllConditions(
            p => p.PersonId.ShouldBe(anna), p => p.Text.ShouldBe("Tischtennis: 3 Termine je 1,50 € (4., 11., 18. Mär)"), p => p.Art.ShouldBe(Positionsart.Terminbeitrag));
        (v.Hinweise.Count, v.Abweichungen.Count).ShouldBe((0, 0));
        (await GrundcodeAsync(() => kasse.B.FreigebenAsync(id, v.Pruefwert, A))).ShouldBe("VIER_AUGEN");
        await vorstand.B.FreigebenAsync(id, v.Pruefwert, A);
        (await kasse.B.LaufAsync(id, A))!.Lauf.Zeitraum.ShouldBe("Besuchte Termine 1. Quartal 2026");
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == jonas.Ich && p.Betreff.EndsWith("Besuchte Termine 1. Quartal 2026") && p.Text.Contains("(4., 11., 18. Mär)"), A)).ShouldBe(1);

        // Der Beitrag desselben Zeitraums bleibt unberührt, und niemand zahlt zweimal
        (await kasse.B.VorschauAsync(Quartal, A)).Pruefwert.ShouldBe(beitragVorher);
        (await GrundcodeAsync(() => kasse.B.TermineVorlegenAsync(Quartal, faellig, A))).ShouldBe("NICHTS_ZU_FORDERN");

        // Die Leitung korrigiert nach der Abrechnung: Sie erfährt es, die Kasse sieht es, nach dem Storno gilt der neue Stand
        var lena = await AlsAsync(db, "lena.kemper");
        var tischtennis = await EinheitAsync(db, "Tischtennis");
        var regel = await db.Q<Regeltermin>().Where(r => r.EinheitId == tischtennis).Select(r => r.Id).SingleAsync(A);
        (await lena.An.ErfassenAsync(new(regel, new(2026, 3, 18)), [new(anna, Anwesenheitsstand.Fehlt)], A)).Meldung.ShouldContain("schon abgerechnet");
        var nachher = await kasse.B.TermineVorschauAsync(Quartal, A);
        (nachher.Zahler.Count, nachher.Hinweise.Single().PersonId).ShouldBe((0, anna));
        var forderung = await db.Q<Forderung>().Where(f => f.BeitragslaufId == id && f.ZahlerPersonId == jonas.Ich).Select(f => f.Id).SingleAsync(A);
        (await kasse.B.StornierenAsync(forderung, "Anwesenheit korrigiert", A)).Schritte[0].Adresse.ShouldBe("/finanzen/terminbeitraege");
        nachher = await kasse.B.TermineVorschauAsync(Quartal, A);
        (nachher.Zahler.Single().SummeCent, nachher.Hinweise.Count).ShouldBe((300, 0));

        // Ist die Anwesenheit nach der Frist gelöscht, bleiben die Belege, und die Kasse bekommt keinen falschen Hinweis
        var spaeter = await AlsAsync(db, "bernd.albers", new(2027, 6, 1));
        await spaeter.An.AlteLoeschenAsync(A);
        nachher = await spaeter.B.TermineVorschauAsync(Quartal, A);
        (nachher.Zahler.Count, nachher.Hinweise.Count, nachher.SchonBerechnet).ShouldBe((0, 0, 1));
        (await spaeter.T.UebersichtAsync(Quartal, A)).TeilweiseGeloescht.ShouldBeTrue();
    }

    [Fact]
    public async Task Regel_Befreiung_Hoechstbetrag_und_eigene_Aufstellung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var transaktion = await db.Database.BeginTransactionAsync(A);   // wird nicht übernommen
        var (kasse, vorstand, elif) = (await AlsAsync(db, "bernd.albers"), await AlsAsync(db, "ute.hoffmann"), await VornameAsync(db, "Elif"));
        var tischtennis = await EinheitAsync(db, "Tischtennis");

        // Jede Person sieht nur sich und ihre Familie; der April ist bei 5 € gedeckelt
        var annas = await (await AlsAsync(db, "anna.brinkmann")).T.MeineAsync(A);
        annas.Select(m => (m.Quartal, m.BetragCent)).ShouldBe([("1. Quartal 2026", 450L), ("2. Quartal 2026", 800L)]);
        annas[1].Text.ShouldEndWith("Höchstbetrag erreicht");
        (await vorstand.T.MeineAsync(A)).ShouldBeEmpty();

        // Der letzte Termin ist nicht eingetragen
        (await kasse.T.UebersichtAsync(Heute, A)).OhneAnwesenheit.ShouldContain(o => o.Gruppe == "Tischtennis" && o.Termine >= 1);

        // Befreit ab Mitte März: Die Termine davor zählen
        (await GrundcodeAsync(() => vorstand.T.BefreiungenAsync(elif, A))).ShouldBe("NICHT_KASSENWART");
        await kasse.T.BefreienAsync(elif, Befreiungsgrund.Persoenlich, new(2026, 3, 15), null, A);
        (await kasse.B.TermineVorschauAsync(Quartal, A)).Zahler.Single(z => z.PersonId == elif).SummeCent.ShouldBe(300);
        (await kasse.T.BefreiungenAsync(elif, A)).ShouldHaveSingleItem().Art.ShouldBe(Befreiungsart.Terminbeitrag);

        // Neue Regel nur ab einem Quartalsbeginn und nie für vergangene Quartale
        (await GrundcodeAsync(() => kasse.T.SatzSetzenAsync(tischtennis, new(200), new(2026, 7, 2), A))).ShouldBe("QUARTAL_UNGUELTIG");
        (await GrundcodeAsync(() => kasse.T.SatzSetzenAsync(tischtennis, new(200), Quartal, A))).ShouldBe("QUARTAL_UNGUELTIG");
        (await GrundcodeAsync(() => kasse.T.SatzSetzenAsync(tischtennis, new(0), new(2026, 7, 1), A))).ShouldBe("BETRAG_UNGUELTIG");
        (await GrundcodeAsync(() => vorstand.T.SatzSetzenAsync(tischtennis, new(200), new(2026, 7, 1), A))).ShouldBe("NICHT_KASSENWART");
        await kasse.T.SatzSetzenAsync(tischtennis, new(200, 18, null, 2000), new(2026, 7, 1), A);
        (await kasse.T.UebersichtAsync(Heute, A)).Saetze.Single().Satz.BetragCent.ShouldBe(150);
        (await kasse.T.UebersichtAsync(new(2026, 9, 1), A)).Saetze.Single().Satz.JahrHoechstensCent.ShouldBe(2000);
        await kasse.T.SatzSetzenAsync(tischtennis, new(null), new(2026, 7, 1), A);
        (await kasse.T.UebersichtAsync(new(2026, 9, 1), A)).Saetze.ShouldBeEmpty();
    }

    [Fact]
    public async Task Altersgrenze_und_Hoechstbetrag_im_Jahr_ueber_Quartale()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (kasse, vorstand) = (await AlsAsync(db, "bernd.albers"), await AlsAsync(db, "ute.hoffmann"));
        var (elif, mats) = (await VornameAsync(db, "Elif"), await VornameAsync(db, "Mats"));
        // Ab dem laufenden Quartal: höchstens 8 € im Jahr; die E-Jugend zahlt erst ab 16, also niemand
        await kasse.T.SatzSetzenAsync(await EinheitAsync(db, "Tischtennis"), new(150, 16, null, 800), new(2026, 4, 1), A);
        await kasse.T.SatzSetzenAsync(await EinheitAsync(db, "Fußball E-Jugend"), new(100, 16), new(2026, 4, 1), A);
        var (id, _) = await kasse.B.TermineVorlegenAsync(Quartal, Heute.AddDays(40), A);
        await vorstand.B.FreigebenAsync(id, (await vorstand.B.LaufAsync(id, A))!.Vorschau!.Pruefwert, A);

        // Elif hat im 1. Quartal 6 € gezahlt, im 2. bleiben 2 €
        var juli = await AlsAsync(db, "bernd.albers", new(2026, 7, 5));
        var v = await juli.B.TermineVorschauAsync(new(2026, 6, 1), A);
        v.Zahler.Single(z => z.PersonId == elif).SummeCent.ShouldBe(200);
        v.Zahler.SelectMany(z => z.Posten).ShouldNotContain(p => p.Posten.PersonId == mats);
    }
}
