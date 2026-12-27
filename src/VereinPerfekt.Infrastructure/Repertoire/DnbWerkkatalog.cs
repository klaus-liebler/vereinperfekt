using CorePerfect.Kataloge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Repertoire;

namespace VereinPerfekt.Infrastructure.Repertoire;

/// <summary>Katalog der Deutschen Nationalbibliothek (FA-2714); Abfrage und Auswertung stehen in coreperfect.</summary>
public sealed partial class DnbWerkkatalog(HttpClient http, ILogger<DnbWerkkatalog> log) : IWerkkatalog
{
    private readonly DnbKatalog katalog = new(http);

    public string Name => "Deutsche Nationalbibliothek";

    public async Task<IReadOnlyList<Katalogtreffer>> SuchenAsync(Katalogbestand bestand, string titel, string? urheber, CancellationToken abbruch = default)
    {
        try
        {
            return await katalog.SuchenAsync(bestand, titel, urheber, abbruch);
        }
        catch (KatalogException e)
        {
            Gescheitert(log, e);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Katalog der DNB: Abruf gescheitert")]
    private static partial void Gescheitert(ILogger log, Exception e);
}

public static class DnbRegistrierung
{
    /// <summary>Schaltet den Katalog mit <c>Katalog:Dnb=true</c> ein (WK-107: ausgehende Verbindungen nur nach Einrichtung).</summary>
    /// <returns>Ob er eingeschaltet ist.</returns>
    public static bool AddDnbKatalog(this IServiceCollection dienste, IConfiguration konfiguration)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        if (!string.Equals(konfiguration["Katalog:Dnb"], "true", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        dienste.AddSingleton<IWerkkatalog>(s =>
        {
            var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(15) }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 10_000_000 };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Werkkatalog/1.0");   // allgemeiner Name, ohne Verein und Kontaktadresse
            return new DnbWerkkatalog(http, s.GetRequiredService<ILogger<DnbWerkkatalog>>());
        });
        return true;
    }
}
