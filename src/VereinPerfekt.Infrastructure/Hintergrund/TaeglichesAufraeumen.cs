using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Fundbuero;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Turniere;

namespace VereinPerfekt.Infrastructure.Hintergrund;

/// <summary>
/// Löscht einmal täglich abgelaufene Personendaten: Name und Kontakt von Gästen in Verlustmeldungen (FA-2003), Kader vergangener
/// Turniere (FA-809), deren Adressen für Monitore und Felder (FA-901), Nachrichten an Gruppen samt Lesebestätigungen (FA-404), Rundschreiben samt Bildern (FA-407), das Zugriffsprotokoll der Teilhabeprofile (FA-603) und
/// Anwesenheit samt Rückmeldungen (FA-703) Gäste bei Training und Proben (UC-206) und Bestellungen von Gästen (FA-2301, FA-1505), zurückgegebene Ausleihen (UC-1602), vergangene Raumreservierungen (UC-708) und Fotos erledigter Mängel (UC-1603), Gelöschtes aus der Ablage (UC-1803), alte Umfragen (UC-407), Stimmzettel geheimer Abstimmungen (FA-1202), entschiedene Mitgliedsanträge (FA-223) und Ehemalige nach Ankündigung (FA-224). Scheitert ein Schritt, laufen die anderen trotzdem.
/// </summary>
public sealed partial class TaeglichesAufraeumen(IServiceScopeFactory bereiche, ILogger<TaeglichesAufraeumen> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            await AusfuehrenAsync("Gastdaten im Fundbüro", d => d.GetRequiredService<FundbueroDienst>().GastdatenLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Kaderdaten", d => d.GetRequiredService<MeldeDienst>().KaderdatenLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Turnieradressen", d => d.GetRequiredService<AdressenDienst>().AufraeumenAsync(stoppingToken));
            await AusfuehrenAsync("Nachrichten", d => d.GetRequiredService<NachrichtenDienst>().AbgelaufeneLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Vermerke über Erinnerungen", d => d.GetRequiredService<FristerinnerungsDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Rundschreiben", d => d.GetRequiredService<RundschreibenDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Zugriffsprotokoll Teilhabe", d => d.GetRequiredService<TeilhabeDienst>().AlteZugriffeLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Anwesenheit", d => d.GetRequiredService<AnwesenheitDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Gäste", d => d.GetRequiredService<GastDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Bestellungen von Gästen", d => d.GetRequiredService<BestellDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Ausleihen", d => d.GetRequiredService<Application.Inventar.AusleiheDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Raumreservierungen", d => d.GetRequiredService<ReservierungsDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Mitgliedsanträge", d => d.GetRequiredService<Application.Antraege.AntragDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Ehemalige anonymisieren", d => d.GetRequiredService<Application.Datenschutz.DatenschutzDienst>().AutomatikAsync(stoppingToken));
            await AusfuehrenAsync("Daten nach Ankündigung", d => d.GetRequiredService<Application.Datenschutz.LoeschfristDienst>().AutomatikAsync(stoppingToken));
            await AusfuehrenAsync("Umfragen", d => d.GetRequiredService<Application.Umfragen.UmfrageDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Formulare", d => d.GetRequiredService<Application.Formulare.FormularDienst>().AlteLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Stimmzettel", d => d.GetRequiredService<Application.Versammlungen.SitzungsDienst>().AlteStimmzettelLoeschenAsync(stoppingToken));
            await AusfuehrenAsync("Papierkorb der Ablage", d => d.GetRequiredService<Application.Ablage.AblageDienst>().PapierkorbLeerenAsync(stoppingToken));
            await AusfuehrenAsync("Fotos von Mängeln", d => d.GetRequiredService<Application.Instandhaltung.InstandhaltungsDienst>().AlteFotosLoeschenAsync(stoppingToken));
        }
        while (await takt.WaitForNextTickAsync(stoppingToken));
    }

    private async Task AusfuehrenAsync(string was, Func<IServiceProvider, Task<int>> schritt)
    {
        try
        {
            await using var bereich = bereiche.CreateAsyncScope();
            var anzahl = await schritt(bereich.ServiceProvider);
            if (anzahl > 0)
            {
                Geloescht(log, was, anzahl);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Fehler(log, was, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Aufräumen: {Was}, {Anzahl} Einträge gelöscht")]
    private static partial void Geloescht(ILogger log, string was, int anzahl);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Aufräumen fehlgeschlagen: {Was}")]
    private static partial void Fehler(ILogger log, string was, Exception e);
}
