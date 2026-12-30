using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Fremdergebnisse;

/// <summary>Woher die Ergebnisse kommen. Automatisch nur über offizielle Schnittstellen (FA-1103), sonst fügt ein Mensch sie ein.</summary>
public enum Ergebnisquelle
{
    [Description("von Hand eingefügt")]
    Einfuegen,

    Challonge,
}

/// <summary>
/// Liga, Pokal oder Einzelwettbewerb einer Mannschaft (UC-1101), oder die Ergebnisse eines Auswärtsturniers (UC-1102). Beim Turnier stehen Mannschaft und Name schon an der
/// <see cref="Veranstaltungen.Veranstaltung"/>, deshalb ist genau eines von beiden gesetzt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Fremdwettbewerb : BeendbarerArbeitsdatensatz
{
    public Guid? EinheitId { get; set; }

    public Guid? VeranstaltungId { get; set; }

    /// <summary>Nur ohne Veranstaltung, z. B. „Kreisliga A, Saison 2026/27“.</summary>
    public string? Bezeichnung { get; set; }

    /// <summary>So heißt die eigene Mannschaft beim Veranstalter, z. B. „SC26 Greven II“.</summary>
    public string EigenerName { get; set; } = string.Empty;

    /// <summary>Öffentliche Seite mit Spielplan und Tabelle.</summary>
    public string? Adresse { get; set; }

    public Ergebnisquelle Quelle { get; set; }

    /// <summary>Kennung bei der Schnittstelle; leer beim Einfügen.</summary>
    public string? Kennung { get; set; }

    /// <summary>Platz der eigenen Mannschaft am Ende, von Hand eingetragen (FA-1003); ohne Angabe gilt die Tabelle.</summary>
    public int? Endplatz { get; set; }

    /// <summary>Von wie vielen Mannschaften; nur mit <see cref="Endplatz"/>.</summary>
    public int? Teilnehmende { get; set; }
}

/// <summary>Ein Spiel, wie es beim Veranstalter steht.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Fremdspiel : BeendbarerArbeitsdatensatz
{
    public Guid FremdwettbewerbId { get; set; }

    /// <summary>Leer bei einem Turnier ohne Tagesangabe.</summary>
    public DateOnly? Tag { get; set; }

    public TimeOnly? Beginn { get; set; }

    public string Heim { get; set; } = string.Empty;

    public string Gast { get; set; } = string.Empty;

    public int? PunkteHeim { get; set; }

    public int? PunkteGast { get; set; }
}

/// <summary>Ein Abruf oder Einfügen (FA-1105): Wann und durch wen steht im Vorgang, ein Fehler der Quelle hier.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Fremdstand : Ereignissatz
{
    public Guid FremdwettbewerbId { get; set; }

    public string? Fehler { get; set; }
}

/// <summary>Zeile der Tabelle aus einem Stand; nur Mannschaften, keine fremden Personen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Fremdtabellenzeile
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid FremdstandId { get; set; }

    public int Platz { get; set; }

    public string Mannschaft { get; set; } = string.Empty;

    public int? Spiele { get; set; }

    /// <summary>Punkte, wie die Quelle sie schreibt („18“, „18:4“).</summary>
    public string? Wertung { get; set; }
}

/// <summary>Platz eines eigenen Mitglieds in einem Einzelwettbewerb. Den Namen hat ein Mensch zugeordnet (FA-1104); andere Teilnehmende speichern wir nicht.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Einzelplatzierung : BeendbarerArbeitsdatensatz
{
    public Guid FremdwettbewerbId { get; set; }

    public Guid PersonId { get; set; }

    public int Platz { get; set; }

    public string? Wertung { get; set; }
}

public sealed record Gelesenesspiel(DateOnly? Tag, TimeOnly? Beginn, string Heim, string Gast, int? PunkteHeim, int? PunkteGast);

/// <param name="Name">Mannschaft oder Person.</param>
public sealed record Gelesenezeile(int Platz, string Name, int? Spiele, string? Wertung);

/// <param name="Unklar">Zeilen, die nicht zu deuten waren; ein Mensch sieht sie vor dem Übernehmen.</param>
public sealed record Gelesenes<T>(IReadOnlyList<T> Zeilen, IReadOnlyList<string> Unklar);

