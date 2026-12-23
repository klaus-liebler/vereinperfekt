using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Saetze">Regeln am ersten Tag des Quartals; ohne sie gibt es nichts zu rechnen.</param>
/// <param name="Posten">Je Person und Gruppe höchstens einer, auch schon abgerechnete.</param>
/// <param name="OhneAlter">Wer da war, dessen Alter für die Altersgrenze aber fehlt.</param>
internal sealed record Terminstand(IReadOnlyList<Terminbeitrag> Saetze, IReadOnlyList<Beitragsposten> Posten, IReadOnlyList<Guid> OhneAlter);

/// <summary>
/// Rechnet den Beitrag für besuchte Termine eines Quartals (UC-311) aus der eingetragenen Anwesenheit; gespeichert wird nichts. Es zählt nur, wer als Mitglied
/// der Gruppe „da“ war, nie Begleitung oder Leitung. Ohne Rechteprüfung, die rufenden Dienste prüfen.
/// </summary>
internal static class Terminabrechnung
{
    public static Abrechnungszeitraum Quartal(DateOnly tag) => Abrechnungszeitraum.Um(tag, Beitragszeitraum.Quartal);

    /// <param name="nur">Nur diese Personen; leer = alle.</param>
    public static async Task<Terminstand> RechnenAsync(Datenbank db, DateOnly tag, IReadOnlyCollection<Guid>? nur, CancellationToken abbruch)
    {
        var q = Quartal(tag);
        var saetze = (await db.Gueltig<Terminbeitrag>(q.Von).AsNoTracking().ToListAsync(abbruch)).ToDictionary(s => s.EinheitId);
        if (saetze.Count == 0)
        {
            return new([], [], []);
        }

        var besuche = await (from a in db.Q<Anwesenheit>()
                             join g in db.Q<Gruppentermin>() on a.GruppenterminId equals g.Id
                             join r in db.Q<Regeltermin>() on g.RegelterminId equals (Guid?)r.Id into regel
                             from r in regel.DefaultIfEmpty()
                             let am = g.NeuesDatum ?? g.Datum
                             where g.BeendetDurchId == null && a.Rolle == Anwesenheitsrolle.Teilnehmend && a.Stand == Anwesenheitsstand.Anwesend && am >= q.Von && am <= q.Bis
                             select new { a.PersonId, Am = am, EinheitId = g.EinheitId ?? r!.EinheitId }).ToListAsync(abbruch);
        besuche = besuche.Where(b => saetze.ContainsKey(b.EinheitId) && nur?.Contains(b.PersonId) != false).ToList();
        var personen = besuche.Select(b => b.PersonId).Distinct().ToList();
        var geboren = await db.Gueltig<Personenkern>(q.Bis).Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => k.Geburtsdatum, abbruch);
        var befreit = (await db.Ueberschneidend<Befreiung>(q.Von, q.Bis.AddDays(1)).AsNoTracking()
            .Where(b => b.Art == Befreiungsart.Terminbeitrag && personen.Contains(b.PersonId)).ToListAsync(abbruch)).ToLookup(b => b.PersonId);
        var namen = await db.Gueltig<Einheitsangaben>(q.Bis).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var imJahr = await ImJahrAsync(db, q, personen, abbruch);

        var posten = new List<Beitragsposten>();
        var ohneAlter = new HashSet<Guid>();
        foreach (var b in besuche.Where(b => !befreit[b.PersonId].Any(x => x.GiltAm(b.Am))).GroupBy(b => (b.PersonId, b.EinheitId)).OrderBy(g => g.Key))
        {
            var satz = saetze[b.Key.EinheitId];
            if (satz.AbAlter > 0)
            {
                if (!geboren.TryGetValue(b.Key.PersonId, out var geburtsdatum))
                {
                    ohneAlter.Add(b.Key.PersonId);
                    continue;
                }

                if (Lebensalter.Alter(geburtsdatum, q.Von) < satz.AbAlter)
                {
                    continue;
                }
            }

            var tage = b.Select(x => x.Am).ToList();
            var cent = Terminbeitragsrechner.Betrag(satz, tage, imJahr.GetValueOrDefault(b.Key));
            posten.Add(new(b.Key.PersonId, b.Key.EinheitId, Positionsart.Terminbeitrag, cent,
                Terminbeitragsrechner.Text(namen.GetValueOrDefault(b.Key.EinheitId, "Frühere Gruppe"), satz, tage, cent)));
        }

