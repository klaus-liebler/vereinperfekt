using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Sponsoring;

/// <summary>
/// Sammelt, wie oft ein Monitor die Folie „Sponsoren“ gezeigt hat (FA-2404), damit nicht jede Folie die Datenbank beschreibt. Singleton; <see cref="EinblendungsDienst"/>
/// schreibt den Stand alle zehn Minuten und beim Beenden.
/// </summary>
public sealed class Einblendungszaehler
{
    private readonly ConcurrentDictionary<(Guid TurnierId, Guid OrganisationId), int> stand = new();

    public void Zaehlen(Guid turnierId, IEnumerable<Guid> organisationen, int anzahl = 1)
    {
        ArgumentNullException.ThrowIfNull(organisationen);
        foreach (var o in organisationen)
        {
            stand.AddOrUpdate((turnierId, o), anzahl, (_, bisher) => bisher + anzahl);
        }
    }

    internal List<(Guid TurnierId, Guid OrganisationId, int Anzahl)> Entnehmen() =>
        stand.Keys.ToList().Select(k => stand.TryRemove(k, out var n) ? (k.TurnierId, k.OrganisationId, n) : default).Where(x => x.n > 0).ToList();
}

/// <summary>Schreibt die gezählten Einblendungen und fasst sie für den Bericht an den Sponsor zusammen (UC-2404).</summary>
public sealed class EinblendungsDienst(Datenbank db, TimeProvider zeit, Einblendungszaehler zaehler)
{
    public async Task<int> SchreibenAsync(CancellationToken abbruch = default)
    {
        var gezaehlt = zaehler.Entnehmen();
        if (gezaehlt.Count == 0)
        {
            return 0;
        }

        try
        {
            // Nur am Turniertag, auch kurz nach Mitternacht: Ein Monitor, der vorher zur Probe läuft, zählt nicht.
            var heute = Vereinszeit.Heute(zeit);
            var turniere = gezaehlt.Select(g => g.TurnierId).Distinct().ToList();
            var laufend = await (from t in db.Q<Turnier>()
                                 join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id
                                 where turniere.Contains(t.Id) && v.ErsterTag.AddDays(t.Tagversatz) <= heute && v.ErsterTag.AddDays(t.Tagversatz) >= heute.AddDays(-1)
                                 select t.Id).ToListAsync(abbruch);
            var zaehlt = gezaehlt.Where(g => laufend.Contains(g.TurnierId)).ToList();
            if (zaehlt.Count == 0)
            {
                return 0;
            }

            var vorgang = db.AutomatikVorgang("Einblendungen gezählt", "Sponsoren auf dem Monitor", zeit);
            foreach (var (turnier, organisation, anzahl) in zaehlt)
            {
                var e = new Sponsoreinblendung { TurnierId = turnier, OrganisationId = organisation, Anzahl = anzahl };
                e.Durch(vorgang);
                db.Add(e);
            }

            await db.SaveChangesAsync(abbruch);
            return zaehlt.Count;
        }
        catch
        {
            foreach (var (turnier, organisation, anzahl) in gezaehlt)
            {
                zaehler.Zaehlen(turnier, [organisation], anzahl);   // beim nächsten Mal
            }

            throw;
        }
    }

    /// <summary>Einblendungen dieses Sponsors bei Turnieren in der Laufzeit (Ende ausschließlich).</summary>
    internal static async Task<Einblendungen?> SummeAsync(Datenbank db, Guid organisationId, DateOnly ab, DateOnly ende, CancellationToken abbruch)
    {
        var je = await (from e in db.Q<Sponsoreinblendung>()
                        join t in db.Q<Turnier>() on e.TurnierId equals t.Id
                        join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id
                        where e.OrganisationId == organisationId && v.ErsterTag.AddDays(t.Tagversatz) >= ab && v.ErsterTag.AddDays(t.Tagversatz) < ende
                        group e.Anzahl by e.TurnierId into g
                        select g.Sum()).ToListAsync(abbruch);
        return je.Count == 0 ? null : new(je.Sum(), je.Count);
    }
}

/// <summary>Wie oft das Logo auf Monitoren zu sehen war; jeder Bildschirm zählt einzeln.</summary>
public sealed record Einblendungen(int Anzahl, int Turniere)
{
    public string Text => $"{Anzahl:N0} Einblendungen auf den Monitoren bei {Turniere} {(Turniere == 1 ? "Turnier" : "Turnieren")}";
}