/// <summary>Liest Spielpläne und Tabellen, wie man sie von einer Ergebnisseite oder aus einer Tabellendatei kopiert. Immer gleiche Regeln, keine Vermutung über fehlende Angaben.</summary>
public static partial class Ergebnistext
{
    public const int HoechstensZeilen = 500;

    private const int Namenslaenge = 100;

    [GeneratedRegex(@"\b(\d{1,2})\.(\d{1,2})\.(\d{4}|\d{2})?(?!\d)")]
    private static partial Regex Datum();

    [GeneratedRegex(@"^[\s,;|]*(?:um\s+)?([01]?\d|2[0-3])[:.]([0-5]\d)(?:\s*Uhr)?\b(?!\s*[:]\s*\d)")]
    private static partial Regex Uhrzeit();

    [GeneratedRegex(@"(?<![\d:])(\d{1,3})\s*:\s*(\d{1,3})(?![\d:])[^\p{L}]*$")]
    private static partial Regex Ergebnis();

    [GeneratedRegex(@"\s+(?:[-–—]|gegen|vs\.?)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Trenner();

    [GeneratedRegex(@"^(?:mo|di|mi|do|fr|sa|so|mon|die|mit|don|fre|sam|son)[a-z]*\.?,?$", RegexOptions.IgnoreCase)]
    private static partial Regex Wochentag();

    [GeneratedRegex(@"^\s*(\d{1,3})\.?\s+(.*?\p{L}.*?)((?:\s+[+\-–±]?\d[\d:.,+/\-–]*)*)\s*$")]
    private static partial Regex Platzzeile();

    private static IEnumerable<string> Zeilen(string? text) =>
        (text ?? "").Split('\n').Select(z => z.Trim('\r', ' ', '\u00a0')).Where(z => z.Length > 0).Take(HoechstensZeilen);

    private static List<string> Zellen(string zeile) =>
        zeile.Split(zeile.Contains('\t', StringComparison.Ordinal) ? '\t' : ';').Select(z => z.Trim().Trim('"')).Where(z => z.Length > 0).ToList();

    private static bool MitBuchstaben(string s) => s.Any(char.IsLetter) && s.Length <= Namenslaenge;

    /// <param name="jahr">Für Daten ohne Jahr.</param>
    /// <param name="ohneTag">Beim Turnier darf der Tag fehlen.</param>
    public static Gelesenes<Gelesenesspiel> Spiele(string? text, int jahr, bool ohneTag)
    {
        var (spiele, unklar) = (new List<Gelesenesspiel>(), new List<string>());
        DateOnly? zuletzt = null;
        foreach (var zeile in Zeilen(text))
        {
            var rest = zeile;
            TimeOnly? beginn = null;
            var tagGenannt = false;
            if (Datum().Match(rest) is { Success: true } d && Tag(d, jahr) is { } tag)
            {
                (zuletzt, tagGenannt) = (tag, true);
                rest = rest[(d.Index + d.Length)..];
                if (Trim(rest).Length == 0)
                {
                    continue;   // Überschrift mit dem Spieltag
                }
            }

            // Eine Uhrzeit steht vor den Namen, ein Ergebnis dahinter
            if (Uhrzeit().Match(rest) is { Success: true } u)
            {
                beginn = new(int.Parse(u.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(u.Groups[2].Value, CultureInfo.InvariantCulture));
                rest = rest[(u.Index + u.Length)..];
            }

            int? heim = null, gast = null;
            if (Ergebnis().Match(rest) is { Success: true } e)
            {
                (heim, gast) = (int.Parse(e.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(e.Groups[2].Value, CultureInfo.InvariantCulture));
                rest = rest[..e.Index];
            }

            // Ohne Tag, Uhrzeit und Ergebnis ist es eine Überschrift
            var leer = !tagGenannt && beginn is null && heim is null && !(ohneTag && Zellen(zeile).Count == 1);
            if (leer || Namen(rest) is not var (a, b) || (zuletzt is null && !ohneTag))
            {
                unklar.Add(zeile);
                continue;
            }

            spiele.Add(new(zuletzt, beginn, a, b, heim, gast));
        }

        return new(spiele, unklar);
    }

    private static string Trim(string s) => s.Trim(' ', '\t', ',', ';', ':', '-', '–', '|');

    private static DateOnly? Tag(Match d, int jahr)
    {
        var j = d.Groups[3] is { Success: true } g ? int.Parse(g.Value, CultureInfo.InvariantCulture) : jahr;
        return DateOnly.TryParseExact($"{d.Groups[1].Value}.{d.Groups[2].Value}.{(j < 100 ? 2000 + j : j)}", "d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var tag) ? tag : null;
    }

    /// <summary>In einer Tabelle stehen Heim und Gast in den letzten beiden Zellen mit Buchstaben, sonst trennt sie ein Strich.</summary>
    private static (string Heim, string Gast)? Namen(string rest)
    {
        var zellen = Zellen(rest).Where(z => MitBuchstaben(z) && !Wochentag().IsMatch(z)).ToList();
        if (zellen.Count >= 2)
        {
            return (Trim(zellen[^2]), Trim(zellen[^1]));
        }

        return zellen.Count == 1 && Trenner().Split(zellen[0]) is [var a, var b] && MitBuchstaben(a) && MitBuchstaben(b) ? (Trim(a), Trim(b)) : null;
    }

    /// <summary>Platz, Name, weitere Zahlen. Die erste Zahl hinter dem Namen sind die Spiele, die letzte die Punkte.</summary>
    public static Gelesenes<Gelesenezeile> Tabelle(string? text)
    {
        var (zeilen, unklar) = (new List<Gelesenezeile>(), new List<string>());
        foreach (var zeile in Zeilen(text))
        {
            var zellen = Zellen(zeile);
            var platz = zellen.FindIndex(z => int.TryParse(z.TrimEnd('.'), NumberStyles.None, CultureInfo.InvariantCulture, out _));
            var name = platz < 0 ? -1 : zellen.FindIndex(platz + 1, MitBuchstaben);
            if (name > 0)
            {
                zeilen.Add(Zeile(zellen[platz], zellen[name], zellen.Skip(name + 1).Where(z => char.IsAsciiDigit(z[^1])).ToList()));
            }
            else if (zellen.Count == 1 && Platzzeile().Match(zeile) is { Success: true } m && m.Groups[2].Length <= Namenslaenge)
            {
                zeilen.Add(Zeile(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList()));
            }
            else
            {
                unklar.Add(zeile);
            }
        }

        return new(zeilen, unklar);

        static Gelesenezeile Zeile(string platz, string name, List<string> zahlen) =>
            new(int.Parse(platz.TrimEnd('.'), CultureInfo.InvariantCulture), name.Trim(),
                zahlen.Count > 1 && int.TryParse(zahlen[0], NumberStyles.None, CultureInfo.InvariantCulture, out var spiele) ? spiele : null, zahlen.Count > 0 && zahlen[^1].Length <= 20 ? zahlen[^1] : null);
    }

    /// <summary>
    /// Zu welchem bekannten Spiel eine gelesene Zeile gehört: gleiche Paarung am gleichen Tag, sonst gleiche Paarung ohne Ergebnis (verlegt). Im Turnier können zwei Mannschaften zweimal
    /// aufeinandertreffen, deshalb wird jedes bekannte Spiel höchstens einmal vergeben.
    /// </summary>
    public static IReadOnlyList<(Gelesenesspiel Neu, Fremdspiel? Bekannt)> Abgleichen(IReadOnlyList<Gelesenesspiel> neu, IReadOnlyList<Fremdspiel> bekannt)
    {
        ArgumentNullException.ThrowIfNull(neu);
        var frei = bekannt.ToList();
        var ergebnis = new (Gelesenesspiel Neu, Fremdspiel? Bekannt)[neu.Count];
        foreach (var gleicherTag in new[] { true, false })
        {
            for (var i = 0; i < neu.Count; i++)
            {
                var n = neu[i];
                ergebnis[i].Neu = n;
                if (ergebnis[i].Bekannt is null && frei.FirstOrDefault(f => f.Heim == n.Heim && f.Gast == n.Gast && (gleicherTag ? f.Tag == n.Tag : f.PunkteHeim is null)) is { } treffer)
                {
                    ergebnis[i].Bekannt = treffer;
                    frei.Remove(treffer);
                }
            }
        }

        return ergebnis;
    }
}
