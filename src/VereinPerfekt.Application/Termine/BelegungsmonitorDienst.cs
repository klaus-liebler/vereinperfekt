using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;

namespace VereinPerfekt.Application.Termine;

/// <param name="Bereich">Raum, dessen Teile gezeigt werden; „Alle Räume“ ohne Einschränkung.</param>
public sealed record Belegungsmonitor(Guid Id, string Bereich, string Pfad, DateTimeOffset Seit);

/// <summary>
/// Belegungsplan am Bildschirm im Vereinsheim (UC-706, FA-706): eine Adresse je Bildschirm, ohne Anmeldung und nur lesend. Gezeigt werden Gruppe, Zeit und Raum; der Zweck einer
/// Reservierung nie, der Name einer Veranstaltung nur, wenn alle im Verein sie sehen.
/// </summary>
public sealed class BelegungsmonitorDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, RaumDienst raeume, IFeldschutz schutz)
{
    private const string AlleRaeume = "Alle Räume";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public static string Adresse(string code) => $"belegung/{code}";

    /// <summary>Gültige Monitore; nur für die Verwaltung der Räume.</summary>
    public async Task<IReadOnlyList<Belegungsmonitor>> ListeAsync(CancellationToken abbruch = default)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        var links = await db.Q<Zugangslink>().AsNoTracking().Include(z => z.AngelegtDurch).Where(z => z.Art == Zugangslinkart.Belegung && z.BeendetDurchId == null).ToListAsync(abbruch);
        var namen = (await raeume.ListeAsync(abbruch)).ToDictionary(r => r.Id, r => r.Pfad);
        return [.. links.Select(z => new Belegungsmonitor(z.Id, z.RaumId is { } r ? namen.GetValueOrDefault(r, "Raum gibt es nicht mehr") : AlleRaeume, Adresse(Turniercodes.Klartext(schutz, z)), z.AngelegtDurch.Zeitpunkt))
            .OrderBy(m => m.Bereich, StringComparer.CurrentCulture).ThenBy(m => m.Seit)];
    }

    public async Task<NaechsteSchritte> AnlegenAsync(Guid? raum, CancellationToken abbruch = default)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        if (raum is { } r && (await raeume.ListeAsync(abbruch)).All(x => x.Id != r))
        {
            throw new FachlicherFehler("RAUM_UNBEKANNT", "Diesen Raum gibt es nicht.");
        }

        db.Add(Turniercodes.Geraet(schutz, new Zugangslink { Art = Zugangslinkart.Belegung, RaumId = raum }, db.NeuerVorgang("Belegungsmonitor angelegt", ausfuehrung, zeit)));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Monitor ist angelegt. Bitte die Adresse am Bildschirm öffnen; dort sind Gruppen und Zeiten ohne Anmeldung zu sehen.");
    }

    public async Task<NaechsteSchritte> SperrenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await raeume.DarfPflegenAsync(abbruch)).Sicherstellen();
        var link = await db.Q<Zugangslink>().FirstOrDefaultAsync(z => z.Id == id && z.Art == Zugangslinkart.Belegung && z.BeendetDurchId == null, abbruch)
            ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Monitor gibt es nicht mehr.");
        link.SperrenVon(db.NeuerVorgang("Belegungsmonitor gesperrt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Die Adresse gilt nicht mehr; der Bildschirm zeigt nichts mehr an.");
    }

    /// <summary>Was heute belegt ist; leer, wenn der Code nicht (mehr) gilt. Braucht keine Anmeldung.</summary>
    public async Task<Belegungsplan?> AnsichtAsync(string? code, CancellationToken abbruch = default)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return null;
        }

        var hash = Zugangslink.Hash(code);
        var link = await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(z => z.CodeHash == hash && z.Art == Zugangslinkart.Belegung && z.BeendetDurchId == null, abbruch);
        return link is null ? null : await raeume.PlanAsync(Heute, 1, link.RaumId, null, abbruch);
    }
}
