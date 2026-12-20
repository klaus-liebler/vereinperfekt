using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Adapters.Mocks;

/// <summary>
/// Zustellung ohne Versand: protokolliert nur (ohne Personendaten) und merkt sich die Nachrichten für Tests und Vorführung. Adressen unter der
/// reservierten Endung <c>.invalid</c> kommen wie eine unbekannte Adresse zurück.
/// </summary>
public sealed class MockZustellung(ILogger<MockZustellung> log, IReadOnlyList<Zustellweg> wege) : IZustellung
{
    private readonly ConcurrentQueue<Postausgangseintrag> zugestellt = new();

    public string Name => "Mock";

    public IReadOnlyList<Zustellweg> Wege => wege;

    public IReadOnlyCollection<Postausgangseintrag> Zugestellt => zugestellt;

    public Task<Zustellergebnis> ZustellenAsync(Postausgangseintrag eintrag, Pushabo? geraet, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(eintrag);
        if (eintrag.Adresse?.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase) == true)
        {
            return Task.FromResult(new Zustellergebnis(false, "Adresse unbekannt, Mail kam zurück", EmpfaengerWeg: true));
        }

        zugestellt.Enqueue(eintrag);
        log.LogInformation("Mock-Zustellung {Weg} „{Anlass}“ ({Id})", eintrag.Weg, eintrag.Anlass, eintrag.Id);
        return Task.FromResult(new Zustellergebnis(true, "nicht versandt (Mock)"));
    }
}
