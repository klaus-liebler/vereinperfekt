using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;

namespace VereinPerfekt.Application.Personen;

/// <summary>
/// Unterscheidet Personen gleichen Namens in Auswahlfeldern (FA-205): der Jahrgang, und wo er fehlt oder ebenfalls gleich ist, der Ort. Die Seite fragt nur nach
/// Personen, die sie ohnehin zur Wahl stellt und deren Name darin mehrfach vorkommt; alle anderen Namen bleiben ohne Zusatz (Datensparsamkeit).
/// </summary>
public sealed class NamenszusatzDienst(Datenbank db, TimeProvider zeit)
{
    /// <summary>Welche Einträge einen Zusatz brauchen: Name mehrfach unter verschiedenen Personen.</summary>
    public static IReadOnlyList<(Guid Id, string Name)> Mehrdeutige(IEnumerable<(Guid Id, string Name)> eintraege) =>
        [.. eintraege.DistinctBy(e => e.Id).GroupBy(e => e.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).SelectMany(g => g)];

    public async Task<IReadOnlyDictionary<Guid, string>> ZusaetzeAsync(IReadOnlyCollection<(Guid Id, string Name)> eintraege, CancellationToken abbruch = default)
    {
        var mehrdeutig = Mehrdeutige(eintraege);
        if (mehrdeutig.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var heute = Vereinszeit.Heute(zeit);
        var ids = mehrdeutig.Select(e => e.Id).ToList();
        var jahre = await db.Gueltig<Personenkern>(heute).Where(k => ids.Contains(k.PersonId)).Select(k => new { k.PersonId, k.Geburtsdatum.Year })
            .ToDictionaryAsync(k => k.PersonId, k => k.Year, abbruch);
        var orte = (await db.Gueltig<Haushaltsmitgliedschaft>(heute).Where(h => ids.Contains(h.PersonId))
                .Join(db.Gueltig<Anschrift>(heute), h => h.HaushaltId, a => a.HaushaltId, (h, a) => new { h.PersonId, a.Ort }).ToListAsync(abbruch))
            .GroupBy(o => o.PersonId).ToDictionary(g => g.Key, g => string.Join(" und ", g.Select(o => o.Ort).Where(o => o.Length > 0).Distinct().Order(StringComparer.CurrentCulture)));

        var zusaetze = new Dictionary<Guid, string>();
        foreach (var gruppe in mehrdeutig.GroupBy(e => e.Name.Trim(), StringComparer.CurrentCultureIgnoreCase))
        {
            var verschieden = gruppe.All(e => jahre.ContainsKey(e.Id)) && gruppe.Select(e => jahre[e.Id]).Distinct().Count() == gruppe.Count();
            foreach (var (id, _) in gruppe)
            {
                var jahrgang = jahre.TryGetValue(id, out var jahr) ? $"Jahrgang {jahr}" : null;
                var ort = verschieden ? null : orte.GetValueOrDefault(id);
                if (string.Join(", ", new[] { jahrgang, ort }.Where(x => !string.IsNullOrEmpty(x))) is { Length: > 0 } zusatz)
                {
                    zusaetze[id] = zusatz;
                }
            }
        }

        return zusaetze;
    }
}
