using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Infrastructure;

/// <summary>Liest für den <see cref="LiveVerteiler"/> je Aufruf mit eigenem Datenbankkontext, ohne angemeldete Person.</summary>
public sealed class Livequelle(IServiceScopeFactory bereiche) : ILivequelle
{
    public async Task<IReadOnlyList<Guid>> TurniereAsync(CancellationToken abbruch)
    {
        await using var bereich = bereiche.CreateAsyncScope();
        return await bereich.ServiceProvider.GetRequiredService<Datenbank>().Q<Turnier>().Select(t => t.Id).ToListAsync(abbruch);
    }

    public async Task<Turnieransicht> AnsichtAsync(Guid turnierId, CancellationToken abbruch)
    {
        await using var bereich = bereiche.CreateAsyncScope();
        return await bereich.ServiceProvider.GetRequiredService<TurnierDienst>().AnsichtAsync(turnierId, abbruch);
    }
}
