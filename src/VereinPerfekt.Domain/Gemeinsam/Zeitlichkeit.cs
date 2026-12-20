using System.ComponentModel;
namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>Zeitlichkeit einer Tabelle (Muster SchulPerfekt FK-00): jede Entität trägt genau eine, ein Architekturtest prüft das.</summary>
public enum Zeitlichkeitsart
{
    /// <summary>Stabile Identität eines Gegenstands (z. B. Person); veränderliche Angaben stehen in bitemporalen Versionen.</summary>
    Stammsatz,

    /// <summary>Gültigkeitszeit und Wissenszeit; Versionen werden nie geändert, nur ersetzt.</summary>
    Bitemporal,

    /// <summary>
    /// Tatsache, unveränderlich; Korrektur nur durch Gegen- oder Korrekturereignis. Wann und durch wen steht im <see cref="Vorgang"/>
    /// (<see cref="Ereignissatz"/>) oder im Ereignis, zu dem die Zeile gehört.
    /// </summary>
    Ereignis,

    /// <summary>
    /// Arbeitsstand einer Planung (Turnier, Mitfahrbörse, Fundsache): darf geändert werden, ohne Versionen. Anlage und letzte Änderung
    /// verweisen auf einen <see cref="Vorgang"/> (<see cref="Arbeitsdatensatz"/>); ein fachliches Ende (widerrufen, zurückgezogen, erledigt)
    /// ist eine Spalte <c>BeendetDurchId</c>, nie ein Löschen oder ein eigener Zeitstempel.
    /// </summary>
    Arbeitsdaten,
}

/// <summary>
/// Weist die Zeitlichkeit einer Tabelle aus. Bei bitemporalen Tabellen nennt <see cref="Schluessel"/> die Spalten, die den Gegenstand bilden;
/// über sie legt die Datenbank eine Ausschlussbedingung (keine überlappenden gültigen Versionen).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ZeitlichkeitAttribute(Zeitlichkeitsart art, params string[] schluessel) : Attribute
{
    public Zeitlichkeitsart Art { get; } = art;

    public IReadOnlyList<string> Schluessel { get; } = schluessel;
}

/// <summary>Schutzstufe der Daten (Need-to-know, Modul 6; Art.-9-Daten sind „Besonders“).</summary>
public enum Schutzstufe
{
    [Description("im Verein sichtbar")]
    ImVerein,
    Intern,
    Sensibel,
    Besonders,
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property, Inherited = false)]
public sealed class SchutzstufeAttribute(Schutzstufe stufe) : Attribute
{
    public Schutzstufe Stufe { get; } = stufe;
}
