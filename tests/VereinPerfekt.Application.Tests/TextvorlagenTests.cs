using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Vorlagen für Rundschreiben (FA-227).</summary>
public class TextvorlagenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private TextvorlagenDienst Dienst(PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), Zeit, t.Dienst(db, wer, Heute));

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string nachname, string vorname) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    [Fact]
    public async Task Eigene_Vorlagen_ersetzen_die_Beispiele_lassen_sich_umbenennen_und_beenden()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, Jonas);
        (await d.ListeAsync(A)).ShouldAllBe(v => v.Mitgeliefert);

        await d.SpeichernAsync(null, "Ausfall", "Training fällt aus", "heute kein Training. {Absender}", A);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.SpeichernAsync(null, "Ausfall", "x", "y", A))).Grundcode.ShouldBe("NAME_VERGEBEN");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.SpeichernAsync(null, "Neu", "x", "Hallo {Vornme}", A))).Grundcode.ShouldBe("PLATZHALTER_UNBEKANNT");
        (await d.ListeAsync(A)).Single().ShouldSatisfyAllConditions(v => v.Name.ShouldBe("Ausfall"), v => v.Mitgeliefert.ShouldBeFalse());

        await d.SpeichernAsync("Ausfall", "Trainingsausfall", "fällt aus", "heute kein Training.", A);
        (await d.ListeAsync(A)).Single().Name.ShouldBe("Trainingsausfall");

        await d.BeendenAsync("Trainingsausfall", A);
        (await d.ListeAsync(A)).ShouldAllBe(v => v.Mitgeliefert);

        var lena = await PersonAsync(db, "Kemper", "Lena");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).SpeichernAsync(null, "X", "x", "y", A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
    }
}
