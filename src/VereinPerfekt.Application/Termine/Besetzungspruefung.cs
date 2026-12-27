using CorePerfect.Ressourcen;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Repertoire;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Wer zu einem Ziel eingeladen ist oder wäre und was gilt.</summary>
/// <param name="Einladung">Jüngste Einladung der Gruppe; leer = noch nicht eingeladen.</param>
/// <param name="Aushilfen">Aushilfe → Posten.</param>
/// <param name="NichtImKader">Von der Leitung herausgenommen oder als Betreuung dabei; zählt bei Spielen nicht (FA-728).</param>
internal sealed record Zusagestaende(Einladung? Einladung, IReadOnlyList<Einladung> Aushilfeneinladungen, IReadOnlyList<Guid> Personen, IReadOnlyDictionary<Guid, Guid> Aushilfen,
    IReadOnlyDictionary<Guid, Rueckmeldung> Antworten, IReadOnlySet<Guid> Benachrichtigt, bool Zusagepflicht, IReadOnlySet<Guid> NichtImKader)
{
    public Zusagestand Kommt(Guid person) => Antworten.GetValueOrDefault(person)?.Antwort switch
    {
        Antwort.Zusage => Zusagestand.Kommt,
        Antwort.Absage => Zusagestand.Abgesagt,
        _ => Zusagepflicht || Aushilfen.ContainsKey(person) ? Zusagestand.Offen : Zusagestand.Kommt,
    };

    /// <summary>Wie <see cref="Kommt"/>, aber wer nicht mitspielt, zählt auch mit Zusage nicht.</summary>
    public Zusagestand Zaehlt(Guid person) => NichtImKader.Contains(person) ? Zusagestand.Abgesagt : Kommt(person);
}

/// <summary>Rechnet zu Terminen, wer kommt und ob alle Posten und der Kader besetzt sind. Ohne Rechteprüfung; die rufenden Dienste prüfen.</summary>
internal static class Besetzungspruefung
{
    /// <param name="ziele">Ziele derselben Gruppe.</param>
    public static async Task<Dictionary<string, Zusagestaende>> StandAsync(Datenbank db, DateOnly heute, IReadOnlyList<Einladungsziel> ziele, CancellationToken abbruch)
    {
        var ids = ziele.Select(z => z.Id).OfType<Guid>().ToList();
        var einladungen = (await db.Q<Einladung>().AsNoTracking().Include(e => e.Vorgang).Zu(ids).ToListAsync(abbruch)).ToLookup(e => e.ZielId());
        var antworten = (await Rueckmeldungen.LetzteJeZielAsync(db, ids, abbruch)).ToLookup(a => a.Key.Ziel, a => a.Value);
        var alleIds = einladungen.SelectMany(g => g).Select(e => e.Id).ToList();
        var benachrichtigt = (await db.Q<Zugangslink>().Where(l => l.EinladungId != null && alleIds.Contains(l.EinladungId.Value)).Select(l => new { l.EinladungId, l.FuerPersonId }).Distinct().ToListAsync(abbruch))
            .ToLookup(l => l.EinladungId!.Value, l => l.FuerPersonId!.Value);
        var pflicht = await Rueckmeldungen.ZusagepflichtAsync(db, ziele.Select(z => z.EinheitId).Distinct().ToList(), abbruch);
        var postenDerGruppe = (await db.Q<Besetzungsposten>().Where(p => ziele.Select(z => z.EinheitId).Contains(p.EinheitId)).Select(p => p.Id).ToListAsync(abbruch)).ToHashSet();
        var spiele = ziele.Where(z => z.Spiel && z.Id is not null).Select(z => z.Id!.Value).ToList();
        var ausgenommen = spiele.Count == 0 ? [] : (await db.Q<Kadereintrag>().AsNoTracking().Where(k => k.PersonId != null && (!k.Aufgestellt || k.Rolle != Kaderrolle.Spieler)
                && ((k.AuswaertsteilnahmeId != null && spiele.Contains(k.AuswaertsteilnahmeId.Value)) || (k.TurniermannschaftId != null && spiele.Contains(k.TurniermannschaftId.Value)))).ToListAsync(abbruch))
            .Select(k => (Ziel: (k.AuswaertsteilnahmeId ?? k.TurniermannschaftId)!.Value, Person: k.PersonId!.Value)).ToList();
        var ergebnis = new Dictionary<string, Zusagestaende>();
        foreach (var z in ziele)
        {
            var id = z.Id ?? Guid.Empty;
            var gruppe = einladungen[id].Where(e => e.EinheitId == z.EinheitId).OrderByDescending(e => e.Vorgang.Zeitpunkt).ThenByDescending(e => e.Id).FirstOrDefault();
            var aushilfen = einladungen[id].Where(e => e.PersonId is not null && postenDerGruppe.Contains(e.BesetzungspostenId!.Value)).OrderByDescending(e => e.Vorgang.Zeitpunkt).DistinctBy(e => e.PersonId).ToList();
            var mitglieder = await Einladungsziele.EingeladeneAsync(db, heute, z, abbruch);
            aushilfen.RemoveAll(a => mitglieder.Contains(a.PersonId!.Value));   // inzwischen selbst in der Gruppe
            ergebnis[z.Schluesseltext] = new(gruppe, aushilfen, mitglieder.Concat(aushilfen.Select(a => a.PersonId!.Value)).ToList(), aushilfen.ToDictionary(a => a.PersonId!.Value, a => a.BesetzungspostenId!.Value),
                antworten[id].ToDictionary(r => r.PersonId), einladungen[id].SelectMany(e => benachrichtigt[e.Id]).ToHashSet(), !z.Probe || pflicht(z.EinheitId, z.Datum), ausgenommen.Where(k => k.Ziel == id).Select(k => k.Person).ToHashSet());
        }

        return ergebnis;
    }

