using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Bis">Letzter Tag des Nachweises.</param>
/// <param name="ErinnertAm">Die Person bzw. ihre Eltern haben Post bekommen.</param>
public sealed record AblaufenderNachweis(Guid PersonId, string Name, Ermaessigungsart Art, DateOnly Bis, DateTimeOffset? ErinnertAm);

/// <summary>Ermäßigungen, die in einem Zeitraum enden, ohne dass eine neue anschließt; nur für laufende Mitglieder. Ohne Rechteprüfung, die rufenden Dienste prüfen.</summary>
internal static class Ermaessigungsablauf
{
    public static async Task<IReadOnlyList<AblaufenderNachweis>> LadenAsync(Datenbank db, DateOnly heute, DateOnly bis, CancellationToken abbruch)
    {
        var liste = await db.Q<Ermaessigung>().AsNoTracking()
            .Where(e => e.ErsetztDurchId == null && e.GueltigVon <= heute && e.GueltigBis > heute && e.GueltigBis <= bis.AddDays(1)
                        && !db.Q<Ermaessigung>().Any(n => n.PersonId == e.PersonId && n.ErsetztDurchId == null && n.GueltigVon >= e.GueltigBis)
                        && db.Gueltig<Mitgliedschaft>(heute).Any(m => m.PersonId == e.PersonId))
            .Select(e => new { e.PersonId, e.Art, Ende = e.GueltigBis!.Value }).ToListAsync(abbruch);
        var ids = liste.Select(e => e.PersonId).ToList();
        var namen = await Zahlerregel.NamenAsync(db, heute, ids, abbruch);
        var erinnert = (await db.Q<Fristerinnerung>().Where(f => f.Anlass == Fristanlass.Ermaessigungsnachweis && ids.Contains(f.PersonId)).Select(f => new { f.PersonId, f.Stichtag, f.Vorgang.Zeitpunkt }).ToListAsync(abbruch))
            .ToDictionary(f => (f.PersonId, f.Stichtag), f => f.Zeitpunkt);
        return [.. liste.Select(e => new AblaufenderNachweis(e.PersonId, namen[e.PersonId], e.Art, e.Ende.AddDays(-1), erinnert.TryGetValue((e.PersonId, e.Ende.AddDays(-1)), out var z) ? z : null))
            .OrderBy(e => e.Bis).ThenBy(e => e.Name, StringComparer.CurrentCulture)];
    }
}
