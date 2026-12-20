using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

public enum Laufart
{
    [Description("Beitrag")]
    Beitrag,

    /// <summary>Ersatzbetrag für nicht geleistete Pflichtstunden eines Kalenderjahrs (FA-1403).</summary>
    [Description("Pflichtstunden")]
    Pflichtstunden,
}

/// <summary>
/// Beitragslauf für einen Zeitraum (UC-301). Solange er auf Freigabe wartet, gibt es nur diese Zeile; gerechnet wird immer neu. Die Freigabe durch
/// eine zweite Person legt die Forderungen an. Verworfen = beendet.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Beitragslauf : BeendbarerArbeitsdatensatz
{
    public Laufart Art { get; set; }

    public DateOnly Von { get; set; }

    /// <summary>Letzter Tag des Zeitraums.</summary>
    public DateOnly Bis { get; set; }

    /// <summary>Fälligkeit der Forderungen, die dieser Lauf anlegt.</summary>
    public DateOnly Faellig { get; set; }

    public Guid? FreigegebenDurchId { get; set; }

    public Vorgang? FreigegebenDurch { get; set; }
}

/// <summary>
/// Forderung des Vereins an eine Person (Beitrag, später auch Ticket oder Shop). Unveränderlich mit fortlaufender Nummer; Korrektur nur durch
/// <see cref="Forderungsstorno"/> und neue Forderung (GoBD ⚑ prüfen). Der Betrag ist die Summe der Positionen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Forderung : Ereignissatz
{
    public int Nummer { get; set; }

    public Guid ZahlerPersonId { get; set; }

    public DateOnly Faellig { get; set; }

    public Guid? BeitragslaufId { get; set; }
}

public enum Positionsart
{
    [Description("Grundbeitrag")]
    Grundbeitrag,
    [Description("Abteilungsbeitrag")]
    Abteilungsbeitrag,
    [Description("Höchstbetrag Abteilungen")]
    AbteilungenHoechstens,
    [Description("Aufnahmegebühr")]
    Aufnahmegebuehr,
    [Description("Ermäßigung")]
    Ermaessigung,
    [Description("Ermäßigung Aufnahmegebühr")]
    ErmaessigungAufnahme,
    [Description("Familienhöchstbetrag")]
    FamilieHoechstens,
    [Description("Ersatzbetrag Pflichtstunden")]
    Pflichtstunden,
}

/// <summary>
/// Zeile einer Forderung, Teil des Belegs. Der Text ist festgeschrieben, weil ein Beleg auch nach einer Änderung der Sätze so bleiben muss; den
/// Grund einer Ermäßigung nennt er nicht (Q-26).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Forderungsposition
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid ForderungId { get; set; }

    /// <summary>Das Mitglied, für das gezahlt wird.</summary>
    public Guid PersonId { get; set; }

    /// <summary>Abteilung beim Abteilungsbeitrag, sonst leer.</summary>
    public Guid? EinheitId { get; set; }

    public Positionsart Art { get; set; }

    public long BetragCent { get; set; }

    public string Text { get; set; } = string.Empty;
}

/// <summary>Storno einer Forderung, höchstens eines; der Grund steht im Vorgang.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Forderungsstorno : Ereignissatz
{
    public Guid ForderungId { get; set; }
}
