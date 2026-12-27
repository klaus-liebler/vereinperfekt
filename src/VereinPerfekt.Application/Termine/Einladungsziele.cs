using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Repertoire;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Probe, Training oder Aufführung, zu der eine Gruppe eingeladen wird (UC-710).</summary>
/// <param name="GruppenterminId">Gespeicherter Termin; leer, solange es zu einem Regeltermin noch nichts zu speichern gab, und bei Aufführungen.</param>
/// <param name="ProgrammpunktId">Nur Aufführungen.</param>
/// <param name="EinheitId">Gruppe, deren Mitglieder eingeladen sind.</param>
/// <param name="Schluessel">Nur Proben und Training.</param>
/// <param name="Kennung">Dieselbe wie im Kalender-Abo, damit niemand den Termin doppelt im Kalender hat.</param>
/// <param name="Inhalt">Stücke oder Szenen.</param>
/// <param name="Ausfall">Warum der Termin nicht stattfindet; leer = findet statt.</param>
/// <param name="Link">Seite in der Anwendung.</param>
public sealed record Einladungsziel(Guid? GruppenterminId, Guid? ProgrammpunktId, Guid EinheitId, string Gruppe, Terminschluessel? Schluessel, Guid Kennung, string Titel, DateOnly Datum,
    TimeOnly? Beginn, TimeOnly? Ende, string Ort, string? Barrierefreiheit, IReadOnlyList<string> Inhalt, string? Ausfall, string Link)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public bool Auffuehrung => ProgrammpunktId is not null;

    /// <summary>Benennt das Ziel in Formularen und Adressen, auch wenn noch nichts gespeichert ist.</summary>
    public string Schluesseltext => ProgrammpunktId is { } p ? $"p{p:N}" : Schluessel!.Value.ToString();

    /// <summary>Ohne Uhrzeit zählt der ganze Tag.</summary>
    public DateTime BeginntAm => Datum.ToDateTime(Beginn ?? new(23, 59));

    public string Wann => $"{Datum.ToString("dddd, dd.MM.yyyy", De)}{(Beginn is { } b ? $", {b:HH:mm}{(Ende is { } e ? $"–{e:HH:mm}" : "")} Uhr" : "")}";

    public string Kurz => $"{Datum.ToString("ddd dd.MM.", De)}{(Beginn is { } b ? $" {b:HH:mm} Uhr" : "")}";
}

/// <summary>Findet Ziele von Einladungen, wer eingeladen ist und welche Rolle oder Stimme jemand dort hat. Ohne Rechteprüfung; die rufenden Dienste prüfen.</summary>
internal static class Einladungsziele
{
    public static readonly Programmart[] Auffuehrungsarten = [Programmart.Konzert, Programmart.Vorstellung];

