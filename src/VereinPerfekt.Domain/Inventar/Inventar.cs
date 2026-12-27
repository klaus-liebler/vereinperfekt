using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Inventar;

public enum Inventarkategorie
{
    [Description("Musikinstrument")]
    Instrument,

    [Description("Sportgerät")]
    Sportgeraet,

    [Description("Spielmaterial (Bretter, Uhren, Bälle …)")]
    Spielmaterial,

    [Description("Trikots und Kleidung")]
    Kleidung,

    [Description("Kostüm oder Requisite")]
    Kostuem,

    [Description("Noten und Texte")]
    Noten,

    [Description("Technik (Ton, Licht, Computer)")]
    Technik,

    [Description("Sicherheit (Defibrillator, Feuerlöscher)")]
    Sicherheit,

    [Description("Möbel und Ausstattung")]
    Moebel,

    [Description("Schlüssel")]
    Schluessel,

    Sonstiges,
}

/// <summary>
/// Gegenstand des Vereins mit Inventarnummer (UC-1601, FA-1601): ein einzelnes Stück oder ein Satz, der zusammenbleibt (Trikotsatz). Ob er da, verliehen
/// oder gesperrt ist, sagen <see cref="Ausleihe"/>, <see cref="Instandhaltung.Mangel"/> und <see cref="Instandhaltung.Pruefung"/>. Beendet = ausgemustert, der Grund steht im Vorgang.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Inventarstueck : BeendbarerArbeitsdatensatz
{
    /// <summary>Fortlaufend und nie neu vergeben; steht auf dem Etikett.</summary>
    public int Nummer { get; set; }

    /// <summary>Öffentlicher Code auf dem Etikett mit QR-Code (<c>/o/{code}</c>); kein Geheimnis und kein Recht.</summary>
    public string Code { get; set; } = CorePerfect.Ressourcen.Objektcode.Neu();

    public string Bezeichnung { get; set; } = string.Empty;

    public Inventarkategorie Kategorie { get; set; }

    /// <summary>So viele Teile hat der Satz, sonst 1.</summary>
    public int Teile { get; set; } = 1;

    public string? Modell { get; set; }

    public string? Seriennummer { get; set; }

    public string? Groesse { get; set; }

    /// <summary>Zubehör, Besonderheiten, Bedienung.</summary>
    public string? Text { get; set; }

    public Guid? RaumId { get; set; }

    /// <summary>Genauer als der Raum, z. B. „Schrank 2, oben“.</summary>
    public string? Lagerplatz { get; set; }

    public bool Ausleihbar { get; set; }

    public DateOnly? AngeschafftAm { get; set; }

    public int? AnschaffungCent { get; set; }

    /// <summary>Nutzungsdauer für die Abschreibung; leer = nicht abgeschrieben (⚑ AfA-Tabelle und Wertgrenzen).</summary>
    public int? Nutzungsjahre { get; set; }

    public Guid? BildId { get; set; }
}

/// <summary>Ausgegeben an eine Person oder eine Gruppe (UC-1602). Ausgabe und Rückgabe stehen in den Vorgängen; beendet = zurück.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Ausleihe : BeendbarerArbeitsdatensatz
{
    public Guid InventarstueckId { get; set; }

    /// <summary>Nur ein Exemplar für diesen Teil eines Werks, z. B. eine Stimme aus dem Notensatz (FA-2705); leer = der ganze Gegenstand.</summary>
    public Guid? WerkteilId { get; set; }

    public Guid? PersonId { get; set; }

    public Guid? EinheitId { get; set; }

    /// <summary>Leer = bis auf Weiteres (Leihinstrument, Trikotsatz der Mannschaft).</summary>
    public DateOnly? RueckgabeBis { get; set; }

    public int? KautionCent { get; set; }

    public Guid? ErinnertDurchId { get; set; }

    public Vorgang? ErinnertDurch { get; set; }
}

/// <summary>
/// Reservierung (FA-1602) für jeden Termin eines Regeltermins („Ballmaschine für das Training am Dienstag“) oder für eine Gruppe in einem Zeitraum.
/// Zum Regeltermin gehören Zeiten und Gruppe schon; fällt er aus oder wird verlegt, zieht die Reservierung von selbst mit.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Inventarreservierung : BeendbarerArbeitsdatensatz
{
    public Guid InventarstueckId { get; set; }

    public Guid? RegelterminId { get; set; }

    public Guid? EinheitId { get; set; }

    public DateTimeOffset? Beginn { get; set; }

    public DateTimeOffset? Ende { get; set; }
}

public static class Inventarregeln
{
    /// <summary>So früh wird an die Rückgabe erinnert.</summary>
    public const int RueckgabeVorlaufTage = 3;

    public static string Nummer(int nummer) => $"INV-{nummer:0000}";

    /// <summary>Restwert bei gleichmäßiger Abschreibung nach Monaten, der Monat der Anschaffung zählt mit (⚑ prüfen). Ohne Nutzungsdauer der Anschaffungswert.</summary>
    public static int? RestwertCent(Inventarstueck s, DateOnly tag)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.AnschaffungCent is not { } wert || s.AngeschafftAm is not { } seit || s.Nutzungsjahre is not { } jahre)
        {
            return s.AnschaffungCent;
        }

        var (monate, dauer) = ((tag.Year - seit.Year) * 12 + tag.Month - seit.Month + 1, jahre * 12);
        return (int)((long)wert * Math.Clamp(dauer - monate, 0, dauer) / dauer);
    }

    /// <summary>Erste Überschneidung zweier Reihen von Zeiträumen.</summary>
    public static DateTime? Ueberschneidung(IEnumerable<(DateTime Von, DateTime Bis)> a, IReadOnlyCollection<(DateTime Von, DateTime Bis)> b) =>
        a.Where(x => b.Any(y => x.Von < y.Bis && y.Von < x.Bis)).Select(x => (DateTime?)x.Von).Min();
}
