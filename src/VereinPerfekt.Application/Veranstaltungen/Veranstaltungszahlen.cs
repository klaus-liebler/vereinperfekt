using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Veranstaltungen;

/// <summary>Wie viele dabei waren, immer gerechnet, nie gespeichert. Ohne Rechteprüfung: Die macht, wer die Zahlen zeigt.</summary>
/// <param name="Helfer">Verschiedene Personen mit einer Zusage für eine Schicht; wer nachweislich nicht kam, zählt nicht.</param>
/// <param name="Plaetze">Gebrauchte Plätze aller Schichten.</param>
/// <param name="Helferminuten">Von der Leitung bestätigt.</param>
/// <param name="Zugesagt">Eingeladene mit Zusage und wen sie mitbringen.</param>
/// <param name="Laufende">Anmeldungen zu Läufen ohne Warteliste und ohne Begleitung.</param>
/// <param name="Verkauft">Ausgestellte Karten ohne Freikarten und Begleitpersonen.</param>
/// <param name="Eingelassen">Entwertete Karten jeder Art.</param>
/// <param name="Anwesend">Verschiedene Mitglieder in der Versammlung, auch vertretene.</param>
internal sealed record Veranstaltungszahlen(int Helfer, int Plaetze, int Helferminuten, int Zugesagt, int Mannschaften, int Laufende, int Verkauft, int Eingelassen, int Anwesend)
{
    public static async Task<Dictionary<Guid, Veranstaltungszahlen>> LadenAsync(Datenbank db, IReadOnlyCollection<Guid> ids, CancellationToken abbruch)
    {
        var schichten = await db.Q<Schicht>().Where(s => ids.Contains(s.VeranstaltungId) && s.BeendetDurchId == null).Select(s => new { s.VeranstaltungId, s.Bedarf }).ToListAsync(abbruch);
        var zusagen = (await (from z in db.Q<Schichtzusage>()
                              join s in db.Q<Schicht>() on z.SchichtId equals s.Id
                              where ids.Contains(s.VeranstaltungId) && s.BeendetDurchId == null && z.BeendetDurchId == null && z.GeleisteteMinuten != 0
                              select new { s.VeranstaltungId, z.PersonId, Minuten = z.GeleisteteMinuten ?? 0 }).ToListAsync(abbruch)).ToLookup(z => z.VeranstaltungId);
        var antworten = (await db.Q<Rueckmeldung>().Where(r => r.VeranstaltungId != null && ids.Contains(r.VeranstaltungId.Value))
            .Select(r => new { Id = r.VeranstaltungId!.Value, r.PersonId, r.Antwort, r.Mitgebracht, r.Vorgang.Zeitpunkt }).ToListAsync(abbruch))
            .GroupBy(r => (r.Id, r.PersonId)).Select(g => g.MaxBy(r => r.Zeitpunkt)!).Where(r => r.Antwort == Antwort.Zusage).ToLookup(r => r.Id, r => 1 + r.Mitgebracht);
        var mannschaften = await (from m in db.Q<Turniermannschaft>()
                                  join t in db.Q<Turnier>() on m.TurnierId equals t.Id
                                  where ids.Contains(t.VeranstaltungId) && m.BeendetDurchId == null
                                  group m by t.VeranstaltungId into g
                                  select new { g.Key, Zahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Zahl, abbruch);
        var laufende = await (from s in db.Q<Laufstart>()
                              join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                              join l in db.Q<Lauf>() on w.LaufId equals l.Id
                              where ids.Contains(l.VeranstaltungId) && s.BeendetDurchId == null && l.BeendetDurchId == null && !s.Warteliste && s.BegleiteterStartId == null
                              group s by l.VeranstaltungId into g
                              select new { g.Key, Zahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Zahl, abbruch);
        var karten = await (from k in db.Q<Karte>()
                            join v in db.Q<Kartenverkauf>() on k.KartenverkaufId equals v.Id
                            join p in db.Q<Kartenpreis>() on k.KartenpreisId equals p.Id
                            where ids.Contains(v.VeranstaltungId) && k.BeendetDurchId == null && k.AusgestelltDurchId != null
                            group new { p.Art, k.EntwertetDurchId } by v.VeranstaltungId into g
                            select new { g.Key, Verkauft = g.Count(x => x.Art == Kartenart.Normal || x.Art == Kartenart.Ermaessigt), Eingelassen = g.Count(x => x.EntwertetDurchId != null) })
            .ToDictionaryAsync(g => g.Key, abbruch);
        var anwesend = await (from a in db.Q<Versammlungsteilnahme>()
                              join v in db.Q<Versammlung>() on a.VersammlungId equals v.Id
                              where ids.Contains(v.VeranstaltungId)
                              select new { v.VeranstaltungId, a.PersonId }).Distinct().GroupBy(a => a.VeranstaltungId).Select(g => new { g.Key, Zahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Zahl, abbruch);
        var plaetze = schichten.ToLookup(s => s.VeranstaltungId, s => s.Bedarf);
        return ids.Distinct().ToDictionary(id => id, id => new Veranstaltungszahlen(zusagen[id].Select(z => z.PersonId).Distinct().Count(), plaetze[id].Sum(), zusagen[id].Sum(z => z.Minuten), antworten[id].Sum(),
            mannschaften.GetValueOrDefault(id), laufende.GetValueOrDefault(id), karten.GetValueOrDefault(id)?.Verkauft ?? 0, karten.GetValueOrDefault(id)?.Eingelassen ?? 0, anwesend.GetValueOrDefault(id)));
    }
}
