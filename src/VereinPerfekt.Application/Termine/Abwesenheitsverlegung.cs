using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Termine;

/// <summary>
/// Termine, die aus einer gemeldeten Abwesenheit hinaus verlegt sind (FA-711): Die Absage galt dem alten Tag. Die Frage ist wieder offen, die Person bzw. ihre Familie erfährt es;
/// wer nach der Meldung selbst geantwortet hat, bleibt dabei. Beim Verlegen eines Trainings sofort, alles andere stündlich.
/// </summary>
internal static class Abwesenheitsverlegung
{
    private const string Regel = "Termin aus der gemeldeten Abwesenheit hinaus verlegt";

    /// <summary>Läuft unter der Sperre des Aufrufers und speichert.</summary>
    /// <param name="gruppentermin">Nur dieser Termin; leer = alle Ziele.</param>
    public static async Task<int> LoesenAsync(Datenbank db, Postausgang postausgang, TimeProvider zeit, Guid? gruppentermin, CancellationToken abbruch)
    {
        var heute = Vereinszeit.Heute(zeit);
        Vorgang? vorgang = null;
        Vorgang Einmal() => vorgang ??= db.AutomatikVorgang("Abmeldung nach Verlegung gelöst", Regel, zeit);
        await AnfragenBeendenAsync(db, heute, gruppentermin, Einmal, abbruch);

        var absagen = await (from r in db.Q<Rueckmeldung>().AsNoTracking()
                             join a in db.Q<Abwesenheit>().AsNoTracking() on r.AbwesenheitId equals a.Id
                             where r.Antwort == Antwort.Absage && a.BeendetDurchId == null && (gruppentermin == null || r.GruppenterminId == gruppentermin)
                             select new { Absage = r, a.Von, a.Bis }).ToListAsync(abbruch);
        var ziele = absagen.Count == 0 ? [] : await ZieleAsync(db, heute, absagen.ConvertAll(x => x.Absage), abbruch);
        var geloest = 0;
        foreach (var x in absagen.Where(x => ziele.TryGetValue(x.Absage.ZielId(), out var z) && z.Datum >= heute && (z.Datum < x.Von || z.Datum > x.Bis)))
        {
            var (ziel, person) = (x.Absage.ZielId(), x.Absage.PersonId);
            var letzte = await ZumZiel(db, x.Absage).Where(r => r.PersonId == person).OrderByDescending(r => r.Vorgang.Zeitpunkt).ThenByDescending(r => r.Id).Select(r => r.Id).FirstAsync(abbruch);
            if (letzte != x.Absage.Id)
            {
                continue;
            }

            var a = x.Absage;
            var offen = new Rueckmeldung
            {
                GruppenterminId = a.GruppenterminId, AuswaertsteilnahmeId = a.AuswaertsteilnahmeId, VeranstaltungId = a.VeranstaltungId, ProgrammpunktId = a.ProgrammpunktId,
                TurniermannschaftId = a.TurniermannschaftId, FremdspielId = a.FremdspielId, PersonId = person,
            };
            offen.Durch(Einmal());
            db.Add(offen);
            var z = ziele[ziel];
            await Familienpost.AnAsync(db, postausgang, Einmal(), heute, [person], z.Link, "Termin verlegt: Abmeldung gilt nicht mehr",
                $"{z.Titel} ist jetzt am {z.Datum:dd.MM.yyyy} und liegt damit außerhalb der gemeldeten Abwesenheit ({x.Von:dd.MM.} bis {x.Bis:dd.MM.yyyy}). Die Abmeldung gilt dafür nicht mehr. "
                + $"Bitte am Termin zu- oder absagen.{(z.Link.Length > 0 ? $"\n\nZum Termin in VereinPerfekt: {z.Link}" : "")}", "Abwesenheit", abbruch);
            geloest++;
        }

        if (vorgang is not null)
        {
            await db.SaveChangesAsync(abbruch);
        }

        return geloest;
    }

