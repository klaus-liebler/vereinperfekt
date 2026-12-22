using System.ComponentModel;
namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>Woher ein Vorgang kommt.</summary>
public enum Kanal
{
    Verwaltung,
    [Description("Mitglieder-App")]
    App,
    [Description("Online-Antrag")]
    OnlineAntrag,
    Import,
    Automatik,
    Startdaten,

    /// <summary>Link ohne Konto (Feld-Link, Einladung eines Gastvereins); welcher, steht in <see cref="Vorgang.ZugangslinkId"/>.</summary>
    [Description("Link ohne Konto")]
    Zugangslink,

    /// <summary>Öffentliches Formular ohne Anmeldung (z. B. Verlustmeldung).</summary>
    [Description("öffentliches Formular")]
    Oeffentlich,
}

/// <summary>
/// Eine schreibende Aktion (Muster SchulPerfekt FK-00, VhsPerfekt „Änderungsvorgang“): Art, Zeitpunkt, Handelnde, Kanal, Grund.
/// Jede Version verweist auf den Vorgang, der sie angelegt bzw. ersetzt hat; Zeitpunkt und Grund stehen nur hier (Q-11, Q-13).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Vorgang
{
    public Guid Id { get; set; } = Ids.Neu();

    /// <summary>Fachliche Art, z. B. „Mitglied aufgenommen“, „Name geändert“.</summary>
    public string Art { get; set; } = string.Empty;

    /// <summary>Erfassungszeit (UTC) = Wissenszeit aller Versionen dieses Vorgangs.</summary>
    public DateTimeOffset Zeitpunkt { get; set; }

    /// <summary>Handelnde Person; <c>null</c> bei Automatik, Startdaten und öffentlichem Online-Antrag.</summary>
    public Guid? HandelndePersonId { get; set; }

    /// <summary>Bei Automatik: die Regel, die gehandelt hat.</summary>
    public string? Regel { get; set; }

    public Kanal Kanal { get; set; }

    /// <summary>Link ohne Konto, über den gehandelt wurde (Kanal <see cref="Kanal.Zugangslink"/>); sonst leer.</summary>
    public Guid? ZugangslinkId { get; set; }

    /// <summary>Pflicht bei Korrektur und Rückdatierung.</summary>
    public string? Grund { get; set; }

    /// <summary>Bei einer Rücknahme (FA-226): der Vorgang, dessen Versionen dieser Vorgang ersetzt und dessen Vorgänger er wiederherstellt.</summary>
    public Guid? NimmtZurueckId { get; set; }

    public static Vorgang Neu(string art, DateTimeOffset zeitpunkt, Kanal kanal, Guid? handelnd = null, string? grund = null, string? regel = null,
        Guid? zugangslink = null) =>
        new() { Art = art, Zeitpunkt = zeitpunkt, Kanal = kanal, HandelndePersonId = handelnd, Grund = grund, Regel = regel, ZugangslinkId = zugangslink };
}
