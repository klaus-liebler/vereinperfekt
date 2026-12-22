using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Personen;

namespace VereinPerfekt.Application.Personen;

/// <summary>
/// Welcher Eintrag heute gilt, wenn jemand doppelt erfasst war (FA-233). Nach dem Zusammenführen hat der doppelte keinen Namen mehr; das Wenige, was
/// bei ihm bleibt (z. B. eine zweite Forderung im selben Beitragslauf), zeigt den Namen des bleibenden.
/// </summary>
internal static class Personenverbleib
{
    /// <summary>Doppelter Eintrag und der, in dem er aufging.</summary>
    public static Task<Dictionary<Guid, Guid>> KetteAsync(Datenbank db, CancellationToken abbruch) =>
        db.Q<Dublettenentscheidung>().Where(d => d.Art == Dublettenart.Zusammengefuehrt && d.BeendetDurchId == null).ToDictionaryAsync(d => d.PersonId, d => d.AnderePersonId, abbruch);

    /// <summary>Zu jeder Id der bleibende Eintrag, meist sie selbst.</summary>
    public static async Task<Dictionary<Guid, Guid>> BleibendAsync(Datenbank db, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var kette = personen.Count == 0 ? [] : await KetteAsync(db, abbruch);
        return personen.Distinct().ToDictionary(p => p, p => Zusammenfuehrung.Bleibend(p, kette));
    }

    /// <summary>Die Person und alle Einträge, die in ihr aufgegangen sind: Dort steht noch Historie, auch frühere Namen.</summary>
    public static async Task<IReadOnlyList<Guid>> MitAufgegangenenAsync(Datenbank db, Guid personId, CancellationToken abbruch) =>
        [personId, .. Zusammenfuehrung.Aufgegangen(personId, await KetteAsync(db, abbruch))];

    /// <summary>„Vorname Nachname“ am Tag.</summary>
    public static Task<Dictionary<Guid, string>> NamenAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        LadenAsync(db, db.Gueltig<Personenname>(tag), personen, abbruch);

    /// <summary>„Vorname Nachname“, jüngster bekannter Name, auch von Ausgeschiedenen.</summary>
    public static Task<Dictionary<Guid, string>> LetzteNamenAsync(Datenbank db, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        LadenAsync(db, db.Q<Personenname>().Where(n => n.ErsetztDurchId == null), personen, abbruch);

    private static async Task<Dictionary<Guid, string>> LadenAsync(Datenbank db, IQueryable<Personenname> quelle, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        if (personen.Count == 0)
        {
            return [];
        }

        var bleibend = await BleibendAsync(db, personen, abbruch);
        var ids = bleibend.Values.Distinct().ToList();
        var namen = (await quelle.AsNoTracking().Where(n => ids.Contains(n.PersonId)).ToListAsync(abbruch))
            .GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.MaxBy(n => n.GueltigVon)!.Anzeigename);
        return bleibend.Where(b => namen.ContainsKey(b.Value)).ToDictionary(b => b.Key, b => namen[b.Value]);
    }
}
