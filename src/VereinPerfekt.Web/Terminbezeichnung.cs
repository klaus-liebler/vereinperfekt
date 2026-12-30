using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Web;

/// <summary>
/// Wie der Verein seine regelmäßigen Termine nennt (FA-235), für Menü und Seiten. Eigene Datenbankverbindung, weil Menü und Seite gleichzeitig laden;
/// kurz gemerkt, weil jede Seite danach fragt. Einmal je Verein registriert, im Mandantenbetrieb hat jeder seinen eigenen Dienstcontainer.
/// </summary>
public sealed class Terminbezeichnung(IServiceScopeFactory bereiche, TimeProvider zeit)
{
    private static readonly TimeSpan Merken = TimeSpan.FromMinutes(1);

    private volatile Gemerkt? gemerkt;

    private sealed record Gemerkt(Terminbegriff Begriff, DateTimeOffset Seit, DateOnly Tag);

    public async ValueTask<Terminbegriff> LadenAsync(CancellationToken abbruch = default)
    {
        var (jetzt, heute) = (zeit.GetUtcNow(), Vereinszeit.Heute(zeit));
        if (gemerkt is { } g && g.Tag == heute && jetzt >= g.Seit && jetzt - g.Seit < Merken)
        {
            return g.Begriff;
        }

        await using var bereich = bereiche.CreateAsyncScope();
        var begriff = (await bereich.ServiceProvider.GetRequiredService<VereinsprofilDienst>().ProfilAsync(heute, abbruch)).Termin;
        gemerkt = new(begriff, jetzt, heute);
        return begriff;
    }

    /// <summary>Nach einer Änderung im Vereinsprofil.</summary>
    public void Vergessen() => gemerkt = null;
}
