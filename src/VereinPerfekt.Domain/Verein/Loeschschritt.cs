using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Verein;

public enum Loeschstand
{
    [Description("Angekündigt")]
    Angekuendigt,

    [Description("Zurückgestellt")]
    Zurueckgestellt,

    [Description("Gelöscht")]
    Geloescht,
}

/// <summary>
/// Schritt beim Löschen einer Datenart nach ihrer Frist: von der Automatik angekündigt, von der Leitung mit Grund zurückgestellt (Grund im
/// <see cref="Vorgang"/>) oder ausgeführt. Je Datenart gilt der jüngste.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Loeschschritt : Ereignissatz
{
    public Aufbewahrungsart Art { get; set; }

    public Loeschstand Stand { get; set; }

    /// <summary>Angekündigt: geplanter Tag; zurückgestellt: Wiedervorlage; gelöscht: leer.</summary>
    public DateOnly? Termin { get; set; }

    /// <summary>Gelöscht wird, was vor diesem Tag liegt. Angekündigt ist das die Obergrenze: Mehr als angekündigt löscht die Automatik nie.</summary>
    public DateOnly? Grenze { get; set; }

    /// <summary>Betroffene Datensätze.</summary>
    public int? Anzahl { get; set; }
}
