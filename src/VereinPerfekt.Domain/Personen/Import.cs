using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Personen;

/// <summary>Was eine Spalte einer Mitgliederliste bedeutet (FA-219).</summary>
public enum Importfeld
{
    [Description("nicht übernehmen")]
    Ignorieren,
    Mitgliedsnummer,
    Vorname,
    Nachname,
    [Description("Vor- und Nachname in einer Spalte")]
    GanzerName,
    Rufname,
    Geburtsname,
    Geburtsdatum,
    [Description("Geschlecht oder Anrede")]
    Geschlecht,
    Eintritt,
    Austritt,
    [Description("Status (aktiv, passiv …)")]
    Status,
    [Description("Abteilung oder Gruppe")]
    Einheit,
    [Description("angekreuzt = in dieser Abteilung oder Gruppe")]
    EinheitAngekreuzt,
    [Description("E-Mail")]
    Mail,
    [Description("Mobiltelefon")]
    Mobil,
    [Description("Festnetz")]
    Festnetz,
    [Description("Straße, auch mit Hausnummer")]
    Strasse,
    Hausnummer,
    Postleitzahl,
    Ort,
    [Description("Elternteil 1: Name")]
    Elternteil1,
    [Description("Elternteil 1: E-Mail")]
    Elternteil1Mail,
    [Description("Elternteil 1: Telefon")]
    Elternteil1Telefon,
    [Description("Elternteil 2: Name")]
    Elternteil2,
    [Description("Elternteil 2: E-Mail")]
    Elternteil2Mail,
    [Description("Elternteil 2: Telefon")]
    Elternteil2Telefon,
    Kontoinhaber,
    [Description("IBAN")]
    Iban,
    [Description("BIC")]
    Bic,
    Mandatsreferenz,
    [Description("Mandat unterschrieben am")]
    Mandatsdatum,
    [Description("letzter Einzug")]
    LetzterEinzug,
}

/// <summary>
/// Ein übernommener Import. Wen er angelegt hat, steht nicht hier, sondern ergibt sich aus dem Vorgang der Anlage. Beendet = zurückgenommen; dann sind
/// die Personen wirklich gelöscht, diese Zeile bleibt als Nachweis.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Importlauf : BeendbarerArbeitsdatensatz
{
    public string Dateiname { get; set; } = string.Empty;

    /// <summary>SHA-256 der Datei: erkennt dieselbe Datei wieder.</summary>
    public string Pruefsumme { get; set; } = string.Empty;
}

/// <summary>Wie eine Spalte beim Import gedeutet wurde; der nächste Import mit denselben Überschriften schlägt das wieder vor.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Importspalte
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid ImportlaufId { get; set; }

    /// <summary>Stelle in der Datei, beginnend bei 1. Überschriften können doppelt vorkommen.</summary>
    public int Position { get; set; }

    public string Ueberschrift { get; set; } = string.Empty;

    public Importfeld Feld { get; set; }
}
