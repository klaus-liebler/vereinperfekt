using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Karten;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Application.Shop;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>
/// Jede Minute: bezahlte Karten ausstellen und unbezahlte Plätze und Waren nach ihrer Frist freigeben (UC-1507, FA-2503), bezahlten Startplätzen ihre Nummer geben und
/// Wartende nachrücken lassen (UC-2304, FA-2307).
/// </summary>
public sealed partial class Platzabgleich(IServiceScopeFactory bereiche, ILogger<Platzabgleich> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            await AusfuehrenAsync("Karten", d => d.GetRequiredService<KartenkaufDienst>().AbgleichenAsync(stoppingToken));
            await AusfuehrenAsync("Vereinsshop", d => d.GetRequiredService<ShopkaufDienst>().AbgleichenAsync(stoppingToken));
            await AusfuehrenAsync("Startplätze", d => d.GetRequiredService<LaufmeldeDienst>().AbgleichenAsync(stoppingToken));
        }
        while (await takt.WaitForNextTickAsync(stoppingToken));
    }

    private async Task AusfuehrenAsync(string was, Func<IServiceProvider, Task> aufgabe)
    {
        try
        {
            await using var bereich = bereiche.CreateAsyncScope();
            await aufgabe(bereich.ServiceProvider);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Fehler(log, was, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Abgleich fehlgeschlagen: {Was}")]
    private static partial void Fehler(ILogger log, string was, Exception e);
}
