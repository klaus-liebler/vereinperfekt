using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Kern;

/// <summary>Eine angehakte Zeile, bei der es nicht ging, mit dem Grund.</summary>
public sealed record Ausgelassen(Guid Id, string Name, string Grund);

/// <summary>Ergebnis einer Sammelaktion. Was nicht ging, bleibt in der Tabelle angehakt.</summary>
public sealed record Sammelergebnis(NaechsteSchritte Schritte, IReadOnlyList<Ausgelassen> Nicht);

/// <summary>
/// Dieselbe Aktion für alle angehakten Zeilen einer Tabelle (Q-33). Jede Zeile läuft für sich über den Fachdienst mit seinen Rechten und Regeln: Geht es bei
/// einer nicht, bleiben die übrigen gültig, und die Meldung nennt Name und Grund.
/// </summary>
public sealed class Sammellauf(Datenbank db)
{
    /// <param name="aktion">Methode des Fachdienstes, die Rechte und Regeln selbst prüft.</param>
    /// <param name="meldung">Erfolgsmeldung zur Zahl der erledigten Zeilen.</param>
    /// <param name="weitergeben">Welche Folgeschritte je Zeile stehen bleiben; ohne Angabe keine, denn bei vielen Zeilen wären sie nur Lärm.</param>
    public async Task<Sammelergebnis> JeZeileAsync(IReadOnlyCollection<Guid> ids, Func<Guid, string> name, Func<Guid, Task<NaechsteSchritte>> aktion, Func<int, string> meldung,
        Func<Folgeschritt, bool>? weitergeben = null, params Folgeschritt[] danach)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(aktion);
        ArgumentNullException.ThrowIfNull(meldung);
        if (ids.Count == 0)
        {
            throw new FachlicherFehler("AUSWAHL_FEHLT", "Bitte mindestens eine Zeile anhaken.");
        }

        var (nicht, schritte, erledigt) = (new List<Ausgelassen>(), new List<Folgeschritt>(danach), 0);
        foreach (var id in ids.Distinct())
        {
            try
            {
                var ergebnis = await aktion(id);
                schritte.AddRange(weitergeben is null ? [] : ergebnis.Schritte.Where(weitergeben));
                erledigt++;
            }
            catch (FachlicherFehler f)
            {
                db.ChangeTracker.Clear();   // nichts Halbes mit der nächsten Zeile speichern
                nicht.Add(new(id, name(id), f.Message));
            }
        }

        return erledigt == 0
            ? throw new FachlicherFehler("NICHTS_ERLEDIGT", nicht.Count == 1 ? nicht[0].Grund : $"Es ging bei keiner der {nicht.Count} Zeilen.{Hinweis(nicht)}")
            : new(new NaechsteSchritte(meldung(erledigt) + Hinweis(nicht), schritte), nicht);
    }

    internal static string Hinweis(IReadOnlyList<Ausgelassen> nicht) => nicht.Count == 0 ? "" :
        $" Nicht möglich bei {nicht.Count}: {string.Join("; ", nicht.Take(5).Select(n => $"{n.Name} ({n.Grund.TrimEnd('.')})"))}{(nicht.Count > 5 ? $" und {nicht.Count - 5} weiteren" : "")}. Diese sind noch angehakt.";
}