    public static async Task<List<Einladungsziel>> ProbenAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Terminvorkommen> termine, CancellationToken abbruch)
    {
        if (termine.Count == 0)
        {
            return [];
        }

        var titel = (await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).Vorlage.Regeltermin;
        var gruppen = await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var raeume = (await RaumDienst.RaeumeAsync(db, heute, abbruch)).ToDictionary(r => r.Id);
        var ids = termine.Select(v => v.Abweichung?.Id).OfType<Guid>().ToList();
        var plan = await (from t in db.Q<Terminabschnitt>()
                          join a in db.Q<Probenabschnitt>() on t.ProbenabschnittId equals a.Id
                          where ids.Contains(t.GruppenterminId) && t.BeendetDurchId == null && a.BeendetDurchId == null
                          orderby a.Position
                          select new { t.GruppenterminId, a.Id }).ToListAsync(abbruch);
        var titelJe = await Werkbesetzung.AbschnittstitelAsync(db, plan.Select(p => p.Id).Distinct().ToList(), abbruch);
        var inhalt = plan.ToLookup(p => p.GruppenterminId, p => titelJe[p.Id]);
        return termine.Select(v =>
        {
            var raum = v.RaumId is { } r ? raeume.GetValueOrDefault(r) : null;
            return new Einladungsziel(v.Abweichung?.Id, null, v.EinheitId, gruppen.GetValueOrDefault(v.EinheitId, "?"), v.Schluessel, v.Schluessel.Kennung, titel, v.Datum, v.Beginn, v.Ende,
                raum is null ? "" : raum.Adresse is { } ort ? $"{raum.Pfad}, {ort}" : raum.Pfad, raum?.Barrierefreiheit, v.Abweichung is { } a ? inhalt[a.Id].ToList() : [], v.Ausfall,
                $"training/termin/{v.Schluessel}");
        }).ToList();
    }

    /// <param name="punkte">Programmpunkte, je mit der eingeladenen Gruppe.</param>
    public static async Task<List<Einladungsziel>> AuffuehrungenAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<(Guid Programmpunkt, Guid Einheit)> punkte, CancellationToken abbruch)
    {
        var ids = punkte.Select(p => p.Programmpunkt).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var gruppen = await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var zeilen = await (from k in db.Q<Programmpunkt>().AsNoTracking()
                            join v in db.Q<Veranstaltung>().AsNoTracking() on k.VeranstaltungId equals v.Id
                            where ids.Contains(k.Id)
                            select new { k, v }).ToDictionaryAsync(x => x.k.Id, abbruch);
        var folge = (await (from f in db.Q<Programmfolge>()
                            join w in db.Q<Werk>() on f.WerkId equals w.Id
                            where ids.Contains(f.ProgrammpunktId) && f.BeendetDurchId == null && !f.Zugabe
                            orderby f.Position
                            select new { f.ProgrammpunktId, f.EinheitId, w.Titel }).ToListAsync(abbruch)).ToLookup(f => f.ProgrammpunktId);
        return punkte.Where(p => zeilen.ContainsKey(p.Programmpunkt)).Select(p =>
        {
            var (k, v) = (zeilen[p.Programmpunkt].k, zeilen[p.Programmpunkt].v);
            return new Einladungsziel(null, k.Id, p.Einheit, gruppen.GetValueOrDefault(p.Einheit, "?"), null, k.Id, k.Titel == v.Name ? k.Titel : $"{k.Titel}, {v.Name}", v.Datum, k.Beginn ?? v.Beginn, k.Ende,
                k.Ort ?? v.Ort, v.Barrierefreiheit, folge[k.Id].Where(f => f.EinheitId is null || f.EinheitId == p.Einheit).Select(f => f.Titel).ToList(),
                k.Beendet || v.Beendet ? "Die Veranstaltung ist abgesagt." : null, $"veranstaltungen/{v.Id}");
        }).ToList();
    }

    /// <summary>Ziele zu Einladungen (Proben, Aufführungen), Schlüssel ist die Einladung.</summary>
    public static async Task<Dictionary<Guid, Einladungsziel>> FuerAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Einladung> einladungen, CancellationToken abbruch)
    {
        var termine = einladungen.Select(e => e.GruppenterminId).OfType<Guid>().Distinct().ToList();
        var gespeichert = await db.Q<Gruppentermin>().AsNoTracking().Where(g => termine.Contains(g.Id)).ToListAsync(abbruch);
        var proben = new Dictionary<Guid, Einladungsziel>();
        if (gespeichert.Count > 0)
        {
            var frueh = gespeichert.Min(g => g.NeuesDatum is { } n && n < g.Datum ? n : g.Datum);
            var plan = await Terminplanlader.LadenAsync(db, heute, frueh < heute ? frueh : heute, abbruch);
            proben = (await ProbenAsync(db, heute, gespeichert.Select(g => plan.Finden(new(g.RegelterminId ?? g.Id, g.RegelterminId is null ? null : g.Datum))).OfType<Terminvorkommen>().ToList(), abbruch))
                .Where(z => z.GruppenterminId is not null).ToDictionary(z => z.GruppenterminId!.Value);
        }

        var posten = einladungen.Select(e => e.BesetzungspostenId).OfType<Guid>().ToList();
        var gruppeJePosten = await db.Q<Besetzungsposten>().Where(p => posten.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.EinheitId, abbruch);
        Guid Einheit(Einladung e) => e.EinheitId ?? gruppeJePosten[e.BesetzungspostenId!.Value];
        var auffuehrungen = (await AuffuehrungenAsync(db, heute, einladungen.Where(e => e.ProgrammpunktId is not null).Select(e => (e.ProgrammpunktId!.Value, Einheit(e))).Distinct().ToList(), abbruch))
            .ToDictionary(z => (z.ProgrammpunktId!.Value, z.EinheitId));
        return einladungen.Select(e => (e.Id, Ziel: e.GruppenterminId is { } g ? proben.GetValueOrDefault(g) : e.ProgrammpunktId is { } p ? auffuehrungen.GetValueOrDefault((p, Einheit(e))) : null))
            .Where(x => x.Ziel is not null).ToDictionary(x => x.Id, x => x.Ziel!);
    }

    /// <summary>
    /// Wer aus der Gruppe eingeladen ist: aktive Mitglieder, eingeschränkt auf die fest Besetzten der Stücke, die dran sind. Ist nichts geplant oder niemand besetzt, die ganze Gruppe.
    /// </summary>
    public static async Task<HashSet<Guid>> EingeladeneAsync(Datenbank db, DateOnly heute, Einladungsziel ziel, CancellationToken abbruch)
    {
        // Für Kommendes zählt, wer heute dazugehört; ein Austritt bis zum Termin schließt aus
        var alle = (await db.Gueltig<Mitgliedschaft>(ziel.Datum < heute ? heute : ziel.Datum).Where(m => m.EinheitId == ziel.EinheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(abbruch)).ToHashSet();
        var gebraucht = ziel.GruppenterminId is { } g ? (await Probenplan.EingeladenAsync(db, [g], abbruch)).GetValueOrDefault(g)
            : ziel.ProgrammpunktId is { } p ? await NachProgrammAsync(db, p, ziel.EinheitId, abbruch) : null;
        if (gebraucht is not null)
        {
            alle.IntersectWith(gebraucht);
        }

        return alle;
    }

    private static async Task<HashSet<Guid>?> NachProgrammAsync(Datenbank db, Guid programmpunkt, Guid einheit, CancellationToken abbruch)
    {
        var posten = (await Werkbesetzung.PostenJeProgrammpunktAsync(db, [programmpunkt], abbruch)).Where(p => p.EinheitId == einheit).ToList();
        if (posten.Count == 0 || await UneingeteiltAsync(db, programmpunkt, einheit, posten.Select(p => p.WerkId).ToHashSet(), abbruch))
        {
            return null;
        }

        var werke = posten.Select(p => p.WerkId).Distinct().ToList();
        var abschnitte = (await db.Q<Probenabschnitt>().AsNoTracking().Where(a => a.EinheitId == einheit && a.WerkId != null && werke.Contains(a.WerkId.Value) && a.Titel == null && a.BeendetDurchId == null).ToListAsync(abbruch))
            .ToDictionary(a => a.WerkId!.Value, a => a.Id);
        var lage = await Besetzungslage.LadenAsync(db, posten.Select(p => p.PostenId).Distinct().ToList(), abbruch);
        var personen = posten.GroupBy(p => p.WerkId).SelectMany(w => lage.Fest(abschnitte.TryGetValue(w.Key, out var a) ? a : null, w.Select(p => p.PostenId).ToHashSet())).Select(b => b.PersonId).ToHashSet();
        return personen.Count == 0 ? null : personen;
    }

    /// <summary>Steht ein Werk im Programm, für das noch niemand eingeteilt ist, braucht es die ganze Gruppe.</summary>
    private static Task<bool> UneingeteiltAsync(Datenbank db, Guid programmpunkt, Guid einheit, HashSet<Guid> eingeteilt, CancellationToken abbruch) =>
        db.Q<Programmfolge>().AnyAsync(f => f.ProgrammpunktId == programmpunkt && f.WerkId != null && !f.Zugabe && f.BeendetDurchId == null && f.EinheitId == einheit && !eingeteilt.Contains(f.WerkId.Value), abbruch);

    /// <summary>Feste Rollen oder Stimmen je Person in der Gruppe, für „Ihre Stimme“ in der Einladung.</summary>
    public static async Task<ILookup<Guid, string>> RollenAsync(Datenbank db, Guid einheit, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await (from b in db.Q<Besetzung>()
                join p in db.Q<Besetzungsposten>() on b.BesetzungspostenId equals p.Id
                where p.EinheitId == einheit && personen.Contains(b.PersonId) && b.Art != Besetzungsart.KannUebernehmen && b.BeendetDurchId == null && p.BeendetDurchId == null
                select new { b.PersonId, p.Name }).Distinct().ToListAsync(abbruch)).OrderBy(x => x.Name, StringComparer.CurrentCulture).ToLookup(x => x.PersonId, x => x.Name);
}

