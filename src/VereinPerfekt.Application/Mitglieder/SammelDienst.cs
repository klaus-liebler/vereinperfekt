using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Mitglieder;

/// <summary>Eine angehakte Zeile, bei der es nicht ging, mit dem Grund.</summary>
public sealed record Ausgelassen(Guid Id, string Name, string Grund);

/// <summary>Ergebnis einer Sammelaktion. Was nicht ging, bleibt in der Tabelle angehakt.</summary>
public sealed record Sammelergebnis(NaechsteSchritte Schritte, IReadOnlyList<Ausgelassen> Nicht);

/// <summary>
/// Aktionen für alle angehakten Zeilen einer Tabelle (Q-33). Jede Zeile läuft für sich über den Fachdienst mit seinen Rechten und Regeln: Geht es bei
/// einer nicht, bleiben die übrigen gültig, und die Meldung nennt Name und Grund.
/// </summary>
public sealed class SammelDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder, BestandspflegeDienst bestand,
    GliederungsDienst gliederung, Postausgang postausgang)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Sammelergebnis> ZuGruppeAsync(IReadOnlyCollection<Guid> personen, Guid einheit, DateOnly ab, CancellationToken abbruch = default)
    {
        await PruefenAsync(personen, abbruch);
        var name = await db.Gueltig<Einheitsangaben>(ab).Where(e => e.EinheitId == einheit).Select(e => e.Name).FirstOrDefaultAsync(abbruch)
                   ?? throw new FachlicherFehler("AUSWAHL_FEHLT", "Bitte eine Abteilung oder Gruppe wählen, die es an diesem Tag gibt.");
        return await JeZeileAsync(personen, await NamenAsync(personen, abbruch), p => bestand.ZuordnenAsync(einheit, [p], ab, abbruch), n => $"{Zahl(n)} ab {ab:dd.MM.yyyy} in {name}.",
            new Folgeschritt("Mitgliederliste ansehen", $"mitglieder?einheit={einheit}", true));
    }

    public async Task<Sammelergebnis> AustretenAsync(IReadOnlyCollection<Guid> personen, DateOnly zum, string? grund, CancellationToken abbruch = default)
    {
        await PruefenAsync(personen, abbruch);
        return await JeZeileAsync(personen, await NamenAsync(personen, abbruch), p => mitglieder.AustretenAsync(p, zum, grund, abbruch), n => $"Austritt zum {zum:dd.MM.yyyy} erfasst: {Zahl(n)}.");
    }

    /// <summary>Tiefste Ebene zuerst: So lässt sich ein ganzer Ast auf einmal auflösen.</summary>
    public async Task<Sammelergebnis> AufloesenAsync(IReadOnlyCollection<Guid> einheiten, DateOnly letzterTag, bool mitgliedschaftenBeenden, CancellationToken abbruch = default)
    {
        await PruefenAsync(einheiten, abbruch, nurVerwaltung: false);   // eine Abteilungsleitung darf es unterhalb ihrer Abteilung
        var zeilen = (await gliederung.LadenAsync(abbruch)).Zeilen.Where(z => einheiten.Contains(z.Id)).OrderByDescending(z => z.Tiefe).ToList();
        return await JeZeileAsync(zeilen.Select(z => z.Id).ToList(), zeilen.ToDictionary(z => z.Id, z => z.Name), id =>
            {
                zeilen.Single(z => z.Id == id).DarfAendern.Sicherstellen();
                return gliederung.AufloesenAsync(id, letzterTag, mitgliedschaftenBeenden, abbruch);
            },
            n => $"{n} {(n == 1 ? "Einheit endet" : "Einheiten enden")} am {letzterTag:dd.MM.yyyy}.");
    }

    /// <summary>Wer heute in einer der Einheiten ist, für ein Rundschreiben an ganze Gruppen.</summary>
    public async Task<IReadOnlyList<Guid>> MitgliederInAsync(IReadOnlyCollection<Guid> einheiten, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        return await db.Gueltig<Mitgliedschaft>(Heute).Where(m => einheiten.Contains(m.EinheitId)).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
    }

    /// <summary>
    /// Rundschreiben per Mail und als Mitteilung aufs Handy, bei Minderjährigen an die Eltern. Jede Person bekommt es einmal, auch wenn sie für mehrere
    /// Kinder steht; Adressen sieht niemand sonst.
    /// </summary>
    public async Task<Sammelergebnis> RundschreibenAsync(IReadOnlyCollection<Guid> personen, string? betreff, string? text, CancellationToken abbruch = default)
    {
        await PruefenAsync(personen, abbruch);
        (betreff, text) = (betreff?.Trim() ?? "", text?.ReplaceLineEndings("\n").Trim() ?? "");
        if (betreff.Length is 0 or > Nachrichtenregeln.HoechstlaengeBetreff || text.Length is 0 or > Nachrichtenregeln.HoechstlaengeText || betreff.Any(char.IsControl))
        {
            throw new FachlicherFehler("NACHRICHT_UNVOLLSTAENDIG",
                $"Bitte Betreff (höchstens {Nachrichtenregeln.HoechstlaengeBetreff} Zeichen) und Text (höchstens {Nachrichtenregeln.HoechstlaengeText} Zeichen) angeben.");
        }

        var ich = ausfuehrung.PersonId!.Value;
        var namen = await NamenAsync([.. personen, ich], abbruch);
        var vorgang = db.NeuerVorgang("Rundschreiben", ausfuehrung, zeit, $"{betreff} (an {personen.Distinct().Count()} Ausgewählte)");
        var (erreicht, nicht) = await Familienpost.ZustellenAsync(db, postausgang, vorgang, Heute, personen.Distinct().ToList(), "", betreff, $"{text}\n\n{namen.GetValueOrDefault(ich, "")}", "Rundschreiben", abbruch);
        if (erreicht == 0)
        {
            db.ChangeTracker.Clear();
            throw new FachlicherFehler("NIEMAND_ERREICHBAR", "Von den Ausgewählten hat niemand eine Mailadresse oder ein angemeldetes Gerät.");
        }

        await db.SaveChangesAsync(abbruch);
        var ausgelassen = nicht.Select(n => new Ausgelassen(n, namen.GetValueOrDefault(n, "?"), "keine Mailadresse")).OrderBy(a => a.Name, StringComparer.CurrentCulture).ToList();
        return new(NaechsteSchritte.Mit($"Das Rundschreiben geht an {(erreicht == 1 ? "eine Person" : $"{erreicht} Personen")}.{Hinweis(ausgelassen)}", new Folgeschritt("Postausgang ansehen", "postausgang", true)), ausgelassen);
    }

    /// <summary>Hält fest, dass Mitgliederdaten das System verlassen haben (wer, wann, welche Spalten); die Datei selbst wird nicht aufbewahrt.</summary>
    public async Task AusgabeFesthaltenAsync(int zeilen, IReadOnlyList<string> spalten, string format, CancellationToken abbruch = default)
    {
        (await mitglieder.DarfLesenAsync(abbruch)).Sicherstellen();
        db.NeuerVorgang("Mitgliederliste exportiert", ausfuehrung, zeit, $"{zeilen} Zeilen als {format}: {string.Join(", ", spalten)}");
        await db.SaveChangesAsync(abbruch);
    }

    private async Task PruefenAsync(IReadOnlyCollection<Guid> auswahl, CancellationToken abbruch, bool nurVerwaltung = true)
    {
        ArgumentNullException.ThrowIfNull(auswahl);
        (nurVerwaltung ? await mitglieder.DarfVerwaltenAsync(abbruch) : await mitglieder.DarfLesenAsync(abbruch)).Sicherstellen();
        if (auswahl.Count == 0)
        {
            throw new FachlicherFehler("AUSWAHL_FEHLT", "Bitte mindestens eine Zeile anhaken.");
        }
    }

    private async Task<Sammelergebnis> JeZeileAsync(IReadOnlyCollection<Guid> ids, Dictionary<Guid, string> namen, Func<Guid, Task<NaechsteSchritte>> aktion, Func<int, string> meldung, params Folgeschritt[] danach)
    {
        var (nicht, schritte, erledigt) = (new List<Ausgelassen>(), new List<Folgeschritt>(danach), 0);
        foreach (var id in ids.Distinct())
        {
            try
            {
                // „Akte öffnen“ je Person wäre bei vielen nur Lärm; offene Rückgaben bleiben stehen
                schritte.AddRange((await aktion(id)).Schritte.Where(s => s.Text.StartsWith("Rückgabe", StringComparison.Ordinal)));
                erledigt++;
            }
            catch (FachlicherFehler f)
            {
                db.ChangeTracker.Clear();   // nichts Halbes mit der nächsten Zeile speichern
                nicht.Add(new(id, namen.GetValueOrDefault(id, "?"), f.Message));
            }
        }

        return erledigt == 0
            ? throw new FachlicherFehler("NICHTS_ERLEDIGT", nicht.Count == 1 ? nicht[0].Grund : $"Es ging bei keiner der {nicht.Count} Zeilen.{Hinweis(nicht)}")
            : new(new NaechsteSchritte(meldung(erledigt) + Hinweis(nicht), schritte), nicht);
    }

    private static string Hinweis(List<Ausgelassen> nicht) => nicht.Count == 0 ? "" :
        $" Nicht möglich bei {nicht.Count}: {string.Join("; ", nicht.Take(5).Select(n => $"{n.Name} ({n.Grund.TrimEnd('.')})"))}{(nicht.Count > 5 ? $" und {nicht.Count - 5} weiteren" : "")}. Diese sind noch angehakt.";

    private static string Zahl(int n) => n == 1 ? "1 Mitglied" : $"{n} Mitglieder";

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        await db.Gueltig<Personenname>(Heute).Where(n => personen.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, n => n.Anzeigename, abbruch);
}
