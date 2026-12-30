using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Identitaet;

/// <summary>Wofür ein Link ohne Konto gilt.</summary>
public enum Zugangslinkart
{
    /// <summary>Ergebniseingabe für ein Feld eines Turniers (FA-804, FA-104).</summary>
    [Description("Feld-Link")]
    Feld,

    /// <summary>Einladung eines Gastvereins zum Meldeportal eines Turniers (FA-809): ein Link je Verein, kein Personenkonto.</summary>
    [Description("Gastverein")]
    Gastverein,

    /// <summary>Persönliches Kalender-Abo (UC-404, FA-403): höchstens ein gültiger Link je Person.</summary>
    Kalender,

    /// <summary>Eigene Anmeldung zu einem Lauf oder eigene Eintrittskarten (UC-2302, UC-1503): je Mail ein neuer Link, weil nur der Hash gespeichert ist.</summary>
    Bestellung,

    /// <summary>Gerät am Einlass (UC-1505): entwertet Karten einer Vorstellung, auch ohne Netz.</summary>
    Einlass,

    /// <summary>Gerät am Mischpult der Halle (FA-2609): Musik, Jingles und Durchsagen eines Turniers.</summary>
    [Description("Medienpult")]
    Regie,

    /// <summary>Antwort auf eine Einladung zu Proben oder Aufführungen (UC-711): nur für eine Person und die Termine dieser Einladung, bis zum Beginn des Termins.</summary>
    Antwort,

    /// <summary>Bildschirm im Vereinsheim mit dem Belegungsplan (UC-706): nur lesend, für einen Raum samt Teilen oder für alle.</summary>
    [Description("Belegungsmonitor")]
    Belegung,

    /// <summary>Helferschichten einer Veranstaltung übernehmen (UC-1402): persönlich, für sich und die Vertretenen.</summary>
    [Description("Helferanfrage")]
    Helfen,

    /// <summary>Laden, der Karten einer Vorstellung für den Verein verkauft (FA-2513).</summary>
    [Description("Vorverkaufsstelle")]
    Vorverkauf,

    /// <summary>Gerät am Meldetisch eines Laufs (UC-2306): Startunterlagen ausgeben, bis zum Lauftag.</summary>
    [Description("Ausgabe der Startunterlagen")]
    Startunterlagen,
}

/// <summary>
/// Link mit zufälligem Code, der ohne Konto etwas freischaltet: Feld-Link, Einladung eines Gastvereins, Kalender-Abo, Bestellung eines Gastes, Einlass, Medienpult. Gespeichert
/// wird der SHA-256-Hash des Codes; der Code selbst wird einmal angezeigt. Nur Feld-, Pult- und Bildschirm-Links kann die Leitung wieder ansehen (<see cref="CodeGeschuetzt"/>). Ein Widerruf beendet den Link (<see cref="BeendbarerArbeitsdatensatz"/>).
/// Turnier-Links nennen das Turnier, der Kalender-Link die Person, der Antwort-Link die Einladung, wer antwortet und für wen, der Link eines Gastes die Bestellung, der Einlass-Link die Vorstellung, der Vorverkaufs-Link den Laden, der Link für die Startunterlagen den Lauf, immer genau eines; der Belegungsmonitor nennt höchstens einen Raum; Feldnummer nur beim Feld-Link, Organisation nur bei der
/// Einladung eines Gastvereins (Prüfbedingungen).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Zugangslink : BeendbarerArbeitsdatensatz
{
    public Zugangslinkart Art { get; set; }

    /// <summary>Turnier bei Feld, Medienpult und Gastverein; sonst leer.</summary>
    public Guid? TurnierId { get; set; }

    /// <summary>Feldnummer bei Feld-Links.</summary>
    public int? Feld { get; set; }

    /// <summary>Eingeladener Gastverein; sonst leer.</summary>
    public Guid? OrganisationId { get; set; }

    /// <summary>Person beim Kalender-Abo; wer antwortet beim Antwort-Link; wer gefragt wurde bei der Helferanfrage; sonst leer.</summary>
    public Guid? PersonId { get; set; }

    /// <summary>Für wen geantwortet wird, z. B. das Kind; nur beim Antwort-Link, dort auch dann, wenn es dieselbe Person ist.</summary>
    public Guid? FuerPersonId { get; set; }

    /// <summary>Einladung, zu der der Antwort-Link gehört; er gilt auch für die übrigen Termine desselben Vorgangs. Sonst leer.</summary>
    public Guid? EinladungId { get; set; }

    /// <summary>Veranstaltung, für die der Link einer Helferanfrage gilt; sonst leer.</summary>
    public Guid? VeranstaltungId { get; set; }

    /// <summary>Bestellung eines Gastes; sonst leer.</summary>
    public Guid? BestellungId { get; set; }

    /// <summary>Vorstellung beim Einlass-Link; sonst leer.</summary>
    public Guid? KartenverkaufId { get; set; }

    /// <summary>Laden beim Vorverkaufs-Link; sonst leer.</summary>
    public Guid? VorverkaufsstelleId { get; set; }

    /// <summary>Lauf beim Link für die Startunterlagen; sonst leer.</summary>
    public Guid? LaufId { get; set; }

    /// <summary>Was der Belegungsmonitor zeigt; leer = alle Räume. Bei anderen Links immer leer.</summary>
    public Guid? RaumId { get; set; }

    public string CodeHash { get; set; } = string.Empty;

    /// <summary>
    /// Verschlüsselter Code gültiger Feld- und Pult-Links, damit die Turnierleitung sie jederzeit weitergeben kann. Beim Antwort-Link nur, bis die Nachricht verschickt ist. Sonst leer.
    /// </summary>
    public string? CodeGeschuetzt { get; set; }

    /// <summary>Beendet den Link und vergisst seinen Code.</summary>
    public void SperrenVon(Vorgang vorgang)
    {
        BeendetVon(vorgang);
        CodeGeschuetzt = null;
    }

    /// <summary>Hash eines Codes; Groß- und Kleinschreibung und Leerzeichen am Rand zählen nicht (Codes werden auch abgetippt).</summary>
    public static string Hash(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant())));
    }

    /// <summary>Langer Zufallscode für Links, die niemand abtippt (Kalender).</summary>
    public static string LangerCode() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
}
