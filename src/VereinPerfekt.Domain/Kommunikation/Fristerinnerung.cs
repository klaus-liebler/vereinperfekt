using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Kommunikation;

public enum Fristanlass
{
    /// <summary>Nachweis für eine Ermäßigung läuft ab (UC-310).</summary>
    Ermaessigungsnachweis,

    /// <summary>Im Kalenderjahr fehlen noch Pflichtstunden (UC-1403).</summary>
    Pflichtstunden,
}

/// <summary>
/// An eine Frist einer Person ist erinnert, je Anlass und Stichtag einmal. Wo die Frist an einem eigenen Arbeitsdatensatz hängt (Schicht, Ausleihe,
/// Umlauf, Auswärtsfahrt), steht der Vermerk dort; hier nur, was aus Versionen oder einer Rechnung folgt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Fristerinnerung : Ereignissatz
{
    /// <summary>Um wen es geht; die Post geht bei Kindern an die Eltern.</summary>
    public Guid PersonId { get; set; }

    public Fristanlass Anlass { get; set; }

    /// <summary>Letzter Tag des Nachweises bzw. des Jahres.</summary>
    public DateOnly Stichtag { get; set; }
}
