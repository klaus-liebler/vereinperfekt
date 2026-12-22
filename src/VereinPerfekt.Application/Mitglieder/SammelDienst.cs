using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Mitglieder;

/// <summary>
/// Aktionen für alle angehakten Zeilen einer Tabelle (Q-33). Jede Zeile läuft für sich über den Fachdienst mit seinen Rechten und Regeln: Geht es bei
/// einer nicht, bleiben die übrigen gültig, und die Meldung nennt Name und Grund.
/// </summary>
public sealed class SammelDienst(Datenbank db, TimeProvider zeit, MitgliederDienst mitglieder, BestandspflegeDienst bestand,
    GliederungsDienst gliederung, Sammellauf lauf)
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

    private async Task PruefenAsync(IReadOnlyCollection<Guid> auswahl, CancellationToken abbruch, bool nurVerwaltung = true)
    {
        ArgumentNullException.ThrowIfNull(auswahl);
        (nurVerwaltung ? await mitglieder.DarfVerwaltenAsync(abbruch) : await mitglieder.DarfLesenAsync(abbruch)).Sicherstellen();
        if (auswahl.Count == 0)
        {
            throw new FachlicherFehler("AUSWAHL_FEHLT", "Bitte mindestens eine Zeile anhaken.");
        }
    }

    private Task<Sammelergebnis> JeZeileAsync(IReadOnlyCollection<Guid> ids, Dictionary<Guid, string> namen, Func<Guid, Task<NaechsteSchritte>> aktion, Func<int, string> meldung, params Folgeschritt[] danach) =>
        lauf.JeZeileAsync(ids, id => namen.GetValueOrDefault(id, "?"), aktion, meldung, s => s.Text.StartsWith("Rückgabe", StringComparison.Ordinal), danach);   // offene Rückgaben bleiben stehen

    private static string Zahl(int n) => n == 1 ? "1 Mitglied" : $"{n} Mitglieder";

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        await db.Gueltig<Personenname>(Heute).Where(n => personen.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, n => n.Anzeigename, abbruch);
}
