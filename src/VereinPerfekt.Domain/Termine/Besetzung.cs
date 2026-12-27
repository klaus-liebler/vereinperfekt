using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

/// <summary>Was in einer Gruppe zu besetzen ist: Rolle (Theater), Stimme (Musik) oder Position (Sport); UC-705. Beendet = gestrichen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Besetzungsposten : BeendbarerArbeitsdatensatz
{
    public Guid EinheitId { get; set; }

    /// <summary>„Räuberhauptmann“, „1. Trompete“.</summary>
    public string Name { get; set; } = string.Empty;
}

public enum Besetzungsart
{
    Erstbesetzung,
    Zweitbesetzung,
}

/// <summary>Wer einen Posten besetzt. Eine Stimme kann viele Erstbesetzungen haben. Beendet = nicht mehr besetzt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Besetzung : BeendbarerArbeitsdatensatz
{
    public Guid BesetzungspostenId { get; set; }

    public Guid PersonId { get; set; }

    public Besetzungsart Art { get; set; }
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
}

/// <summary>Probenplan: An diesem Termin wird dieser Abschnitt geprobt. Wer eingeladen ist, wird daraus berechnet.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Terminabschnitt : BeendbarerArbeitsdatensatz
{
    public Guid GruppenterminId { get; set; }

    public Guid ProbenabschnittId { get; set; }
}
