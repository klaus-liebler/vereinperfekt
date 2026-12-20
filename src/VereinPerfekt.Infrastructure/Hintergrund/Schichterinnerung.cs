using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Veranstaltungen;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>Erinnert Helferinnen und Helfer am Vortag an ihre Schicht (UC-1402); sieht stündlich nach, der Dienst schreibt nur tagsüber.</summary>
public sealed partial class Schichterinnerung(IServiceScopeFactory bereiche, ILogger<Schichterinnerung> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await using var bereich = bereiche.CreateAsyncScope();
                await bereich.ServiceProvider.GetRequiredService<SchichtDienst>().ErinnernAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Fehler(log, e);
            }
        }
        while (await takt.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Erinnerung an Schichten fehlgeschlagen")]
    private static partial void Fehler(ILogger log, Exception e);
}
