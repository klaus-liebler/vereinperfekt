using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Personen;

namespace VereinPerfekt.Application.Personen;

/// <summary>Gültige Sorgebeziehung mit den am Stichtag wirksamen Befugnissen.</summary>
internal sealed record Vertretung(Guid KindId, Guid PersonId, Sorgeart Art, IReadOnlyList<Befugnis> Befugnisse);

/// <summary>
/// Die eine Stelle, die Sorgebeziehungen, Abweichungen, Volljährigkeit und Sperren zusammenführt (FA-210). Ohne Rechteprüfung; die rufenden
/// Dienste prüfen, wer das Ergebnis sehen darf.
/// </summary>
internal static class Familienrechte
{
    public static async Task<List<Vertretung>> VertretungenAsync(Datenbank db, DateOnly tag, Expression<Func<Sorgebeziehung, bool>> auswahl,
        CancellationToken abbruch)
    {
        var beziehungen = await db.Q<Sorgebeziehung>().AsNoTracking().Where(auswahl).ToListAsync(abbruch);
        var ids = beziehungen.Select(b => b.Id).ToList();
        var kinder = beziehungen.Select(b => b.KindId).Distinct().ToList();
        var versionen = await db.Gueltig<Sorgebeziehungsversion>(tag).Where(v => ids.Contains(v.SorgebeziehungId)).ToDictionaryAsync(v => v.SorgebeziehungId, abbruch);
        var abweichungen = (await db.Gueltig<Befugnisabweichung>(tag).Where(a => ids.Contains(a.SorgebeziehungId)).ToListAsync(abbruch)).ToLookup(a => a.SorgebeziehungId);
        var volljaehrige = await VolljaehrigeAsync(db, tag, kinder, abbruch);
        var sperren = (await db.Gueltig<Sperre>(tag).Where(s => kinder.Contains(s.KindId)).Select(s => new { s.KindId, s.GesperrtePersonId }).ToListAsync(abbruch))
            .Select(s => (s.KindId, s.GesperrtePersonId)).ToHashSet();
        return beziehungen.Where(b => versionen.ContainsKey(b.Id))
            .Select(b => new Vertretung(b.KindId, b.PersonId, versionen[b.Id].Art, Befugnisregel.Wirksam(versionen[b.Id].Art,
                abweichungen[b.Id].ToDictionary(a => a.Befugnis, a => a.Erteilt), volljaehrige.Contains(b.KindId), sperren.Contains((b.KindId, b.PersonId)))))
            .ToList();
    }

    /// <summary>Wer Post für diese Personen bekommt (Eltern, Vormund, rechtliche Betreuung), je vertretener Person.</summary>
    public static async Task<ILookup<Guid, Guid>> ZustellberechtigteAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await VertretungenAsync(db, tag, s => personen.Contains(s.KindId), abbruch))
        .Where(v => v.Befugnisse.Contains(Befugnis.Zustellung)).ToLookup(v => v.KindId, v => v.PersonId);

    /// <summary>Wer am Tag volljährig ist; ohne bekanntes Geburtsdatum gilt jemand als minderjährig.</summary>
    public static async Task<HashSet<Guid>> VolljaehrigeAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await db.Gueltig<Personenkern>(tag).Where(k => personen.Contains(k.PersonId)).ToListAsync(abbruch))
        .Where(k => Lebensalter.Volljaehrig(k.Geburtsdatum, tag)).Select(k => k.PersonId).ToHashSet();
}
