using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Fundbuero;

/// <summary>
/// Besitzer finden (UC-2002): fragt die Gruppe, bei deren Termin eine Sache liegen blieb, und nimmt „Gehört mir“ entgegen. Vereinseigenes geht zurück ins Inventar (FA-2005).
/// </summary>
public sealed class FundgruppenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, FundbueroDienst fundbuero, Postausgang post)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>
    /// Fragt einmal nach, wem die Sache gehört: wer am Fundtag beim Termin der Gruppe da war, ohne eingetragene Anwesenheit alle Mitglieder; bei Kindern die Eltern.
    /// Von Wertsachen und Hilfsmitteln steht nichts Näheres in der Nachricht (FA-2002, diskret).
    /// </summary>
    public async Task<NaechsteSchritte> FragenAsync(Guid fundsacheId, Guid einheitId, CancellationToken abbruch = default)
    {
        (await fundbuero.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var gruppe = (await fundbuero.GruppenAsync(abbruch)).FirstOrDefault(g => g.Id == einheitId)?.Name ?? throw new FachlicherFehler("UNBEKANNT", "Diese Gruppe gibt es nicht.");
        db.NeuBeginnen();
        var sache = await OffenAsync(fundsacheId, abbruch);
        if (sache.GefragtDurchId is not null)
        {
            throw new FachlicherFehler("SCHON_GEFRAGT", "Zu dieser Fundsache ist die Gruppe schon gefragt.");
        }

        var tag = DateOnly.FromDateTime(Vereinszeit.Lokal(sache.GefundenAm));
        var da = await (from a in db.Q<Anwesenheit>()
                        join g in db.Q<Gruppentermin>() on a.GruppenterminId equals g.Id
                        where a.Stand == Anwesenheitsstand.Anwesend && (g.NeuesDatum ?? g.Datum) == tag
                              && (g.EinheitId == einheitId || db.Q<Regeltermin>().Any(r => r.Id == g.RegelterminId && r.EinheitId == einheitId))
                        select a.PersonId).Distinct().ToListAsync(abbruch);
        var personen = da.Count > 0 ? da : await db.Gueltig<Mitgliedschaft>(tag).Where(m => m.EinheitId == einheitId).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
        var vorgang = db.NeuerVorgang("Gruppe nach Fundsache gefragt", ausfuehrung, zeit);
        var text = Fundregeln.Wertsache(sache.Kategorie)
            ? $"am {tag:dd.MM.yyyy} ist bei „{gruppe}“ etwas liegen geblieben, das jemand vermissen könnte. Fehlt Ihnen oder Ihrem Kind etwas? Bitte in VereinPerfekt unter „Fundbüro“ auf „Gehört mir“ tippen und es beschreiben."
            : $"am {tag:dd.MM.yyyy} ist bei „{gruppe}“ liegen geblieben: {sache.Beschreibung} ({sache.Fundort}). Gehört das Ihnen oder Ihrem Kind? Bitte in VereinPerfekt unter „Fundbüro“ auf „Gehört mir“ tippen.";
        var erreicht = await Familienpost.AnAsync(db, post, vorgang, Heute, personen, "fundbuero", $"Liegen geblieben bei {gruppe}", text, "Fundsache", abbruch);
        if (erreicht == 0)
        {
            throw new FachlicherFehler("NIEMAND", $"Bei „{gruppe}“ ist zurzeit niemand erreichbar.");
        }

        (sache.EinheitId, sache.GefragtDurchId) = (einheitId, vorgang.Id);
        sache.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(erreicht == 1 ? $"„{gruppe}“ ist gefragt: 1 Nachricht." : $"„{gruppe}“ ist gefragt: {erreicht} Nachrichten.");
    }

    /// <summary>„Gehört mir“: wird zur Verlustmeldung, die auf genau diese Sache zeigt. Wertsachen muss die Person selbst beschreiben.</summary>
    public async Task<NaechsteSchritte> GehoertMirAsync(Guid fundsacheId, string? beschreibung, CancellationToken abbruch = default)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var sache = await OffenAsync(fundsacheId, abbruch);
        if (await db.Q<Verlustmeldung>().AnyAsync(v => v.FundsacheId == fundsacheId && v.AngelegtDurch.HandelndePersonId == ich && v.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEMELDET", "Das haben Sie schon gemeldet. Das Fundbüro gibt Ihnen die Sache heraus.");
        }

        var wert = Fundregeln.Wertsache(sache.Kategorie);
        if (wert && string.IsNullOrWhiteSpace(beschreibung))
        {
            throw new FachlicherFehler("BESCHREIBUNG_FEHLT", "Bitte beschreiben, was es ist und woran man es erkennt. Nur dann geben wir es heraus.");
        }

        var meldung = new Verlustmeldung
        {
            Kategorie = sache.Kategorie, Beschreibung = string.IsNullOrWhiteSpace(beschreibung) ? sache.Beschreibung : beschreibung.Trim(), VerlorenAm = sache.GefundenAm, VeranstaltungId = sache.VeranstaltungId, FundsacheId = sache.Id,
        };
        meldung.AngelegtVon(db.NeuerVorgang("Fundsache als eigene erkannt", ausfuehrung, zeit));
        db.Add(meldung);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(wert ? "Danke! Das Fundbüro vergleicht Ihre Beschreibung und meldet sich." : $"Danke! Die Sache liegt bereit: {sache.Aufbewahrungsort}. Bitte vom Fundbüro herausgeben lassen.");
    }

    /// <summary>Inventar zur Auswahl; auch Ausgemustertes, denn Verlorenes ist oft schon ausgetragen.</summary>
    public async Task<IReadOnlyList<Veranstaltungen.Personenwahl>> InventarAsync(CancellationToken abbruch = default)
    {
        (await fundbuero.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        return (await db.Q<Inventarstueck>().AsNoTracking().OrderBy(s => s.Nummer).Select(s => new { s.Id, s.Nummer, s.Bezeichnung, Weg = s.BeendetDurchId != null }).ToListAsync(abbruch))
            .Select(s => new Veranstaltungen.Personenwahl(s.Id, $"{Inventarregeln.Nummer(s.Nummer)} {s.Bezeichnung}{(s.Weg ? " (ausgemustert)" : "")}")).ToList();
    }

    /// <summary>Die Sache gehört dem Verein: Sie verlässt das Fundbüro und ist ihrem Inventareintrag zugeordnet.</summary>
    public async Task<NaechsteSchritte> InsInventarAsync(Guid fundsacheId, Guid inventarstueckId, CancellationToken abbruch = default)
    {
        (await fundbuero.DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var sache = await OffenAsync(fundsacheId, abbruch);
        var stueck = await db.Q<Inventarstueck>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == inventarstueckId, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Gegenstand gibt es nicht.");
        var vorgang = db.NeuerVorgang("Fundsache dem Inventar zugeordnet", ausfuehrung, zeit);
        var name = $"{Inventarregeln.Nummer(stueck.Nummer)} {stueck.Bezeichnung}";
        var ausgabe = new Fundsachenausgabe { FundsacheId = sache.Id, Verbleib = Fundverbleib.Inventar, AnWen = name, InventarstueckId = stueck.Id };
        ausgabe.Durch(vorgang);
        db.Add(ausgabe);
        await fundbuero.AbschliessenAsync(sache, vorgang, abbruch);
        await fundbuero.MonitorMeldenAsync(sache, abbruch);
        var hinweis = stueck.BeendetDurchId is not null ? " Der Eintrag ist ausgemustert; bitte neu aufnehmen, wenn der Gegenstand wieder benutzt wird."
            : await db.Q<Ausleihe>().AnyAsync(a => a.InventarstueckId == stueck.Id && a.BeendetDurchId == null, abbruch) ? " Er ist noch als verliehen eingetragen; bitte die Rückgabe eintragen lassen."
            : $" Er gehört an seinen Platz{(stueck.Lagerplatz is { } l ? $": {l}" : "")}.";
        return NaechsteSchritte.Mit($"Zugeordnet: {name}.{hinweis}", new Folgeschritt("Zum Gegenstand", $"inventar/{stueck.Id}", true));
    }

    private async Task<Fundsache> OffenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Fundsache>().FirstOrDefaultAsync(s => s.Id == id && !db.Q<Fundsachenausgabe>().Any(a => a.FundsacheId == id), abbruch)
        ?? throw new FachlicherFehler("SCHON_AUSGEGEBEN", "Diese Fundsache liegt nicht mehr beim Verein.");
}
