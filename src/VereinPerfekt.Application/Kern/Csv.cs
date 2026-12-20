namespace VereinPerfekt.Application.Kern;

internal static class Csv
{
    /// <summary>Feld einer Liste mit Semikolon. Was Menschen frei eingeben, darf in der Tabellenkalkulation keine Formel werden.</summary>
    public static string Feld(string? wert)
    {
        var w = wert ?? string.Empty;
        w = w.Length > 0 && w[0] is ('=' or '+' or '-' or '@' or '\t') ? "'" + w : w;
        return w.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? $"\"{w.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : w;
    }
}
