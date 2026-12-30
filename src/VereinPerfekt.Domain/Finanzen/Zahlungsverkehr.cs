using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Konto des Vereins für Beiträge und Regeln für den Einzug, versioniert (FA-302).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Vereinskonto : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public string Kontoinhaber { get; set; } = string.Empty;

    public string Iban { get; set; } = string.Empty;

    public string? Bic { get; set; }

    /// <summary>Gläubiger-Identifikationsnummer der Bundesbank; ohne sie gibt es keine Lastschrift, nur Überweisungen.</summary>
    public string? GlaeubigerId { get; set; }

    /// <summary>So viele Tage vor der Fälligkeit muss die Vorankündigung hinaus (üblich 14, mit Vereinbarung kürzer ⚑ prüfen).</summary>
    public int VorankuendigungTage { get; set; } = 14;
}

/// <summary>
/// SEPA-Mandat (Basislastschrift, wiederkehrend) einer zahlenden Person. Neue Bankverbindung = neues Mandat; widerrufen = beendet. Höchstens eines
/// je Person gilt. Wann es hier zuletzt genutzt wurde, steht in den Lastschriften.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class SepaMandat : BeendbarerArbeitsdatensatz
{
    /// <summary>Ohne Nutzung verfällt ein Mandat nach so vielen Monaten.</summary>
    public const int VerfallMonate = 36;

    public Guid PersonId { get; set; }

    public string Referenz { get; set; } = string.Empty;

    public string Kontoinhaber { get; set; } = string.Empty;

    public string Iban { get; set; } = string.Empty;

    public string? Bic { get; set; }

    public DateOnly UnterschriebenAm { get; set; }

    /// <summary>Letzter Einzug vor der Übernahme aus einem anderen Programm (Import, FA-219). Spätere Einzüge stehen in den Lastschriften.</summary>
    public DateOnly? LetzterEinzugVorher { get; set; }

    /// <summary>Ab wann die 36 Monate zählen, solange es hier noch keine Lastschrift gibt.</summary>
    public DateOnly GenutztVorher => LetzterEinzugVorher ?? UnterschriebenAm;
}

/// <summary>Einzug: eine SEPA-Datei mit allen Lastschriften eines Ausführungstags. Nicht eingereicht oder von der Bank abgelehnt = beendet.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Lastschriftlauf : BeendbarerArbeitsdatensatz
{
    public DateOnly Ausfuehrung { get; set; }
}

/// <summary>Eine Lastschrift der Datei. Der Betrag ist der offene Betrag beim Erstellen und bleibt wie eingereicht.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Lastschrift
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid LastschriftlaufId { get; set; }

    public Guid ForderungId { get; set; }

    public Guid SepaMandatId { get; set; }

    public long BetragCent { get; set; }
}

public enum Zahlungsart
{
    [Description("Lastschrift")]
    Lastschrift,
    [Description("Überweisung")]
    Ueberweisung,
    [Description("bar")]
    Bar,
    [Description("online")]
    Online,

    /// <summary>Karte am Gerät der Abendkasse; die Bank schreibt die Summe später gut.</summary>
    [Description("Karte vor Ort")]
    Karte,

    /// <summary>Mit einem Gutschein; das Geld kam schon beim Verkauf des Gutscheins und zählt deshalb hier nicht noch einmal als Einnahme.</summary>
    [Description("Gutschein")]
    Gutschein,
}

/// <summary>
/// Geldbewegung zu einer Forderung: positiv = Eingang, negativ = Rücklastschrift oder Erstattung. Nie geändert, nur durch eine Gegenzahlung
/// ausgeglichen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Zahlung : Ereignissatz
{
    public Guid ForderungId { get; set; }

    public Zahlungsart Art { get; set; }

    public long BetragCent { get; set; }

    /// <summary>Buchungstag laut Konto oder Kasse.</summary>
    public DateOnly Buchungstag { get; set; }

    /// <summary>Nur bei der Art Lastschrift.</summary>
    public Guid? LastschriftId { get; set; }

    /// <summary>Nur bei der Art Online.</summary>
    public Guid? OnlinezahlungId { get; set; }

    /// <summary>Nur bei der Art Bar: die Kasse, in der das Geld liegt.</summary>
    public Guid? BarkasseId { get; set; }

    /// <summary>Nur bei der Art Gutschein.</summary>
    public Guid? GutscheinId { get; set; }
}
