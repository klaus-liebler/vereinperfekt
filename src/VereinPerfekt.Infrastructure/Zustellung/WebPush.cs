using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Infrastructure.Zustellung;

/// <summary>
/// Web Push ohne Fremdbibliothek (Muster aus FraktionPerfekt): Verschlüsselung nach RFC 8291 (aes128gcm, RFC 8188), Absendernachweis nach
/// RFC 8292 (VAPID, JWT mit ES256). Der Push-Dienst des Browserherstellers sieht den Inhalt nicht.
/// </summary>
public static class WebPush
{
    private const int Datensatzlaenge = 4096;

    public static (string Oeffentlich, string Privat) SchluesselErzeugen()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ec.ExportParameters(true);
        return (Base64Url.EncodeToString(Bytes(p.Q)), Base64Url.EncodeToString(p.D));
    }

    /// <summary>Vollständiger Rumpf: salt(16) | Datensatzlänge(4) | 65 | öffentlicher Einmalschlüssel(65) | Chiffrat mit Prüfsumme.</summary>
    /// <param name="inhalt">Klartext.</param>
    /// <param name="geraet">Öffentlicher Schlüssel des Geräts (65 Byte).</param>
    /// <param name="auth">Gemeinsames Geheimnis mit dem Gerät (16 Byte).</param>
    /// <param name="salt">Nur für Tests mit festen Werten.</param>
    /// <param name="absender">Nur für Tests mit festen Werten; sonst ein Einmalschlüssel je Nachricht.</param>
    public static byte[] Verschluesseln(byte[] inhalt, byte[] geraet, byte[] auth, byte[]? salt = null, ECDiffieHellman? absender = null)
    {
        ArgumentNullException.ThrowIfNull(inhalt);
        ArgumentNullException.ThrowIfNull(geraet);
        salt ??= RandomNumberGenerator.GetBytes(16);
        using var einmal = absender is null ? ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256) : null;
        var ich = absender ?? einmal!;
        var ichOeffentlich = Bytes(ich.ExportParameters(false).Q);
        using var gegenueber = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = Punkt(geraet) });
        var gemeinsam = ich.DeriveRawSecretAgreement(gegenueber.PublicKey);

        byte[] info = [.. "WebPush: info\0"u8, .. geraet, .. ichOeffentlich];
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, gemeinsam, 32, auth, info);
        var schluessel = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

        byte[] klartext = [.. inhalt, 0x02];   // Trenner: letzter (einziger) Datensatz
        var chiffrat = new byte[klartext.Length];
        var pruefsumme = new byte[16];
        using (var aes = new AesGcm(schluessel, pruefsumme.Length))
        {
            aes.Encrypt(nonce, klartext, chiffrat, pruefsumme);
        }

        return [.. salt, 0, 0, Datensatzlaenge >> 8, Datensatzlaenge & 0xFF, 65, .. ichOeffentlich, .. chiffrat, .. pruefsumme];
    }

    /// <summary>Kopfzeile „Authorization“; der Nachweis gilt zwölf Stunden und nur für den Push-Dienst dieses Geräts.</summary>
    public static string Absendernachweis(Uri endpunkt, VapidSchluessel vapid, DateTimeOffset jetzt)
    {
        ArgumentNullException.ThrowIfNull(endpunkt);
        ArgumentNullException.ThrowIfNull(vapid);
        var kopf = Base64Url.EncodeToString("""{"typ":"JWT","alg":"ES256"}"""u8);
        var anspruch = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["aud"] = endpunkt.GetLeftPart(UriPartial.Authority), ["exp"] = jetzt.AddHours(12).ToUnixTimeSeconds(), ["sub"] = vapid.Kontakt,
        }));
        using var ec = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256, D = Base64Url.DecodeFromChars(vapid.Privat), Q = Punkt(Base64Url.DecodeFromChars(vapid.Oeffentlich)),
        });
        var signatur = ec.SignData(Encoding.ASCII.GetBytes($"{kopf}.{anspruch}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={kopf}.{anspruch}.{Base64Url.EncodeToString(signatur)}, k={vapid.Oeffentlich}";
    }

    private static byte[] Bytes(ECPoint q) => [0x04, .. q.X!, .. q.Y!];

    private static ECPoint Punkt(byte[] q) => new() { X = q[1..33], Y = q[33..65] };
}

