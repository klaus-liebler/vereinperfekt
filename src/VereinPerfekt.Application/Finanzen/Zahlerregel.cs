using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Wer für wen zahlt, und die Namen dazu. Ohne Rechteprüfung; die rufenden Dienste prüfen.</summary>
internal static class Zahlerregel
{
    /// <summary>
    /// Eingetragener Zahler, sonst Erwachsene selbst, sonst eine Person mit der Befugnis „Zahlung“: zuerst aus demselben Haushalt, dann mit der
    /// kleinsten Mitgliedsnummer. Wer niemanden hat, fehlt im Ergebnis.
    /// </summary>
    public static async Task<Dictionary<Guid, Guid>> ZahlerAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var fest = await db.Gueltig<Beitragszahler>(tag).Where(b => personen.Contains(b.PersonId)).ToDictionaryAsync(b => b.PersonId, b => b.ZahlerPersonId, abbruch);
        var volljaehrig = await Familienrechte.VolljaehrigeAsync(db, tag, personen, abbruch);
        var eltern = (await Familienrechte.VertretungenAsync(db, tag, s => personen.Contains(s.KindId), abbruch))
            .Where(v => v.Befugnisse.Contains(Befugnis.Zahlung)).ToLookup(v => v.KindId, v => v.PersonId);
        var alle = personen.Concat(eltern.SelectMany(g => g)).ToList();
        var wohnungen = (await db.Gueltig<Haushaltsmitgliedschaft>(tag).Where(h => alle.Contains(h.PersonId)).ToListAsync(abbruch)).ToLookup(h => h.PersonId, h => h.HaushaltId);
        var nummern = await db.Q<Mitgliedsnummer>().Where(n => alle.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, n => n.Nummer, abbruch);
        var ergebnis = new Dictionary<Guid, Guid>();
        foreach (var p in personen)
        {
            var wer = fest.TryGetValue(p, out var f) ? f
                : volljaehrig.Contains(p) ? p
                : eltern[p].OrderByDescending(e => wohnungen[e].Intersect(wohnungen[p]).Any())
                    .ThenBy(e => nummern.GetValueOrDefault(e, int.MaxValue)).ThenBy(e => e).FirstOrDefault();
            if (wer != Guid.Empty)
            {
                ergebnis[p] = wer;
            }
        }

        return ergebnis;
    }

    /// <summary>„Nachname, Vorname“ von heute, ersatzweise der jüngste bekannte Name; jede angefragte Id hat einen Eintrag. Auch für Gäste (Bestellung) und Sponsoren.</summary>
    public static async Task<Dictionary<Guid, string>> NamenAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var bleibend = await Personenverbleib.BleibendAsync(db, personen, abbruch);
        var namen = (await db.Q<Personenname>().AsNoTracking().Where(n => n.ErsetztDurchId == null && bleibend.Values.Contains(n.PersonId)).ToListAsync(abbruch)).ToLookup(n => n.PersonId);
        // Startgeld eines Turniers zahlt der Gastverein; ohne Verein steht hier die gemeldete Person oder Mannschaft.
        var turnier = (await (from p in db.Q<Forderungsposition>()
                              join f in db.Q<Forderung>() on p.ForderungId equals f.Id
                              join m in db.Q<Turniermannschaft>() on p.TurniermannschaftId equals m.Id
                              where f.BestellungId != null && personen.Contains(f.BestellungId.Value)
                              select new { Bestellung = f.BestellungId!.Value, Name = db.Q<Organisation>().Where(o => o.Id == m.OrganisationId).Select(o => o.Name).FirstOrDefault() ?? m.Name })
            .Distinct().ToListAsync(abbruch)).ToLookup(x => x.Bestellung, x => x.Name);
        var gaeste = await db.Q<Bestellung>().Where(m => personen.Contains(m.Id)).ToDictionaryAsync(m => m.Id,
            m => turnier[m.Id].FirstOrDefault() ?? m.Name ?? (m.Zahlweg == Zahlweg.VorOrt ? "Verkauf vor Ort" : "Gast (Name gelöscht)"), abbruch);
        foreach (var o in await db.Q<Organisation>().Where(o => personen.Contains(o.Id)).Select(o => new { o.Id, o.Name }).ToListAsync(abbruch))
        {
            gaeste[o.Id] = o.Name;
        }

        return personen.Distinct().ToDictionary(p => p,
            p => gaeste.TryGetValue(p, out var gast) ? gast : (namen[bleibend[p]].FirstOrDefault(n => n.GiltAm(tag)) ?? namen[bleibend[p]].MaxBy(n => n.GueltigVon))?.Sortiername ?? "(ohne Namen)");
    }
}