    /// <summary>Wer zu diesem Ziel schon Post bekommen hat, auch über eine andere Gruppe.</summary>
    public static async Task<HashSet<Guid>> BenachrichtigteAsync(Datenbank db, Einladungsziel z, CancellationToken abbruch)
    {
        var einladungen = db.Q<Einladung>().Zu(z.Id is { } id ? [id] : []).Select(e => e.Id);
        return (await db.Q<Zugangslink>().Where(l => l.EinladungId != null && einladungen.Contains(l.EinladungId.Value)).Select(l => l.FuerPersonId!.Value).Distinct().ToListAsync(abbruch)).ToHashSet();
    }

    /// <summary>Je Stück oder Szene alle gebrauchten Posten; ohne Probenplan und Programmfolge alle Posten der Gruppe (FA-719).</summary>
    public static async Task<IReadOnlyList<Stueckpruefung>> PruefenAsync(Datenbank db, DateOnly heute, Einladungsziel z, Zusagestaende s, CancellationToken abbruch)
    {
        var alle = await db.Q<Besetzungsposten>().AsNoTracking().Where(p => p.EinheitId == z.EinheitId && p.BeendetDurchId == null).ToDictionaryAsync(p => p.Id, abbruch);
        if (alle.Count == 0)
        {
            return [];
        }

        var stuecke = await StueckeAsync(db, z, abbruch);
        var lage = await Besetzungslage.LadenAsync(db, alle.Keys.ToList(), abbruch);
        var abschnitte = stuecke.Select(x => x.Abschnitt).OfType<Guid>().ToList();
        var bedarf = (await db.Q<Abschnittsposten>().AsNoTracking().Where(a => abschnitte.Contains(a.ProbenabschnittId) && a.BeendetDurchId == null && a.Mindestzahl != null).ToListAsync(abbruch))
            .ToDictionary(a => (a.ProbenabschnittId, a.BesetzungspostenId));
        // Wer einspringen kann, ist nicht immer eingeladen; gefragt ist, wer zur Gruppe gehört und nicht abgesagt hat
        var mitglieder = (await db.Gueltig<Mitgliedschaft>(z.Datum).Where(m => m.EinheitId == z.EinheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(abbruch)).ToHashSet();
        var namen = await Versammlungsrechte.NamenAsync(db, heute, mitglieder, abbruch);
        return stuecke.Select(x =>
        {
            var posten = (x.Posten.Count > 0 ? x.Posten : alle.Keys).Where(alle.ContainsKey).ToHashSet();
            var fest = lage.Fest(x.Abschnitt, posten).Where(b => mitglieder.Contains(b.PersonId)).ToList();
            var moeglich = lage.Moeglich(x.Abschnitt, posten).Where(b => mitglieder.Contains(b.PersonId)).ToList();
            var personen = fest.Concat(moeglich).Select(b => b.PersonId).Distinct().OrderBy(p => namen.GetValueOrDefault(p, ""), StringComparer.CurrentCulture).Select(p => new Bedarfsperson(p, s.Zaehlt(p),
                    fest.Where(b => b.PersonId == p && b.Art == Besetzungsart.Erstbesetzung).Select(b => b.BesetzungspostenId).ToList(),
                    fest.Where(b => b.PersonId == p && b.Art == Besetzungsart.Zweitbesetzung).Select(b => b.BesetzungspostenId).ToList(), moeglich.Where(b => b.PersonId == p).Select(b => b.BesetzungspostenId).ToList()))
                .Concat(s.Aushilfen.Where(a => posten.Contains(a.Value)).Select(a => new Bedarfsperson(a.Key, s.Zaehlt(a.Key), [a.Value], [], []))).ToList();
            var stand = Bedarfsregeln.Pruefen(posten.OrderBy(p => alle[p].Name, StringComparer.CurrentCulture).Select(p => x.Abschnitt is { } a && bedarf.TryGetValue((a, p), out var eigen)
                ? new Bedarf(p, eigen.Mindestzahl!.Value, eigen.Wunschzahl) : new Bedarf(p, alle[p].Mindestzahl, alle[p].Wunschzahl)).ToList(), personen);
            return new Stueckpruefung(x.Abschnitt, x.Werk, x.Titel, stand.Select(b => new Postenpruefung(b.Bedarf.Posten, alle[b.Bedarf.Posten].Name, b,
                b.Vorschlaege.Select(p => new Einspringer(p, namen.GetValueOrDefault(p, "?"))).ToList())).ToList());
        }).ToList();
    }

    private static async Task<List<(Guid? Abschnitt, Guid? Werk, string Titel, IReadOnlyCollection<Guid> Posten)>> StueckeAsync(Datenbank db, Einladungsziel z, CancellationToken abbruch)
    {
        var stuecke = new List<(Guid?, Guid?, string, IReadOnlyCollection<Guid>)>();
        if (z.GruppenterminId is { } g)
        {
            var ids = await (from t in db.Q<Terminabschnitt>()
                             join a in db.Q<Probenabschnitt>() on t.ProbenabschnittId equals a.Id
                             where t.GruppenterminId == g && t.BeendetDurchId == null && a.BeendetDurchId == null
                             orderby a.Position
                             select a.Id).ToListAsync(abbruch);
            var titel = await Werkbesetzung.AbschnittstitelAsync(db, ids, abbruch);
            var posten = await Werkbesetzung.PostenJeAbschnittAsync(db, ids, abbruch);
            stuecke.AddRange(ids.Select(a => ((Guid?)a, (Guid?)null, titel[a], (IReadOnlyCollection<Guid>)posten[a].ToList())));
        }
        else if (z.ProgrammpunktId is { } p)
        {
            var werke = await (from f in db.Q<Programmfolge>()
                               join w in db.Q<Werk>() on f.WerkId equals w.Id
                               where f.ProgrammpunktId == p && f.BeendetDurchId == null && !f.Zugabe && (f.EinheitId == null || f.EinheitId == z.EinheitId)
                               orderby f.Position
                               select new { w.Id, w.Titel, f.EinheitId }).ToListAsync(abbruch);
            var posten = (await Werkbesetzung.PostenJeProgrammpunktAsync(db, [p], abbruch)).Where(x => x.EinheitId == z.EinheitId).ToLookup(x => x.WerkId, x => x.PostenId);
            var werkIds = werke.Select(w => w.Id).ToList();
            var abschnitte = (await db.Q<Probenabschnitt>().AsNoTracking().Where(a => a.EinheitId == z.EinheitId && a.WerkId != null && werkIds.Contains(a.WerkId.Value) && a.Titel == null && a.BeendetDurchId == null).ToListAsync(abbruch))
                .GroupBy(a => a.WerkId!.Value).ToDictionary(x => x.Key, x => (Guid?)x.First().Id);
            // Nennt die Zeile kein Ensemble, gehört das Werk nur dann zu dieser Gruppe, wenn sie es einstudiert hat
            stuecke.AddRange(werke.DistinctBy(w => w.Id).Where(w => w.EinheitId is not null || posten[w.Id].Any() || abschnitte.ContainsKey(w.Id))
                .Select(w => (abschnitte.GetValueOrDefault(w.Id), (Guid?)w.Id, w.Titel, (IReadOnlyCollection<Guid>)posten[w.Id].Distinct().ToList())));
        }

        return stuecke.Count > 0 ? stuecke : [(null, null, z.Spiel ? "Positionen" : "Ganze Gruppe", [])];
    }

    /// <summary>Kader für Spiele: Zahl der Mannschaft und alle Positionen (FA-728); für alles andere leer.</summary>
    /// <param name="pruefung">Schon gerechnete Positionen, sonst rechnet die Methode selbst.</param>
    public static async Task<Kaderlage?> KaderAsync(Datenbank db, DateOnly heute, Einladungsziel z, Zusagestaende s, CancellationToken abbruch, IReadOnlyList<Stueckpruefung>? pruefung = null)
    {
        if (!z.Spiel)
        {
            return null;
        }

        var posten = (pruefung ?? await PruefenAsync(db, heute, z, s, abbruch)).SelectMany(x => x.Posten).ToList();
        var eigen = await BedarfAsync(db, z, abbruch);
        var gruppe = eigen is null ? await db.Gueltig<Gruppeneinstellung>(z.Datum < heute ? heute : z.Datum).AsNoTracking().FirstOrDefaultAsync(g => g.EinheitId == z.EinheitId, abbruch) : null;
        return new(s.Personen.Count(p => s.Zaehlt(p) == Zusagestand.Kommt), s.Personen.Count(p => s.Zaehlt(p) == Zusagestand.Offen), eigen?.Mindestzahl ?? gruppe?.Mindestzahl, eigen is null ? gruppe?.Wunschzahl : eigen.Wunschzahl,
            posten.Count, posten.Where(p => p.Stand.Stufe == Bedarfsstufe.Fehlt).Select(p => p.Name).ToList());
    }

    /// <summary>Stand des Kaders zu einem Ziel, frisch geladen.</summary>
    public static async Task<Kaderlage?> KaderAsync(Datenbank db, DateOnly heute, Einladungsziel z, CancellationToken abbruch) =>
        z.Spiel ? await KaderAsync(db, heute, z, (await StandAsync(db, heute, [z], abbruch))[z.Schluesseltext], abbruch) : null;

    /// <summary>Abweichende Zahl nur für dieses Spiel.</summary>
    public static Task<Kaderbedarf?> BedarfAsync(Datenbank db, Einladungsziel z, CancellationToken abbruch) => z.Art switch
    {
        Zielart.Auswaertsturnier => db.Q<Kaderbedarf>().FirstOrDefaultAsync(k => k.AuswaertsteilnahmeId == z.Id, abbruch),
        Zielart.EigenesTurnier => db.Q<Kaderbedarf>().FirstOrDefaultAsync(k => k.TurniermannschaftId == z.Id, abbruch),
        Zielart.Ligaspiel => db.Q<Kaderbedarf>().FirstOrDefaultAsync(k => k.FremdspielId == z.Id, abbruch),
        _ => Task.FromResult<Kaderbedarf?>(null),
    };
}
