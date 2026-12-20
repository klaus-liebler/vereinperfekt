using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Regie;
using VereinPerfekt.Domain.Regie;

namespace VereinPerfekt.Infrastructure.Medien;

/// <param name="Ab">Beginn eines Ausschnitts in Sekunden; ohne Angabe die ganze Datei.</param>
public sealed record Listenstueck(string Titel, Klangart Art, double? Ab = null, double? Laenge = null);

/// <summary>Eine Datei der Musikliste (<c>medien/musikliste.json</c>). Im Repository steht nur diese Angabe, nie die Musik selbst.</summary>
public sealed record Listendatei(string Datei, string Kuenstler, bool KiGeneriert, Uri Adresse, Uri Seite, Musiklizenz Lizenz, string Lizenzname, Uri Lizenztext, string Sha256, long Bytes,
    IReadOnlyList<Listenstueck> Stuecke)
{
    public string Urheber => KiGeneriert ? $"{Kuenstler}, KI-generiert" : Kuenstler;
}

/// <summary>Begleitdatei gleichen Namens zu einer eigenen Musikdatei, z. B. <c>einlauf.json</c> zu <c>einlauf.mp3</c>.</summary>
public sealed record Begleitangaben(string? Titel, string? Kuenstler, Klangart Art = Klangart.Musik, Musiklizenz Lizenz = Musiklizenz.Ungeklaert, string? Quelle = null, bool Gema = true);

