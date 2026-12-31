namespace VereinPerfekt.Domain.Veranstaltungen;

/// <summary>
/// Teil einer Veranstaltung mit eigenem Tag: Programmpunkt, Turnier, Lauf, Versammlung, Kartenverkauf, Schicht (FA-1420). Eine
/// <see cref="Auswaerts.Auswaertsteilnahme"/> gehört nicht dazu, sie umfasst die ganze Fahrt.
/// </summary>
public interface ITagespunkt
{
    Guid VeranstaltungId { get; }

    /// <summary>Tage nach dem ersten Tag der Veranstaltung, 0 = erster Tag. Nur Schichten liegen auch außerhalb (Aufbau, Abbau).</summary>
    int Tagversatz { get; }

    /// <summary>Leer = Ort der Veranstaltung.</summary>
    string? Ort { get; }
}

/// <summary>Zeitraum einer Veranstaltung als Text, überall gleich.</summary>
public static class Veranstaltungstage
{
    /// <summary>So lange darf eine Veranstaltung dauern (Ferienlager, Festspielwochen).</summary>
    public const int Hoechstens = 31;

    /// <summary>„05.02.2027“, „05.–07.02.2027“, „30.01.–01.02.2027“ oder „31.12.2026–02.01.2027“.</summary>
    public static string Text(DateOnly von, DateOnly bis) =>
        von == bis ? $"{von:dd.MM.yyyy}"
        : von.Year != bis.Year ? $"{von:dd.MM.yyyy}–{bis:dd.MM.yyyy}"
        : von.Month != bis.Month ? $"{von:dd.MM.}–{bis:dd.MM.yyyy}"
        : $"{von:dd.}–{bis:dd.MM.yyyy}";

    /// <summary>Für Sätze: „am 05.02.2027“ oder „vom 05.02. bis 07.02.2027“.</summary>
    public static string Satz(DateOnly von, DateOnly bis) =>
        von == bis ? $"am {von:dd.MM.yyyy}" : von.Year == bis.Year ? $"vom {von:dd.MM.} bis {bis:dd.MM.yyyy}" : $"vom {von:dd.MM.yyyy} bis {bis:dd.MM.yyyy}";

    public static string Zeitraum(this Veranstaltung v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return Text(v.ErsterTag, v.LetzterTag);
    }

    public static string ImSatz(this Veranstaltung v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return Satz(v.ErsterTag, v.LetzterTag);
    }
}
