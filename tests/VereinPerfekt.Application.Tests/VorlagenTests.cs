using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Tests;

/// <summary>Checklisten-Vorlagen direkt anlegen und bearbeiten (FA-1411): jede Änderung ist eine neue Fassung.</summary>
public class VorlagenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private Application.Veranstaltungen.VorlagenDienst Dienst(Infrastructure.Persistenz.PostgresDatenbank db, Guid person, FesteZeit zeit)
    {
        var wer = new FesteAusfuehrung(person);
        return new(db, wer, zeit, new(db, wer, zeit, t.Turniere(db, person), new(db, wer, zeit)));
    }

    [Fact]
    public async Task Bearbeiten_ergibt_neue_Fassung_und_ueberschreibt_nichts()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var zeit = new FesteZeit(new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        async Task<Application.Veranstaltungen.VorlagenDienst> Als(string kennung) =>
            Dienst(db, await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A), zeit);
        async Task<string> Grundcode(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;
        var (jonas, elternteil) = (await Als("jonas.brinkmann"), await Als("kerstin.overbeck"));
        await using var transaktion = await db.Database.BeginTransactionAsync(A);

        Vorlagenpunkt[] punkte = [new(Veranstaltungsebene.Organisation, "Raum reservieren", -30), new(Veranstaltungsebene.Helfer, "Aufräumen", 1)];
        (await Grundcode(() => elternteil.SpeichernAsync(null, 0, "Vereinsabend", punkte, A))).ShouldBe("NICHT_ANLEGEN");
        (await Grundcode(() => jonas.SpeichernAsync(null, 0, "Vereinsabend", [], A))).ShouldBe("PUNKTE_UNGUELTIG");
        (await Grundcode(() => jonas.SpeichernAsync(null, 0, "Vereinsabend", [punkte[0] with { Fristtage = 9000 }], A))).ShouldBe("FRIST_UNGUELTIG");
        await jonas.SpeichernAsync(null, 0, "Vereinsabend", punkte, A);
        (await Grundcode(() => jonas.SpeichernAsync(null, 0, "vereinsabend", punkte, A))).ShouldBe("NAME_VERGEBEN");
        var v = (await jonas.ListeAsync(A)).Vorlagen.Single(x => x.Name == "Vereinsabend");
        (v.Fassung, v.Punkte.Count).ShouldBe((1, 2));

        await jonas.SpeichernAsync(v.Id, 1, "Vereinsabend", [punkte[1], punkte[0]], A);
        (await Grundcode(() => jonas.SpeichernAsync(v.Id, 1, "Vereinsabend", punkte, A))).ShouldBe("INZWISCHEN_GEAENDERT");
        await jonas.SpeichernAsync(v.Id, 2, "Spieleabend", [punkte[1], punkte[0]], A);   // nur der Name: keine neue Fassung
        v = (await jonas.ListeAsync(A)).Vorlagen.Single(x => x.Id == v.Id);
        (v.Name, v.Fassung, v.Punkte[0].Text).ShouldBe(("Spieleabend", 2, "Aufräumen"));
        (await db.Q<Checklistenfassung>().CountAsync(f => f.ChecklistenvorlageId == v.Id, A)).ShouldBe(2);
    }
}
