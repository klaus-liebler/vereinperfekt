namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>
/// Eine Zeile, deren Verweis beim Zusammenführen doppelter Einträge (z. B. zweier Organisationen, FA-232) auf den bleibenden Eintrag umgehängt wurde.
/// Gehört zum Vorgang des Zusammenführens; mit diesen Zeilen lässt er sich genau zurücknehmen. Bitemporale Sätze bekommen eine neue Version
/// (<see cref="NeueZeileId"/>), alle anderen werden in der Zeile selbst umgehängt (dokumentierte Ausnahme, architektur.md).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Umhaengung : Ereignissatz
{
    /// <summary>Tabelle (Klassenname), z. B. „Turniermannschaft“.</summary>
    public string Tabelle { get; set; } = string.Empty;

    /// <summary>Umgehängte Spalte, z. B. „OrganisationId“.</summary>
    public string Spalte { get; set; } = string.Empty;

    /// <summary>Die umgehängte Zeile; bei bitemporalen Sätzen die ersetzte Version.</summary>
    public Guid ZeileId { get; set; }

    /// <summary>Nur bitemporal: die neue Version mit dem Verweis auf den bleibenden Eintrag.</summary>
    public Guid? NeueZeileId { get; set; }
}
