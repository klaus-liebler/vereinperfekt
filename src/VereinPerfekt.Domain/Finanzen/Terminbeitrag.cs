using System.Globalization;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>
/// Beitrag je besuchtem Termin einer Gruppe, z. B. „Dirigentenabgabe“ oder Hallengeld (UC-311, FA-311), versioniert. Gilt je Quartal, es zählt der Stand
/// am ersten Tag. Braucht eine Grundlage in Satzung oder Beitragsordnung (⚑ prüfen).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Terminbeitrag : BitemporaleVersion
{
    /// <summary>Gruppe oder Abteilung, deren Termine zählen; zugleich die Kostenstelle der Einnahme.</summary>
    public Guid EinheitId { get; set; }

    public long BetragCent { get; set; }

    /// <summary>Wer am ersten Tag des Quartals jünger ist, zahlt nichts; 0 = alle zahlen.</summary>
    public int AbAlter { get; set; }

    /// <summary>Je Person und Kalendermonat; <c>null</c> = keiner.</summary>
    public long? MonatHoechstensCent { get; set; }

    /// <summary>Je Person und Kalenderjahr; <c>null</c> = keiner.</summary>
    public long? JahrHoechstensCent { get; set; }
}

/// <summary>Rechnet den Beitrag für besuchte Termine, ohne Datenbank.</summary>
public static class Terminbeitragsrechner
{
    /// <summary>So lang darf der Text einer Position sein.</summary>
    public const int TextHoechstens = 400;

    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    /// <param name="satz">Regel der Gruppe.</param>
    /// <param name="tage">Besuchte Termine eines Quartals; zwei am selben Tag zählen zweimal.</param>
    /// <param name="schonImJahrCent">Für andere Quartale desselben Jahres schon gefordert.</param>
    public static long Betrag(Terminbeitrag satz, IReadOnlyCollection<DateOnly> tage, long schonImJahrCent)
    {
        ArgumentNullException.ThrowIfNull(satz);
        ArgumentNullException.ThrowIfNull(tage);
        var summe = tage.GroupBy(t => (t.Year, t.Month)).Sum(m => Math.Min(m.Count() * satz.BetragCent, satz.MonatHoechstensCent ?? long.MaxValue));
        return Math.Max(0, Math.Min(summe, (satz.JahrHoechstensCent ?? long.MaxValue) - schonImJahrCent));
    }

    /// <summary>
    /// Text der Position mit allen Tagen, z. B. „Orchester: 3 Termine je 2,00 € (2., 9. Okt; 6. Nov)“. Er ist die Einzelaufstellung und bleibt, wenn die
    /// Anwesenheit nach ihrer Frist gelöscht ist. Passt er nicht in die Position, entfallen die Tage.
    /// </summary>
    public static string Text(string gruppe, Terminbeitrag satz, IReadOnlyCollection<DateOnly> tage, long betragCent)
    {
        ArgumentNullException.ThrowIfNull(gruppe);
        ArgumentNullException.ThrowIfNull(satz);
        ArgumentNullException.ThrowIfNull(tage);
        var anfang = $"{gruppe}: {tage.Count} {(tage.Count == 1 ? "Termin" : "Termine")} je {Geld.Text(satz.BetragCent)}";
        var ende = betragCent < tage.Count * satz.BetragCent ? ", Höchstbetrag erreicht" : string.Empty;
        var monate = string.Join("; ", tage.Order().GroupBy(t => (t.Year, t.Month))
            .Select(m => $"{string.Join(", ", m.Select(t => $"{t.Day}."))} {m.First().ToString("MMM", Deutsch)}"));
        var text = $"{anfang} ({monate}){ende}";
        text = text.Length <= TextHoechstens ? text : anfang + ende;
        return text.Length <= TextHoechstens ? text : text[^TextHoechstens..];
    }
}
