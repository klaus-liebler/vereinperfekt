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

    /// <summary>Veranstaltung, zu der das Geld gehört (FA-321); leer = keine bestimmte.</summary>
    public Guid? VeranstaltungId { get; set; }

    /// <summary>Tag des Kaufs.</summary>
    public DateOnly Tag { get; set; }

    public string Zweck { get; set; } = string.Empty;

    public long BetragCent { get; set; }

    /// <summary>Fahrt im Privat-Pkw zu einem Auswärtsturnier (UC-1005): gefahrene Kilometer statt eines Belegs.</summary>
    public int? Kilometer { get; set; }

    public Guid? FreigegebenDurchId { get; set; }

    public Vorgang? FreigegebenDurch { get; set; }

    /// <summary>
    /// Die einreichende Person verzichtet auf die Erstattung und spendet den Betrag (FA-2101). Der Zeitpunkt ist der Tag der Zuwendung; gebucht werden dann
    /// die Ausgabe und die Spende, ohne dass Geld fließt.
    /// </summary>
    public Guid? VerzichtDurchId { get; set; }

    public Vorgang? VerzichtDurch { get; set; }

    /// <summary>Überweisung, in der sie steht; leer bei Barzahlung.</summary>
    public Guid? AuszahlungId { get; set; }

    /// <summary>Buchung der Ausgabe: vom Konto, aus einer Barkasse oder bei einem Verzicht ohne Geldfluss. Ist sie storniert, gilt die Auslage wieder als nicht gebucht.</summary>
    public Guid? BuchungId { get; set; }
}
