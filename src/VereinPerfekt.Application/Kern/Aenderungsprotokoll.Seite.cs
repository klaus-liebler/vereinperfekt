using CorePerfect.Suche;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Kern;

public enum Protokollspalte
{
    Wann,
    Art,
    Wer,
    Kanal,
    Grund,
}

/// <summary>Welcher Ausschnitt des Protokolls gebraucht wird; leere Filter lassen alles durch.</summary>
/// <param name="Nur">Nur diese Vorgänge, ohne Rücksicht auf den Zeitraum.</param>
public sealed record Protokollabfrage(int Tage = 30, string? Suche = null, IReadOnlyCollection<string>? Arten = null, IReadOnlyCollection<string>? Handelnde = null,
    IReadOnlyCollection<Kanal>? Kanaele = null, bool NurZurueckgenommene = false, Protokollspalte Sortierung = Protokollspalte.Wann, bool Absteigend = true, int Ab = 0, int Anzahl = 50,
    IReadOnlyCollection<Guid>? Nur = null);

public sealed record Protokollseite(IReadOnlyList<Protokollzeile> Zeilen, int Gesamt);

/// <summary>Filterwerte im Zeitraum.</summary>
/// <param name="Alles">Falsch bei einer Abteilungsleitung: Sie sieht nur Änderungen an den Personen ihrer Abteilung.</param>
public sealed record Protokollauswahl(bool Alles, IReadOnlyList<string> Arten, IReadOnlyList<string> Handelnde);

/// <summary>Ausschnitt, Suche und Filter in der Datenbank, damit auch lange Zeiträume vollständig sind, und das Leserecht der Abteilungsleitungen.</summary>
public sealed partial class Aenderungsprotokoll
{
    /// <summary>
    /// Was eine Abteilungsleitung sieht: dieselben Angaben wie in der Datenhistorie der Akte und die Funktionen. Geld, Familie, Sperren, Teilhabe und alles
    /// Übrige bleiben Vorstand und Geschäftsführung.
    /// </summary>
    internal static readonly IReadOnlyList<Type> BereicheDerAbteilung = [typeof(Personenname), typeof(Personenkern), typeof(Kontaktweg), typeof(Mitgliedschaft), typeof(Funktion)];

    /// <summary>Wessen Änderungen die angemeldete Person sieht; <c>Personen</c> ist leer, wenn sie alles sieht.</summary>
    private sealed record Sicht(bool Alles, HashSet<Guid> Personen);

