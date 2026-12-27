using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Personen;

// Personen und Familienmodell nach SchulPerfekt FK-02 (Entscheidung Klaus, 19.12.2026; FA-209, FA-210).
// Eine Person gibt es genau einmal; alle Angaben sind bitemporale Versionen (Q-11). Rollen hängen parallel an der Person (Modul Verein).
// Arten, Befugnisse und Altersregeln kommen aus dem Baustein „Personen“ (CorePerfect.Personen, WK-817); hier stehen nur die Tabellen.

/// <summary>Mensch im Verein: nur stabile Id; alle Angaben sind versioniert.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Person
{
    public Guid Id { get; set; } = Ids.Neu();
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId))]
public class Personenname : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public string Vorname { get; set; } = string.Empty;

    public string? Rufname { get; set; }

    public string Nachname { get; set; } = string.Empty;

    public string? Geburtsname { get; set; }

    public string Anzeigename => $"{Rufname ?? Vorname} {Nachname}";

    public string Sortiername => $"{Nachname}, {Rufname ?? Vorname}";
}

public enum Geschlecht
{
    [Description("weiblich")]
    Weiblich,
    [Description("männlich")]
    Maennlich,
    [Description("divers")]
    Divers,
    [Description("ohne Angabe")]
    OhneAngabe,
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId))]
public class Personenkern : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public DateOnly Geburtsdatum { get; set; }

    public Geschlecht Geschlecht { get; set; }
}

public enum Kontaktart
{
    [Description("Mobiltelefon")]
    TelefonMobil,
    [Description("Festnetz")]
    TelefonFest,
    [Description("E-Mail")]
    Mail,
}

public enum Kontaktverwendung
{
    Allgemein,
    Notfall,
    Zustellung,
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId), nameof(Art), nameof(Reihenfolge))]
public class Kontaktweg : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Kontaktart Art { get; set; }

    public string Wert { get; set; } = string.Empty;

    public Kontaktverwendung Verwendung { get; set; }

    public int Reihenfolge { get; set; }
}

/// <summary>Wohngemeinschaft mit Anschrift; Grundlage für gemeinsame Post und den Familienverbund (FA-206).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Haushalt
{
    public Guid Id { get; set; } = Ids.Neu();

    public string Bezeichnung { get; set; } = string.Empty;
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(HaushaltId))]
public class Anschrift : BitemporaleVersion
{
    public Guid HaushaltId { get; set; }

    public string Strasse { get; set; } = string.Empty;

    public string Postleitzahl { get; set; } = string.Empty;

    public string Ort { get; set; } = string.Empty;

    public string Einzeilig => $"{Strasse}, {Postleitzahl} {Ort}";
}

public enum Haushaltsrolle
{
    Kind,
    Erwachsen,
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(HaushaltId), nameof(PersonId))]
public class Haushaltsmitgliedschaft : BitemporaleVersion
{
    public Guid HaushaltId { get; set; }

    public Guid PersonId { get; set; }

    public Haushaltsrolle Rolle { get; set; }

    /// <summary>Getrennt lebende Eltern: Hauptwohnung ja/nein.</summary>
    public bool Hauptwohnung { get; set; } = true;
}

/// <summary>
/// Sorgebeziehung zwischen einer Person (Kind oder betreute erwachsene Person) und einer verantwortlichen Person. Stammsatz, damit
/// Versionen und Abweichungen darauf zeigen können. „Rechtliche Betreuung“ deckt Erwachsene mit Betreuung ab (Inklusion, Modul 6).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Sorgebeziehung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid KindId { get; set; }

    public Guid PersonId { get; set; }
}

/// <summary>Art und Gültigkeit der Sorgebeziehung, versioniert (Sorgerechtsänderung ist eine Änderung ab Datum).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(SorgebeziehungId))]
public class Sorgebeziehungsversion : BitemporaleVersion
{
    public Guid SorgebeziehungId { get; set; }

    public Sorgeart Art { get; set; }