        return new([.. saetze.Values], posten, [.. ohneAlter]);
    }

    /// <summary>Was für dieses Quartal je Person und Gruppe schon gefordert und nicht storniert ist.</summary>
    public static Task<Dictionary<(Guid PersonId, Guid EinheitId), long>> BerechnetAsync(Datenbank db, DateOnly tag, CancellationToken abbruch)
    {
        var von = Quartal(tag).Von;
        return SummenAsync(Gefordert(db, db.Q<Beitragslauf>().Where(l => l.Von == von)), abbruch);
    }

    /// <summary>Gibt es für das Quartal, in dem der Tag liegt, schon Forderungen für Termine dieser Gruppe?</summary>
    public static Task<bool> AbgerechnetAsync(Datenbank db, Guid einheitId, DateOnly tag, CancellationToken abbruch)
    {
        var von = Quartal(tag).Von;
        return Gefordert(db, db.Q<Beitragslauf>().Where(l => l.Von == von)).AnyAsync(p => p.EinheitId == einheitId, abbruch);
    }

    /// <summary>Ist die Anwesenheit seit dem ersten Tag noch da, oder hat die Löschfrist schon zugegriffen?</summary>
    public static async Task<bool> VollstaendigAsync(Datenbank db, DateOnly von, DateOnly heute, CancellationToken abbruch) => von >= await AeltesteAsync(db, heute, abbruch);

    /// <summary>Erster Tag, dessen Anwesenheit noch nicht gelöscht ist.</summary>
    public static async Task<DateOnly> AeltesteAsync(Datenbank db, DateOnly heute, CancellationToken abbruch) =>
        heute.AddDays(-(await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).Fristen.Anwesenheit);

    /// <summary>In den anderen Quartalen des Jahres gefordert, für den Höchstbetrag im Jahr.</summary>
    private static Task<Dictionary<(Guid PersonId, Guid EinheitId), long>> ImJahrAsync(Datenbank db, Abrechnungszeitraum q, List<Guid> personen, CancellationToken abbruch)
    {
        DateOnly von = new(q.Von.Year, 1, 1), bis = new(q.Von.Year, 12, 31);
        return SummenAsync(Gefordert(db, db.Q<Beitragslauf>().Where(l => l.Von >= von && l.Bis <= bis && l.Von != q.Von)).Where(p => personen.Contains(p.PersonId!.Value)), abbruch);
    }

    private static IQueryable<Forderungsposition> Gefordert(Datenbank db, IQueryable<Beitragslauf> laeufe) =>
        from p in db.Q<Forderungsposition>()
        join f in db.Q<Forderung>() on p.ForderungId equals f.Id
        join l in laeufe on f.BeitragslaufId equals l.Id
        where l.Art == Laufart.Termine && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)
        select p;

    private static async Task<Dictionary<(Guid PersonId, Guid EinheitId), long>> SummenAsync(IQueryable<Forderungsposition> positionen, CancellationToken abbruch) =>
        (await positionen.GroupBy(p => new { p.PersonId, p.EinheitId }).Select(g => new { g.Key.PersonId, g.Key.EinheitId, Summe = g.Sum(p => p.BetragCent) }).ToListAsync(abbruch))
        .ToDictionary(g => (g.PersonId!.Value, g.EinheitId!.Value), g => g.Summe);
}
