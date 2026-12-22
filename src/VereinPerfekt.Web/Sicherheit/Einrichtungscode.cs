using System.Security.Cryptography;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>
/// Schlüssel für die Ersteinrichtung (FA-228): Nur wer ihn aus dem Serverprotokoll (oder aus <c>Einrichtung:Code</c>) kennt, darf eine leere Datenbank
/// einrichten. So kann niemand, der die Adresse zufällig zuerst aufruft, sich zur Geschäftsführung machen.
/// </summary>
public sealed class Einrichtungscode(IConfiguration konfiguration)
{
    public string Code { get; } = konfiguration["Einrichtung:Code"] is { Length: >= 8 } c ? c : RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10);

    /// <summary>Solange kein Verein besteht; danach nie wieder (ohne Neustart).</summary>
    public bool Offen { get; set; }

    public bool Passt(string? eingabe) =>
        Offen && eingabe is not null && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(eingabe.Trim().ToUpperInvariant().Replace(" ", "", StringComparison.Ordinal)), System.Text.Encoding.UTF8.GetBytes(Code));
}
