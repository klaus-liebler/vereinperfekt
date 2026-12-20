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

/// <summary>Rechte an einer Datei (FA-2607). ⚑ Auch eine freie Lizenz klärt nicht, ob der Urheber Mitglied der GEMA ist.</summary>
public enum Musikrecht
{
    [Description("GEMA-pflichtig")]
    GemaPflichtig,

    [Description("GEMA-frei")]
    GemaFrei,

    [Description("eigene Aufnahme")]
    EigeneAufnahme,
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

    public Musikrecht Recht { get; set; }

    /// <summary>Lizenz und Quelle, z. B. „CC BY 4.0, Adresse der Seite“; bei eigener Aufnahme leer.</summary>
    public string? Lizenz { get; set; }

    public Klangformat Format { get; set; }

    public byte[] Inhalt { get; set; } = [];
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
