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

    /// <summary>Beitrag für die besuchten Termine eines Quartals (FA-311).</summary>
    [Description("Besuchte Termine")]
    Termine,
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
/// Forderung des Vereins an eine Person (Beitrag), einen Gast (Startgeld, Eintritt) oder einen Sponsor, genau eines davon. Unveränderlich mit
/// fortlaufender Nummer; Korrektur nur durch <see cref="Forderungsstorno"/> und neue Forderung (GoBD ⚑ prüfen). Der Betrag ist die Summe der Positionen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Forderung : Ereignissatz
{
    public int Nummer { get; set; }

    public Guid? ZahlerPersonId { get; set; }

    /// <summary>Bestellung eines Gastes (FA-2302, FA-1503).</summary>
    public Guid? BestellungId { get; set; }

    /// <summary>Sponsor (FA-2403).</summary>
    public Guid? OrganisationId { get; set; }

    /// <summary>Wer zahlt, gleich ob Person, Gast oder Sponsor; nicht gespeichert.</summary>
    public Guid Zahler => ZahlerPersonId ?? BestellungId ?? OrganisationId!.Value;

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
    [Description("Beitrag je Termin")]
    Terminbeitrag,
    [Description("Startgeld")]
    Startgeld,

    /// <summary>Freiwilliger Aufschlag bei der Anmeldung zu einem Lauf (FA-2302); hängt am ersten Startplatz der Anmeldung.</summary>
    [Description("Spende")]
    Spendenaufschlag,
    [Description("Eintritt")]
    Eintritt,
    [Description("Artikel")]
    Ware,
    [Description("Sponsoring")]
    Sponsoring,
    [Description("Umsatzsteuer")]
    Umsatzsteuer,

    /// <summary>Was die Bank dem Verein für eine zurückgegebene Lastschrift berechnet (UC-303).</summary>
    [Description("Kosten der Rücklastschrift")]
    Ruecklastschrift,

    /// <summary>Versandkosten einer Bestellung im Shop (FA-2506); gehört zu keinem einzelnen Artikel.</summary>
    [Description("Versand")]
    Versand,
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

    /// <summary>Das Mitglied, für das gezahlt wird; leer, wenn ein Gast zahlt.</summary>
    public Guid? PersonId { get; set; }

    /// <summary>Der Startplatz eines Laufs, für den gezahlt wird; nur beim Startgeld und beim <see cref="Positionsart.Spendenaufschlag"/>.</summary>
    public Guid? LaufstartId { get; set; }

    /// <summary>Die gemeldete Mannschaft oder Person eines Turniers, für die gezahlt wird; nur beim Startgeld.</summary>
    public Guid? TurniermannschaftId { get; set; }

    /// <summary>Die Eintrittskarte, für die gezahlt wird; nur beim Eintritt.</summary>
    public Guid? KarteId { get; set; }

    /// <summary>Was im Shop bestellt wurde; nur bei <see cref="Positionsart.Ware"/>.</summary>
    public Guid? ArtikelpostenId { get; set; }

    /// <summary>Der Vertrag, für den gezahlt wird; nur bei <see cref="Positionsart.Sponsoring"/> und der <see cref="Positionsart.Umsatzsteuer"/> dazu.</summary>
    public Guid? SponsoringvertragId { get; set; }

    /// <summary>
    /// Beginn des Zeitraums, für den der Posten gilt. Beim <see cref="Positionsart.Sponsoring"/> sagt er mit dem Vertrag, welche Rate berechnet ist; beim Beitrag steht er nur
    /// an einer Nachberechnung für einen schon abgerechneten Zeitraum (FA-324), sonst gilt der des Laufs.
    /// </summary>
    public DateOnly? LeistungAb { get; set; }

    /// <summary>Die zurückgegebene Lastschrift, deren Kosten weitergegeben werden; nur bei <see cref="Positionsart.Ruecklastschrift"/>.</summary>
    public Guid? LastschriftId { get; set; }

    /// <summary>Abteilung beim Abteilungsbeitrag, Gruppe beim Beitrag je Termin, sonst leer.</summary>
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

/// <summary>Zahlungserinnerung zu einer offenen Forderung (UC-303); die Stufe ist ihre Anzahl.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Zahlungserinnerung : Ereignissatz
{
    public Guid ForderungId { get; set; }

    /// <summary>Neue Frist; vorher gibt es keine weitere Erinnerung.</summary>
    public DateOnly ZahlbarBis { get; set; }
}