    /// <summary>Alle Rückmeldungen zum selben Ziel.</summary>
    public static IQueryable<Rueckmeldung> ZumZiel(Datenbank db, Rueckmeldung a) => db.Q<Rueckmeldung>().Where(r => r.GruppenterminId == a.GruppenterminId && r.AuswaertsteilnahmeId == a.AuswaertsteilnahmeId
        && r.VeranstaltungId == a.VeranstaltungId && r.ProgrammpunktId == a.ProgrammpunktId && r.TurniermannschaftId == a.TurniermannschaftId && r.FremdspielId == a.FremdspielId);

    /// <summary>Unbeantwortete Anfragen um Vertretung sind hinfällig. Wer schon zugesagt hat, bekommt beim Verlegen Bescheid und behält den Termin, bis die Leitung es anders regelt.</summary>
    private static async Task AnfragenBeendenAsync(Datenbank db, DateOnly heute, Guid? gruppentermin, Func<Vorgang> vorgang, CancellationToken abbruch)
    {
        foreach (var v in await (from v in db.Q<Vertretungsanfrage>()
                                 join a in db.Q<Abwesenheit>() on v.AbwesenheitId equals a.Id
                                 join g in db.Q<Gruppentermin>() on v.GruppenterminId equals g.Id
                                 where v.BeendetDurchId == null && v.Antwort == null && (gruppentermin == null || g.Id == gruppentermin) && (g.NeuesDatum ?? g.Datum) >= heute
                                     && ((g.NeuesDatum ?? g.Datum) < a.Von || (g.NeuesDatum ?? g.Datum) > a.Bis)
                                 select v).ToListAsync(abbruch))
        {
            v.BeendetVon(vorgang());
        }
    }

    private sealed record Ziel(string Titel, DateOnly Datum, string Link);

    private static async Task<Dictionary<Guid, Ziel>> ZieleAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Rueckmeldung> absagen, CancellationToken abbruch)
    {
        // Eine Aufführung kann mehrere Gruppen haben; Tag und Titel sind für alle gleich
        var punkte = absagen.Select(r => r.ProgrammpunktId).OfType<Guid>().Distinct().ToList();
        var auffuehrungen = await db.Q<Einladung>().AsNoTracking().Where(e => e.ProgrammpunktId != null && punkte.Contains(e.ProgrammpunktId.Value)).ToListAsync(abbruch);
        var fragen = absagen.Where(r => r.ProgrammpunktId is null && r.VeranstaltungId is null).DistinctBy(r => r.ZielId())
            .Select(r => new Einladung { GruppenterminId = r.GruppenterminId, AuswaertsteilnahmeId = r.AuswaertsteilnahmeId, TurniermannschaftId = r.TurniermannschaftId, FremdspielId = r.FremdspielId, EinheitId = Guid.Empty })
            .Concat(auffuehrungen.DistinctBy(e => e.ProgrammpunktId)).ToList();
        var gefunden = await Einladungsziele.FuerAsync(db, heute, fragen, abbruch);
        var ergebnis = fragen.Where(f => gefunden.TryGetValue(f.Id, out var z) && z.Ausfall is null)
            .ToDictionary(f => f.ZielId(), f => gefunden[f.Id] is var z ? new Ziel($"{z.Titel}{(z.Titel.Contains(z.Gruppe, StringComparison.Ordinal) ? "" : $" ({z.Gruppe})")}", z.Datum, z.Link) : null!);
        var feste = absagen.Select(r => r.VeranstaltungId).OfType<Guid>().Distinct().ToList();
        foreach (var v in await db.Q<Veranstaltung>().AsNoTracking().Where(v => feste.Contains(v.Id) && v.BeendetDurchId == null).ToListAsync(abbruch))
        {
            ergebnis[v.Id] = new(v.Name, v.ErsterTag, "");
        }

        return ergebnis;
    }
}