    private async Task<bool> SiehtAllesAsync(CancellationToken abbruch) =>
        ausfuehrung.PersonId is { } ich && await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == ich && VerwaltendeRollen.Contains(f.Rolle), abbruch);

    private async Task<Sicht?> SichtAsync(CancellationToken abbruch)
    {
        if (ausfuehrung.PersonId is not { } ich)
        {
            return null;
        }

        if (await SiehtAllesAsync(abbruch))
        {
            return new(true, []);
        }

        var geleitet = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich && f.Rolle == Rolle.Abteilungsleitung).Select(f => f.EinheitId).ToListAsync(abbruch);
        if (geleitet.Count == 0)
        {
            return null;
        }

        var einheiten = new HashSet<Guid>();
        foreach (var g in geleitet)
        {
            einheiten.UnionWith((await EinladungsDienst.EinheitenUnterAsync(db, Heute, g, abbruch)).Select(e => e.EinheitId));
        }

        // Wer kürzlich ausgetreten ist, gehört noch dazu: Gerade den Austritt will die Abteilung nachsehen
        var grenze = Heute.AddYears(-1);
        return new(false, (await db.Q<Mitgliedschaft>().Where(m => m.ErsetztDurchId == null && einheiten.Contains(m.EinheitId) && (m.GueltigBis == null || m.GueltigBis > grenze))
            .Select(m => m.PersonId).Distinct().ToListAsync(abbruch)).ToHashSet());
    }

    private async Task<Sicht> SichtOderFehlerAsync(CancellationToken abbruch)
    {
        var s = await SichtAsync(abbruch);
        Lesen(s is not null).Sicherstellen();
        return s!;
    }

    /// <summary>Vorgänge, die eine der Personen betreffen, in den Angaben, die ihre Abteilungsleitung sehen darf.</summary>
    private IQueryable<Vorgang> Sichtbare(Sicht s)
    {
        var alle = db.Q<Vorgang>().AsNoTracking();
        if (s.Alles)
        {
            return alle;
        }

        var p = s.Personen;
        var ids = Beruehrte(db.Q<Personenname>().Where(x => p.Contains(x.PersonId)))
            .Union(Beruehrte(db.Q<Personenkern>().Where(x => p.Contains(x.PersonId))))
            .Union(Beruehrte(db.Q<Kontaktweg>().Where(x => p.Contains(x.PersonId))))
            .Union(Beruehrte(db.Q<Mitgliedschaft>().Where(x => p.Contains(x.PersonId))))
            .Union(Beruehrte(db.Q<Funktion>().Where(x => p.Contains(x.PersonId))));
        return alle.Where(v => ids.Contains(v.Id));

        static IQueryable<Guid> Beruehrte<T>(IQueryable<T> versionen) where T : BitemporaleVersion =>
            versionen.Select(x => x.ErfasstDurchId).Union(versionen.Where(x => x.ErsetztDurchId != null).Select(x => x.ErsetztDurchId!.Value));
    }

    private IQueryable<Vorgang> Seit(IQueryable<Vorgang> vorgaenge, int tage)
    {
        var seit = zeit.GetUtcNow().AddDays(-Math.Clamp(tage, 1, 3660));
        return vorgaenge.Where(v => v.Zeitpunkt >= seit);
    }

    /// <summary>Arten und handelnde Personen im Zeitraum, für die Filter.</summary>
    public async Task<Protokollauswahl> AuswahlAsync(int tage = 30, CancellationToken abbruch = default)
    {
        var s = await SichtOderFehlerAsync(abbruch);
        var vorgaenge = Seit(Sichtbare(s), tage);
        var arten = await vorgaenge.Select(v => v.Art).Distinct().ToListAsync(abbruch);
        var namen = await HandelndeAsync(vorgaenge, abbruch);
        return new(s.Alles, [.. arten.Order(StringComparer.CurrentCulture)], [.. namen.Values.Distinct().Order(StringComparer.CurrentCulture)]);
    }

    private async Task<Dictionary<Guid, string>> HandelndeAsync(IQueryable<Vorgang> vorgaenge, CancellationToken abbruch) =>
        await Personenverbleib.LetzteNamenAsync(db, await vorgaenge.Where(v => v.HandelndePersonId != null).Select(v => v.HandelndePersonId!.Value).Distinct().ToListAsync(abbruch), abbruch);

    /// <summary>Ein Ausschnitt des Protokolls mit der Zahl aller Treffer; Suche, Filter und Reihenfolge rechnet die Datenbank.</summary>
    public async Task<Protokollseite> SeiteAsync(Protokollabfrage a, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(a);
        var s = await SichtOderFehlerAsync(abbruch);
        var q = a.Nur is { } nur ? Sichtbare(s).Where(v => nur.Contains(v.Id)) : Seit(Sichtbare(s), a.Tage);
        if (a.Arten is { Count: > 0 } arten)
        {
            q = q.Where(v => arten.Contains(v.Art));
        }

        if (a.Kanaele is { Count: > 0 } kanaele)
        {
            q = q.Where(v => kanaele.Contains(v.Kanal));
        }

        if (a.NurZurueckgenommene)
        {
            q = q.Where(v => db.Q<Vorgang>().Any(r => r.NimmtZurueckId == v.Id));
        }

        var suche = new Suchanfrage(a.Suche);
        if (a.Handelnde is { Count: > 0 } || !suche.Leer)
        {
            var namen = await HandelndeAsync(q, abbruch);
            if (a.Handelnde is { Count: > 0 } wer)
            {
                var ids = namen.Where(n => wer.Contains(n.Value)).Select(n => n.Key).ToList();
                q = q.Where(v => v.HandelndePersonId != null && ids.Contains(v.HandelndePersonId.Value));
            }

            if (!suche.Leer)
            {
                // Namen und Arten mit Tippfehlern, im Grund der Wortlaut
                var personen = namen.Where(n => suche.Passt(n.Value)).Select(n => n.Key).ToList();
                var passend = (await q.Select(v => v.Art).Distinct().ToListAsync(abbruch)).Where(x => suche.Passt(x)).ToList();
                var wort = a.Suche!.Trim().ToLowerInvariant();
                q = q.Where(v => passend.Contains(v.Art) || (v.HandelndePersonId != null && personen.Contains(v.HandelndePersonId.Value)) || (v.Grund != null && v.Grund.ToLower().Contains(wort)));
            }
        }

        var gesamt = await q.CountAsync(abbruch);
        var vorgaenge = await Geordnet(q, a.Sortierung, a.Absteigend).Skip(a.Ab).Take(a.Anzahl).ToListAsync(abbruch);
        return new(await ZeilenAsync(vorgaenge, s, abbruch), gesamt);
    }

    private IQueryable<Vorgang> Geordnet(IQueryable<Vorgang> q, Protokollspalte spalte, bool absteigend)
    {
        var namen = db.Q<Personenname>().Where(n => n.ErsetztDurchId == null);
        var geordnet = spalte switch
        {
            Protokollspalte.Art => absteigend ? q.OrderByDescending(v => v.Art) : q.OrderBy(v => v.Art),
            Protokollspalte.Kanal => absteigend ? q.OrderByDescending(v => v.Kanal) : q.OrderBy(v => v.Kanal),
            Protokollspalte.Grund => absteigend ? q.OrderBy(v => v.Grund == null).ThenByDescending(v => v.Grund) : q.OrderBy(v => v.Grund == null).ThenBy(v => v.Grund),
            Protokollspalte.Wer => absteigend
                ? q.OrderBy(v => v.HandelndePersonId == null).ThenByDescending(v => namen.Where(n => n.PersonId == v.HandelndePersonId).OrderByDescending(n => n.GueltigVon).Select(n => n.Vorname + " " + n.Nachname).FirstOrDefault())
                : q.OrderBy(v => v.HandelndePersonId == null).ThenBy(v => namen.Where(n => n.PersonId == v.HandelndePersonId).OrderByDescending(n => n.GueltigVon).Select(n => n.Vorname + " " + n.Nachname).FirstOrDefault()),
            _ => absteigend ? q.OrderByDescending(v => v.Zeitpunkt) : q.OrderBy(v => v.Zeitpunkt),
        };
        return spalte == Protokollspalte.Wann ? geordnet.ThenBy(v => v.Id) : geordnet.ThenByDescending(v => v.Zeitpunkt).ThenBy(v => v.Id);
    }

    /// <summary>Für eine Abteilungsleitung: welche ihrer Personen der Vorgang berührt hat und worin, z. B. „Ida Brinkmann (Personenname)“.</summary>
    private async Task<Dictionary<Guid, string>> BetroffeneAsync(IReadOnlyList<Guid> vorgaenge, Sicht s, CancellationToken abbruch)
    {
        var treffer = new List<(Guid Vorgang, Guid Person, string Bereich)>();
        await SammelnAsync(db.Q<Personenname>().Where(x => s.Personen.Contains(x.PersonId)), x => x.PersonId);
        await SammelnAsync(db.Q<Personenkern>().Where(x => s.Personen.Contains(x.PersonId)), x => x.PersonId);
        await SammelnAsync(db.Q<Kontaktweg>().Where(x => s.Personen.Contains(x.PersonId)), x => x.PersonId);
        await SammelnAsync(db.Q<Mitgliedschaft>().Where(x => s.Personen.Contains(x.PersonId)), x => x.PersonId);
        await SammelnAsync(db.Q<Funktion>().Where(x => s.Personen.Contains(x.PersonId)), x => x.PersonId);
        var namen = await Personenverbleib.LetzteNamenAsync(db, [.. treffer.Select(t => t.Person).Distinct()], abbruch);
        return treffer.GroupBy(t => t.Vorgang).ToDictionary(g => g.Key, g =>
        {
            var personen = g.GroupBy(t => t.Person).Select(p => $"{namen.GetValueOrDefault(p.Key, "Person")} ({string.Join(", ", p.Select(t => t.Bereich).Distinct().Order(StringComparer.Ordinal))})")
                .Order(StringComparer.CurrentCulture).ToList();
            return string.Join(", ", personen.Take(3)) + (personen.Count > 3 ? $" und {personen.Count - 3} weitere" : "");
        });

        async Task SammelnAsync<T>(IQueryable<T> versionen, Func<T, Guid> person) where T : BitemporaleVersion
        {
            foreach (var x in await versionen.AsNoTracking().Where(x => vorgaenge.Contains(x.ErfasstDurchId) || (x.ErsetztDurchId != null && vorgaenge.Contains(x.ErsetztDurchId.Value))).ToListAsync(abbruch))
            {
                treffer.Add((x.ErfasstDurchId, person(x), typeof(T).Name));
                if (x.ErsetztDurchId is { } ersetzt)
                {
                    treffer.Add((ersetzt, person(x), typeof(T).Name));
                }
            }
        }
    }
}
