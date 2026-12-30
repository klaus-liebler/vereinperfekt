using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Planung;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>
/// Freigegebene, noch nicht gebuchte Auslagen als Vormerkung (FA-320), ohne die, auf deren Erstattung verzichtet wurde. Sie zählen in dem Jahr, in dem sie noch offen sind, denn gerechnet wird der Geldfluss;
/// eine Kategorie bekommen sie erst beim Buchen. Ohne Namen, der steht in der Auslage.
/// </summary>
public sealed class Auslagenvormerkung(Datenbank db, TimeProvider zeit) : IVormerkungsquelle
{
    public async Task<IReadOnlyList<OffenerBetrag>> OffeneBetraegeAsync(DateOnly von, DateOnly bis, CancellationToken abbruch = default)
    {
        var heute = Vereinszeit.Heute(zeit);
        return heute < von || heute >= bis ? []
            : [.. (await db.Q<Auslage>().Where(a => a.BeendetDurchId == null && a.FreigegebenDurchId != null && a.VerzichtDurchId == null && (a.BuchungId == null || db.Q<Buchung>().Any(s => s.StornierteBuchungId == a.BuchungId)))
                .OrderBy(a => a.Id).Select(a => new { a.BetragCent, a.Zweck, a.EinheitId, a.VeranstaltungId }).ToListAsync(abbruch))
                .Select(a => new OffenerBetrag(Geldseite.Ausgabe, a.BetragCent, heute, a.Zweck, "Auslage", null, new Dictionary<string, string>
                {
                    [PlanungsDienst.Abteilung] = a.EinheitId.ToString(), [PlanungsDienst.Veranstaltung] = a.VeranstaltungId?.ToString() ?? "",
                }))];
    }
}
