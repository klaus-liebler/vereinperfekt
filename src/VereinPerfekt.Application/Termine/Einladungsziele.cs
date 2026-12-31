using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Repertoire;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Fremdergebnisse;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using Besetzung = VereinPerfekt.Domain.Termine.Besetzung;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

public enum Zielart
{
    Probe,
    Auffuehrung,
    Auswaertsturnier,

    /// <summary>Eigene Mannschaft in einem eigenen Turnier.</summary>
    EigenesTurnier,

    Ligaspiel,
}

/// <summary>Wie der Verein zum Veranstalter steht (FA-725).</summary>
/// <param name="EntscheidungBis">Nur bei der Vorabanfrage.</param>
/// <param name="ZugesagtAm">Nur, wenn es vorher eine Vorabanfrage gab: Ältere Zusagen stammen aus ihr.</param>
public sealed record Terminlage(Terminzusage Stand, DateOnly? EntscheidungBis = null, DateTimeOffset? ZugesagtAm = null)
{
    /// <summary>Wie <see cref="Satz"/>, wenn „Vorabanfrage“ oder „fester Termin“ schon davor steht.</summary>
    public string Kurzsatz => Stand == Terminzusage.Angefragt ? Satz : "Wir haben dem Veranstalter zugesagt.";

    public string Satz => Stand == Terminzusage.Angefragt ? $"Noch nicht zugesagt: Wir entscheiden bis zum {EntscheidungBis:dd.MM.yyyy}, ob wir teilnehmen." : "Fester Termin: Wir haben dem Veranstalter zugesagt.";
}

/// <summary>Probe, Training, Aufführung, Spiel oder Turnier, zu dem eine Gruppe eingeladen wird (UC-710, UC-716).</summary>
/// <param name="Id">Gruppentermin, Programmpunkt, Auswärtsteilnahme, eigene Turniermannschaft oder Ligaspiel; leer, solange es zu einem Regeltermin noch nichts zu speichern gab.</param>
/// <param name="EinheitId">Gruppe, deren Mitglieder eingeladen sind.</param>
/// <param name="Schluessel">Nur Proben und Training.</param>
/// <param name="Kennung">Dieselbe wie im Kalender-Abo, damit niemand den Termin doppelt im Kalender hat.</param>
/// <param name="Inhalt">Stücke oder Szenen.</param>
/// <param name="Ausfall">Warum der Termin nicht stattfindet; leer = findet statt.</param>
/// <param name="Link">Seite in der Anwendung.</param>
/// <param name="Lage">Zusage an den Veranstalter; leer, wo es keinen anderen gibt (Proben, eigene Aufführungen und Turniere, Ligaspiele).</param>
public sealed record Einladungsziel(Zielart Art, Guid? Id, Guid EinheitId, string Gruppe, Terminschluessel? Schluessel, Guid Kennung, string Titel, DateOnly Datum,
    TimeOnly? Beginn, TimeOnly? Ende, string Ort, string? Barrierefreiheit, IReadOnlyList<string> Inhalt, string? Ausfall, string Link, Terminlage? Lage = null,
    string? Treffpunkt = null, string? Hinweis = null)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public Guid? GruppenterminId => Art == Zielart.Probe ? Id : null;

    public Guid? ProgrammpunktId => Art == Zielart.Auffuehrung ? Id : null;

    /// <summary>Zu Proben sind alle dabei, wenn die Gruppe nichts anderes will; überall sonst zählt nur eine Zusage.</summary>
    public bool Probe => Art == Zielart.Probe;

    /// <summary>Hier wird der Kader geprüft (FA-728).</summary>
    public bool Spiel => Art is Zielart.Auswaertsturnier or Zielart.EigenesTurnier or Zielart.Ligaspiel;

    /// <summary>Der Verein fragt erst und hat noch nicht zugesagt (FA-725).</summary>
    public bool Vorab => Lage?.Stand == Terminzusage.Angefragt;

    /// <summary>Der Verein hat abgelehnt: Die Veranstaltung endete während der Vorabanfrage.</summary>
    public bool Abgelehnt => Vorab && Ausfall is not null;

    /// <summary>Benennt das Ziel in Formularen und Adressen, auch wenn noch nichts gespeichert ist.</summary>
    public string Schluesseltext => Art == Zielart.Probe ? Schluessel!.Value.ToString() : $"{Kuerzel[(int)Art]}{Id:N}";

    /// <summary>Kürzel je <see cref="Zielart"/> vor der Kennung; Proben haben ihren eigenen Schlüssel.</summary>
    internal const string Kuerzel = "-patl";

    /// <summary>„Vorabanfrage“ steht überall dabei, auch im Kalender.</summary>
    public string Kalendertitel => Vorab ? $"Vorabanfrage: {Titel}" : Titel;

    /// <summary>Ohne Uhrzeit zählt der ganze Tag.</summary>
    public DateTime BeginntAm => Datum.ToDateTime(Beginn ?? new(23, 59));

    public string Wann => $"{Datum.ToString("dddd, dd.MM.yyyy", De)}{(Beginn is { } b ? $", {b:HH:mm}{(Ende is { } e ? $"–{e:HH:mm}" : "")} Uhr" : "")}";

    public string Kurz => $"{Datum.ToString("ddd dd.MM.", De)}{(Beginn is { } b ? $" {b:HH:mm} Uhr" : "")}";
}

