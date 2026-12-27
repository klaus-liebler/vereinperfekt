using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

/// <summary>
/// Einladung zu genau einem Ziel: Veranstaltung (UC-1410), Probe oder Training, Aufführung (UC-710), Auswärtsturnier, eigene Mannschaft im eigenen Turnier, Ligaspiel (UC-716). Eingeladen sind die Mitglieder einer Einheit; wer genau, ergibt sich aus
/// Mitgliedschaft, Besetzung und Probenplan, so ist auch dabei, wer später eintritt. Oder eine einzelne Aushilfe für einen Posten (FA-721). Mehrere Termine in einer Mail sind
/// mehrere Zeilen desselben Vorgangs. Geantwortet wird mit <see cref="Rueckmeldung"/>. Eine zweite Einladung derselben Einheit zum selben Ziel fragt neu: Ältere Antworten gelten dann als offen, außer <see cref="AntwortenGelten"/>.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Einladung : Ereignissatz
{
    public Guid? VeranstaltungId { get; set; }

    public Guid? GruppenterminId { get; set; }

    /// <summary>Aufführung: Konzert oder Vorstellung im Programm einer Veranstaltung.</summary>
    public Guid? ProgrammpunktId { get; set; }

    public Guid? AuswaertsteilnahmeId { get; set; }

    /// <summary>Eigene Mannschaft in einem eigenen Turnier.</summary>
    public Guid? TurniermannschaftId { get; set; }

    /// <summary>Ligaspiel aus einer fremden Quelle.</summary>
    public Guid? FremdspielId { get; set; }

    /// <summary>Wessen Mitglieder eingeladen sind; leer bei einer Aushilfe.</summary>
    public Guid? EinheitId { get; set; }

    /// <summary>Aushilfe; sonst leer.</summary>
    public Guid? PersonId { get; set; }

    /// <summary>Stimme oder Rolle, die die Aushilfe übernehmen soll; sonst leer.</summary>
    public Guid? BesetzungspostenId { get; set; }

    /// <summary>Bis zu diesem Tag (einschließlich) bittet der Verein um Antwort.</summary>
    public DateOnly AntwortBis { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Aus der Vorabanfrage wurde ein fester Termin (FA-726): Wer schon geantwortet hat, wird nicht noch einmal gefragt.</summary>
    public bool AntwortenGelten { get; set; }
}

public enum Terminzusage
{
    /// <summary>Vorabanfrage: Der Verein prüft erst, ob genug Leute können.</summary>
    [Description("Vorabanfrage")]
    Angefragt,

    /// <summary>Der Verein hat dem Veranstalter zugesagt.</summary>
    [Description("fester Termin")]
    Zugesagt,
}

/// <summary>
/// Hat der Verein einem Veranstalter schon zugesagt (UC-715, FA-725)? Der letzte Stand gilt, ohne Zeile ist der Termin fest. Abgelehnt heißt: Die Veranstaltung endete, während sie angefragt war.
/// Gilt für alle Gefragten gleich und steht deshalb an der Veranstaltung, nicht an der Einladung.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Terminstand : Ereignissatz
{
    public Guid VeranstaltungId { get; set; }

    public Terminzusage Stand { get; set; }

    /// <summary>Bis zu diesem Tag will der Verein dem Veranstalter antworten; nur und immer bei der Vorabanfrage.</summary>
    public DateOnly? EntscheidungBis { get; set; }
}

/// <summary>Abweichende Zahl der Mannschaft für ein einzelnes Spiel oder Turnier, z. B. auf dem Kleinfeld (FA-728); sonst gilt die <see cref="Gruppeneinstellung"/>. Genau ein Ziel.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Kaderbedarf : Arbeitsdatensatz
{
    public Guid? AuswaertsteilnahmeId { get; set; }

    public Guid? TurniermannschaftId { get; set; }

    public Guid? FremdspielId { get; set; }

    public int Mindestzahl { get; set; }

    /// <summary>Ab hier ist der Kader gut besetzt; leer = die Mindestzahl genügt.</summary>
    public int? Wunschzahl { get; set; }
}

public static class Einladungsregeln
{
    /// <summary>So viele Menschen ohne eigene Einladung kann eine Person höchstens mitbringen.</summary>
    public const int HoechstensMitgebracht = 5;

    /// <summary>So viele Termine passen in eine Mail, ohne dass jemand den Überblick verliert.</summary>
    public const int HoechstensTermine = 20;

    /// <summary>So viele Tage vorher kann eine Gruppe höchstens von selbst einladen.</summary>
    public const int VorherHoechstens = 60;

    /// <summary>Größer ist keine Mannschaft.</summary>
    public const int KaderHoechstens = 99;

    /// <summary>So viele Tage vor der Entscheidung des Vereins sollen die Antworten da sein (FA-725).</summary>
    public const int TageVorEntscheidung = 2;

    /// <summary>Vorgabe für „Antwort erbeten bis“: zwei Tage vor der Entscheidung, sonst der Tag vor dem Termin, nie vor heute.</summary>
    public static DateOnly Antwortfrist(DateOnly heute, DateOnly termin, DateOnly? entscheidungBis)
    {
        var bis = entscheidungBis is { } e ? e.AddDays(-TageVorEntscheidung) : termin.AddDays(-1);
        return bis < heute ? heute : bis;
    }
}
