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
    private readonly ConcurrentDictionary<string, (string Referenz, long Cent)> erstattungen = new();
    private readonly ConcurrentDictionary<string, long> rueckbuchungen = new();

    public string Name => "Testanbieter";

    public IReadOnlySet<(Zahlungszweck Zweck, Onlinezahlart Zahlart)> Moeglich { get; } =
        new[] { Zahlungszweck.Beitrag, Zahlungszweck.Startgeld, Zahlungszweck.Ticket, Zahlungszweck.Shop }.SelectMany(z => new[] { (z, Onlinezahlart.PayPal), (z, Onlinezahlart.Karte) }).ToHashSet();

    public long Erstattet => erstattungen.Values.Sum(e => e.Cent);

    public Zahlungsauftrag? Auftrag(string referenz) => zahlungen.TryGetValue(referenz, out var z) ? z.Auftrag : null;

    public void Setzen(string referenz, Anbieterstand stand) => zahlungen[referenz] = (zahlungen[referenz].Auftrag, stand);

    /// <summary>Wie eine Rückbuchung durch die Bank der zahlenden Person; 0 hebt sie auf.</summary>
    public void Zurueckbuchen(string referenz, long cent) => rueckbuchungen[referenz] = cent;

    /// <summary>Wie eine Erstattung, die nach dem Beauftragen scheitert.</summary>
    public void ErstattungenScheitern(string referenz)
    {
        foreach (var e in erstattungen.Where(e => e.Value.Referenz == referenz))
        {
            erstattungen.TryRemove(e.Key, out _);
        }
    }

    public Task<Anbieterzahlung> AnlegenAsync(Zahlungsauftrag auftrag, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(auftrag);
        var referenz = $"test_{auftrag.Schluessel:N}";
        zahlungen.TryAdd(referenz, (auftrag, Anbieterstand.Offen));
        return StandAsync(referenz, abbruch);
    }

    public Task<Anbieterzahlung> StandAsync(string referenz, CancellationToken abbruch = default) => Task.FromResult(zahlungen.TryGetValue(referenz, out var z)
        ? new Anbieterzahlung(referenz, z.Stand, z.Auftrag.BetragCent, z.Stand == Anbieterstand.Offen ? new Uri(z.Auftrag.Rueckkehr, $"{Pfad}/{referenz}") : null,
            erstattungen.Values.Where(e => e.Referenz == referenz).Sum(e => e.Cent), rueckbuchungen.GetValueOrDefault(referenz))
        : new Anbieterzahlung(referenz, Anbieterstand.Abgebrochen, 0, null));

    public Task ErstattenAsync(string referenz, long betragCent, string schluessel, CancellationToken abbruch = default)
    {
        erstattungen.TryAdd(schluessel, (referenz, betragCent));
        return Task.CompletedTask;
    }
}
