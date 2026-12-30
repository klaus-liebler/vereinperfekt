using System.Globalization;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Laeufe;

/// <summary>Was für Platz und Wertung zählt.</summary>
public sealed record Wertungszeile(Guid StartId, Laufwertung Wertung, Startart Startart, int Geburtsjahr, Zielstand? Stand, int? ZeitMs);

/// <param name="Gesamt">Platz in der Wertung (Frauen, Männer, offen; Rollstuhl und Handbike eigen).</param>
/// <param name="Klasse">Platz in der Altersklasse.</param>
public sealed record Laufplatz(int Gesamt, int Klasse);

/// <summary>Altersklassen, Plätze, Zeiten und Preise eines Laufs (FA-2302, FA-2304). Rein gerechnet, nichts davon wird gespeichert.</summary>
public static class Laufregeln
{
    /// <summary>Vorgabe für den Takt der Live-Seite in Sekunden.</summary>
    public const int TaktVorgabe = 30;

    public const int VolljaehrigAb = 18;

    /// <summary>Altersklassen rechnen nach Kalenderjahren: Es zählt das Alter, das jemand im Jahr des Laufs erreicht.</summary>
    public static int Alter(int geburtsjahr, int jahr) => jahr - geburtsjahr;

    /// <summary>
    /// Wer im Jahr des Laufs 18 wird, kann am Lauftag noch minderjährig sein; gefragt ist nur das Geburtsjahr, also zählt im Zweifel minderjährig.
    /// </summary>
    public static bool KannMinderjaehrigSein(int geburtsjahr, int jahr) => Alter(geburtsjahr, jahr) <= VolljaehrigAb;

    /// <summary>Kinder bekommen öffentlich nie einen Platz, auch nicht in einem Wettbewerb für alle (Q-21; Grenze wie bei Turnieren).</summary>
    public static bool PlatzOeffentlich(bool ranglisteOeffentlich, int geburtsjahr, int jahr) => ranglisteOeffentlich && Alter(geburtsjahr, jahr) > Liveregeln.OhneRanglisteBisAlter;

    /// <summary>
    /// Altersklasse nach dem Muster der Deutschen Leichtathletik-Ordnung (⚑ prüfen): U8 bis U20 in Zweijahresschritten, Hauptklasse 20 bis 29, danach
    /// alle fünf Jahre bis 85. Rollstuhl und Handbike bleiben eine Klasse, sonst stünden viele allein.
    /// </summary>
    public static string Klasse(Laufwertung wertung, Startart art, int geburtsjahr, int jahr)
    {
        var kurz = wertung switch { Laufwertung.Frauen => "W", Laufwertung.Maenner => "M", _ => "X" };
        if (art != Startart.ZuFuss)
        {
            return $"{(art == Startart.Rollstuhl ? "Rollstuhl" : "Handbike")} {kurz}";
        }

        var alter = Alter(geburtsjahr, jahr);
        return alter switch
        {
            < 8 => $"{kurz}U8",
            < 20 => $"{kurz}U{(alter / 2 * 2) + 2}",
            < 30 => $"{kurz}HK",
            _ => $"{kurz}{Math.Min(alter / 5 * 5, 85)}",
        };
    }

    /// <summary>Gleiche Zeit, gleicher Platz; danach bleibt ein Platz frei. Ohne Zeit kein Platz.</summary>
    public static IReadOnlyDictionary<Guid, Laufplatz> Plaetze(IEnumerable<Wertungszeile> zeilen, int jahr)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        var imZiel = zeilen.Where(z => z is { Stand: Zielstand.ImZiel, ZeitMs: not null }).ToList();
        var gesamt = Raenge(imZiel, z => $"{z.Startart}|{z.Wertung}");
        var klasse = Raenge(imZiel, z => Klasse(z.Wertung, z.Startart, z.Geburtsjahr, jahr));
        return imZiel.ToDictionary(z => z.StartId, z => new Laufplatz(gesamt[z.StartId], klasse[z.StartId]));
    }

    private static Dictionary<Guid, int> Raenge(List<Wertungszeile> zeilen, Func<Wertungszeile, string> gruppe)
    {
        var ergebnis = new Dictionary<Guid, int>();
        foreach (var g in zeilen.GroupBy(gruppe))
        {
            var (platz, zuletzt) = (0, -1);
            foreach (var (z, i) in g.OrderBy(z => z.ZeitMs).Select((z, i) => (z, i)))
            {
                (platz, zuletzt) = z.ZeitMs == zuletzt ? (platz, zuletzt) : (i + 1, z.ZeitMs!.Value);
                ergebnis[z.StartId] = platz;
            }
        }

        return ergebnis;
    }

    /// <summary>Der günstigste passende Preis; ohne passenden <c>null</c>, wenn es nur Preise gibt, die nicht (mehr) gelten.</summary>
    /// <param name="preise">Preise des Wettbewerbs.</param>
    /// <param name="tag">Tag der Anmeldung.</param>
    /// <param name="geburtsjahr">Wer startet.</param>
    /// <param name="laufjahr">Jahr des Laufs.</param>
    /// <param name="belegt">So viele Startplätze waren vorher schon belegt; zählt für Preise mit Kontingent.</param>
    public static int? Preis(IReadOnlyCollection<Startpreis> preise, DateOnly tag, int geburtsjahr, int laufjahr, int belegt = 0)
    {
        ArgumentNullException.ThrowIfNull(preise);
        return preise.Count == 0 ? 0
            : preise.Where(p => (p.Bis is null || tag <= p.Bis) && (p.BisAlter is null || Alter(geburtsjahr, laufjahr) <= p.BisAlter) && (p.Kontingent is null || belegt < p.Kontingent)).Min(p => (int?)p.BetragCent);
    }

    /// <summary>Preis nach Abzug des Rabatts, nie unter null; Bruchteile eines Cents gehen zugunsten der Teilnehmenden.</summary>
    public static int Rabattiert(int cent, Laufrabatt? rabatt) =>
        rabatt is null ? cent : Math.Max(0, cent - (rabatt.Prozent is { } p ? (int)Math.Ceiling(cent * (decimal)p / 100) : rabatt.BetragCent ?? 0));

    /// <summary>„42:07“ oder „1:02:33“, Zehntel nur auf Wunsch; Laufzeiten werden auf die volle Sekunde aufgerundet (⚑ prüfen).</summary>
    public static string Zeit(int ms)
    {
        var s = (ms + 999) / 1000;
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    /// <summary>Liest „42:07“, „1:02:33“ und „42:07,4“; sonst <c>null</c>.</summary>
    public static int? ZeitLesen(string? text)
    {
        var teile = (text ?? string.Empty).Trim().Replace(',', '.').Split(':');
        if (teile.Length is < 2 or > 3 || !decimal.TryParse(teile[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var sekunden) || sekunden >= 60)
        {
            return null;
        }

        var ganze = new List<int>();
        foreach (var t in teile[..^1])
        {
            if (!int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var z))
            {
                return null;
            }

            ganze.Add(z);
        }

        if ((ganze.Count == 2 && ganze[1] > 59) || ganze[0] > 999)
        {
            return null;
        }

        var minuten = ganze.Count == 2 ? (ganze[0] * 60) + ganze[1] : ganze[0];
        var ms = (minuten * 60_000L) + (long)(sekunden * 1000);
        return ms is > 0 and < 48 * 3_600_000L ? (int)ms : null;
    }
}
