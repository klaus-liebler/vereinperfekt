using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Pflichtstunden einer Person in einem Jahr. <paramref name="Fehlend"/> ist nach dem Ausgleich in der Familie gerechnet.</summary>
public sealed record Stundenkonto(Guid PersonId, int Soll, int Geleistet, int Fehlend, long ErsatzCent)
{
    public int AusFamilie => Math.Max(0, Soll - Geleistet) - Fehlend;
}

/// <param name="Regel">Regel am 1. Januar; ohne sie gibt es kein Soll.</param>
/// <param name="Konten">Wer ein Soll hat oder geholfen hat.</param>
/// <param name="OhneAlter">Mitglieder ohne Geburtsdatum, für die sich kein Soll rechnen lässt.</param>
/// <param name="Unbestaetigt">Wen eine vergangene Schicht betrifft, deren Zeit noch niemand bestätigt hat.</param>
internal sealed record Stundenjahr(Pflichtstundenregel? Regel, IReadOnlyDictionary<Guid, Stundenkonto> Konten, IReadOnlyList<Guid> OhneAlter, IReadOnlySet<Guid> Unbestaetigt);

/// <summary>Rechnet die Stundenkonten eines Kalenderjahrs; gespeichert wird nichts. Ohne Rechteprüfung, die rufenden Dienste prüfen.</summary>
internal static class Stundenrechnung
{
    public static string Stunden(int minuten) => (minuten / 60m).ToString("0.##", CultureInfo.GetCultureInfo("de-DE")) + (minuten == 60 ? " Stunde" : " Stunden");

    public static async Task<Stundenjahr> RechnenAsync(Datenbank db, int jahr, DateOnly heute, CancellationToken abbruch)
    {
        DateOnly von = new(jahr, 1, 1), ende = new(jahr + 1, 1, 1);
        var regel = await db.Gueltig<Pflichtstundenregel>(von).FirstOrDefaultAsync(abbruch);
        var schichten = await (from z in db.Q<Schichtzusage>()
                               join s in db.Q<Schicht>() on z.SchichtId equals s.Id
                               join v in db.Q<Veranstaltung>() on s.VeranstaltungId equals v.Id
                               where z.BeendetDurchId == null && v.Datum >= von && v.Datum < ende
                                     && (z.GeleisteteMinuten > 0 || (z.GeleisteteMinuten == null && s.BeendetDurchId == null && v.BeendetDurchId == null && v.Datum < heute))
                               select new { z.PersonId, z.GeleisteteMinuten }).ToListAsync(abbruch);
        var gutschriften = await db.Q<Stundengutschrift>().Where(g => g.BeendetDurchId == null && g.Datum >= von && g.Datum < ende)
            .Select(g => new { g.PersonId, g.Minuten }).ToListAsync(abbruch);
        var geleistet = schichten.Select(s => (s.PersonId, Minuten: s.GeleisteteMinuten ?? 0)).Concat(gutschriften.Select(g => (g.PersonId, g.Minuten)))
            .GroupBy(x => x.PersonId).ToDictionary(g => g.Key, g => g.Sum(x => x.Minuten));
        var soll = new Dictionary<Guid, int>();
        var ohneAlter = new List<Guid>();
        if (regel is not null)
        {
            var saetze = await db.Gueltig<Pflichtstundensatz>(von).Where(s => s.EinheitId == regel.EinheitId).ToListAsync(abbruch);
            var mitglieder = (await db.Ueberschneidend<Mitgliedschaft>(von, ende).AsNoTracking().Where(m => m.EinheitId == regel.EinheitId).ToListAsync(abbruch)).ToLookup(m => m.PersonId);
            var befreit = (await db.Ueberschneidend<Befreiung>(von, ende).AsNoTracking().Where(b => b.Art == Befreiungsart.Pflichtstunden).ToListAsync(abbruch)).ToLookup(b => b.PersonId);
            var kerne = (await db.Ueberschneidend<Personenkern>(von, ende).AsNoTracking().ToListAsync(abbruch)).ToLookup(k => k.PersonId);
            foreach (var m in mitglieder)
            {
                var versionen = m.OrderBy(v => v.GueltigVon).ToList();
                var stichtag = versionen[0].GueltigVon > von ? versionen[0].GueltigVon : von;
                if (kerne[m.Key].FirstOrDefault(k => k.GiltAm(stichtag)) is not { } kern )
                {
                    ohneAlter.Add(m.Key);
                    continue;
                }

                var alter = Lebensalter.Alter(kern.Geburtsdatum, stichtag);
                var monate = Enumerable.Range(0, 12).Select(von.AddMonths).Select(erster =>
                    befreit[m.Key].Any(b => b.Ueberschneidet(erster, erster.AddMonths(1))) ? null
                        : versionen.FirstOrDefault(v => v.Ueberschneidet(erster, erster.AddMonths(1)))?.Status).ToList();
                soll[m.Key] = Pflichtstundenrechner.Soll(saetze, monate, alter);
            }
        }

        var haushalte = (await db.Gueltig<Haushaltsmitgliedschaft>(heute).Where(h => h.Hauptwohnung).ToListAsync(abbruch))
            .GroupBy(h => h.PersonId).ToDictionary(g => g.Key, g => g.Min(h => h.HaushaltId));
        var staende = soll.Keys.Union(geleistet.Keys).Select(p => new Stundenstand(p, soll.GetValueOrDefault(p), geleistet.GetValueOrDefault(p), haushalte.TryGetValue(p, out var h) ? h : null))
            .Where(s => s.Soll > 0 || s.Geleistet > 0).ToList();
        var fehlend = Pflichtstundenrechner.Fehlend(staende, regel?.FamilieGemeinsam == true);
        return new(regel, staende.ToDictionary(s => s.PersonId, s => new Stundenkonto(s.PersonId, s.Soll, s.Geleistet, fehlend[s.PersonId],
            Pflichtstundenrechner.Ersatz(fehlend[s.PersonId], regel?.ErsatzCentJeStunde ?? 0))), ohneAlter,
            MitFamilie(schichten.Where(s => s.GeleisteteMinuten == null).Select(s => s.PersonId).ToHashSet()));

        // Gleicht die Familie aus, betrifft eine offene Schicht alle im Haushalt.
        HashSet<Guid> MitFamilie(HashSet<Guid> personen)
        {
            if (regel?.FamilieGemeinsam == true)
            {
                var betroffen = haushalte.Where(h => personen.Contains(h.Key)).Select(h => h.Value).ToHashSet();
                personen.UnionWith(haushalte.Where(h => betroffen.Contains(h.Value)).Select(h => h.Key));
            }

            return personen;
        }
    }
}
