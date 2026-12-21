using System.ComponentModel;
using System.Globalization;
using VereinPerfekt.Domain.Gemeinsam;
using Webkern.Kalender;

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
}

/// <summary>IBAN und Gläubiger-ID mit Prüfziffern nach ISO 7064 (Modulo 97).</summary>
public static class Iban
{
    public static string Normalisieren(string? text) => new string((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    public static bool Gueltig(string? iban)
    {
        var s = Normalisieren(iban);
        return s.Length is >= 15 and <= 34 && s.All(char.IsAsciiLetterOrDigit) && char.IsAsciiLetterUpper(s[0]) && char.IsAsciiLetterUpper(s[1])
               && (!s.StartsWith("DE", StringComparison.Ordinal) || (s.Length == 22 && s.Skip(2).All(char.IsAsciiDigit))) && Rest(s[4..] + s[..4]) == 1;
    }

    /// <summary>Gläubiger-ID, z. B. DE98ZZZ09999999999; die Geschäftsbereichskennung (Stellen 5 bis 7) zählt bei der Prüfziffer nicht mit.</summary>
    public static bool GlaeubigerIdGueltig(string? id)
    {
        var s = Normalisieren(id);
        return s.Length is >= 8 and <= 35 && s.All(char.IsAsciiLetterOrDigit) && (!s.StartsWith("DE", StringComparison.Ordinal) || s.Length == 18) && Rest(s[7..] + s[..4]) == 1;
    }

    /// <summary>Nur die letzten vier Stellen, für Anzeigen und Mails.</summary>
    public static string Verdeckt(string iban)
    {
        ArgumentNullException.ThrowIfNull(iban);
        return iban.Length < 8 ? "…" : $"{iban[..2]}… {iban[^4..]}";
    }

    public static string Lesbar(string iban)
    {
        ArgumentNullException.ThrowIfNull(iban);
        return string.Join(' ', iban.Chunk(4).Select(c => new string(c)));
    }

    private static int Rest(string s) => s.Aggregate(0, (rest, c) => char.IsAsciiDigit(c) ? (rest * 10 + (c - '0')) % 97 : (rest * 100 + (c - 'A' + 10)) % 97);
}

/// <summary>Tage, an denen Banken im Euroraum Zahlungen ausführen (T2-Kalender).</summary>
public static class Bankkalender
{
    public static bool Geschaeftstag(DateOnly tag)
    {
        if (tag.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || (tag.Month, tag.Day) is (1, 1) or (5, 1) or (12, 25) or (12, 26))
        {
            return false;
        }

        var ostern = Feiertage.Ostersonntag(tag.Year);
        return tag != ostern.AddDays(-2) && tag != ostern.AddDays(1);
    }

    /// <summary>Der Tag selbst oder der nächste Geschäftstag danach.</summary>
    public static DateOnly Ab(DateOnly tag)
    {
        while (!Geschaeftstag(tag))
        {
            tag = tag.AddDays(1);
        }

        return tag;
    }
}
