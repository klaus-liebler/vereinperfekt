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
/// oder gesperrt ist, sagen <see cref="Ausleihe"/> und <see cref="Mangel"/>. Beendet = ausgemustert, der Grund steht im Vorgang.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Inventarstueck : BeendbarerArbeitsdatensatz
{
    /// <summary>Fortlaufend und nie neu vergeben; steht auf dem Etikett.</summary>
    public int Nummer { get; set; }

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

/// <summary>Gemeldeter Schaden oder fehlendes Teil (UC-1603). Beendet = behoben.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Mangel : BeendbarerArbeitsdatensatz
{
    public Guid InventarstueckId { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Bis zur Reparatur nicht benutzen und nicht ausgeben.</summary>
    public bool Gesperrt { get; set; }
}

/// <summary>Wiederkehrende Wartung oder Prüfung (UC-1604), z. B. Elektroprüfung alle 24 Monate. Wann die nächste fällig ist, wird gerechnet.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Prueffrist : BeendbarerArbeitsdatensatz
{
    public Guid InventarstueckId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Monate { get; set; }

    /// <summary>Fällig, solange noch keine Prüfung eingetragen ist.</summary>
    public DateOnly ErstesMal { get; set; }
}

/// <summary>Durchgeführte Prüfung; wer sie gemacht hat und was auffiel, steht als Grund im Vorgang.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Inventarpruefung : Ereignissatz
{
    public Guid PrueffristId { get; set; }

    public DateOnly GeprueftAm { get; set; }

    public bool Bestanden { get; set; }
}

public static class Inventarregeln
{
    /// <summary>So früh steht eine Prüfung unter „Zu tun“.</summary>
    public const int PruefungVorlaufTage = 30;

    /// <summary>So früh wird an die Rückgabe erinnert.</summary>
    public const int RueckgabeVorlaufTage = 3;

    public static string Nummer(int nummer) => $"INV-{nummer:0000}";

    /// <summary>Nach der letzten bestandenen Prüfung; eine nicht bestandene verlängert nichts.</summary>
    public static DateOnly Faellig(Prueffrist frist, IEnumerable<Inventarpruefung> pruefungen)
    {
        ArgumentNullException.ThrowIfNull(frist);
        return pruefungen.Where(p => p.PrueffristId == frist.Id && p.Bestanden).Select(p => (DateOnly?)p.GeprueftAm).Max() is { } letzte ? letzte.AddMonths(frist.Monate) : frist.ErstesMal;
    }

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
