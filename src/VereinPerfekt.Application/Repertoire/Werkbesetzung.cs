using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Repertoire;

/// <summary>Ein Posten, der in einer Aufführung gebraucht wird, mit dem Teil, den er dort übernimmt.</summary>
/// <param name="EinheitId">Gruppe des Postens.</param>
public sealed record Auffuehrungsposten(Guid ProgrammpunktId, Guid EinheitId, Guid WerkId, Guid WerkteilId, Guid PostenId);

/// <summary>Welche Posten ein Werk braucht: die eine Stelle für Probenplan, Einladung und Besetzungsübersicht.</summary>
public static class Werkbesetzung
{
    /// <summary>Angezeigter Titel je Abschnitt: der eigene, sonst der des Werks.</summary>
    public static async Task<Dictionary<Guid, string>> AbschnittstitelAsync(Datenbank db, IReadOnlyCollection<Guid> abschnitte, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        return await (from a in db.Q<Probenabschnitt>()
                      join w in db.Q<Werk>() on a.WerkId equals w.Id into werke
                      from w in werke.DefaultIfEmpty()
                      where abschnitte.Contains(a.Id)
                      select new { a.Id, Titel = a.Titel ?? w.Titel }).ToDictionaryAsync(x => x.Id, x => x.Titel, abbruch);
    }

    /// <summary>
    /// Laufende Posten je Abschnitt. Ist der Abschnitt das ganze Werk, ergeben sie sich aus der Einstudierung, sonst aus <see cref="Abschnittsposten"/>.
    /// Ein Abschnitt ohne Posten braucht die ganze Gruppe.
    /// </summary>
    public static async Task<ILookup<Guid, Guid>> PostenJeAbschnittAsync(Datenbank db, IReadOnlyCollection<Guid> abschnitte, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var genannt = await (from x in db.Q<Abschnittsposten>()
                             join a in db.Q<Probenabschnitt>() on x.ProbenabschnittId equals a.Id
                             join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
                             where abschnitte.Contains(a.Id) && a.Titel != null && x.BeendetDurchId == null && p.BeendetDurchId == null
                             select new { Abschnitt = a.Id, Posten = p.Id }).ToListAsync(abbruch);
        var ausWerk = await (from a in db.Q<Probenabschnitt>()
                             join t in db.Q<Werkteil>() on a.WerkId equals t.WerkId
                             join x in db.Q<Postenteil>() on t.Id equals x.WerkteilId
                             join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
                             where abschnitte.Contains(a.Id) && a.Titel == null && p.EinheitId == a.EinheitId
                                   && t.BeendetDurchId == null && x.BeendetDurchId == null && p.BeendetDurchId == null
                             select new { Abschnitt = a.Id, Posten = p.Id }).Distinct().ToListAsync(abbruch);
        return genannt.Concat(ausWerk).ToLookup(x => x.Abschnitt, x => x.Posten);
    }

    /// <summary>
    /// Posten, die eine Aufführung nach ihrer Programmfolge braucht. Nennt die Zeile ein Ensemble, zählen nur dessen Posten, sonst alle Gruppen, die das
    /// Werk einstudiert haben. Zugaben laden niemanden ein.
    /// </summary>
    public static async Task<IReadOnlyList<Auffuehrungsposten>> PostenJeProgrammpunktAsync(Datenbank db, IReadOnlyCollection<Guid> programmpunkte, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        return (await (from f in db.Q<Programmfolge>()
                       join k in db.Q<Programmpunkt>() on f.ProgrammpunktId equals k.Id
                       join t in db.Q<Werkteil>() on f.WerkId equals t.WerkId
                       join x in db.Q<Postenteil>() on t.Id equals x.WerkteilId
                       join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
                       where programmpunkte.Contains(k.Id) && !f.Zugabe && (f.EinheitId == null || f.EinheitId == p.EinheitId)
                             && f.BeendetDurchId == null && k.BeendetDurchId == null && t.BeendetDurchId == null && x.BeendetDurchId == null && p.BeendetDurchId == null
                       select new { Punkt = k.Id, p.EinheitId, t.WerkId, Teil = t.Id, Posten = p.Id }).Distinct().ToListAsync(abbruch))
            .Select(x => new Auffuehrungsposten(x.Punkt, x.EinheitId, x.WerkId, x.Teil, x.Posten)).ToList();
    }
}