/// <summary>Laufende Besetzungen einiger Posten. Eine feste Besetzung nur für ein Stück ersetzt dort die allgemeine dieser Person (FA-718).</summary>
internal sealed class Besetzungslage(IReadOnlyList<Besetzung> alle)
{
    public static async Task<Besetzungslage> LadenAsync(Datenbank db, IReadOnlyCollection<Guid> posten, CancellationToken abbruch)
    {
        // Wer für ein Stück einen anderen Posten derselben Gruppe hat, verliert dort den allgemeinen; deshalb alle Posten der Gruppen
        var einheiten = db.Q<Besetzungsposten>().Where(p => posten.Contains(p.Id)).Select(p => p.EinheitId);
        return new(await db.Q<Besetzung>().AsNoTracking().Where(b => b.BeendetDurchId == null
            && db.Q<Besetzungsposten>().Any(p => p.Id == b.BesetzungspostenId && p.BeendetDurchId == null && einheiten.Contains(p.EinheitId))).ToListAsync(abbruch));
    }

    /// <summary>Erst- und Zweitbesetzungen der Posten im Abschnitt; <c>null</c> = allgemein.</summary>
    public IEnumerable<Besetzung> Fest(Guid? abschnitt, IReadOnlySet<Guid> posten)
    {
        var fest = alle.Where(b => b.Art != Besetzungsart.KannUebernehmen).ToList();
        var besonders = fest.Where(b => abschnitt is not null && b.ProbenabschnittId == abschnitt).Select(b => b.PersonId).ToHashSet();
        return fest.Where(b => posten.Contains(b.BesetzungspostenId) && (besonders.Contains(b.PersonId) ? b.ProbenabschnittId == abschnitt : b.ProbenabschnittId is null));
    }

    /// <summary>Wer einspringen kann, allgemein oder für diesen Abschnitt.</summary>
    public IEnumerable<Besetzung> Moeglich(Guid? abschnitt, IReadOnlySet<Guid> posten) =>
        alle.Where(b => b.Art == Besetzungsart.KannUebernehmen && posten.Contains(b.BesetzungspostenId) && (b.ProbenabschnittId is null || b.ProbenabschnittId == abschnitt));
}
