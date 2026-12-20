using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Laeufe;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>Vergibt bezahlten Startplätzen ihre Nummer und lässt Wartende nachrücken (UC-2304, FA-2307).</summary>
public sealed partial class Startplatzabgleich(IServiceScopeFactory bereiche, ILogger<Startplatzabgleich> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromMinutes(2));
        do
        {
            try
            {
                await using var bereich = bereiche.CreateAsyncScope();
                await bereich.ServiceProvider.GetRequiredService<LaufmeldeDienst>().AbgleichenAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Fehler(log, e);
            }
        }
        while (await takt.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Abgleich der Startplätze fehlgeschlagen")]
    private static partial void Fehler(ILogger log, Exception e);
}
