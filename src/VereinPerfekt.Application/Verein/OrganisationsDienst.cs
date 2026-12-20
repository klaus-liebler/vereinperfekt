using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Verein;

/// <summary>Fremde Vereine und Organisationen: einmal erfasst, von Turnieren, Einladungen und später Sponsoren gemeinsam genutzt.</summary>
public static class OrganisationsDienst
{
    /// <summary>
    /// Organisation zum Namen (Schreibweise egal, „Sportverein Auental“ ≠ „SV Auental“), sonst neu angelegt mit dem Vorgang der Aktion, die sie
    /// braucht.
    /// </summary>
    internal static async Task<Organisation> FindenOderAnlegenAsync(Datenbank db, string name, Vorgang vorgang, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var gesucht = Suchtext.Normalisieren(name);
        var vorhanden = db.ChangeTracker.Entries<Organisation>().Select(e => e.Entity).FirstOrDefault(o => Suchtext.Normalisieren(o.Name) == gesucht)
                        ?? (await db.Q<Organisation>().ToListAsync(abbruch)).FirstOrDefault(o => Suchtext.Normalisieren(o.Name) == gesucht);
        if (vorhanden is not null)
        {
            return vorhanden;
        }

        var neu = new Organisation { Name = name.Trim() };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        return neu;
    }
}
