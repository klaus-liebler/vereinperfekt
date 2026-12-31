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
/// <param name="AbteilungId">Zuletzt galt die eigene Regel dieser Abteilung oder Gruppe; leer = die des Vereins.</param>
public sealed record Stundenkonto(Guid PersonId, int Soll, int Geleistet, int Fehlend, long ErsatzCent, Guid? AbteilungId = null)
{
    public int AusFamilie => Math.Max(0, Soll - Geleistet) - Fehlend;
}

/// <param name="Regel">Regel des Vereins am 1. Januar.</param>
/// <param name="Eigene">Regeln einzelner Abteilungen und Gruppen. Ohne jede Regel gibt es kein Soll.</param>
/// <param name="Konten">Wer ein Soll hat oder geholfen hat.</param>
/// <param name="OhneAlter">Mitglieder ohne Geburtsdatum, für die sich kein Soll rechnen lässt.</param>
/// <param name="Geloescht">Die Stunden des Jahres sind nach der Frist gelöscht; es gibt nichts mehr zu rechnen.</param>
/// <param name="Unbestaetigt">Wen eine vergangene Schicht betrifft, deren Zeit noch niemand bestätigt hat.</param>
internal sealed record Stundenjahr(Pflichtstundenregel? Regel, IReadOnlyList<Pflichtstundenregel> Eigene, IReadOnlyDictionary<Guid, Stundenkonto> Konten, IReadOnlyList<Guid> OhneAlter, IReadOnlySet<Guid> Unbestaetigt, bool Geloescht = false)
{
    public bool HatRegel => Regel is not null || Eigene.Count > 0;
}

/// <summary>Rechnet die Stundenkonten eines Kalenderjahrs; gespeichert wird nichts. Ohne Rechteprüfung, die rufenden Dienste prüfen.</summary>
internal static class Stundenrechnung
{
    public static string Stunden(int minuten) => (minuten / 60m).ToString("0.##", CultureInfo.GetCultureInfo("de-DE")) + (minuten == 60 ? " Stunde" : " Stunden");

