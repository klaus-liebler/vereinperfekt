namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Direktlink zum Mitgliedsantrag (FA-211) für Website, QR-Code und Aushang.</summary>
public static class Antragslink
{
    public const string HinweisLokal =
        "Als öffentliche Adresse ist nur dieser Rechner eingetragen (Verein:OeffentlicheAdresse). Auf anderen Geräten führt der QR-Code ins Leere – bitte vor dem Drucken einstellen.";

    /// <summary>Öffentliche Adresse ohne Schrägstrich am Ende (<c>Verein:OeffentlicheAdresse</c>).</summary>
    public static string Server(IConfiguration konfiguration)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        return (konfiguration["Verein:OeffentlicheAdresse"] ?? "http://localhost:5310/").TrimEnd('/');
    }

    public static string Adresse(string server, string? abteilung) =>
        string.IsNullOrEmpty(abteilung) ? $"{server}/antrag" : $"{server}/antrag/{Uri.EscapeDataString(abteilung)}";

    /// <summary>Seite mit dem druckbaren Aushang (relativ zur Basisadresse).</summary>
    public static string Aushang(string? abteilung) =>
        "verwaltung/einbettung/aushang" + (string.IsNullOrEmpty(abteilung) ? "" : $"?abteilung={Uri.EscapeDataString(abteilung)}");

    public static bool NurLokal(string server) => !Uri.TryCreate(server, UriKind.Absolute, out var u) || u.IsLoopback;
}
