using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Versammlungen;

/// <param name="JeBeschluss">Aufgaben je Beschluss, nur zu denen, die man pflegt.</param>
/// <param name="Waehlbar">Wer sich kümmern kann.</param>
public sealed record Beschlussaufgaben(ILookup<Guid, Aufgabenzeile> JeBeschluss, IReadOnlyList<Veranstaltungen.Personenwahl> Waehlbar);

/// <summary>Aufgaben zur Umsetzung eines Beschlusses (UC-1304): gewöhnliche Aufgaben, die auf ihn verweisen. Anlegen darf, wer den Beschluss pflegt.</summary>
public sealed class BeschlussaufgabenDienst(BeschlussDienst beschluesse, AufgabenDienst aufgaben)
{
    public async Task<Beschlussaufgaben> LadenAsync(IReadOnlyCollection<Beschlusszeile> lage, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(lage);
        var meine = lage.Where(b => b.Pflegen).Select(b => b.Id).ToList();
        return new(await aufgaben.ZuBeschluessenAsync(meine, abbruch), meine.Count == 0 ? [] : await aufgaben.AlleAsync(abbruch));
    }

    public async Task<NaechsteSchritte> AnlegenAsync(Guid beschlussId, string text, Guid? person, DateOnly? frist, CancellationToken abbruch = default)
    {
        var b = (await beschluesse.LageAsync(abbruch: abbruch)).Beschluesse.FirstOrDefault(x => x.Id == beschlussId);
        if (b is not { Pflegen: true })
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Aufgaben zu einem Beschluss legen Vorstand und Geschäftsführung an, in einer Abteilung auch die Abteilungsleitung.", "Vorstand");
        }

        return await aufgaben.AnlegenAsync(new(null, null, null, text, null, frist, null, person), new(BeschlussId: beschlussId), abbruch);
    }
}
