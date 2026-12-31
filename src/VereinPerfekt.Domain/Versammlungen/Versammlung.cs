using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Versammlungen;

public enum Versammlungsform
{
    [Description("vor Ort")]
    Praesenz,
    [Description("vor Ort und online")]
    Hybrid,
    [Description("nur online")]
    Virtuell,
}

/// <summary>
/// Versammlung oder Sitzung als Programmpunkt einer Veranstaltung (FA-1207). Wer tagt, steht an der Veranstaltung (Verein = Mitgliederversammlung,
/// Abteilung, Vorstand); Tag und Ort ebenso. Beendet = abgesagt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Versammlung : BeendbarerArbeitsdatensatz, Veranstaltungen.ITagespunkt
{
    public Guid VeranstaltungId { get; set; }

    /// <summary>Tag der Veranstaltung: 0 = erster Tag (<see cref="Veranstaltungen.ITagespunkt"/>).</summary>
    public int Tagversatz { get; set; }

    /// <summary>Leer = Ort der Veranstaltung.</summary>
    public string? Ort { get; set; }

    /// <summary>Name in Einladung und Protokoll, wenn die Veranstaltung anders heißt (z. B. „Vereinsversammlung“ in einer Tagung); leer = Name der Veranstaltung.</summary>
    public string? Bezeichnung { get; set; }

    public Versammlungsform Form { get; set; }

    public TimeOnly Beginn { get; set; }

    /// <summary>Adresse der Videokonferenz; nur bei Teilnahme online.</summary>
    public string? Onlinezugang { get; set; }

    /// <summary>Code im Raum (QR) für den Check-in am eigenen Handy; gilt nur zusammen mit der Anmeldung und nur bis zum Ende der Versammlung.</summary>
    public string? Einlasscode { get; set; }

    public Guid? EinlassDurchId { get; set; }

    public Vorgang? EinlassDurch { get; set; }

    public Guid? EroeffnetDurchId { get; set; }

    public Vorgang? EroeffnetDurch { get; set; }

    public Guid? GeschlossenDurchId { get; set; }

    public Vorgang? GeschlossenDurch { get; set; }
}

public enum Versammlungsaufgabe
{
    [Description("Versammlungsleitung")]
    Leitung,

    /// <summary>Leitet nur die Wahlen; die Versammlungsleitung hat so lange Pause.</summary>
    [Description("Wahlleitung")]
    Wahlleitung,
    [Description("Protokoll")]
    Protokoll,
}

/// <summary>Wer eine Versammlung leitet oder das Protokoll führt, je Aufgabe höchstens eine Person zur selben Zeit. Beendet = abgegeben; so steht im Protokoll, wer wann geleitet hat.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Versammlungsfunktion : BeendbarerArbeitsdatensatz
{
    public Guid VersammlungId { get; set; }

    public Guid PersonId { get; set; }

    public Versammlungsaufgabe Aufgabe { get; set; }
}

public enum Punktart
{
    Formalie,
    Bericht,
    Entlastung,
    Wahl,
    Antrag,
    [Description("Satzungsänderung")]
    Satzungsaenderung,
    Verschiedenes,

    /// <summary>Nur bei Parteien: Personen für eine öffentliche Wahl aufstellen; abgestimmt wird nur mit Stimmzetteln aus Papier (⚑ § 17 PartG, § 21 BWahlG und die Kommunalwahlgesetze).</summary>
    [Description("Aufstellung für eine öffentliche Wahl")]
    Aufstellung,
}

public static class Punktarten
{
    /// <summary>Es stehen Personen zur Wahl, nicht ein Wortlaut.</summary>
    public static bool IstWahl(this Punktart art) => art is Punktart.Wahl or Punktart.Aufstellung;
}

public enum Punktstand
{
    Offen,
    Behandelt,
    Vertagt,
}

/// <summary>Punkt der Tagesordnung samt dem, was dazu im Protokoll steht. Vertagte Punkte kommen in die nächste Einladung derselben Einheit (FA-1203).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Tagesordnungspunkt : BeendbarerArbeitsdatensatz
{
    public Guid VersammlungId { get; set; }

    public int Reihenfolge { get; set; }

    public Punktart Art { get; set; }

    public string Titel { get; set; } = string.Empty;

    /// <summary>Erläuterung für die Einladung.</summary>
    public string? Text { get; set; }

    public Punktstand Stand { get; set; }

    public string? Protokolltext { get; set; }

    /// <summary>Aufgenommener Antrag eines Mitglieds.</summary>
    public Guid? VersammlungsantragId { get; set; }

    /// <summary>Vertagter Punkt einer früheren Versammlung.</summary>
    public Guid? VertagterPunktId { get; set; }
}

/// <summary>Datei zu einem Tagesordnungspunkt, z. B. Kassenbericht oder neue Fassung der Satzung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Versammlungsunterlage : Ereignissatz
{
    public const int HoechstensBytes = 10 * 1024 * 1024;

    public Guid TagesordnungspunktId { get; set; }

    public string Dateiname { get; set; } = string.Empty;

    public Dateiformat Format { get; set; }

    /// <summary>Leer beim Bericht der Kassenprüfung: Er wird nicht kopiert.</summary>
    public byte[]? Inhalt { get; set; }

    /// <summary>Bericht der Kassenprüfung zur Entlastung (UC-2206).</summary>
    public Guid? PruefberichtId { get; set; }
}

/// <summary>Antrag eines Mitglieds (UC-1202), gestellt von der Person des Vorgangs. Aufgenommen = ein Tagesordnungspunkt verweist darauf; beendet = zurückgezogen oder nicht aufgenommen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Versammlungsantrag : BeendbarerArbeitsdatensatz
{
    public Guid VersammlungId { get; set; }

    public string Titel { get; set; } = string.Empty;

    /// <summary>Wortlaut und Begründung.</summary>
    public string Text { get; set; } = string.Empty;
}

/// <summary>Versandte Einladung; der Zeitpunkt des Vorgangs zählt für die Ladungsfrist. Weitere Zeilen sind Nachträge.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Versammlungseinladung : Ereignissatz
{
    public Guid VersammlungId { get; set; }
}

public enum Einladungsweg
{
    Mail,
    Brief,

    /// <summary>Weder Mail noch Anschrift bekannt.</summary>
    [Description("nicht erreichbar")]
    Keiner,
}

/// <summary>Nachweis, wer die Einladung für welches Mitglied auf welchem Weg bekommen hat.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Einladungsempfaenger
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid VersammlungseinladungId { get; set; }

    public Guid PersonId { get; set; }

    /// <summary>Das Mitglied, für das eingeladen wird; bei Minderjährigen eine andere Person als der Empfänger.</summary>
    public Guid FuerPersonId { get; set; }

    public Einladungsweg Weg { get; set; }
}
