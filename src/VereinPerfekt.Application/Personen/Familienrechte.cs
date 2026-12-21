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
        var sperren = (await db.Gueltig<Sperre>(tag).Where(s => kinder.Contains(s.KindId)).ToListAsync(abbruch)).ToLookup(s => (s.KindId, s.GesperrtePersonId), s => s.Art);
        return beziehungen.Where(b => versionen.ContainsKey(b.Id))
            .Select(b => new Vertretung(b.KindId, b.PersonId, versionen[b.Id].Art, Befugnisregel.Wirksam(versionen[b.Id].Art,
                abweichungen[b.Id].ToDictionary(a => a.Befugnis, a => a.Erteilt), volljaehrige.Contains(b.KindId), sperren[(b.KindId, b.PersonId)].ToList())))
            .ToList();
    }

    /// <summary>Wer Post für diese Personen bekommt (Eltern, Vormund, rechtliche Betreuung), je vertretener Person.</summary>
    public static async Task<ILookup<Guid, Guid>> ZustellberechtigteAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await VertretungenAsync(db, tag, s => personen.Contains(s.KindId), abbruch))
        .Where(v => v.Befugnisse.Contains(Befugnis.Zustellung)).ToLookup(v => v.KindId, v => v.PersonId);

    /// <summary>Wer am Tag volljährig ist; ohne bekanntes Geburtsdatum gilt jemand als minderjährig, außer als Elternteil.</summary>
    public static async Task<HashSet<Guid>> VolljaehrigeAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var geboren = await db.Gueltig<Personenkern>(tag).Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => k.Geburtsdatum, abbruch);
        var ohne = personen.Where(p => !geboren.ContainsKey(p)).ToList();
        // Eltern ohne Geburtsdatum (z. B. aus einem Import): Wer für ein Kind sorgt, gilt als erwachsen.
        var eltern = ohne.Count == 0 ? [] : await db.Q<Sorgebeziehung>()
            .Where(s => ohne.Contains(s.PersonId) && db.Gueltig<Sorgebeziehungsversion>(tag).Any(v => v.SorgebeziehungId == s.Id)).Select(s => s.PersonId).ToListAsync(abbruch);
        return geboren.Where(g => Lebensalter.Volljaehrig(g.Value, tag)).Select(g => g.Key).Concat(eltern).ToHashSet();
    }
}
