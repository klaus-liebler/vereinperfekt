using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

public enum Antwort
{
    [Description("kommt mit")]
    Zusage,
    [Description("kommt nicht mit")]
    Absage,
}

/// <summary>
/// Zu- oder Absage einer Person zu einem Auswärtsturnier, einem Training, einer Veranstaltung mit Einladung, einer Aufführung, einem eigenen Turnier oder einem Ligaspiel (Ereignis; die letzte gilt), genau eins davon.
/// Bei einer Vorabanfrage heißt die Zusage „ich könnte“; das sagt der <see cref="Terminstand"/>.
/// Eltern mit Befugnis „An- und Abmeldung“, Begleitpersonen, Volljährige selbst oder die Übungsleitung; wer, steht im Vorgang, bei einer Antwort ohne Anmeldung über den Link.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Rueckmeldung : Ereignissatz
{
    public Guid? AuswaertsteilnahmeId { get; set; }

    public Guid? GruppenterminId { get; set; }

    public Guid? VeranstaltungId { get; set; }

    public Guid? ProgrammpunktId { get; set; }

    /// <summary>Eigene Mannschaft in einem eigenen Turnier.</summary>
    public Guid? TurniermannschaftId { get; set; }

    public Guid? FremdspielId { get; set; }

    /// <summary>Wer kommt oder nicht (Kind, Jugendliche, Erwachsene).</summary>
    public Guid PersonId { get; set; }

    /// <summary>Leer = die Antwort davor ist zurückgenommen, die Frage wieder offen (FA-714).</summary>
    public Antwort? Antwort { get; set; }

    /// <summary>Entstand beim Öffnen des Links in der Mail, nicht auf einer Schaltfläche; vielleicht war es ein Prüfprogramm (FA-714).</summary>
    public bool DirektAusMail { get; set; }

    /// <summary>Entstand aus einer gemeldeten Abwesenheit; „doch da“ nimmt sie damit zurück.</summary>
    public Guid? AbwesenheitId { get; set; }

    /// <summary>Weitere Menschen ohne eigene Einladung, z. B. eine Begleitperson; nur bei der Zusage zu einer Veranstaltung.</summary>
    public int Mitgebracht { get; set; }

    /// <summary>Hinweis für die Übungsleitung (z. B. „erst ab 11 Uhr“, Unterstützungsbedarf).</summary>
    public string? Bemerkung { get; set; }
}

/// <summary>
/// Regeln einer Gruppe für ihre Termine, versioniert. Fehlt eine Zeile, gilt: Alle sind dabei, bis sie sich abmelden (Klaus, 20.12.2026).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Gruppeneinstellung : BitemporaleVersion
{
    public Guid EinheitId { get; set; }

    /// <summary>Wer kommen will, sagt zu; ohne Antwort gilt niemand als dabei.</summary>
    public bool Zusagepflicht { get; set; }

    /// <summary>So viele Tage vor jedem Termin lädt die Gruppe von selbst ein (FA-712); leer = nur von Hand.</summary>
    public int? EinladenTageVorher { get; set; }

    /// <summary>So viele braucht die Mannschaft für ein Spiel (FA-728); leer = wird nicht geprüft.</summary>
    public int? Mindestzahl { get; set; }

    /// <summary>Mit so vielen ist der Kader gut besetzt; leer = die Mindestzahl genügt.</summary>
    public int? Wunschzahl { get; set; }
}

public enum Anwesenheitsrolle
{
    /// <summary>Mitglied der Gruppe; nur diese Anwesenheiten zählen für einen Beitrag je besuchter Probe (UC-311).</summary>
    Teilnehmend,

    /// <summary>Begleitperson eines Mitglieds (FA-604); zahlt nichts und zählt in keiner Quote.</summary>
    Begleitung,

    /// <summary>Übungsleitung oder Vertretung, mit Minuten für die Abrechnung (FA-304).</summary>
    Leitung,
}

public enum Anwesenheitsstand
{
    [Description("da")]
    Anwesend,
    [Description("entschuldigt")]
    Entschuldigt,
    [Description("fehlt")]
    Fehlt,
}

/// <summary>
/// Wer bei einem Termin war (FA-703), je Person genau einmal. Wird nach der Frist im Vereinsprofil gelöscht; Abrechnungen behalten eigene Belege.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Anwesenheit : Arbeitsdatensatz
{
    public Guid GruppenterminId { get; set; }

    public Guid PersonId { get; set; }

    public Anwesenheitsrolle Rolle { get; set; }

    public Anwesenheitsstand Stand { get; set; }

    /// <summary>Geleistete Minuten; nur und immer bei anwesender Leitung.</summary>
    public int? Minuten { get; set; }
}

/// <summary>
/// Anfrage an eine Person, die Leitung an einem Termin zu vertreten (UC-702). Beendet heißt: zurückgezogen, oder jemand anderes hat zugesagt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Vertretungsanfrage : BeendbarerArbeitsdatensatz
{
    public Guid GruppenterminId { get; set; }

    public Guid PersonId { get; set; }

    /// <summary>Leer = noch keine Antwort.</summary>
    public Antwort? Antwort { get; set; }

    /// <summary>Vom System der Reihe nach gestellt, weil die Leitung abwesend ist (UC-709).</summary>
    public Guid? AbwesenheitId { get; set; }

    /// <summary>Mit dieser Anfrage war die Reihe zu Ende, ohne dass jemand zugesagt hat; Leitung und Abteilungsleitung wissen Bescheid.</summary>
    public Guid? ErfolglosDurchId { get; set; }

    public Vorgang? ErfolglosDurch { get; set; }

    /// <summary>Für die gefragte Person, z. B. „Schlüssel liegt im Vereinsheim“.</summary>
    public string? Bemerkung { get; set; }
}