/// <summary>Medienordner auf dem Server: <c>demo</c> füllt die Anwendung aus der Musikliste, <c>eigene</c> der Verein (FA-2611, FA-2612).</summary>
public sealed partial class Musiklager(string ordner, IReadOnlyList<Listendatei> liste, HttpClient http, ILogger<Musiklager> log) : IMedienordner, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly SemaphoreSlim nachsehen = new(0, 1);

    public string? Hinweis { get; private set; }

    public static IReadOnlyList<Listendatei> Lesen(string json) => JsonSerializer.Deserialize<List<Listendatei>>(json, Json) ?? [];

    public string? Pfad(string datei)
    {
        var wurzel = Path.GetFullPath(ordner) + Path.DirectorySeparatorChar;
        var pfad = Path.GetFullPath(Path.Combine(wurzel, datei));
        return pfad.StartsWith(wurzel, StringComparison.Ordinal) && File.Exists(pfad) ? pfad : null;
    }

    public void Nachsehen()
    {
        if (Hinweis is null || nachsehen.CurrentCount > 0)
        {
            return;
        }

        try
        {
            nachsehen.Release();
        }
        catch (SemaphoreFullException)
        {
            // ein anderes Pult war schneller
        }
    }

    /// <summary>Wartet, bis ein Pult nachfragt, längstens die angegebene Zeit.</summary>
    public Task WartenAsync(TimeSpan laengstens, CancellationToken abbruch) => nachsehen.WaitAsync(laengstens, abbruch);

    /// <summary>Holt fehlende Dateien und liefert, was danach da ist. Ein Fehler bei einer Datei hält die anderen nicht auf.</summary>
    public async Task<IReadOnlyList<Klangfund>> LadenAsync(CancellationToken abbruch = default)
    {
        if (liste.Count == 0)
        {
            return [];
        }

        var funde = new List<Klangfund>();
        var demo = Directory.CreateDirectory(Path.Combine(ordner, "demo")).FullName;
        var fehlt = false;
        foreach (var d in liste)
        {
            var ziel = Path.Combine(demo, Path.GetFileName(d.Datei));
            if (await HolenAsync(d, ziel, abbruch))
            {
                funde.AddRange(await StueckeAsync(d, ziel, abbruch));
            }
            else
            {
                fehlt = true;
            }
        }

        Hinweis = fehlt ? "Die Demo-Musik ist noch nicht auf dem Server. Bis dahin spielt das Pult seine eingebauten Stücke." : null;
        return funde;
    }

    private async Task<bool> HolenAsync(Listendatei d, string ziel, CancellationToken abbruch)
    {
        var teil = ziel + ".teil";
        try
        {
            if (File.Exists(ziel))
            {
                if (await StimmtAsync(ziel, d, abbruch))
                {
                    return true;
                }

                Abweichung(log, d.Datei);
                File.Delete(ziel);
            }

            if (d.Adresse.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException("Nur verschlüsselte Adressen (https) sind erlaubt.");
            }

            using var antwort = await http.GetAsync(d.Adresse, HttpCompletionOption.ResponseHeadersRead, abbruch);
            antwort.EnsureSuccessStatusCode();
            await using (var von = await antwort.Content.ReadAsStreamAsync(abbruch))
            await using (var nach = File.Create(teil))
            {
                var puffer = new byte[81920];
                var gelesen = 0L;
                for (int n; gelesen <= d.Bytes && (n = await von.ReadAsync(puffer, abbruch)) > 0; gelesen += n)   // mehr als angekündigt: aufhören, die Prüfung verwirft es
                {
                    await nach.WriteAsync(puffer.AsMemory(0, n), abbruch);
                }
            }

            if (!await StimmtAsync(teil, d, abbruch))
            {
                Abweichung(log, d.Datei);
                return false;
            }

            File.Move(teil, ziel, overwrite: true);
            Geladen(log, d.Datei);
            return true;
        }
        catch (Exception e) when (!abbruch.IsCancellationRequested)
        {
            NichtGeladen(log, d.Datei, e.Message);
            return false;
        }
        finally
        {
            File.Delete(teil);
        }
    }

    private static async Task<bool> StimmtAsync(string pfad, Listendatei d, CancellationToken abbruch)
    {
        if (new FileInfo(pfad).Length != d.Bytes)
        {
            return false;
        }

        await using var strom = File.OpenRead(pfad);
        return string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(strom, abbruch)), d.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<IReadOnlyList<Klangfund>> StueckeAsync(Listendatei d, string pfad, CancellationToken abbruch)
    {
        var funde = new List<Klangfund>();
        foreach (var s in d.Stuecke)
        {
            var angaben = new Klangangaben(s.Titel, s.Art, d.Urheber, d.Lizenz, d.Seite.AbsoluteUri, GemaPflichtig: true);
            if (s.Ab is not { } ab)
            {
                funde.Add(new(angaben, Klangformat.Mp3, $"demo/{Path.GetFileName(d.Datei)}", null));
            }
            else if (Mp3.Ausschnitt(await File.ReadAllBytesAsync(pfad, abbruch), ab, s.Laenge ?? 5) is { Length: > 0 } stueck)
            {
                funde.Add(new(angaben, Klangformat.Mp3, null, stueck));
            }
        }

        return funde;
    }

    /// <summary>Dateien, die der Verein in den Ordner <c>eigene</c> gelegt hat.</summary>
    public async Task<IReadOnlyList<Klangfund>> EigeneAsync(CancellationToken abbruch = default)
    {
        var funde = new List<Klangfund>();
        foreach (var pfad in Directory.CreateDirectory(Path.Combine(ordner, "eigene")).EnumerateFiles().Select(f => f.FullName).Order(StringComparer.Ordinal))
        {
            var kopf = new byte[12];
            await using (var strom = File.OpenRead(pfad))
            {
                await strom.ReadAtLeastAsync(kopf, kopf.Length, throwOnEndOfStream: false, abbruch);
            }

            if (Path.GetExtension(pfad).Equals(".json", StringComparison.OrdinalIgnoreCase) || Regieregeln.Format(kopf) is not { } format)
            {
                continue;
            }

            var b = await BegleitungAsync(Path.ChangeExtension(pfad, ".json"), abbruch);
            var lizenz = Regieregeln.Quellenmangel(b.Lizenz, b.Quelle) is null ? b.Lizenz : Musiklizenz.Ungeklaert;
            funde.Add(new(new(Kurz(b.Titel, Path.GetFileNameWithoutExtension(pfad)), b.Art, Kurz(b.Kuenstler, "unbekannt"), lizenz, string.IsNullOrWhiteSpace(b.Quelle) ? null : b.Quelle.Trim(), b.Gema),
                format, $"eigene/{Path.GetFileName(pfad)}", null));
        }

        return funde;

        static string Kurz(string? text, string sonst)
        {
            var t = string.IsNullOrWhiteSpace(text) ? sonst : text.Trim();
            return t.Length > 200 ? t[..200] : t;
        }
    }

    private async Task<Begleitangaben> BegleitungAsync(string pfad, CancellationToken abbruch)
    {
        try
        {
            return File.Exists(pfad) && JsonSerializer.Deserialize<Begleitangaben>(await File.ReadAllTextAsync(pfad, abbruch), Json) is { } b ? b : new(null, null);
        }
        catch (JsonException e)
        {
            Unlesbar(log, Path.GetFileName(pfad), e.Message);
            return new(null, null);
        }
    }

    public void Dispose()
    {
        nachsehen.Dispose();
        http.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo-Musik geladen: {Datei}")]
    private static partial void Geladen(ILogger log, string datei);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Demo-Musik verworfen, Prüfsumme oder Größe stimmt nicht: {Datei}")]
    private static partial void Abweichung(ILogger log, string datei);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Demo-Musik noch nicht geladen: {Datei} ({Warum})")]
    private static partial void NichtGeladen(ILogger log, string datei, string warum);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Begleitdatei nicht lesbar: {Datei} ({Warum})")]
    private static partial void Unlesbar(ILogger log, string datei, string warum);
}

