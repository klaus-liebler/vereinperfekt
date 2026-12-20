using System.ComponentModel;

namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>Erlaubte Dateien zum Hochladen; die Beschreibung ist der MIME-Typ.</summary>
public enum Dateiformat
{
    [Description("application/pdf")]
    Pdf,
    [Description("image/jpeg")]
    Jpeg,
    [Description("image/png")]
    Png,
}

public static class Dateiformate
{
    /// <summary>Format nach dem Inhalt, nicht nach Dateiname oder Angabe des Browsers; <c>null</c> = nicht erlaubt.</summary>
    public static Dateiformat? Erkennen(ReadOnlySpan<byte> inhalt) =>
        inhalt.StartsWith("%PDF-"u8) ? Dateiformat.Pdf
        : inhalt.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? Dateiformat.Jpeg
        : inhalt.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? Dateiformat.Png
        : null;
}
