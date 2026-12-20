using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Verein;

/// <summary>
/// Fremder Verein bzw. Organisation (Gastverein, einladender Verein, später Verband, Sponsor, Firma): einmal erfasst statt als Freitext in jeder
/// Meldung. Der eigene Verein ist keine Organisation, sondern die <see cref="Einheit"/> der Art „Verein“.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Organisation : Arbeitsdatensatz
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Sitz, zur Unterscheidung gleichnamiger Vereine; leer = unbekannt.</summary>
    public string? Ort { get; set; }

    /// <summary>Anschrift für Briefe, z. B. an spendende Firmen; leer = unbekannt.</summary>
    public string? Strasse { get; set; }

    public string? Postleitzahl { get; set; }

    /// <summary>Logo für Monitor und Sponsorenliste.</summary>
    public Guid? LogoBildId { get; set; }

    /// <summary>Wer sich im Verein um den Sponsor oder Förderer kümmert (FA-2401).</summary>
    public Guid? BetreuendePersonId { get; set; }
}
