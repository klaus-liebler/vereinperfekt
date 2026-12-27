using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Application.Repertoire;

public sealed record Einteilung(Guid WerkteilId, Guid PostenId);

/// <summary>Welche Posten einer Gruppe welchen Teil eines Werks übernehmen (UC-2705, FA-2706). Festlegen darf, wer die Gruppe leitet.</summary>
public sealed class EinstudierungDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere)
{
    /// <summary>Laufende Einteilung der Gruppe für das Werk; nur für die Leitung.</summary>
    public async Task<IReadOnlyList<Einteilung>> EinteilungAsync(Guid einheitId, Guid werkId, CancellationToken abbruch = default)
    {
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        return (await LaufendeAsync(einheitId, werkId, abbruch)).Select(x => new Einteilung(x.WerkteilId, x.BesetzungspostenId)).ToList();
    }

    /// <summary>Legt die Einteilung vollständig fest: Was fehlt, endet. Eine leere Einteilung beendet die Einstudierung.</summary>
    public async Task<NaechsteSchritte> EinteilenAsync(Guid einheitId, Guid werkId, IReadOnlyCollection<Einteilung> einteilung, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(einteilung);
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Werk einstudiert", async vorgang =>
        {
            var w = await db.Q<Werk>().FirstOrDefaultAsync(x => x.Id == werkId && x.BeendetDurchId == null, abbruch) ?? throw WerkDienst.Unbekannt();
            var teile = await db.Q<Werkteil>().Where(t => t.WerkId == werkId && t.BeendetDurchId == null).Select(t => t.Id).ToListAsync(abbruch);
            var posten = await db.Q<Besetzungsposten>().Where(p => p.EinheitId == einheitId && p.BeendetDurchId == null).Select(p => p.Id).ToListAsync(abbruch);
            var gewuenscht = einteilung.ToHashSet();
            if (gewuenscht.Any(e => !teile.Contains(e.WerkteilId) || !posten.Contains(e.PostenId)))
            {
                throw Repertoirespeicher.Unbekannt();
            }

            var bisher = await LaufendeAsync(einheitId, werkId, abbruch);
            bisher.Where(x => !gewuenscht.Contains(new(x.WerkteilId, x.BesetzungspostenId))).ToList().ForEach(x => x.BeendetVon(vorgang.Value));
            foreach (var e in gewuenscht.Except(bisher.Select(x => new Einteilung(x.WerkteilId, x.BesetzungspostenId))))
            {
                Repertoirespeicher.Anlegen(db, new Postenteil { WerkteilId = e.WerkteilId, BesetzungspostenId = e.PostenId }, vorgang.Value);
            }

            var offen = teile.Count(t => gewuenscht.All(e => e.WerkteilId != t));
            return NaechsteSchritte.Mit($"„{w.Titel}“: Die Einteilung ist gespeichert.{(offen > 0 ? $" Ohne Posten: {(offen == 1 ? "1 Teil" : $"{offen} Teile")}." : "")}",
                new Folgeschritt("Besetzung der Gruppe", $"/training/besetzung/{einheitId}", true));
        }, abbruch);
    }

    private Task<List<Postenteil>> LaufendeAsync(Guid einheitId, Guid werkId, CancellationToken abbruch) =>
        (from x in db.Q<Postenteil>()
         join t in db.Q<Werkteil>() on x.WerkteilId equals t.Id
         join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
         where t.WerkId == werkId && p.EinheitId == einheitId && x.BeendetDurchId == null && t.BeendetDurchId == null && p.BeendetDurchId == null
         select x).ToListAsync(abbruch);
}
