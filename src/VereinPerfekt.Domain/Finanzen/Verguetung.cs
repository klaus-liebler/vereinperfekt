using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Steuerliche Art einer Vergütung (UC-1901) ⚑ Einordnung je Fall prüfen.</summary>
public enum Verguetungsart
{
    [Description("Übungsleiterpauschale")]
    Uebungsleiterpauschale,
    [Description("Ehrenamtspauschale")]
    Ehrenamtspauschale,
    [Description("Minijob")]
    Minijob,
    [Description("Honorar auf Rechnung")]
    Honorar,
    [Description("Auslagenersatz")]
    Aufwandsersatz,
}

public enum Satzart
{
    [Description("je Stunde")]
    Stunde,
    [Description("je Termin")]
    Termin,
    [Description("je Monat")]
    Monat,
}

/// <summary>Stufe der Vergütung, z. B. „Trainer mit C-Lizenz“; ihr Satz gilt für alle, die danach bezahlt werden (FA-1901).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Verguetungsstufe : BeendbarerArbeitsdatensatz
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Nur mit diesem Nachweis; läuft er ab, erinnert das System.</summary>
    public Qualifikation? Qualifikation { get; set; }
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(VerguetungsstufeId))]
public class Stufensatz : BitemporaleVersion
{
    public Guid VerguetungsstufeId { get; set; }

    /// <summary>Je Stunde.</summary>
    public int SatzCent { get; set; }
}

/// <summary>Vereinbarung mit einer Person für eine Gruppe, eine Abteilung (dann auch deren Gruppen) oder den ganzen Verein.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId), nameof(EinheitId))]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Verguetungsvereinbarung : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Guid EinheitId { get; set; }

    public Verguetungsart Art { get; set; }

    public Satzart Satzart { get; set; }

    /// <summary>Satz nach Stufe, nur je Stunde; sonst steht er in <see cref="SatzCent"/>.</summary>
    public Guid? VerguetungsstufeId { get; set; }

    public int? SatzCent { get; set; }
}

/// <summary>Freibetrag im Jahr oder Verdienstgrenze im Monat (FA-1903), versioniert. Fehlt sie, gilt <see cref="Verguetungsregeln.Vorgabe"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(Art))]
public class Verguetungsgrenze : BitemporaleVersion
{
    public Verguetungsart Art { get; set; }

    public int BetragCent { get; set; }
}

/// <summary>Erklärung einer Person, was sie von einem Freibetrag im Jahr schon anderswo nutzt (UC-1904); die letzte gilt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Freibetragserklaerung : Ereignissatz
{
    public Guid PersonId { get; set; }

    public int Jahr { get; set; }

    public Verguetungsart Art { get; set; }

    public int AnderweitigCent { get; set; }
}

/// <summary>Konto, auf das der Verein einer Person Geld überweist.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId))]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Auszahlungskonto : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public string Kontoinhaber { get; set; } = string.Empty;

    public string Iban { get; set; } = string.Empty;

    public string? Bic { get; set; }
}

/// <summary>
/// Monatsabrechnung einer Person (UC-1902), angelegt durch ihr Einreichen. Beendet = zurückgezogen oder mit Grund zurückgegeben; danach kann sie neu
/// einreichen. Je Person und Monat läuft höchstens eine.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Verguetungsabrechnung : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    /// <summary>Erster Tag des Monats.</summary>
    public DateOnly Monat { get; set; }

    public Guid? FreigegebenDurchId { get; set; }

    public Vorgang? FreigegebenDurch { get; set; }

    public Guid? AuszahlungId { get; set; }

    /// <summary>Verzicht auf die Auszahlung zugunsten des Vereins (FA-1908); Minijobs darin sind ausgenommen. Gebucht ist er, sobald es dazu eine <see cref="Spende"/> gibt.</summary>
    public Guid? VerzichtDurchId { get; set; }

    public Vorgang? VerzichtDurch { get; set; }
}

/// <summary>Zeile einer Abrechnung, Teil des Belegs: Betrag und Minuten stehen fest, weil Sätze sich ändern und Anwesenheiten gelöscht werden.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Abrechnungsposition
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid VerguetungsabrechnungId { get; set; }

    /// <summary>Kostenstelle.</summary>
    public Guid EinheitId { get; set; }

    public DateOnly Tag { get; set; }

    public Verguetungsart Art { get; set; }

    public string Text { get; set; } = string.Empty;

    public int? Minuten { get; set; }

    public int BetragCent { get; set; }

    /// <summary>Warum die Zeit von der erfassten Anwesenheit abweicht (FA-1902).</summary>
    public string? Abweichung { get; set; }
}

/// <summary>Überweisungsdatei mit freigegebenen Abrechnungen (UC-1903) und Auslagen (FA-309). Verworfen = beendet, beides ist dann wieder offen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Auszahlung : BeendbarerArbeitsdatensatz
{
    public DateOnly Ausfuehrung { get; set; }

    /// <summary>Der Umsatz, mit dem sie auf dem Vereinskonto abgebucht wurde.</summary>
    public Guid? KontoumsatzId { get; set; }
}

public static class Verguetungsregeln
{
    /// <summary>Je gefahrenem Kilometer ⚑ steuerfreie Pauschale prüfen.</summary>
    public const int KilometerCent = 30;

    /// <summary>So lange nach dem Ende des Monats kann jemand auf die Auszahlung verzichten, damit der Verzicht als zeitnah gilt ⚑.</summary>
    public const int VerzichtMonate = 3;

    /// <summary>So früh erinnert das System an einen ablaufenden Nachweis.</summary>
    public const int NachweisVorlaufTage = 90;

    /// <summary>Ab diesem Anteil einer Grenze wird gewarnt.</summary>
    public const int WarnProzent = 90;

    /// <summary>Stand 2026: § 3 Nr. 26 und 26a EStG je Jahr, Minijob je Monat ⚑ jährlich prüfen und unter „Vergütung“ anpassen.</summary>
    public static int? Vorgabe(Verguetungsart art) => art switch
    {
        Verguetungsart.Uebungsleiterpauschale => 330_000,
        Verguetungsart.Ehrenamtspauschale => 96_000,
        Verguetungsart.Minijob => 60_300,
        _ => null,
    };

    public static bool HatFreibetrag(Verguetungsart art) => art is Verguetungsart.Uebungsleiterpauschale or Verguetungsart.Ehrenamtspauschale;

    /// <summary>Minijobs rechnet das Lohnbüro ab, alles andere überweist der Verein selbst.</summary>
    public static bool UeberweistVerein(Verguetungsart art) => art != Verguetungsart.Minijob;

    public static int BetragCent(Satzart art, int satzCent, int minuten) =>
        art == Satzart.Stunde ? (int)Math.Round(satzCent * (decimal)minuten / 60, MidpointRounding.AwayFromZero) : minuten == 0 && art == Satzart.Termin ? 0 : satzCent;
}
