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
}
