using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>
/// Ausgelegtes Geld, das der Verein erstattet (UC-309, FA-309), angelegt durch das Einreichen; Belege stehen in <see cref="Buchungsbeleg"/>. Beendet =
/// zurückgezogen oder mit Grund zurückgegeben. Den Stand leitet <see cref="CorePerfect.Auslagen.Auslagenregeln.Stand"/> ab.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Auslage : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    /// <summary>Kostenstelle.</summary>
    public Guid EinheitId { get; set; }

    /// <summary>Tag des Kaufs.</summary>
    public DateOnly Tag { get; set; }

    public string Zweck { get; set; } = string.Empty;

    public long BetragCent { get; set; }

    public Guid? FreigegebenDurchId { get; set; }

    public Vorgang? FreigegebenDurch { get; set; }

    /// <summary>Überweisung, in der sie steht; leer bei Barzahlung.</summary>
    public Guid? AuszahlungId { get; set; }

    /// <summary>Buchung der Erstattung, vom Konto oder aus einer Barkasse. Ist sie storniert, gilt die Auslage wieder als nicht gebucht.</summary>
    public Guid? BuchungId { get; set; }
}
