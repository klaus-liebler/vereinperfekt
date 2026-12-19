using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Fundbuero;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>Löscht einmal täglich Name und Kontakt von Gästen aus abgelaufenen Verlustmeldungen (FA-2003).</summary>
public sealed partial class FundbueroAufraeumen(IServiceScopeFactory bereiche, ILogger<FundbueroAufraeumen> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                await using var bereich = bereiche.CreateAsyncScope();
                var anzahl = await bereich.ServiceProvider.GetRequiredService<FundbueroDienst>().GastdatenLoeschenAsync(stoppingToken);
                if (anzahl > 0)
                {
                    Geloescht(log, anzahl);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Fehler(log, e);
            }
        }
        while (await takt.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Fundbüro: Gastdaten aus {Anzahl} Verlustmeldungen gelöscht")]
    private static partial void Geloescht(ILogger log, int anzahl);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fundbüro: Aufräumen fehlgeschlagen")]
    private static partial void Fehler(ILogger log, Exception e);
}
