using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Auswertung;

namespace VereinPerfekt.Domain.Auswertungen;

/// <summary>
/// Was ausgewertet werden soll (FA-1704), unveränderlich: Dieselbe Frage steht nur einmal da, gespeicherte Auswertungen und Läufe verweisen auf sie.
/// Kennzahl, Dimensionen und Werte sind Schlüssel aus dem Katalog der Auswertungsquelle; Ergebnisse werden nie gespeichert.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Auswertungsfrage : Ereignissatz
{
    public string Kennzahl { get; set; } = string.Empty;

    public Zeitraumart Zeitraumart { get; set; }

    /// <summary>Nur bei festem Zeitraum; bei Kennzahlen zum Stichtag leer.</summary>
    public DateOnly? Von { get; set; }

    /// <summary>Nur bei festem Zeitraum, einschließlich; zugleich der Stichtag.</summary>
    public DateOnly? Bis { get; set; }

    public Darstellung Darstellung { get; set; }
}

/// <summary>Wonach die Frage aufteilt, in dieser Reihenfolge.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Frageaufteilung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid AuswertungsfrageId { get; set; }

    public int Position { get; set; }

    public string Dimension { get; set; } = string.Empty;
}

/// <summary>Ein Wert, der zählen soll; mehrere Werte derselben Dimension gelten als „oder“.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Fragefilter
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid AuswertungsfrageId { get; set; }

    public string Dimension { get; set; } = string.Empty;

    public string Wert { get; set; } = string.Empty;
}

/// <summary>Wer wann was ausgewertet hat (steht im Vorgang), je Person, Frage und Tag einmal. Grundlage für den Vergleich mit früheren Abfragen (WK-1212).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Auswertungslauf : Ereignissatz
{
    public Guid AuswertungsfrageId { get; set; }

    /// <summary>Warum es kein Ergebnis gab; sonst leer.</summary>
    public string? Ablehnung { get; set; }
}

/// <summary>Unter einem Titel gespeicherte Auswertung. Sie gehört der Person, die sie angelegt hat (steht im Vorgang der Anlage).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Auswertungsvorlage : BeendbarerArbeitsdatensatz
{
    public string Titel { get; set; } = string.Empty;

    public Guid AuswertungsfrageId { get; set; }

    /// <summary>Für alle sichtbar, die auswerten dürfen.</summary>
    public bool Geteilt { get; set; }

    /// <summary>Steht als Kachel auf der Startseite der Person, der sie gehört.</summary>
    public bool Kachel { get; set; }
}
