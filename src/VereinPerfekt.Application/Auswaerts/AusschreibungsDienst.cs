using CorePerfect.Auslagen;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Auswaerts;

/// <summary>Ausschreibung und weitere Dateien des einladenden Vereins (FA-1001): Die Leitung legt sie ab, die Mannschaft und ihre Familien lesen sie.</summary>
public sealed class AusschreibungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AuswaertsDienst auswaerts)
{
    /// <summary>Zur schon geprüften Ansicht eines Turniers.</summary>
    public async Task<IReadOnlyList<(Guid Id, string Dateiname)>> ListeAsync(AuswaertsAnsicht ansicht, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(ansicht);
        return (await db.Q<Ausschreibung>().Where(a => a.AuswaertsteilnahmeId == ansicht.Id).OrderBy(a => a.Id).Select(a => new { a.Id, a.Dateiname }).ToListAsync(abbruch)).ConvertAll(a => (a.Id, a.Dateiname));
    }

    public async Task<NaechsteSchritte> AblegenAsync(Guid auswaertsId, Belegdatei datei, CancellationToken abbruch = default)
    {
        (await auswaerts.DarfLeitenAsync(auswaertsId, abbruch)).Sicherstellen();
        var geprueft = Belegpruefung.Pruefen([datei])[0];
        if (await db.Q<Ausschreibung>().CountAsync(a => a.AuswaertsteilnahmeId == auswaertsId, abbruch) >= Ausschreibung.Hoechstzahl)
        {
            throw new FachlicherFehler("ZU_VIELE", $"Höchstens {Ausschreibung.Hoechstzahl} Dateien je Turnier. Bitte zuerst eine entfernen.");
        }

        var a = new Ausschreibung { AuswaertsteilnahmeId = auswaertsId, Dateiname = geprueft.Dateiname, Format = Dateiformate.Erkennen(geprueft.Inhalt)!.Value, Inhalt = geprueft.Inhalt };
        a.Durch(db.NeuerVorgang("Ausschreibung abgelegt", ausfuehrung, zeit));
        db.Add(a);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{a.Dateiname}“ steht jetzt beim Turnier; die Mannschaft und ihre Familien können es öffnen.");
    }

    public async Task<NaechsteSchritte> EntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        (await auswaerts.DarfLeitenAsync(a.AuswaertsteilnahmeId, abbruch)).Sicherstellen();
        await db.Q<Ausschreibung>().Where(x => x.Id == id).ExecuteDeleteAsync(abbruch);
        return NaechsteSchritte.Mit($"„{a.Dateiname}“ ist entfernt.");
    }

    public async Task<Ausschreibung> OeffnenAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        await auswaerts.AnsichtAsync(a.AuswaertsteilnahmeId, abbruch);   // prüft die Sichtbarkeit
        return a;
    }

    private async Task<Ausschreibung> LadenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Ausschreibung>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Datei gibt es nicht (mehr).");
}
