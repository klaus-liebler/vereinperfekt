using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Personen;

// Personen und Familienmodell nach SchulPerfekt FK-02 (Entscheidung Klaus, 19.12.2026; FA-209, FA-210).
// Eine Person gibt es genau einmal; alle Angaben sind bitemporale Versionen (Q-11). Rollen hängen parallel an der Person (Modul Verein).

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

/// <summary>Art der Sorgebeziehung; bestimmt die Standardbefugnisse (<see cref="Befugnisregel"/>).</summary>
public enum Sorgeart
{
    [Description("gemeinsames Sorgerecht")]
    GemeinsamesSorgerecht,
    [Description("alleiniges Sorgerecht")]
    AlleinigesSorgerecht,
    [Description("Elternteil ohne Sorgerecht")]
    ElternteilOhneSorgerecht,
    Vormundschaft,
    Pflegeeltern,
    [Description("rechtliche Betreuung")]
    RechtlicheBetreuung,
}

/// <summary>Einzelne Rechte aus einer Sorgebeziehung, zugeschnitten auf den Verein.</summary>
public enum Befugnis
{
    Auskunft,
    Zustellung,

    /// <summary>Von Training, Probe, Turnier ab- und anmelden.</summary>
    [Description("An- und Abmeldung")]
    Abmeldung,
    Einwilligung,
    Zahlung,
    Abholung,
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

public enum Sperrart
{
    Auskunftssperre,
    Kontaktsperre,
    Abholverbot,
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

public enum Bezugsfunktion
{
    Notfallkontakt,
    Abholberechtigt,
    Kontaktperson,

    /// <summary>Assistenz/Begleitperson (FA-604): sieht Termine, meldet mit an, Zutritt ohne Mitgliedschaft.</summary>
    Begleitperson,
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(KindId), nameof(PersonId), nameof(Funktion))]
public class Bezugsperson : BitemporaleVersion
{
    public Guid KindId { get; set; }

    public Guid PersonId { get; set; }

    public Bezugsfunktion Funktion { get; set; }

    public int Reihenfolge { get; set; }
}

/// <summary>Standardbefugnisse je Art (⚑ prüfen: § 1686, § 1688 BGB) und Volljährigkeit.</summary>
public static class Befugnisregel
{
    public static bool Standard(Sorgeart art, Befugnis befugnis) => art switch
    {
        Sorgeart.GemeinsamesSorgerecht or Sorgeart.AlleinigesSorgerecht or Sorgeart.Vormundschaft => true,
        Sorgeart.Pflegeeltern => befugnis != Befugnis.Einwilligung,
        Sorgeart.RechtlicheBetreuung => true,
        _ => false,
    };

    /// <summary>Befugnisse, die mit der Volljährigkeit enden; bei rechtlicher Betreuung bleiben sie (⚑ Umfang der Betreuung prüfen).</summary>
    public static bool EndetMitVolljaehrigkeit(Sorgeart art, Befugnis befugnis) =>
        art != Sorgeart.RechtlicheBetreuung
        && befugnis is Befugnis.Auskunft or Befugnis.Zustellung or Befugnis.Einwilligung or Befugnis.Abmeldung or Befugnis.Zahlung;

    /// <summary>
    /// Wirksame Befugnisse zum Stichtag: Standard der Art, dann einzelne Abweichungen, dann Ende mit Volljährigkeit; zuletzt die Sperren:
    /// Ein Abholverbot nimmt nur das Abholen (Klaus, 20.12.2026), jede andere Sperre alles (SchulPerfekt FK-02). Notfallkontakte sind davon unberührt (FA-210).
    /// </summary>
    public static IReadOnlyList<Befugnis> Wirksam(Sorgeart art, IReadOnlyDictionary<Befugnis, bool> abweichungen, bool volljaehrig,
        IReadOnlyCollection<Sperrart> sperren)
    {
        ArgumentNullException.ThrowIfNull(abweichungen);
        ArgumentNullException.ThrowIfNull(sperren);
        if (sperren.Any(s => s != Sperrart.Abholverbot))
        {
            return [];
        }

        return Enum.GetValues<Befugnis>()
            .Where(b => abweichungen.TryGetValue(b, out var erteilt) ? erteilt : Standard(art, b))
            .Where(b => !volljaehrig || !EndetMitVolljaehrigkeit(art, b))
            .Where(b => b != Befugnis.Abholung || sperren.Count == 0)
            .ToList();
    }
}

/// <summary>Alter und Volljährigkeit, immer zur Laufzeit zum Stichtag berechnet (Q-12).</summary>
public static class Lebensalter
{
    /// <summary>
    /// Vollendete Lebensjahre am Stichtag. Wer am 29. Februar geboren ist, wird in Gemeinjahren erst am 1. März ein Jahr älter
    /// (Ablauf des 28. Februar, §§ 187, 188 BGB ⚑ prüfen).
    /// </summary>
    public static int Alter(DateOnly geburtsdatum, DateOnly stichtag)
    {
        var alter = stichtag.Year - geburtsdatum.Year;
        var geburtstag = geburtsdatum is { Month: 2, Day: 29 } && !DateTime.IsLeapYear(stichtag.Year)
            ? new DateOnly(stichtag.Year, 3, 1)
            : new DateOnly(stichtag.Year, geburtsdatum.Month, geburtsdatum.Day);
        return stichtag < geburtstag ? alter - 1 : alter;
    }

    public static bool Volljaehrig(DateOnly geburtsdatum, DateOnly stichtag, int grenze = 18) => Alter(geburtsdatum, stichtag) >= grenze;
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
