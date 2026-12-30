using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Finanzen;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>Sieht alle zehn Minuten nach, ob begonnene Online-Zahlungen bezahlt oder abgebrochen sind (FA-313), und täglich, ob bezahlte erstattet oder zurückgebucht wurden (FA-323).</summary>
public sealed partial class Zahlungsabgleich(IServiceScopeFactory bereiche, ILogger<Zahlungsabgleich> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromMinutes(10));
        for (var runde = 0; await takt.WaitForNextTickAsync(stoppingToken); runde++)
        {
            await AusfuehrenAsync(d => d.AlleAbgleichenAsync(stoppingToken));
            if (runde % 144 == 0)
            {
                await AusfuehrenAsync(d => d.BezahlteAbgleichenAsync(stoppingToken));
            }
        }
    }

    private async Task AusfuehrenAsync(Func<OnlinezahlungsDienst, Task<int>> schritt)
    {
        try
        {
            await using var bereich = bereiche.CreateAsyncScope();
            await schritt(bereich.ServiceProvider.GetRequiredService<OnlinezahlungsDienst>());
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Fehler(log, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Abgleich der Online-Zahlungen fehlgeschlagen")]
    private static partial void Fehler(ILogger log, Exception e);
}
