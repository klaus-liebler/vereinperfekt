using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Infrastructure.Schutz;

/// <summary>
/// Feldverschlüsselung mit AES-256-GCM (FA-603, coreperfect WK-403/404). Ein Wert besteht aus Format (1 Byte), Schlüsselkennung (4), Nonce (12),
/// Prüfwert (16) und Geheimtext; Texte als Base64, Dateien binär. Verschlüsselt wird mit dem letzten Schlüssel, entschlüsselt mit dem, den die Kennung nennt; so
/// lassen sich Schlüssel wechseln, ohne alte Werte zu verlieren.
/// </summary>
public sealed class Feldschutz : IFeldschutz
{
    private const byte Format = 1;
    private const int Kennungslaenge = 4, Noncelaenge = 12, Pruefwertlaenge = 16, Kopf = 1 + Kennungslaenge + Noncelaenge + Pruefwertlaenge;

    private readonly List<(byte[] Kennung, byte[] Schluessel)> schluessel;

    /// <param name="hauptschluessel">Hauptschlüssel (je mindestens 32 Byte), der neueste zuletzt.</param>
    public Feldschutz(IReadOnlyCollection<byte[]> hauptschluessel)
    {
        ArgumentNullException.ThrowIfNull(hauptschluessel);
        if (hauptschluessel.Count == 0 || hauptschluessel.Any(h => h.Length < 32))
        {
            throw new InvalidOperationException("Der Feldschutz braucht mindestens einen Hauptschlüssel mit 32 Byte.");
        }

        schluessel = hauptschluessel.Select(h => (Ableiten(h, "Kennung", Kennungslaenge), Ableiten(h, "AES-256-GCM", 32))).ToList();
    }

    /// <summary>Länge des Anfangs, an dem <see cref="Kennt"/> den Schlüssel erkennt: 6 Zeichen Base64 enthalten Format und 28 Bit der Kennung.</summary>
    internal const int Anfang = 6;

    /// <summary>Ob ein Geheimtext, der so beginnt, mit einem der vorhandenen Hauptschlüssel entstanden ist.</summary>
    internal bool Kennt(string anfang) => schluessel.Exists(s => Convert.ToBase64String([Format, .. s.Kennung, 0])[..Anfang] == anfang);

    public string Verschluesseln(string klartext, string bindung) => Convert.ToBase64String(Verschluesseln(Encoding.UTF8.GetBytes(klartext), bindung));

    public string Entschluesseln(string geheimtext, string bindung)
    {
        ArgumentNullException.ThrowIfNull(geheimtext);
        var wert = new byte[geheimtext.Length];
        return Convert.TryFromBase64String(geheimtext, wert, out var laenge) ? Encoding.UTF8.GetString(Entschluesseln(wert[..laenge], bindung)) : throw Unlesbar();
    }

    public byte[] Verschluesseln(byte[] klartext, string bindung)
    {
        ArgumentNullException.ThrowIfNull(klartext);
        var (kennung, k) = schluessel[^1];
        var wert = new byte[Kopf + klartext.Length];
        wert[0] = Format;
        kennung.CopyTo(wert, 1);
        var nonce = wert.AsSpan(1 + Kennungslaenge, Noncelaenge);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(k, Pruefwertlaenge);
        aes.Encrypt(nonce, klartext, wert.AsSpan(Kopf), wert.AsSpan(1 + Kennungslaenge + Noncelaenge, Pruefwertlaenge), Encoding.UTF8.GetBytes(bindung));
        return wert;
    }

    public byte[] Entschluesseln(byte[] geheim, string bindung)
    {
        ArgumentNullException.ThrowIfNull(geheim);
        if (geheim.Length < Kopf || geheim[0] != Format)
        {
            throw Unlesbar();
        }

        var kennung = geheim[1..(1 + Kennungslaenge)];
        var k = schluessel.Where(s => s.Kennung.AsSpan().SequenceEqual(kennung)).Select(s => s.Schluessel).FirstOrDefault() ?? throw Unlesbar();
        var klartext = new byte[geheim.Length - Kopf];
        try
        {
            using var aes = new AesGcm(k, Pruefwertlaenge);
            aes.Decrypt(geheim.AsSpan(1 + Kennungslaenge, Noncelaenge), geheim.AsSpan(Kopf), geheim.AsSpan(1 + Kennungslaenge + Noncelaenge, Pruefwertlaenge),
                klartext, Encoding.UTF8.GetBytes(bindung));
        }
        catch (AuthenticationTagMismatchException)
        {
            throw Unlesbar();
        }

        return klartext;
    }

    private static byte[] Ableiten(byte[] hauptschluessel, string zweck, int laenge) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, hauptschluessel, laenge, info: Encoding.UTF8.GetBytes($"VereinPerfekt Feldschutz {zweck}"));

    private static FachlicherFehler Unlesbar() =>
        new("SCHUTZ_UNLESBAR", "Diese geschützte Angabe lässt sich nicht lesen. Bitte die Systemverwaltung informieren: Schlüssel fehlt oder Daten sind beschädigt.");
}

public static class FeldschutzRegistrierung
{
    private sealed record Feldschutzdatei(IReadOnlyList<string> Hauptschluessel);

    /// <summary>
    /// Liest die Hauptschlüssel aus <c>Feldschutz:Schluesseldatei</c> (Docker Secret oder systemd-Credential, WK-405). Ohne diese Einstellung
    /// entsteht beim ersten Start <c>feldschutz.json</c> im Schlüsselordner. Geht die Datei verloren, sind die geschützten Angaben verloren.
    /// </summary>
    public static IServiceCollection AddFeldschutz(this IServiceCollection dienste, IConfiguration konfiguration, string schluesselOrdner)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        var datei = konfiguration["Feldschutz:Schluesseldatei"] is { Length: > 0 } eigene
            ? File.Exists(eigene) ? eigene : throw new InvalidOperationException($"Feldschutz:Schluesseldatei fehlt: {eigene}")
            : Path.Combine(schluesselOrdner, "feldschutz.json");
        var inhalt = Schluesselablage.LadenOderErzeugen(datei, () => new Feldschutzdatei([Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))]));
        return dienste.AddSingleton<IFeldschutz>(new Feldschutz(inhalt.Hauptschluessel.Select(Convert.FromBase64String).ToList()));
    }
}
