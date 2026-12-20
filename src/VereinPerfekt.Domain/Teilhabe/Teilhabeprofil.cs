using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Teilhabe;

// Teilhabeprofil (Modul 6, FA-601 bis FA-603): freiwillig, von der Familie gesteuert, nie nach Diagnosen gefragt. Gesundheitsdaten im Sinn von
// Art. 9 DSGVO: Inhalt nur verschlüsselt, jeder Zugriff außerhalb der Familie protokolliert, Löschen entfernt die Daten wirklich.

/// <summary>Worum es in einer Angabe geht; je Person und Art gibt es höchstens eine geltende Angabe.</summary>
public enum Teilhabeart
{
    [Description("Was hilft")]
    Hilft,
    [Description("Was vermieden werden soll")]
    Vermeiden,
    Kommunikation,
    [Description("Hinweise für den Notfall")]
    Notfall,
}

/// <summary>Wer eine Angabe sieht (FA-601).</summary>
public enum Teilhabesicht
{
    [Description("Übungsleitung und Inklusionsbeauftragte")]
    Uebungsleitung,
    [Description("nur Inklusionsbeauftragte")]
    Inklusionsbeauftragte,
    [Description("beide, aber nur im Notfall")]
    NurNotfall,
}

/// <summary>
/// Fassung einer Angabe. Unveränderlich: Eine Änderung ist eine neue Fassung, es gilt die jüngste; so bleibt belegt, was die Übungsleitung an
/// einem Tag wissen konnte. Nicht bitemporal, weil die Familie ihre Angaben jederzeit endgültig löschen darf (Widerruf der Einwilligung,
/// Art. 7 und 17 DSGVO ⚑ prüfen): Löschen entfernt alle Fassungen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
[Schutzstufe(Schutzstufe.Besonders)]
public class Teilhabeangabe : Ereignissatz
{
    public Guid PersonId { get; set; }

    public Teilhabeart Art { get; set; }

    public Teilhabesicht Sicht { get; set; }

    /// <summary>Text der Angabe, nur verschlüsselt (FA-603); gebunden an diese Zeile über <see cref="Bindung"/>.</summary>
    public string Geheimtext { get; set; } = string.Empty;

    /// <summary>Wozu der Geheimtext gehört: In eine andere Zeile kopiert, lässt er sich nicht entschlüsseln.</summary>
    public string Bindung => $"{nameof(Teilhabeangabe)}|{Id:N}|{PersonId:N}|{Art}";
}

/// <summary>Freigabe des Profils für die Übungsleitung einer Gruppe; widerrufbar und nur wirksam, solange die Person dort aktiv ist.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Teilhabefreigabe : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    public Guid EinheitId { get; set; }

    /// <summary>Gilt auch für eine zugesagte Vertretung, aber nur am Tag ihres Termins (Klaus, 20.12.2026); Vorgabe nein.</summary>
    public bool AuchVertretung { get; set; }
}

/// <summary>Jemand außerhalb der Familie hat Angaben zu einer Person gesehen (wer und wann: Vorgang); die Familie kann das einsehen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Teilhabezugriff : Ereignissatz
{
    public Guid PersonId { get; set; }

    public Zugriffsart Art { get; set; }
}

public enum Zugriffsart
{
    [Description("Hinweise angesehen")]
    Hinweise,
    [Description("im Notfall geöffnet")]
    Notfall,
    [Description("mit Notfallhinweisen für einen Termin aufs Handy geladen")]
    Offline,
}

/// <summary>
/// Notfallplan als Dokument am Profil (FA-602), z. B. vom Arzt ausgefüllt. Nur im Notfall sichtbar; Bezeichnung und Inhalt liegen nur
/// verschlüsselt vor, weil schon der Dateiname eine Diagnose verraten kann. Unveränderlich; Löschen entfernt ihn wirklich.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
[Schutzstufe(Schutzstufe.Besonders)]
public class Notfallplan : Ereignissatz
{
    public Guid PersonId { get; set; }

    public Planformat Format { get; set; }

    /// <summary>Bezeichnung, verschlüsselt.</summary>
    public string Geheimtext { get; set; } = string.Empty;

    /// <summary>Datei, verschlüsselt.</summary>
    public byte[] Geheiminhalt { get; set; } = [];

    public string Bindung => $"{nameof(Notfallplan)}|{Id:N}|{PersonId:N}";
}

public enum Planformat
{
    [Description("application/pdf")]
    Pdf,
    [Description("image/jpeg")]
    Jpeg,
    [Description("image/png")]
    Png,
}

public static class Teilhaberegeln
{
    public const int Hoechstlaenge = 2000;

    public const int PlaeneHoechstens = 3;

    public const int PlanBytesHoechstens = 3 * 1024 * 1024;

    /// <summary>Wie lange Hinweise höchstens auf dem Handy bleiben: ein Turniertag.</summary>
    public const int OfflineStundenHoechstens = 12;

    /// <summary>Format nach dem Inhalt, nicht nach Dateiname oder Angabe des Browsers; <c>null</c> = nicht erlaubt.</summary>
    public static Planformat? Format(ReadOnlySpan<byte> inhalt) =>
        inhalt.StartsWith("%PDF-"u8) ? Planformat.Pdf
        : inhalt.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? Planformat.Jpeg
        : inhalt.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? Planformat.Png
        : null;

    /// <summary>Welche Angaben jemand in seiner Rolle sieht; im Notfall kommen die Notfallangaben dazu.</summary>
    public static bool Sichtbar(Teilhabesicht sicht, bool inklusionsbeauftragt, bool notfall) => sicht switch
    {
        Teilhabesicht.Uebungsleitung => true,
        Teilhabesicht.Inklusionsbeauftragte => inklusionsbeauftragt,
        Teilhabesicht.NurNotfall => notfall,
        _ => false,
    };

    /// <summary>Vorschlag für neue Angaben: praktische Hinweise für die Übungsleitung, Notfallhinweise nur im Notfall.</summary>
    public static Teilhabesicht Vorschlag(Teilhabeart art) => art == Teilhabeart.Notfall ? Teilhabesicht.NurNotfall : Teilhabesicht.Uebungsleitung;
}