    public static async Task<Stundenjahr> RechnenAsync(Datenbank db, int jahr, DateOnly heute, CancellationToken abbruch)
    {
        DateOnly von = new(jahr, 1, 1), ende = new(jahr + 1, 1, 1);
        if (await db.Q<Loeschschritt>().AnyAsync(l => l.Art == Aufbewahrungsart.Arbeitseinsaetze && l.Stand == Loeschstand.Geloescht && l.Grenze >= ende, abbruch))
        {
            return new(null, [], new Dictionary<Guid, Stundenkonto>(), [], new HashSet<Guid>(), Geloescht: true);
        }

        var regeln = await db.Gueltig<Pflichtstundenregel>(von).AsNoTracking().ToListAsync(abbruch);
        var verein = await db.Gueltig<Einheitsangaben>(von).Where(e => e.Art == Einheitsart.Verein).Select(e => (Guid?)e.EinheitId).FirstOrDefaultAsync(abbruch) ?? Guid.Empty;
        var regel = regeln.FirstOrDefault(r => r.EinheitId == verein);
        var schichten = await (from z in db.Q<Schichtzusage>()
                               join s in db.Q<Schicht>() on z.SchichtId equals s.Id
                               join v in db.Q<Veranstaltung>() on s.VeranstaltungId equals v.Id
                               where z.BeendetDurchId == null && v.ErsterTag.AddDays(s.Tagversatz) >= von && v.ErsterTag.AddDays(s.Tagversatz) < ende
                                     && (z.GeleisteteMinuten > 0 || (z.GeleisteteMinuten == null && s.BeendetDurchId == null && v.BeendetDurchId == null && v.ErsterTag.AddDays(s.Tagversatz) < heute))
                               select new { z.PersonId, z.GeleisteteMinuten }).ToListAsync(abbruch);
        var gutschriften = await db.Q<Stundengutschrift>().Where(g => g.BeendetDurchId == null && g.Datum >= von && g.Datum < ende)
            .Select(g => new { g.PersonId, g.Minuten }).ToListAsync(abbruch);
        var geleistet = schichten.Select(s => (s.PersonId, Minuten: s.GeleisteteMinuten ?? 0)).Concat(gutschriften.Select(g => (g.PersonId, g.Minuten)))
            .GroupBy(x => x.PersonId).ToDictionary(g => g.Key, g => g.Sum(x => x.Minuten));
        var soll = new Dictionary<Guid, List<Monatssoll?>>();
        var ohneAlter = new List<Guid>();
        if (regeln.Count > 0)
        {
            var saetze = (await db.Gueltig<Pflichtstundensatz>(von).AsNoTracking().ToListAsync(abbruch)).ToLookup(s => s.EinheitId);
            var jeEinheit = regeln.ToDictionary(r => r.EinheitId, r => (IReadOnlyList<Pflichtstundensatz>)[.. saetze[r.EinheitId]]);
            var einheiten = jeEinheit.Keys.Append(verein).ToList();
            var alle = (await db.Ueberschneidend<Mitgliedschaft>(von, ende).AsNoTracking().Where(m => einheiten.Contains(m.EinheitId)).ToListAsync(abbruch)).ToLookup(m => m.PersonId);
            var mitglieder = alle.SelectMany(g => g).Where(m => m.EinheitId == verein).ToLookup(m => m.PersonId);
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
                        : Pflichtstundenrechner.Monat(jeEinheit, verein, [.. alle[m.Key].Where(v => v.Ueberschneidet(erster, erster.AddMonths(1))).GroupBy(v => v.EinheitId).Select(g => (g.Key, g.MinBy(v => v.GueltigVon)!.Status))], alter)).ToList();
                soll[m.Key] = monate;
            }
        }

        var haushalte = (await db.Gueltig<Haushaltsmitgliedschaft>(heute).Where(h => h.Hauptwohnung).ToListAsync(abbruch))
            .GroupBy(h => h.PersonId).ToDictionary(g => g.Key, g => g.Min(h => h.HaushaltId));
        var nachEinheit = regeln.ToDictionary(r => r.EinheitId);
        // Es gleicht aus, wessen Regel das vorsieht; wer kein eigenes Soll hat und hilft, hilft der Familie
        var jemals = regeln.Any(r => r.FamilieGemeinsam);
        bool Gemeinsam(Guid p) => soll.GetValueOrDefault(p)?.OfType<Monatssoll>().Where(m => m.Jahresminuten > 0).ToList() is { Count: > 0 } m ? m.All(x => nachEinheit[x.EinheitId].FamilieGemeinsam) : jemals;
        var staende = soll.Keys.Union(geleistet.Keys).Select(p => new Stundenstand(p, Pflichtstundenrechner.Soll(soll.GetValueOrDefault(p) ?? []), geleistet.GetValueOrDefault(p), Gemeinsam(p) && haushalte.TryGetValue(p, out var h) ? h : null))
            .Where(s => s.Soll > 0 || s.Geleistet > 0).ToList();
        var fehlend = Pflichtstundenrechner.Fehlend(staende);
        return new(regel, [.. regeln.Where(r => r.EinheitId != verein)], staende.ToDictionary(s => s.PersonId, s => new Stundenkonto(s.PersonId, s.Soll, s.Geleistet, fehlend[s.PersonId],
            Pflichtstundenrechner.Ersatz(fehlend[s.PersonId], Pflichtstundenrechner.Satz(soll.GetValueOrDefault(s.PersonId) ?? [], e => nachEinheit[e].ErsatzCentJeStunde)),
            soll.GetValueOrDefault(s.PersonId)?.LastOrDefault(m => m is not null)?.EinheitId is { } zuletzt && zuletzt != verein ? zuletzt : null)), ohneAlter,
            MitFamilie(schichten.Where(s => s.GeleisteteMinuten == null).Select(s => s.PersonId).ToHashSet()));

        // Gleicht die Familie aus, betrifft eine offene Schicht alle im Haushalt.
        HashSet<Guid> MitFamilie(HashSet<Guid> personen)
        {
            if (jemals)
            {
                var betroffen = haushalte.Where(h => personen.Contains(h.Key)).Select(h => h.Value).ToHashSet();
                personen.UnionWith(haushalte.Where(h => betroffen.Contains(h.Value)).Select(h => h.Key));
            }

            return personen;
        }
    }
}
