using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

/// <summary>
/// Einladung zu genau einem Ziel: Veranstaltung (UC-1410), Probe oder Training, Aufführung (UC-710). Eingeladen sind die Mitglieder einer Einheit; wer genau, ergibt sich aus
/// Mitgliedschaft, Besetzung und Probenplan, so ist auch dabei, wer später eintritt. Oder eine einzelne Aushilfe für einen Posten (FA-721). Mehrere Termine in einer Mail sind
/// mehrere Zeilen desselben Vorgangs. Geantwortet wird mit <see cref="Rueckmeldung"/>. Eine zweite Einladung derselben Einheit zum selben Ziel fragt neu: Ältere Antworten gelten dann als offen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Einladung : Ereignissatz
{
    public Guid? VeranstaltungId { get; set; }

    public Guid? GruppenterminId { get; set; }

    /// <summary>Aufführung: Konzert oder Vorstellung im Programm einer Veranstaltung.</summary>
    public Guid? ProgrammpunktId { get; set; }

    /// <summary>Wessen Mitglieder eingeladen sind; leer bei einer Aushilfe.</summary>
    public Guid? EinheitId { get; set; }

    /// <summary>Aushilfe; sonst leer.</summary>
    public Guid? PersonId { get; set; }

    /// <summary>Stimme oder Rolle, die die Aushilfe übernehmen soll; sonst leer.</summary>
    public Guid? BesetzungspostenId { get; set; }

    /// <summary>Bis zu diesem Tag (einschließlich) bittet der Verein um Antwort.</summary>
    public DateOnly AntwortBis { get; set; }

    public string Text { get; set; } = string.Empty;
}

public static class Einladungsregeln
{
    /// <summary>So viele Menschen ohne eigene Einladung kann eine Person höchstens mitbringen.</summary>
    public const int HoechstensMitgebracht = 5;

    /// <summary>So viele Termine passen in eine Mail, ohne dass jemand den Überblick verliert.</summary>
    public const int HoechstensTermine = 20;

    /// <summary>So viele Tage vorher kann eine Gruppe höchstens von selbst einladen.</summary>
    public const int VorherHoechstens = 60;
}