/// <summary>Das eine Ziel einer Einladung oder Rückmeldung. Kennungen sind über alle Tabellen eindeutig, deshalb genügt meist die Kennung ohne Art.</summary>
internal static class Zielbezug
{
    public static Guid ZielId(this Einladung e) => (e.GruppenterminId ?? e.ProgrammpunktId ?? e.AuswaertsteilnahmeId ?? e.TurniermannschaftId ?? e.FremdspielId ?? e.VeranstaltungId)!.Value;

    public static Guid ZielId(this Rueckmeldung r) => (r.GruppenterminId ?? r.ProgrammpunktId ?? r.AuswaertsteilnahmeId ?? r.TurniermannschaftId ?? r.FremdspielId ?? r.VeranstaltungId)!.Value;

    public static Einladung Zu(this Einladung e, Einladungsziel z)
    {
        (e.GruppenterminId, e.ProgrammpunktId, e.AuswaertsteilnahmeId, e.TurniermannschaftId, e.FremdspielId) = Spalten(z);
        return e;
    }

    public static Rueckmeldung Zu(this Rueckmeldung r, Einladungsziel z)
    {
        (r.GruppenterminId, r.ProgrammpunktId, r.AuswaertsteilnahmeId, r.TurniermannschaftId, r.FremdspielId) = Spalten(z);
        return r;
    }

    private static (Guid?, Guid?, Guid?, Guid?, Guid?) Spalten(Einladungsziel z)
    {
        Guid? Wenn(Zielart art) => z.Art == art ? z.Id : null;
        return (Wenn(Zielart.Probe), Wenn(Zielart.Auffuehrung), Wenn(Zielart.Auswaertsturnier), Wenn(Zielart.EigenesTurnier), Wenn(Zielart.Ligaspiel));
    }

    /// <summary>Alles zu diesen Zielen, ohne Feste.</summary>
    public static IQueryable<Einladung> Zu(this IQueryable<Einladung> alle, IReadOnlyCollection<Guid> ziele) => alle.Where(e => (e.GruppenterminId != null && ziele.Contains(e.GruppenterminId.Value))
        || (e.ProgrammpunktId != null && ziele.Contains(e.ProgrammpunktId.Value)) || (e.AuswaertsteilnahmeId != null && ziele.Contains(e.AuswaertsteilnahmeId.Value))
        || (e.TurniermannschaftId != null && ziele.Contains(e.TurniermannschaftId.Value)) || (e.FremdspielId != null && ziele.Contains(e.FremdspielId.Value)));