/// <summary>Adapter für Mitteilungen aufs Handy (aktiv mit <c>Push:Art=WebPush</c>).</summary>
public sealed class WebPushZustellung(HttpClient http, VapidSchluessel vapid, TimeProvider zeit) : IZustellung
{
    /// <summary>So lange hebt der Push-Dienst die Mitteilung auf, wenn das Gerät aus ist.</summary>
    private static readonly TimeSpan Haltbarkeit = TimeSpan.FromDays(3);

    public string Name => "WebPush";

    public IReadOnlyList<Zustellweg> Wege => [Zustellweg.Push];

    public async Task<Zustellergebnis> ZustellenAsync(Postausgangseintrag eintrag, Pushabo? geraet, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(eintrag);
        ArgumentNullException.ThrowIfNull(geraet);
        if (!Pushregeln.ZulaessigerEndpunkt(geraet.Endpunkt))
        {
            return new(false, "kein zugelassener Push-Dienst", EmpfaengerWeg: true);
        }

        var ziel = new Uri(geraet.Endpunkt);
        var inhalt = JsonSerializer.SerializeToUtf8Bytes(new { titel = eintrag.Betreff, text = eintrag.Text, link = eintrag.Link });
        using var anfrage = new HttpRequestMessage(HttpMethod.Post, ziel)
        {
            Content = new ByteArrayContent(WebPush.Verschluesseln(inhalt, Base64Url.DecodeFromChars(geraet.P256dh), Base64Url.DecodeFromChars(geraet.Auth))),
        };
        anfrage.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        anfrage.Content.Headers.ContentEncoding.Add("aes128gcm");
        anfrage.Headers.TryAddWithoutValidation("Authorization", WebPush.Absendernachweis(ziel, vapid, zeit.GetUtcNow()));
        anfrage.Headers.Add("TTL", ((int)Haltbarkeit.TotalSeconds).ToString(CultureInfo.InvariantCulture));
        anfrage.Headers.Add("Urgency", "normal");
        using var antwort = await http.SendAsync(anfrage, abbruch);
        return antwort.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone
            ? new(false, "Gerät hat Mitteilungen abgeschaltet", EmpfaengerWeg: true)
            : new(antwort.IsSuccessStatusCode, antwort.IsSuccessStatusCode ? null : $"Push-Dienst antwortet {(int)antwort.StatusCode}");
    }
}

public static class WebPushRegistrierung
{
    /// <summary>
    /// Schaltet Web Push ein, wenn <c>Push:Art=WebPush</c> gesetzt ist (sonst Demo-Schutz: nur Mock). Das Schlüsselpaar wird einmal erzeugt und
    /// in <c>vapid.json</c> im Schlüsselordner abgelegt; geht es verloren, müssen alle Geräte neu angemeldet werden.
    /// </summary>
    /// <returns>Ob Web Push eingeschaltet ist.</returns>
    public static bool AddWebPush(this IServiceCollection dienste, IConfiguration konfiguration, string schluesselOrdner)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        if (!string.Equals(konfiguration["Push:Art"], "WebPush", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var kontakt = konfiguration["Push:Kontakt"];
        if (kontakt is null || !(kontakt.StartsWith("mailto:", StringComparison.Ordinal) || kontakt.StartsWith("https://", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Push:Kontakt fehlt: Die Push-Dienste verlangen eine Kontaktadresse des Betreibers (mailto:… oder https://…).");
        }

        var (oeffentlich, privat) = SchluesselLaden(Path.Combine(schluesselOrdner, "vapid.json"));
        var vapid = new VapidSchluessel(oeffentlich, privat, kontakt);
        dienste.AddSingleton(vapid);
        dienste.AddSingleton<IZustellung>(s => new WebPushZustellung(
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(15) }) { Timeout = TimeSpan.FromSeconds(15) },
            vapid, s.GetRequiredService<TimeProvider>()));
        return true;
    }

    private sealed record Schluesseldatei(string Oeffentlich, string Privat);

    private static (string Oeffentlich, string Privat) SchluesselLaden(string datei)
    {
        if (File.Exists(datei))
        {
            var s = JsonSerializer.Deserialize<Schluesseldatei>(File.ReadAllText(datei)) ?? throw new InvalidOperationException($"{datei} ist leer.");
            return (s.Oeffentlich, s.Privat);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(datei)!);
        var neu = WebPush.SchluesselErzeugen();
        var optionen = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            optionen.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var strom = new FileStream(datei, optionen);
        JsonSerializer.Serialize(strom, new Schluesseldatei(neu.Oeffentlich, neu.Privat));
        return neu;
    }
}
