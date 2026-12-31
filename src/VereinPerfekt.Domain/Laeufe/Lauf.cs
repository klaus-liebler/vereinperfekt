using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Laeufe;

/// <summary>
/// Laufevent mit offener Anmeldung (Modul 23), ein Programmpunkt einer <see cref="Veranstaltungen.Veranstaltung"/>; Tag und Ort stehen dort.
/// Beendet = aus dem Programm genommen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Lauf : BeendbarerArbeitsdatensatz, Veranstaltungen.ITagespunkt
{
    public Guid VeranstaltungId { get; set; }

    /// <summary>Tag der Veranstaltung: 0 = erster Tag (<see cref="Veranstaltungen.ITagespunkt"/>).</summary>
    public int Tagversatz { get; set; }

    /// <summary>Leer = Ort der Veranstaltung.</summary>
    public string? Ort { get; set; }

    public string Bezeichnung { get; set; } = string.Empty;

    /// <summary>Ab wann sich jeder anmelden kann; leer = noch nicht geöffnet.</summary>
    public DateTimeOffset? MeldungAb { get; set; }

    public DateTimeOffset Meldeschluss { get; set; }

    /// <summary>Ausschreibung, Teilnahmebedingungen und Haftungshinweis; steht auch in der Bestätigungsmail (Nachweis, was zugestimmt wurde).</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Wofür ein freiwilliger Aufschlag bei der Anmeldung gespendet wird (FA-2302), z. B. „Schwimmkurse für Kinder“; leer = es wird keiner angeboten.</summary>
    public string? Spendenzweck { get; set; }

    /// <summary>Wer die Urkunden unterschreibt, mit Funktion (FA-2308); leer = ohne Unterschrift.</summary>
    public string? Urkundenunterschrift { get; set; }

    /// <summary>Live-Seite: höchstens alle so viele Sekunden ein neues Datenpaket (FA-908).</summary>
    public int LiveTaktSekunden { get; set; } = Laufregeln.TaktVorgabe;
}

/// <summary>Wettbewerb eines Laufs, z. B. 5 km oder Bambini, mit Nummernkreis und Regeln (UC-2301, FA-2303). Beendet = gestrichen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Laufwettbewerb : BeendbarerArbeitsdatensatz
{
    public Guid LaufId { get; set; }

    public string Name { get; set; } = string.Empty;

    public TimeOnly Beginn { get; set; }

    /// <summary>Höchstzahl der Startplätze; Begleitläufer zählen nicht mit. Leer = ohne Grenze.</summary>
    public int? Hoechstzahl { get; set; }

    public int NummerVon { get; set; }

    public int NummerBis { get; set; }

    /// <summary>Ältester zugelassener Jahrgang, leer = ohne Grenze.</summary>
    public int? JahrgangAb { get; set; }

    /// <summary>Jüngster zugelassener Jahrgang, leer = ohne Grenze.</summary>
    public int? JahrgangBis { get; set; }

    /// <summary>Ohne Zeitwertung gibt es nur „im Ziel“ (Walking, Bambini, Spendenlauf).</summary>
    public bool Zeitwertung { get; set; } = true;

    /// <summary>Plätze und Zeiten öffentlich; bei Kindern Vorgabe nein. Unter der Altersgrenze gibt es nie öffentliche Plätze (Q-21).</summary>
    public bool RanglisteOeffentlich { get; set; } = true;

    /// <summary>Untergrund, Steigung, Breite, Begleitung: damit alle selbst entscheiden können, ob die Strecke passt (Q-23).</summary>
    public string? Strecke { get; set; }

    /// <summary>Ergebnisse geprüft und freigegeben; erst dann gibt es Urkunden (FA-2308).</summary>
    public Guid? ErgebnisseFreigegebenDurchId { get; set; }

    public Vorgang? ErgebnisseFreigegebenDurch { get; set; }
}

/// <summary>Startgeld eines Wettbewerbs (FA-2302). Es gilt immer der günstigste Preis, dessen Bedingungen passen; ohne Preis ist der Start frei.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Startpreis : BeendbarerArbeitsdatensatz
{
    public Guid LaufwettbewerbId { get; set; }

    /// <summary>Letzter Tag der Anmeldung zu diesem Preis, leer = bis zum Schluss.</summary>
    public DateOnly? Bis { get; set; }

    /// <summary>Nur bis zu diesem Alter im Jahr des Laufs, leer = für alle.</summary>
    public int? BisAlter { get; set; }

    /// <summary>Nur solange weniger Startplätze des Wettbewerbs belegt sind, z. B. „die ersten 50“; leer = ohne Grenze.</summary>
    public int? Kontingent { get; set; }

    public int BetragCent { get; set; }
}