    /// <summary>Alles zu diesen Zielen, ohne Feste.</summary>
    public static IQueryable<Rueckmeldung> Zu(this IQueryable<Rueckmeldung> alle, IReadOnlyCollection<Guid> ziele) => alle.Where(r => (r.GruppenterminId != null && ziele.Contains(r.GruppenterminId.Value))
        || (r.ProgrammpunktId != null && ziele.Contains(r.ProgrammpunktId.Value)) || (r.AuswaertsteilnahmeId != null && ziele.Contains(r.AuswaertsteilnahmeId.Value))
        || (r.TurniermannschaftId != null && ziele.Contains(r.TurniermannschaftId.Value)) || (r.FremdspielId != null && ziele.Contains(r.FremdspielId.Value)));
}

/// <summary>Stand gegenüber dem Veranstalter je Veranstaltung; ohne Zeile fehlt der Eintrag.</summary>
internal static class Terminstaende
{
    public static async Task<Dictionary<Guid, Terminlage>> LadenAsync(Datenbank db, IReadOnlyCollection<Guid> veranstaltungen, CancellationToken abbruch) =>
        (await db.Q<Terminstand>().AsNoTracking().Include(s => s.Vorgang).Where(s => veranstaltungen.Contains(s.VeranstaltungId)).ToListAsync(abbruch)).GroupBy(s => s.VeranstaltungId).ToDictionary(g => g.Key, g =>
        {
            var folge = g.OrderBy(s => s.Vorgang.Zeitpunkt).ThenBy(s => s.Id).ToList();
            return new Terminlage(folge[^1].Stand, folge[^1].EntscheidungBis, folge[^1].Stand == Terminzusage.Zugesagt && folge[0].Stand == Terminzusage.Angefragt ? folge.First(s => s.Stand == Terminzusage.Zugesagt).Vorgang.Zeitpunkt : null);
        });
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

