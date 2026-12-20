using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Finanzen;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>Sieht alle zehn Minuten nach, ob begonnene Online-Zahlungen bezahlt oder abgebrochen sind (FA-313).</summary>
public sealed partial class Zahlungsabgleich(IServiceScopeFactory bereiche, ILogger<Zahlungsabgleich> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromMinutes(10));
        while (await takt.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var bereich = bereiche.CreateAsyncScope();
                await bereich.ServiceProvider.GetRequiredService<OnlinezahlungsDienst>().AlleAbgleichenAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Fehler(log, e);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Abgleich der Online-Zahlungen fehlgeschlagen")]
    private static partial void Fehler(ILogger log, Exception e);
}
