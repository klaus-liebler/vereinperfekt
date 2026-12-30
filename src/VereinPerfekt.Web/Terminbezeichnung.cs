using System.Collections.Concurrent;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Web;

/// <summary>
/// Wie regelmäßige Termine heißen (FA-235), für Menü und Seiten: im ganzen Verein, je Gruppe und Tag oder für die Übersicht einer Person. Eigene Datenbankverbindung, weil Menü und Seite
/// gleichzeitig laden; kurz gemerkt, weil jede Seite danach fragt. Einmal je Verein registriert, im Mandantenbetrieb hat jeder seinen eigenen Dienstcontainer.
/// </summary>
public sealed class Terminbezeichnung(IServiceScopeFactory bereiche, TimeProvider zeit)
{
    private static readonly TimeSpan Merken = TimeSpan.FromMinutes(1);

    private volatile Gemerkt? gemerkt;

    /// <param name="JePerson">Bezeichnung der Übersicht je Person, nur für dieselbe Minute.</param>
    private sealed record Gemerkt(Terminbegriffe Begriffe, DateTimeOffset Seit, DateOnly Tag, ConcurrentDictionary<Guid, Terminbegriff> JePerson);

    private async ValueTask<Gemerkt> StandAsync(CancellationToken abbruch)
    {
        var (jetzt, heute) = (zeit.GetUtcNow(), Vereinszeit.Heute(zeit));
        if (gemerkt is { } g && g.Tag == heute && jetzt >= g.Seit && jetzt - g.Seit < Merken)
        {
            return g;
        }

        await using var bereich = bereiche.CreateAsyncScope();
        return gemerkt = new(await bereich.ServiceProvider.GetRequiredService<VereinsprofilDienst>().BegriffeAsync(abbruch), jetzt, heute, new());
    }

    /// <summary>Bezeichnung des Vereins, für alles, was mehrere Gruppen betrifft.</summary>
    public async ValueTask<Terminbegriff> LadenAsync(CancellationToken abbruch = default)
    {
        var s = await StandAsync(abbruch);
        return s.Begriffe.Verein(s.Tag);
    }

    /// <summary>Bezeichnung einer Gruppe, am Tag des Termins oder heute.</summary>
    public async ValueTask<Terminbegriff> FuerAsync(Guid einheit, DateOnly? tag = null, CancellationToken abbruch = default)
    {
        var s = await StandAsync(abbruch);
        return s.Begriffe.Fuer(einheit, tag ?? s.Tag);
    }

    /// <summary>Alle Bezeichnungen im Verein, für die Suche.</summary>
    public async ValueTask<IReadOnlyList<Terminbegriff>> AlleAsync(CancellationToken abbruch = default)
    {
        var s = await StandAsync(abbruch);
        return s.Begriffe.Alle(s.Tag);
    }

    /// <summary>Wie die Übersicht der Termine für diese Person heißt, im Menü und auf der Seite selbst.</summary>
    public async ValueTask<Terminbegriff> UebersichtAsync(Guid? person, CancellationToken abbruch = default)
    {
        var s = await StandAsync(abbruch);
        if (person is not { } p)
        {
            return s.Begriffe.Verein(s.Tag);
        }

        if (!s.JePerson.TryGetValue(p, out var begriff))
        {
            await using var bereich = bereiche.CreateAsyncScope();
            begriff = s.JePerson[p] = await bereich.ServiceProvider.GetRequiredService<TrainingDienst>().UebersichtsbegriffAsync(p, abbruch);
        }

        return begriff;
    }

    /// <summary>Nach einer Änderung im Vereinsprofil oder Organigramm.</summary>
    public void Vergessen() => gemerkt = null;
}
