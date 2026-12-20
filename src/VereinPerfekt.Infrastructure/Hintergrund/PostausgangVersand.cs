using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Kommunikation;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>Versendet den Postausgang im Takt (<c>Postausgang:TaktSekunden</c>, Vorgabe 30) über die eingetragenen Adapter.</summary>
public sealed partial class PostausgangVersand(IServiceScopeFactory bereiche, IConfiguration k, ILogger<PostausgangVersand> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, k.GetValue("Postausgang:TaktSekunden", 30))));
        do
        {
            try
            {
                await using var bereich = bereiche.CreateAsyncScope();
                var anzahl = 0;
                foreach (var adapter in bereich.ServiceProvider.GetServices<IZustellung>())
                {
                    anzahl += await bereich.ServiceProvider.GetRequiredService<Postausgang>().VersendenAsync(adapter, stoppingToken);
                }

                if (anzahl > 0)
                {
                    Versandt(log, anzahl);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Fehler(log, e);
            }
        }
        while (await takt.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Postausgang: {Anzahl} Zustellversuche")]
    private static partial void Versandt(ILogger log, int anzahl);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postausgang: Versanddurchlauf fehlgeschlagen")]
    private static partial void Fehler(ILogger log, Exception e);
}
