using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Veranstaltungen;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>Erinnert am Vortag an die Schicht (UC-1402) und kurz vorher an die Rückgabe von Geliehenem (UC-1602), mahnt überfällige Aufgaben an (UC-1801), schließt Umfragen ab (UC-407), sagt bei Abwesenheit neue Termine ab und fragt die nächste Vertretung (UC-709), lädt zu Proben ein und erinnert an offene Antworten (UC-710), erinnert an Umläufe, Nachweise, Pflichtstunden und Auswärtsfahrten und ruft Fremdergebnisse ab (UC-1101); sieht stündlich nach, die Dienste schreiben nur tagsüber.</summary>
public sealed partial class Erinnerungen(IServiceScopeFactory bereiche, ILogger<Erinnerungen> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            await AusfuehrenAsync("Schichten", d => d.GetRequiredService<SchichtDienst>().ErinnernAsync(stoppingToken));
            await AusfuehrenAsync("Ausleihen", d => d.GetRequiredService<AusleiheDienst>().ErinnernAsync(stoppingToken));
            await AusfuehrenAsync("Absagen bei Abwesenheit", d => d.GetRequiredService<Application.Termine.AbwesenheitDienst>().NachtraeglichAbsagenAsync(stoppingToken));
            await AusfuehrenAsync("Vertretungen", d => d.GetRequiredService<Application.Termine.VertretungDienst>().WeiterfragenAsync(stoppingToken));
            await AusfuehrenAsync("Einladungen zu Terminen", d => d.GetRequiredService<Application.Termine.ZusagenDienst>().LaufAsync(stoppingToken));
            await AusfuehrenAsync("Überfällige Aufgaben", d => d.GetRequiredService<AufgabenDienst>().VerzugMeldenAsync(stoppingToken));
            await AusfuehrenAsync("Umfragen", d => d.GetRequiredService<Application.Umfragen.UmfrageDienst>().AbschliessenUndErinnernAsync(stoppingToken));
            await AusfuehrenAsync("Formulare", d => d.GetRequiredService<Application.Formulare.FormularDienst>().ErinnernAsync(stoppingToken));
            await AusfuehrenAsync("Umläufe", d => d.GetRequiredService<Application.Kommunikation.FristerinnerungsDienst>().UmlaeufeAsync(stoppingToken));
            await AusfuehrenAsync("Nachweise für Ermäßigungen", d => d.GetRequiredService<Application.Kommunikation.FristerinnerungsDienst>().NachweiseAsync(stoppingToken));
            await AusfuehrenAsync("Pflichtstunden", d => d.GetRequiredService<Application.Kommunikation.FristerinnerungsDienst>().PflichtstundenAsync(stoppingToken));
            await AusfuehrenAsync("Auswärtsfahrten", d => d.GetRequiredService<Application.Kommunikation.FristerinnerungsDienst>().FahrtenAsync(stoppingToken));
            await AusfuehrenAsync("Fremdergebnisse", d => d.GetRequiredService<Application.Fremdergebnisse.FremdergebnisDienst>().FaelligeAbrufenAsync(stoppingToken));
        }
        while (await takt.WaitForNextTickAsync(stoppingToken));
    }

    private async Task AusfuehrenAsync(string was, Func<IServiceProvider, Task<int>> schritt)
    {
        try
        {
            await using var bereich = bereiche.CreateAsyncScope();
            await schritt(bereich.ServiceProvider);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Fehler(log, was, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Regelmäßige Aufgabe fehlgeschlagen: {Was}")]
    private static partial void Fehler(ILogger log, string was, Exception e);
}
