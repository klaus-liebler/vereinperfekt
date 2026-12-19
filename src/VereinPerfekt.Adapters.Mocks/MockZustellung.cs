using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Adapters.Mocks;

/// <summary>Zustellung ohne Versand: protokolliert nur (ohne Personendaten) und merkt sich die Nachrichten für Tests und Vorführung.</summary>
public sealed class MockZustellung(ILogger<MockZustellung> log) : IZustellung
{
    private readonly ConcurrentQueue<Postausgangseintrag> zugestellt = new();

    public string Name => "Mock";

    public IReadOnlyCollection<Postausgangseintrag> Zugestellt => zugestellt;

    public Task<(bool Erfolgreich, string? Bemerkung)> ZustellenAsync(Postausgangseintrag eintrag, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(eintrag);
        zugestellt.Enqueue(eintrag);
        log.LogInformation("Mock-Zustellung {Weg} „{Anlass}“ ({Id})", eintrag.Weg, eintrag.Anlass, eintrag.Id);
        return Task.FromResult<(bool, string?)>((true, "nicht versandt (Mock)"));
    }
}
