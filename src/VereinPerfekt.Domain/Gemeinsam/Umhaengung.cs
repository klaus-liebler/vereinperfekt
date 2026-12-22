namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>
/// Eine Zeile, deren Verweis beim Zusammenführen doppelter Einträge (Personen FA-233, Organisationen FA-232) in der Zeile selbst auf den bleibenden
/// umgehängt wurde (dokumentierte Ausnahme, architektur.md). Gehört zum Vorgang des Zusammenführens; mit diesen Zeilen lässt er sich genau
/// zurücknehmen. Bitemporale Sätze brauchen das nicht: Sie werden ersetzt und nennen den Vorgang selbst.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Umhaengung : Ereignissatz
{
    /// <summary>Tabelle (Klassenname), z. B. „Turniermannschaft“.</summary>
    public string Tabelle { get; set; } = string.Empty;

    /// <summary>Umgehängte Spalte, z. B. „OrganisationId“.</summary>
    public string Spalte { get; set; } = string.Empty;

    /// <summary>Die umgehängte Zeile.</summary>
    public Guid ZeileId { get; set; }
}
