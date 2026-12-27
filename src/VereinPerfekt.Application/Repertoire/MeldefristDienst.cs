using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;

namespace VereinPerfekt.Application.Repertoire;

public sealed record Fristzeile(Meldeart Art, Fristregel Gilt);

/// <param name="Version">Wie sie in der Datei steht.</param>
/// <param name="Am">Tag des Hochladens.</param>
public sealed record Vorlagenstand(string Version, DateOnly Am);

/// <summary>Fristen für Meldungen als Regel mit Gültigkeit (FA-2710) und die Excel-Vorlage der GEMA (FA-2709). Ändern dürfen Vorstand und Geschäftsführung.</summary>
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

    public Task<Vorlagenstand?> VorlageAsync(CancellationToken abbruch = default)
    {
        Repertoirespeicher.Angemeldet(ausfuehrung);
        return VorlageAsync(db, abbruch);
    }

    /// <summary>Hinterlegt die leere Vorlage aus dem GEMA-Portal, nachdem Blatt und Überschriften geprüft sind. Ab dann füllt jede Musikfolge diese Fassung.</summary>
    public async Task<NaechsteSchritte> VorlageHinterlegenAsync(byte[] inhalt, CancellationToken abbruch = default)
    {
        (await DarfAendernAsync(abbruch)).Sicherstellen();
        var vorlage = Gemavorlage.Oeffnen(inhalt);
        var m = new Meldevorlage { Version = Gemavorlage.Version(vorlage), Inhalt = inhalt };
        m.Durch(db.NeuerVorgang("Vorlage der GEMA hinterlegt", ausfuehrung, zeit));
        db.Add(m);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Vorlage in Version {m.Version} ist hinterlegt, mit Platz für {Gemavorlage.Plaetze(vorlage)} Musikstücke.", new Folgeschritt("Veranstaltungen", "/veranstaltungen", true));
    }

    internal static async Task<Vorlagenstand?> VorlageAsync(Datenbank db, CancellationToken abbruch) =>
        await db.Q<Meldevorlage>().OrderByDescending(m => m.Vorgang.Zeitpunkt).ThenByDescending(m => m.Id).Select(m => new { m.Version, m.Vorgang.Zeitpunkt }).FirstOrDefaultAsync(abbruch) is { } x
            ? new(x.Version, DateOnly.FromDateTime(Vereinszeit.Lokal(x.Zeitpunkt))) : null;
}
