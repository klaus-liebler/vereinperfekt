using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Was Startgeld bei Läufen (FA-2302) und Turnieren (FA-819) gemeinsam hat. Ohne Rechteprüfung und ohne Transaktion; die rufenden Dienste sorgen dafür.</summary>
internal static class Startgeldregel
{
    /// <summary>In 14 Tagen, spätestens am Tag der Veranstaltung.</summary>
    public static DateOnly Faellig(DateOnly heute, DateOnly tag) => heute.AddDays(14) < tag ? heute.AddDays(14) : tag > heute ? tag : heute;

    /// <param name="db">Datenbank.</param>
    /// <param name="positionen">Positionen, die zu den Gemeldeten gehören, auch aus stornierten Belegen.</param>
    /// <param name="bezug">Wofür eine Position gefordert ist.</param>
    /// <param name="gemeldete">Startplätze oder Mannschaften; jede bekommt einen Eintrag.</param>
    /// <param name="abbruch">Abbruch.</param>
    public static async Task<Dictionary<Guid, Startgeldstand>> StaendeAsync(Datenbank db, IQueryable<Forderungsposition> positionen, Func<Forderungsposition, Guid> bezug, IReadOnlyCollection<Guid> gemeldete,
        CancellationToken abbruch)
    {
        var posten = await positionen.AsNoTracking().Select(p => new { Position = p, Storniert = db.Q<Forderungsstorno>().Any(s => s.ForderungId == p.ForderungId) }).ToListAsync(abbruch);
        var forderungen = posten.Where(p => !p.Storniert).Select(p => p.Position.ForderungId).Distinct().ToList();
        var bezahlt = (await db.Q<Forderung>().Where(f => forderungen.Contains(f.Id)
                && db.Q<Zahlung>().Where(z => z.ForderungId == f.Id).Sum(z => z.BetragCent) >= db.Q<Forderungsposition>().Where(p => p.ForderungId == f.Id).Sum(p => p.BetragCent))
            .Select(f => f.Id).ToListAsync(abbruch)).ToHashSet();
        var je = posten.ToLookup(p => bezug(p.Position), p => (p.Storniert, p.Position.ForderungId));
        return gemeldete.Distinct().ToDictionary(g => g, g => !je[g].Any() ? Startgeldstand.Frei
            : je[g].All(p => p.Storniert) ? Startgeldstand.Erlassen
            : je[g].Where(p => !p.Storniert).All(p => bezahlt.Contains(p.ForderungId)) ? Startgeldstand.Bezahlt : Startgeldstand.Offen);
    }

    /// <summary>
    /// Nimmt die Forderung für Abgemeldete zurück. Ist noch nichts gezahlt, wird sie storniert und für die übrigen Positionen neu gefordert. Gezahltes
    /// erstattet die Kasse nach der Ausschreibung (⚑ Regel prüfen); von selbst geschieht nichts.
    /// </summary>
    /// <param name="db">Datenbank.</param>
    /// <param name="vorgang">Vorgang des rufenden Dienstes.</param>
    /// <param name="weg">Positionen der Abgemeldeten.</param>
    /// <param name="bleibt">Positionen, die weiter gelten.</param>
    /// <param name="faellig">Fälligkeit der neuen Forderung.</param>
    /// <param name="abbruch">Abbruch.</param>
    /// <returns>Ob schon Geld eingegangen oder unterwegs ist.</returns>
    public static async Task<bool> ZuruecknehmenAsync(Datenbank db, Vorgang vorgang, IQueryable<Forderungsposition> weg, IQueryable<Forderungsposition> bleibt, DateOnly faellig, CancellationToken abbruch)
    {
        var (gezahlt, storniert) = await StornierenAsync(db, vorgang, weg, bleibt, abbruch);
        foreach (var (bestellung, rest) in storniert)
        {
            await BestellDienst.FordernAsync(db, vorgang, bestellung, faellig, rest, abbruch);
            await db.SaveChangesAsync(abbruch);   // die nächste Forderung braucht die nächste Nummer
        }

        return gezahlt;
    }

    /// <summary>Storniert die Forderungen, in denen etwas aus <paramref name="weg"/> steht, solange nichts gezahlt oder unterwegs ist; speichert.</summary>
    /// <returns>Ob etwas schon gezahlt ist, und je Storno die Bestellung mit dem, was daraus neu zu fordern ist.</returns>
    public static async Task<(bool Gezahlt, List<(Guid Bestellung, List<Forderungsposition> Uebrig)> Storniert)> StornierenAsync(Datenbank db, Vorgang vorgang, IQueryable<Forderungsposition> weg,
        IQueryable<Forderungsposition> bleibt, CancellationToken abbruch)
    {
        var storniert = new List<(Guid Bestellung, List<Forderungsposition> Uebrig)>();
        var forderungen = await db.Q<Forderung>().AsNoTracking().Where(f => weg.Any(p => p.ForderungId == f.Id) && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)).ToListAsync(abbruch);
        var gezahlt = false;
        foreach (var f in forderungen)
        {
            await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
            if (await db.Q<Zahlung>().Where(z => z.ForderungId == f.Id).SumAsync(z => z.BetragCent, abbruch) > 0 || await OnlinezahlungsDienst.Laufende(db).AnyAsync(o => o.ForderungId == f.Id, abbruch))
            {
                gezahlt = true;
                continue;
            }

            BestellDienst.Stornieren(db, f.Id, vorgang);
            var rest = await bleibt.AsNoTracking().Where(p => p.ForderungId == f.Id).ToListAsync(abbruch);
            storniert.Add((f.BestellungId!.Value, rest.Select(p => new Forderungsposition
            {
                LaufstartId = p.LaufstartId, TurniermannschaftId = p.TurniermannschaftId, Art = p.Art, BetragCent = p.BetragCent, Text = p.Text,
            }).ToList()));
        }

        await db.SaveChangesAsync(abbruch);
        return (gezahlt, storniert);
    }
}
