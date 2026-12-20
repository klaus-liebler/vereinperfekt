using System.Collections.Concurrent;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Domain.Finanzen;

namespace VereinPerfekt.Adapters.Mocks;

/// <summary>
/// Zahlungsanbieter ohne Geld für Entwicklung und Tests (FA-314): Bezahlt oder abgebrochen wird auf der Seite <see cref="Pfad"/>. Merkt sich alles nur
/// im Speicher; nach einem Neustart gelten begonnene Zahlungen als abgebrochen.
/// </summary>
public sealed class MockZahlungsanbieter : IZahlungsanbieter
{
    public const string Pfad = "/entwicklung/zahlung";

    private readonly ConcurrentDictionary<string, (Zahlungsauftrag Auftrag, Anbieterstand Stand)> zahlungen = new();
    private readonly ConcurrentDictionary<string, long> erstattungen = new();

    public string Name => "Testanbieter";

    public IReadOnlySet<(Zahlungszweck Zweck, Onlinezahlart Zahlart)> Moeglich { get; } =
        new[] { Zahlungszweck.Beitrag, Zahlungszweck.Startgeld, Zahlungszweck.Ticket, Zahlungszweck.Shop }.SelectMany(z => new[] { (z, Onlinezahlart.PayPal), (z, Onlinezahlart.Karte) }).ToHashSet();

    public long Erstattet => erstattungen.Values.Sum();

    public Zahlungsauftrag? Auftrag(string referenz) => zahlungen.TryGetValue(referenz, out var z) ? z.Auftrag : null;

    public void Setzen(string referenz, Anbieterstand stand) => zahlungen[referenz] = (zahlungen[referenz].Auftrag, stand);

    public Task<Anbieterzahlung> AnlegenAsync(Zahlungsauftrag auftrag, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(auftrag);
        var referenz = $"test_{auftrag.Schluessel:N}";
        zahlungen.TryAdd(referenz, (auftrag, Anbieterstand.Offen));
        return StandAsync(referenz, abbruch);
    }

    public Task<Anbieterzahlung> StandAsync(string referenz, CancellationToken abbruch = default) => Task.FromResult(zahlungen.TryGetValue(referenz, out var z)
        ? new Anbieterzahlung(referenz, z.Stand, z.Auftrag.BetragCent, z.Stand == Anbieterstand.Offen ? new Uri(z.Auftrag.Rueckkehr, $"{Pfad}/{referenz}") : null)
        : new Anbieterzahlung(referenz, Anbieterstand.Abgebrochen, 0, null));

    public Task ErstattenAsync(string referenz, long betragCent, string schluessel, CancellationToken abbruch = default)
    {
        erstattungen.TryAdd(schluessel, betragCent);
        return Task.CompletedTask;
    }
}
