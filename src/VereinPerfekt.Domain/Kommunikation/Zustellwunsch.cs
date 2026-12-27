using CorePerfect.Post;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Kommunikation;

/// <summary>Wie eine Person Einladungen und Erinnerungen zu Terminen bekommen möchte (UC-714). Keine Zeile = beides. Höchstens eine Zeile je Person.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Zustellwunsch : Arbeitsdatensatz
{
    public Guid PersonId { get; set; }

    public Zustellwahl Wahl { get; set; }
}
