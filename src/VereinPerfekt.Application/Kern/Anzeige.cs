using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace VereinPerfekt.Application.Kern;

/// <summary>Anzeigetext einer Aufzählung aus <see cref="DescriptionAttribute"/>, sonst der Name.</summary>
public static class Anzeige
{
    public static string Text(Enum wert)
    {
        ArgumentNullException.ThrowIfNull(wert);
        var feld = wert.GetType().GetField(wert.ToString());
        return feld?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? wert.ToString();
    }
}

/// <summary>Fehlertolerante Suche, einfache Form (FA-205): Kleinschreibung, ä = ae, ö = oe, ü = ue, ß = ss, Akzente entfernt.</summary>
public static class Suchtext
{
    public static string Normalisieren(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var s = text.Trim().ToLower(CultureInfo.GetCultureInfo("de-DE"))
            .Replace("ä", "ae", StringComparison.Ordinal).Replace("ö", "oe", StringComparison.Ordinal)
            .Replace("ü", "ue", StringComparison.Ordinal).Replace("ß", "ss", StringComparison.Ordinal);
        var zerlegt = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(zerlegt.Length);
        foreach (var c in zerlegt.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
        {
            sb.Append(c);
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static IReadOnlyList<string> Woerter(string text) =>
        Normalisieren(text).Split([' ', ',', '.', '-', '/', '(', ')', '\'', '"', '„', '“'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Jedes gesuchte Wort kommt vor: als Wortanfang, ab drei Zeichen als Teil, ab vier Zeichen mit einem Tippfehler, ab acht mit zweien.</summary>
    public static bool Passt(string suche, string text)
    {
        var worte = Woerter(text);
        return Woerter(suche) is { Count: > 0 } gesucht && gesucht.All(s => worte.Any(w => Wort(s, w)));
    }

    /// <summary>
    /// 0 = passt nicht, sonst bis 100: alle Wörter am Wortanfang im Titel, als Teil im Titel, im weiteren Text, zuletzt mit Tippfehler
    /// (nur im Titel, sonst findet jede Suche zu viel).
    /// </summary>
    public static int Bewerten(string suche, string titel, string? weiteres)
    {
        var (gesucht, t) = (Woerter(suche), Woerter(titel));
        if (gesucht.Count == 0)
        {
            return 0;
        }

        bool Anfang(string s) => t.Any(w => w.StartsWith(s, StringComparison.Ordinal));
        if (gesucht.All(Anfang))
        {
            return t.Count > 0 && t[0].StartsWith(gesucht[0], StringComparison.Ordinal) ? 100 : 90;
        }

        static bool Genau(string s, string w) => w.StartsWith(s, StringComparison.Ordinal) || (s.Length >= 3 && w.Contains(s, StringComparison.Ordinal));
        if (gesucht.All(s => t.Any(w => Genau(s, w))))
        {
            return 75;
        }

        var alles = t.Concat(Woerter(weiteres ?? string.Empty)).ToList();
        return gesucht.All(s => alles.Any(w => Genau(s, w))) ? 60 : gesucht.All(s => t.Any(w => Wort(s, w))) ? 40 : 0;
    }

    private static bool Wort(string s, string w) =>
        w.StartsWith(s, StringComparison.Ordinal) || (s.Length >= 3 && w.Contains(s, StringComparison.Ordinal)) || (s.Length >= 4 && Abstand(s, w) <= (s.Length >= 8 ? 2 : 1));

    /// <summary>Derselbe Name in beliebiger Reihenfolge („Brinkmann, Mia“), höchstens ein Tippfehler je Wort.</summary>
    public static bool GleicherName(string a, string b)
    {
        var (x, y) = (Woerter(a), Woerter(b).ToList());
        return x.Count > 1 && x.Count == y.Count && x.All(w => y.FindIndex(v => v == w || (w.Length >= 4 && Abstand(v, w) <= 1)) is >= 0 and var i && Nimm(y, i));

        static bool Nimm(List<string> liste, int i)
        {
            liste.RemoveAt(i);
            return true;
        }
    }

    /// <summary>Einfügen, Löschen, Ersetzen und Vertauschen von Nachbarn zählen je eins.</summary>
    public static int Abstand(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (Math.Abs(a.Length - b.Length) > 2)
        {
            return 3;   // genauer braucht es niemand
        }

        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            for (var j = 0; j <= b.Length; j++)
            {
                d[i, j] = i == 0 ? j : j == 0 ? i : Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }
}
