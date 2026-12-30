using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Regie;

public enum Klangart
{
    [Description("Hintergrundmusik")]
    Musik,

    Jingle,

    /// <summary>Werbespot eines Sponsors oder vorbereitete Ansage.</summary>
    [Description("Spot oder Ansage")]
    Spot,
}

/// <summary>Woher der Verein das Recht hat, eine Datei zu spielen (FA-2607).</summary>
public enum Musiklizenz
{
    [Description("eigene Aufnahme")]
    EigeneAufnahme,

    [Description("gekauft (CD, Download)")]
    Gekauft,

    [Description("CC0, frei ohne Bedingungen")]
    Cc0,

    [Description("CC BY, Namen nennen")]
    CcBy,

    [Description("CC BY-SA, Namen nennen, gleiche Bedingungen")]
    CcBySa,

    [Description("Pixabay Content License")]
    Pixabay,

    [Description("andere Lizenz")]
    Andere,

    /// <summary>Nur bei Dateien aus dem Serverordner ohne Begleitangaben (FA-2612).</summary>
    [Description("Lizenz unbekannt, vor öffentlicher Nutzung prüfen")]
    Ungeklaert,
}

public enum Klangformat
{
    [Description("audio/mpeg")]
    Mp3,

    [Description("audio/ogg")]
    Ogg,

    [Description("audio/wav")]
    Wav,

    [Description("audio/mp4")]
    M4a,
}

/// <summary>Musik, Jingle oder Spot des Vereins für das Medienpult (UC-2601).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Klang : BeendbarerArbeitsdatensatz
{
    public const int HoechstensBytes = 12 * 1024 * 1024;

    public string Bezeichnung { get; set; } = string.Empty;

    public Klangart Art { get; set; }

    /// <summary>Wer das Stück gemacht hat; steht am Pult, solange es läuft.</summary>
    public string Urheber { get; set; } = string.Empty;

    public Musiklizenz Lizenz { get; set; }

    /// <summary>Adresse der Seite oder woher das Stück stammt; bei eigener Aufnahme freiwillig.</summary>
    public string? Quelle { get; set; }

    /// <summary>Gehört in die Meldung an die GEMA. ⚑ Auch eine freie Lizenz klärt nicht, ob der Urheber Mitglied der GEMA ist.</summary>
    public bool GemaPflichtig { get; set; }

    /// <summary>Spieldauer für die Musikfolge; freiwillig.</summary>
    public int? DauerSekunden { get; set; }

    public Klangformat Format { get; set; }

    /// <summary>Hochgeladene Dateien und Ausschnitte.</summary>
    public byte[]? Inhalt { get; set; }

    /// <summary>Statt des Inhalts: Datei im Medienordner des Servers, z. B. „eigene/einlauf.mp3“ (FA-2611).</summary>
    public string? Datei { get; set; }
}

/// <summary>Was das Pult bei einem Ereignis der Live-Erfassung tut (FA-2603).</summary>
public enum Jingleausloesung
{
    [Description("sofort spielen")]
    Automatisch,

    [Description("nur vorschlagen")]
    Vorschlagen,

    [Description("nichts tun")]
    Aus,
}

/// <summary>Einstellungen des Medienpults für ein Turnier; ohne Zeile gelten die Vorgaben.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Hallenregie : Arbeitsdatensatz
{
    public Guid TurnierId { get; set; }

    /// <summary>So stark wird die Musik bei Jingle und Durchsage leiser (FA-2602).</summary>
    public int AbsenkungDb { get; set; } = 18;

    public int BlendeMillisekunden { get; set; } = 600;

    /// <summary>Höher lässt sich der Hauptregler nicht schieben (FA-2608).</summary>
    public int HoechstlautstaerkeProzent { get; set; } = 80;

    public Jingleausloesung Ausloesung { get; set; }

    /// <summary>Ruhige Zeit ohne Musik und Jingles am Turniertag (FA-2608); beides oder nichts.</summary>
    public TimeOnly? RuheVon { get; set; }

    public TimeOnly? RuheBis { get; set; }
}

public enum Spielereignisart
{
    Tor,

    Anpfiff,

    Spielende,

    Turniersieg,
}

/// <summary>Klänge, die das Pult selbst erzeugt: ohne Datei, ohne Lizenzfrage.</summary>
public enum Klangmuster
{
    Fanfare,

    Hupe,

    Pfiff,

    Gong,

    Trommelwirbel,

    Applaus,
}

/// <summary>Welcher Klang bei einem Ereignis ertönt (FA-2603), je Mannschaft oder für alle; genau eins von Datei und eingebautem Muster.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Jinglezuordnung : Arbeitsdatensatz
{
    public Guid TurnierId { get; set; }

    public Spielereignisart Ereignis { get; set; }

    /// <summary>Nur für Tore dieser Mannschaft; leer = für alle.</summary>
    public Guid? TurniermannschaftId { get; set; }

    public Guid? KlangId { get; set; }

    public Klangmuster? Muster { get; set; }
}

/// <summary>Durchsage aus dem Pult; steht zugleich als Text auf allen Monitoren (FA-2608, Q-21).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Durchsage : Ereignissatz
{
    public Guid TurnierId { get; set; }

    public string Text { get; set; } = string.Empty;
}

/// <summary>Ein Stück wurde gespielt: Grundlage der Liste für die GEMA (FA-2607).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Klangeinsatz : Ereignissatz
{
    public Guid TurnierId { get; set; }

    public Guid KlangId { get; set; }
}
