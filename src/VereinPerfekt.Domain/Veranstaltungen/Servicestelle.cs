using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Veranstaltungen;

public enum Servicestellenart
{
    [Description("Essen und Trinken")]
    Verkauf,
    [Description("Ruheraum")]
    Ruheraum,
    [Description("Fundbüro vor Ort")]
    Fundbuero,
}

/// <summary>
/// Anlaufstelle für Gäste einer Veranstaltung (FA-1415, FA-1416): Verkaufsstand, Ruheraum oder Fundbüro vor Ort. Alles hier ist öffentlich.
/// Beendet = gibt es nicht mehr.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Servicestelle : BeendbarerArbeitsdatensatz
{
    public Guid VeranstaltungId { get; set; }

    public Servicestellenart Art { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Wie man hinkommt, in einfachen Worten: „Durch die Glastür, zweite Tür links“.</summary>
    public string Weg { get; set; } = string.Empty;

    public TimeOnly? Von { get; set; }

    public TimeOnly? Bis { get; set; }

    /// <summary>Stufenlos erreichbar; leer = nicht bekannt.</summary>
    public bool? Stufenlos { get; set; }

    /// <summary>Was Gäste wissen sollten: Ansprechperson (Funktion oder Vorname), Ausstattung, Bezahlung.</summary>
    public string? Hinweis { get; set; }
}

public enum Kostform
{
    [Description("keine Angabe")]
    OhneAngabe,
    Vegetarisch,
    Vegan,
}

/// <summary>Speise oder Getränk an einem Verkaufsstand.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Speiseangebot : BeendbarerArbeitsdatensatz
{
    public Guid ServicestelleId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int PreisCent { get; set; }

    public Kostform Kostform { get; set; }

    /// <summary>Enthaltene Allergene im Klartext; leer = nicht angegeben (nicht: enthält keine).</summary>
    public string? Allergene { get; set; }

    public bool Ausverkauft { get; set; }
}
