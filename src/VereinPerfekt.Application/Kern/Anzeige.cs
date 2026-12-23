using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text;
using CorePerfect.Suche;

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

/// <summary>Namen vergleichen und Schlüssel bilden: Kleinschreibung, ä = ae, ö = oe, ü = ue, ß = ss, Akzente entfernt. Zum Suchen dient <see cref="Suchanfrage"/> (FA-205).</summary>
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

    /// <summary>Derselbe Name in beliebiger Reihenfolge („Brinkmann, Mia“), höchstens ein Tippfehler je Wort.</summary>
    public static bool GleicherName(string a, string b)
    {
        var (x, y) = (Woerter(a), Woerter(b).ToList());
        return x.Count > 1 && x.Count == y.Count && x.All(w => y.FindIndex(v => v == w || (w.Length >= 4 && Unscharf.Abstand(v, w) <= 1)) is >= 0 and var i && Nimm(y, i));

        static bool Nimm(List<string> liste, int i)
        {
            liste.RemoveAt(i);
            return true;
        }
    }


}
