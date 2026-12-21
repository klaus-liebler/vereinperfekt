using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Infrastructure;

/// <summary>Liest für den <see cref="LiveVerteiler"/> je Aufruf mit eigenem Datenbankkontext, ohne angemeldete Person.</summary>
public sealed class Livequelle(IServiceScopeFactory bereiche) : ILivequelle
{
    public async Task<IReadOnlyList<Guid>> IdsAsync(CancellationToken abbruch)
    {
        await using var bereich = bereiche.CreateAsyncScope();
        var db = bereich.ServiceProvider.GetRequiredService<Datenbank>();
        return [.. await db.Q<Turnier>().Select(t => t.Id).ToListAsync(abbruch), .. await db.Q<Lauf>().Where(l => l.BeendetDurchId == null).Select(l => l.Id).ToListAsync(abbruch)];
    }

    public async Task<Livedaten> LadenAsync(Guid id, CancellationToken abbruch)
    {
        await using var bereich = bereiche.CreateAsyncScope();
        var db = bereich.ServiceProvider.GetRequiredService<Datenbank>();
        var daten = await db.Q<Lauf>().AnyAsync(l => l.Id == id, abbruch)
            ? await Laufzuschnitt.DatenAsync(db, id, abbruch)
            : Livezuschnitt.Daten(await bereich.ServiceProvider.GetRequiredService<TurnierDienst>().AnsichtAsync(id, abbruch));
        var veranstaltung = await db.Q<Turnier>().Where(t => t.Id == id).Select(t => t.VeranstaltungId)
            .Concat(db.Q<Lauf>().Where(l => l.Id == id).Select(l => l.VeranstaltungId)).FirstOrDefaultAsync(abbruch);
        return Livezuschnitt.MitService(daten, await GastserviceDienst.PunkteAsync(db, veranstaltung, abbruch));
    }
}
