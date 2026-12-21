using System.ComponentModel;
using Webkern.Suche;

namespace VereinPerfekt.Application.Veranstaltungen;

public enum Zeitwahl
{
    Kommende,
    Vergangene,
    Alle,
}

public enum Veranstaltungsstatus
{
    Geplant,
    [Description("abgesagt")]
    Abgesagt,
}

/// <summary>
/// Filter der Veranstaltungsliste (UC-1412). Gefiltert wird nach dem, was die Veranstaltung enthält (<paramref name="Programm"/>); eine Veranstaltung selbst
/// hat keine Art. Ein Zeitraum mit <paramref name="Von"/> oder <paramref name="Bis"/> geht <paramref name="Zeit"/> vor.
/// </summary>
public sealed record Veranstaltungsfilter(string? Suche = null, Zeitwahl Zeit = Zeitwahl.Kommende, DateOnly? Von = null, DateOnly? Bis = null, string? Programm = null, Guid? EinheitId = null, Veranstaltungsstatus? Status = null)
{
    /// <summary>Zahl der gesetzten Filter ohne den Suchtext.</summary>
    public int Aktiv => (Von is not null || Bis is not null || Zeit != Zeitwahl.Kommende ? 1 : 0) + (Programm is not null ? 1 : 0) + (EinheitId is not null ? 1 : 0) + (Status is not null ? 1 : 0);

    /// <summary>Kommende zuerst nach Nähe, vergangene die jüngste zuerst; beide zusammen: kommende, dann vergangene.</summary>
    public IReadOnlyList<Veranstaltungszeile> Anwenden(IEnumerable<Veranstaltungszeile> alle, DateOnly heute)
    {
        ArgumentNullException.ThrowIfNull(alle);
        var suche = new Suchanfrage(Suche);
        var passend = alle.Where(z => ImZeitraum(z.Datum, heute)
            && (Programm is null || z.Programm.Contains(Programm, StringComparer.OrdinalIgnoreCase))
            && (EinheitId is null || z.EinheitId == EinheitId)
            && (Status is null || z.Abgesagt == (Status == Veranstaltungsstatus.Abgesagt))
            && suche.Passt(z.Name, $"{z.Ort} {z.Einheit} {string.Join(' ', z.Programm)}")).ToList();
        return passend.Where(z => z.Datum >= heute).OrderBy(z => z.Datum).ThenBy(z => z.Beginn).Concat(passend.Where(z => z.Datum < heute).OrderByDescending(z => z.Datum)).ToList();
    }

    private bool ImZeitraum(DateOnly tag, DateOnly heute) => Von is null && Bis is null
        ? Zeit switch { Zeitwahl.Kommende => tag >= heute, Zeitwahl.Vergangene => tag < heute, _ => true }
        : (Von is null || tag >= Von) && (Bis is null || tag <= Bis);
}
