using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

/// <summary>Was in einer Gruppe zu besetzen ist: Rolle (Theater), Stimme (Musik) oder Position (Sport); UC-705. Beendet = gestrichen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Besetzungsposten : BeendbarerArbeitsdatensatz
{
    public Guid EinheitId { get; set; }

    /// <summary>„Räuberhauptmann“, „1. Trompete“.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Darunter „fehlt“ jemand (FA-717).</summary>
    public int Mindestzahl { get; set; } = 1;

    /// <summary>Ab hier „gut besetzt“; leer = die Mindestzahl genügt.</summary>
    public int? Wunschzahl { get; set; }
}

public enum Besetzungsart
{
    Erstbesetzung,
    Zweitbesetzung,

    /// <summary>Kann einspringen (UC-713): zählt nie von selbst und lädt nicht ein, sondern erscheint als Vorschlag. Sichtbar nur für die Leitung und die Person selbst.</summary>
    KannUebernehmen,
}

/// <summary>
/// Wer einen Posten besetzt, allgemein oder nur für ein Stück. Eine feste Besetzung für ein Stück ersetzt dort die allgemeine dieser Person (FA-718).
/// Eine Stimme kann viele Erstbesetzungen haben. Beendet = nicht mehr besetzt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Besetzung : BeendbarerArbeitsdatensatz
{
    public Guid BesetzungspostenId { get; set; }

    public Guid PersonId { get; set; }

    public Besetzungsart Art { get; set; }

    /// <summary>Nur für dieses Stück oder diese Szene; leer = allgemein.</summary>
    public Guid? ProbenabschnittId { get; set; }
}

/// <summary>Was geprobt wird: Szene, Stück oder Übung einer Gruppe (UC-704). Beendet = gestrichen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Probenabschnitt : BeendbarerArbeitsdatensatz
{
    public Guid EinheitId { get; set; }

    /// <summary>Werk, zu dem der Abschnitt gehört (Modul 27); leer = ohne Werk, z. B. eine Übung.</summary>
    public Guid? WerkId { get; set; }

    /// <summary>Szene oder Übung. Leer = das ganze Werk; dann gilt dessen Titel.</summary>
    public string? Titel { get; set; }

    /// <summary>Reihenfolge im Stück oder Programm.</summary>
    public int Position { get; set; }
}

/// <summary>Ein Posten kommt in einem Abschnitt vor. Ohne eine solche Zeile braucht der Abschnitt die ganze Gruppe.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Abschnittsposten : BeendbarerArbeitsdatensatz
{
    public Guid ProbenabschnittId { get; set; }

    public Guid BesetzungspostenId { get; set; }

    /// <summary>Bedarf nur in diesem Abschnitt; leer = wie am Posten.</summary>
    public int? Mindestzahl { get; set; }

    public int? Wunschzahl { get; set; }
}

/// <summary>Probenplan: An diesem Termin wird dieser Abschnitt geprobt. Wer eingeladen ist, wird daraus berechnet.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Terminabschnitt : BeendbarerArbeitsdatensatz
{
    public Guid GruppenterminId { get; set; }

    public Guid ProbenabschnittId { get; set; }
}