    [Schutzstufe(Schutzstufe.Sensibel)]
    public string? Nachweis { get; set; }
}

/// <summary>Einzelne Abweichung von den Standardbefugnissen (keine Kopie der Befugnisliste).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(SorgebeziehungId), nameof(Befugnis))]
public class Befugnisabweichung : BitemporaleVersion
{
    public Guid SorgebeziehungId { get; set; }

    public Befugnis Befugnis { get; set; }

    public bool Erteilt { get; set; }
}

/// <summary>
/// Gerichtliche oder behördliche Sperre gegen eine Person in Bezug auf ein Kind; geht den Befugnissen vor. Ein Abholverbot nimmt nur das
/// Abholen, jede andere Sperre alle Befugnisse (<see cref="Befugnisregel.Wirksam"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(KindId), nameof(GesperrtePersonId), nameof(Art))]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Sperre : BitemporaleVersion
{
    public Guid KindId { get; set; }

    public Guid GesperrtePersonId { get; set; }

    public Sperrart Art { get; set; }

    public string? Aktenzeichen { get; set; }
}

/// <summary>
/// „Antwortet selbst“ (FA-506): In diesem Zeitraum sagt das Kind selbst zu und ab, die Eltern bleiben daneben berechtigt. Gilt nur für Zu- und Absagen; wer es eingestellt hat, steht im Vorgang.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(KindId))]
public class Selbstantwort : BitemporaleVersion
{
    public Guid KindId { get; set; }
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(KindId), nameof(PersonId), nameof(Funktion))]
public class Bezugsperson : BitemporaleVersion
{
    public Guid KindId { get; set; }

    public Guid PersonId { get; set; }

    public Bezugsfunktion Funktion { get; set; }

    public int Reihenfolge { get; set; }
}

/// <summary>
/// Entscheidung über zwei Einträge, die dieselbe Person sein könnten (FA-233): Es sind verschiedene Personen, oder der eine ist im anderen
/// aufgegangen. Endet, wenn sie zurückgenommen wird. Bei „verschieden“ steht die kleinere Id vorn, damit es jedes Paar nur einmal gibt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Dublettenentscheidung : BeendbarerArbeitsdatensatz
{
    /// <summary>Zusammengeführt: der doppelte Eintrag.</summary>
    public Guid PersonId { get; set; }

    /// <summary>Zusammengeführt: der bleibende Eintrag.</summary>
    public Guid AnderePersonId { get; set; }

    public Dublettenart Art { get; set; }
}

public enum Dublettenart
{
    [Description("verschiedene Personen")]
    Verschieden,
    [Description("zusammengeführt")]
    Zusammengefuehrt,
}

/// <summary>
/// Schritt des Vereins nach DSGVO an einer ehemaligen Person: eingeschränkt (Art. 18, FA-222) oder anonymisiert (FA-221), von der Automatik
/// angekündigt oder von der Geschäftsführung zurückgestellt (FA-224). Eingeschränkt heißt: alles
/// gelöscht, was die Buchführung nicht braucht; Name und Anschrift bleiben nur bis zum Ende der Aufbewahrungsfrist. Anonymisiert heißt: Name,
/// Geburtstag und Anschrift sind ersetzt, was bleibt (Finanzen, Protokolle, Statistik), zeigt auf eine Person ohne Namen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Datenschutzschritt : Ereignissatz
{
    public Guid PersonId { get; set; }

    public Datenschutzart Art { get; set; }

    /// <summary>Angekündigt: geplanter Tag; zurückgestellt: Wiedervorlage. Sonst leer; der Grund steht im Vorgang.</summary>
    public DateOnly? Termin { get; set; }
}

public enum Datenschutzart
{
    [Description("Eingeschränkt")]
    Eingeschraenkt,
    [Description("Anonymisiert")]
    Anonymisiert,
    [Description("Angekündigt")]
    Angekuendigt,
    [Description("Zurückgestellt")]
    Zurueckgestellt,
}