/// <summary>Beim Start im Hintergrund: eigene Dateien übernehmen, Demo-Musik holen. Was fehlt, versucht es jede Stunde wieder oder wenn jemand ein Pult öffnet (höchstens alle fünf Minuten).</summary>
public sealed partial class Musiknachschub(Musiklager lager, IServiceScopeFactory bereiche, ILogger<Musiknachschub> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await UebernehmenAsync(await lager.EigeneAsync(stoppingToken), stoppingToken);   // ohne auf das Netz zu warten
                await UebernehmenAsync(await lager.LadenAsync(stoppingToken), stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                Fehler(log, e);
            }

            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
            await lager.WartenAsync(TimeSpan.FromMinutes(55), stoppingToken);
        }
    }

    private async Task UebernehmenAsync(IReadOnlyList<Klangfund> funde, CancellationToken abbruch)
    {
        if (funde.Count > 0)
        {
            await using var bereich = bereiche.CreateAsyncScope();
            await bereich.ServiceProvider.GetRequiredService<MusikDienst>().UebernehmenAsync(funde, abbruch);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Musik konnte nicht übernommen werden")]
    private static partial void Fehler(ILogger log, Exception e);
}

public static class MusikErweiterungen
{
    /// <param name="stammordner">Ordner der Anwendung mit <c>medien/musikliste.json</c>; relative Angaben zum Medienordner gelten von hier.</param>
    public static IServiceCollection AddMusik(this IServiceCollection dienste, IConfiguration konfiguration, string stammordner)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        var ordner = Path.Combine(stammordner, konfiguration["Speicher:Medien"] ?? "data/medien");
        var datei = Path.Combine(stammordner, "medien", "musikliste.json");
        var liste = (konfiguration.GetValue<bool?>("Medien:Demomusik") ?? true) && File.Exists(datei) ? Musiklager.Lesen(File.ReadAllText(datei)) : [];
        dienste.AddSingleton(s =>
        {
            var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(konfiguration["Medien:Kennung"] ?? "Vereinssoftware/1.0");   // Wikimedia bittet um eine Kennung mit Kontaktadresse und weist Abrufe ohne sie eher ab
            return new Musiklager(ordner, liste, http, s.GetRequiredService<ILogger<Musiklager>>());
        });
        dienste.AddSingleton<IMedienordner>(s => s.GetRequiredService<Musiklager>());
        dienste.AddScoped<MusikDienst>();
        return dienste.AddHostedService<Musiknachschub>();
    }
}
