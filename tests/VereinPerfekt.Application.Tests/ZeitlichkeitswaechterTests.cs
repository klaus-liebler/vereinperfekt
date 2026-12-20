using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Tests;

/// <summary>Die Datenbank lehnt Änderungen ab, die nicht zur Zeitlichkeit der Tabelle passen (Klaus, 20.12.2026: Modell sauber halten).</summary>
public class ZeitlichkeitswaechterTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Arbeitsdaten_nur_mit_Vorgang_Ereignisse_nie_bitemporale_Versionen_nur_durch_Ersetzen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zuruecknehmen = await db.Database.BeginTransactionAsync(A);

        var hinweis = await db.Q<Hinweisfolie>().FirstAsync(A);
        hinweis.Titel = "Ohne Vorgang";
        (await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync(A))).Message.ShouldContain("ohne Vorgang");
        var vorgang = Vorgang.Neu("Hinweis geändert", DateTimeOffset.UtcNow, Kanal.Verwaltung);
        db.Add(vorgang);
        hinweis.GeaendertVon(vorgang);
        await db.SaveChangesAsync(A);

        db.ChangeTracker.Clear();
        var meldung = await db.Q<Ergebnismeldung>().FirstAsync(A);
        meldung.ToreHeim++;
        (await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync(A))).Message.ShouldContain("unveränderlich");

        db.ChangeTracker.Clear();
        var name = await db.Q<Personenname>().FirstAsync(A);
        db.Remove(name);
        (await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync(A))).Message.ShouldContain("nie gelöscht");
    }
}
