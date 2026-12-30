using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Fremdergebnisse;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Fremdergebnisse;

/// <summary>Jüngste Wertungszahl einer Person; <paramref name="Vorher"/> ist die davor.</summary>
public sealed record Wertungszeile(Guid Id, Guid PersonId, string Name, Wertungsart Art, decimal Wert, DateOnly Stand, decimal? Vorher);

/// <summary>
/// Wertungszahlen je Mitglied (UC-1103), nur von Hand. Sehen und eintragen dürfen die Person selbst, ihre Familie und die Leitung ihrer Gruppe; andere Mitglieder sehen nichts,
/// und eine Rangliste gibt es nicht.
/// </summary>
public sealed class WertungszahlDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, AuswaertsDienst auswaerts)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private async Task<HashSet<Guid>> DuerfenAsync(CancellationToken abbruch)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var einheiten = (await turniere.EinheitenZumLeitenAsync(abbruch)).Select(e => e.EinheitId).ToList();
        var personen = (await db.Gueltig<Mitgliedschaft>(Heute).Where(m => einheiten.Contains(m.EinheitId)).Select(m => m.PersonId).ToListAsync(abbruch)).ToHashSet();
        personen.UnionWith(await auswaerts.VertreteneAsync(ich, abbruch));
        personen.Add(ich);
        return personen;
    }

    /// <summary>Für wen ich eintragen darf.</summary>
    public async Task<IReadOnlyList<Personenwahl>> PersonenAsync(CancellationToken abbruch = default) =>
        (await Personenverbleib.NamenAsync(db, Heute, await DuerfenAsync(abbruch), abbruch)).Select(n => new Personenwahl(n.Key, n.Value)).OrderBy(n => n.Name, StringComparer.CurrentCulture).ToList();

    public async Task<IReadOnlyList<Wertungszeile>> ListeAsync(CancellationToken abbruch = default)
    {
        var personen = await DuerfenAsync(abbruch);
        var alle = await db.Q<Wertungszahl>().AsNoTracking().Where(z => z.BeendetDurchId == null && personen.Contains(z.PersonId)).ToListAsync(abbruch);
        var namen = await Personenverbleib.NamenAsync(db, Heute, alle.Select(z => z.PersonId).Distinct().ToList(), abbruch);
        return alle.GroupBy(z => (z.PersonId, z.Art)).Select(g => g.OrderByDescending(z => z.Stand).Take(2).ToList())
            .Select(g => new Wertungszeile(g[0].Id, g[0].PersonId, namen.GetValueOrDefault(g[0].PersonId, "?"), g[0].Art, g[0].Wert, g[0].Stand, g.Count > 1 ? g[1].Wert : null))
            .OrderBy(z => z.Name, StringComparer.CurrentCulture).ThenBy(z => z.Art).ToList();
    }

    public async Task<NaechsteSchritte> EintragenAsync(Guid personId, Wertungsart art, decimal wert, DateOnly stand, CancellationToken abbruch = default)
    {
        if (!(await DuerfenAsync(abbruch)).Contains(personId))
        {
            throw Fremd();
        }

        Wertungsregeln.Pruefen(art, wert, stand, Heute).Sicherstellen();
        var vorgang = db.NeuerVorgang("Wertungszahl eingetragen", ausfuehrung, zeit);
        var da = await db.Q<Wertungszahl>().FirstOrDefaultAsync(z => z.PersonId == personId && z.Art == art && z.Stand == stand && z.BeendetDurchId == null, abbruch);
        if (da is null)
        {
            da = new Wertungszahl { PersonId = personId, Art = art, Stand = stand };
            da.AngelegtVon(vorgang);
            db.Add(da);
        }
        else
        {
            da.GeaendertVon(vorgang);
        }

        da.Wert = wert;
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzeige.Text(art)} {Wertungsregeln.Text(art, wert)}, Stand {stand:dd.MM.yyyy}, ist eingetragen.");
    }

    /// <summary>Entfernt den jüngsten Eintrag, z. B. nach einem Tippfehler; dann gilt wieder der davor.</summary>
    public async Task<NaechsteSchritte> EntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        var z = await db.Q<Wertungszahl>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Eintrag gibt es nicht (mehr).");
        if (!(await DuerfenAsync(abbruch)).Contains(z.PersonId))
        {
            throw Fremd();
        }

        z.BeendetVon(db.NeuerVorgang("Wertungszahl entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Eintrag ist entfernt.");
    }

    private static FachlicherFehler Fremd() => new("FREMD", "Wertungszahlen sehen und ändern die Person selbst, ihre Familie und die Leitung ihrer Gruppe.");
}
