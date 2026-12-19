using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Turniere;

public enum Geraeteart
{
    /// <summary>Ergebniseingabe für ein Feld ohne Konto (FA-804, FA-104).</summary>
    [Description("Feld-Link")]
    Feld,

    /// <summary>Monitor (Fernseher, Beamer) ohne Anmeldung (FA-901).</summary>
    Monitor,

    /// <summary>Einladung eines Gastvereins zum Meldeportal (FA-809): ein Zugang je Verein, kein Personenkonto.</summary>
    [Description("Gastverein")]
    Gastverein,
}

/// <summary>
/// Zugang eines Geräts ohne Konto zu einem Turnier: Feld-Link für Schiedsrichter/innen oder Monitor-Kopplung. Gespeichert wird nur der
/// SHA-256-Hash des Codes; der Code selbst wird einmal angezeigt. Widerruf ist ein eigenes Ereignis.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Geraetezugang
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid TurnierId { get; set; }

    public Geraeteart Art { get; set; }

    /// <summary>Feldnummer bei Feld-Links.</summary>
    public int? Feld { get; set; }

    /// <summary>z. B. „Beamer Halle“ oder „Feld 2“.</summary>
    public string Bezeichnung { get; set; } = string.Empty;

    public string CodeHash { get; set; } = string.Empty;

    public DateTimeOffset AngelegtAm { get; set; }

    public Guid? HandelndePersonId { get; set; }
}

/// <summary>Widerruf eines Gerätezugangs; danach führt der Link ins Leere.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Geraetezugangswiderruf
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid GeraetezugangId { get; set; }

    public DateTimeOffset Zeitpunkt { get; set; }

    public Guid? HandelndePersonId { get; set; }
}