/// <summary>
/// Rabattcode für einen Lauf (FA-2302): mindert den Preis jedes Startplatzes der Anmeldung um Prozent oder einen festen Betrag. Beendet = gilt nicht mehr.
/// Wer ihn genutzt hat, zeigt keine Liste (Q-26).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Laufrabatt : BeendbarerArbeitsdatensatz
{
    public Guid LaufId { get; set; }

    /// <summary>In Großbuchstaben, je Lauf eindeutig.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Wofür der Code gedacht ist, nur für die Leitung.</summary>
    public string? Zweck { get; set; }

    /// <summary>Entweder Prozent oder <see cref="BetragCent"/>.</summary>
    public int? Prozent { get; set; }

    public int? BetragCent { get; set; }

    /// <summary>So viele Startplätze können ihn nutzen; leer = ohne Grenze.</summary>
    public int? Hoechstens { get; set; }

    /// <summary>Letzter Tag, leer = bis zum Schluss.</summary>
    public DateOnly? Bis { get; set; }
}

/// <summary>Wertungsklasse nach eigener Angabe; niemand muss sich festlegen.</summary>
public enum Laufwertung
{
    [Description("Frauen")]
    Frauen,
    [Description("Männer")]
    Maenner,

    /// <summary>Divers oder ohne Angabe: eigene Wertung.</summary>
    [Description("offene Wertung (divers oder ohne Angabe)")]
    Offen,
}

/// <summary>Eigene Wertungen, damit Zeiten vergleichbar bleiben (UC-2308).</summary>
public enum Startart
{
    [Description("zu Fuß")]
    ZuFuss,
    [Description("im Rollstuhl")]
    Rollstuhl,
    [Description("mit dem Handbike")]
    Handbike,
}

/// <summary>
/// Ein Startplatz. Wer begleitet (Guide, Begleitperson), hat eine eigene Zeile mit <see cref="BegleiteterStartId"/>: kostenlos, ohne Wertung, mit
/// der Nummer der begleiteten Person und dem Zusatz „B“. Beendet = abgemeldet; die Nummer wird nicht neu vergeben.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Laufstart : BeendbarerArbeitsdatensatz
{
    public Guid BestellungId { get; set; }

    public Guid LaufwettbewerbId { get; set; }

    /// <summary>Leer nach der Löschfrist.</summary>
    public string? Vorname { get; set; }

    public string? Nachname { get; set; }

    public int Geburtsjahr { get; set; }

    public Laufwertung Wertung { get; set; }

    public Startart Startart { get; set; }

    public string? Verein { get; set; }

    /// <summary>Vergibt die Automatik, sobald das Startgeld da ist (UC-2304).</summary>
    public int? Startnummer { get; set; }

    public Guid? BegleiteterStartId { get; set; }

    /// <summary>Rabattcode aus der Anmeldung; er gilt auch beim Nachrücken und Ummelden.</summary>
    public Guid? LaufrabattId { get; set; }

    public bool Warteliste { get; set; }

    /// <summary>Wer Ausschreibung und Haftungshinweis zugestimmt hat; bei Minderjährigen immer die Erziehungsberechtigten.</summary>
    public Einwilligende Zustimmung { get; set; }

    /// <summary>„Bitte melden Sie sich bei mir wegen Unterstützung am Start“; was gebraucht wird, steht bewusst nirgends.</summary>
    public bool Rueckruf { get; set; }

    /// <summary>Startunterlagen abgeholt (UC-2306).</summary>
    public Guid? AusgegebenDurchId { get; set; }

    public Vorgang? AusgegebenDurch { get; set; }
}

public enum Zielstand
{
    [Description("im Ziel")]
    ImZiel,
    [Description("nicht im Ziel")]
    Aufgegeben,
    [Description("nicht gestartet")]
    NichtGestartet,
    [Description("disqualifiziert")]
    Disqualifiziert,
}

/// <summary>
/// Ergebnis eines Starts, unveränderlich: Eine Korrektur ist eine neue Zeile mit Grund im Vorgang, es gilt die jüngste. Auf ihre Id verweist der
/// Prüfcode der Urkunde; mit der nächsten Zeile ist die alte Urkunde ungültig (FA-2308).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Laufergebnis : Ereignissatz
{
    public Guid LaufstartId { get; set; }

    public Zielstand Stand { get; set; }

    /// <summary>Nur im Ziel und nur mit Zeitwertung.</summary>
    public int? ZeitMs { get; set; }
}
