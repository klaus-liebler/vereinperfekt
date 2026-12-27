using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;

namespace VereinPerfekt.Application.Repertoire;

public sealed record Fristzeile(Meldeart Art, Fristregel Gilt);

/// <summary>Fristen für Meldungen als Regel mit Gültigkeit (FA-2710). Ändern dürfen Vorstand und Geschäftsführung.</summary>
public sealed class MeldefristDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Für andere Dienste: rechnet Fristen aus allen geltenden Versionen und dem Bundesland des Vereins.</summary>
    internal static async Task<Fristenplan> PlanAsync(Datenbank db, DateOnly heute, CancellationToken abbruch) =>
        new(await db.Q<Meldefrist>().AsNoTracking().Where(f => f.ErsetztDurchId == null).ToListAsync(abbruch), (await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).Land);

    public Task<Freigabe> DarfAendernAsync(CancellationToken abbruch = default) => Finanzen.Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch);

    public async Task<IReadOnlyList<Fristzeile>> ListeAsync(CancellationToken abbruch = default)
    {
        Repertoirespeicher.Angemeldet(ausfuehrung);
        var plan = await PlanAsync(db, Heute, abbruch);
        return Enum.GetValues<Meldeart>().Select(a => new Fristzeile(a, plan.Regel(a, Heute))).ToList();
    }

    /// <param name="ab">Gilt für Aufführungen ab diesem Tag.</param>
    public async Task<NaechsteSchritte> AendernAsync(Meldeart art, int tage, bool arbeitstage, DateOnly ab, CancellationToken abbruch = default)
    {
        (await DarfAendernAsync(abbruch)).Sicherstellen();
        if (!Enum.IsDefined(art) || Math.Abs(tage) > Fristenplan.HoechstensTage)
        {
            throw new FachlicherFehler("FRIST_UNGUELTIG", $"Bitte höchstens {Fristenplan.HoechstensTage} Tage angeben.");
        }

        var bisher = await db.Q<Meldefrist>().Where(f => f.Art == art && f.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Meldefrist { Art = art, Tage = tage, Arbeitstage = arbeitstage }, ab, null, db.NeuerVorgang("Meldefrist geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{Anzeige.Text(art)}“ gilt so ab {ab:dd.MM.yyyy}.", new Folgeschritt("Veranstaltungen", "/veranstaltungen", true));
    }
}