        var begriffe = await VereinsprofilDienst.BegriffeAsync(db, abbruch);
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
            return new Einladungsziel(Zielart.Probe, v.Abweichung?.Id, v.EinheitId, gruppen.GetValueOrDefault(v.EinheitId, "?"), v.Schluessel, v.Schluessel.Kennung, begriffe.Fuer(v.EinheitId, v.Datum).Einzahl, v.Datum, v.Beginn, v.Ende,
                raum is null ? "" : raum.Adresse is { } ort ? $"{raum.Pfad}, {ort}" : raum.Pfad, raum?.Barrierefreiheit, v.Abweichung is { } a ? inhalt[a.Id].ToList() : [], v.Ausfall,
                $"regeltermin/termin/{v.Schluessel}");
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
        var lagen = await Terminstaende.LadenAsync(db, zeilen.Values.Select(z => z.v.Id).Distinct().ToList(), abbruch);
        return punkte.Where(p => zeilen.ContainsKey(p.Programmpunkt)).Select(p =>
        {
            var (k, v) = (zeilen[p.Programmpunkt].k, zeilen[p.Programmpunkt].v);
            var lage = lagen.GetValueOrDefault(v.Id);
            return new Einladungsziel(Zielart.Auffuehrung, k.Id, p.Einheit, gruppen.GetValueOrDefault(p.Einheit, "?"), null, k.Id, k.Titel == v.Name ? k.Titel : $"{k.Titel}, {v.Name}", v.Tag(k), k.Beginn ?? v.Beginn, k.Ende,
                v.OrtVon(k), v.Barrierefreiheit, folge[k.Id].Where(f => f.EinheitId is null || f.EinheitId == p.Einheit).Select(f => f.Titel).ToList(),
                Ausfall(k.Beendet || v.Beendet, lage), $"veranstaltungen/{v.Id}", lage);
        }).ToList();
    }

    private static string? Ausfall(bool beendet, Terminlage? lage) => !beendet ? null : lage?.Stand == Terminzusage.Angefragt ? "Wir nehmen nicht teil." : "Die Veranstaltung ist abgesagt.";

    /// <summary>Auswärtsturniere, eigene Mannschaften in eigenen Turnieren und Ligaspiele nach ihren Kennungen; andere Kennungen bleiben unbeachtet.</summary>
    public static async Task<List<Einladungsziel>> SpieleAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> ids, CancellationToken abbruch)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var gruppen = await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        string Gruppe(Guid id) => gruppen.GetValueOrDefault(id, "?");
        var fremd = await (from a in db.Q<Auswaertsteilnahme>().AsNoTracking() join v in db.Q<Veranstaltung>().AsNoTracking() on a.VeranstaltungId equals v.Id where ids.Contains(a.Id) select new { a, v }).ToListAsync(abbruch);
        var lagen = await Terminstaende.LadenAsync(db, fremd.ConvertAll(x => x.v.Id), abbruch);
        var eigene = await (from m in db.Q<Turniermannschaft>().AsNoTracking()
                            join t in db.Q<Turnier>().AsNoTracking() on m.TurnierId equals t.Id
                            join v in db.Q<Veranstaltung>().AsNoTracking() on t.VeranstaltungId equals v.Id
                            where ids.Contains(m.Id) && m.EinheitId != null && !t.Einzelturnier && m.BeendetDurchId == null
                            select new { m, t, v }).ToListAsync(abbruch);
        var liga = await (from s in db.Q<Fremdspiel>().AsNoTracking()
                          join w in db.Q<Fremdwettbewerb>().AsNoTracking() on s.FremdwettbewerbId equals w.Id
                          where ids.Contains(s.Id) && s.Tag != null && w.EinheitId != null
                          select new { s, w }).ToListAsync(abbruch);
        return fremd.Select(x =>
            {
                var lage = lagen.GetValueOrDefault(x.v.Id) ?? new(Terminzusage.Zugesagt);
                return new Einladungsziel(Zielart.Auswaertsturnier, x.a.Id, x.v.EinheitId, Gruppe(x.v.EinheitId), null, x.a.Id, x.v.Name, x.v.ErsterTag, x.v.Beginn, null, x.v.Ort, x.v.Barrierefreiheit, [], Ausfall(x.v.Beendet, lage),
                    $"auswaerts/{x.a.Id}", lage, x.a.Treffpunkt, x.a.Hinweis);
            })
            .Concat(eigene.Select(x => new Einladungsziel(Zielart.EigenesTurnier, x.m.Id, x.m.EinheitId!.Value, Gruppe(x.m.EinheitId.Value), null, x.m.Id, Turniere.TurnierDienst.Turniername(x.v, x.t), x.v.Tag(x.t), x.t.Beginn, null, x.v.OrtVon(x.t),
                x.v.Barrierefreiheit, [], Ausfall(x.v.Beendet, null), $"turniere/{x.t.Id}/live")))
            .Concat(liga.Select(x => new Einladungsziel(Zielart.Ligaspiel, x.s.Id, x.w.EinheitId!.Value, Gruppe(x.w.EinheitId.Value), null, x.s.Id, $"{x.s.Heim} – {x.s.Gast}", x.s.Tag!.Value, x.s.Beginn, null, "", null,
                x.w.Bezeichnung is { Length: > 0 } b ? [b] : [], x.s.Beendet || x.w.Beendet ? "Das Spiel steht nicht mehr im Spielplan." : null, $"ergebnisse/{x.w.Id}")))
            .ToList();
    }

    /// <summary>Ziele zu Einladungen (ohne Feste), Schlüssel ist die Einladung.</summary>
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
        var spiele = (await SpieleAsync(db, heute, einladungen.Select(e => e.AuswaertsteilnahmeId ?? e.TurniermannschaftId ?? e.FremdspielId).OfType<Guid>().Distinct().ToList(), abbruch)).ToDictionary(z => z.Id!.Value);
        return einladungen.Select(e => (e.Id, Ziel: e.GruppenterminId is { } g ? proben.GetValueOrDefault(g) : e.ProgrammpunktId is { } p ? auffuehrungen.GetValueOrDefault((p, Einheit(e))) : spiele.GetValueOrDefault(e.ZielId())))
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
