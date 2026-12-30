using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Auswertungen;
using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Auswertung;

namespace VereinPerfekt.Application.Auswertungen;

/// <summary>Gespeicherte Auswertungen und Läufe (FA-1704, FA-1705). Rechte je Kennzahl nach <see cref="Auswertungsrechte"/>, auch bei Geteiltem; ändern und löschen darf nur, wer sie angelegt hat.</summary>
public sealed class Auswertungsspeicher(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder) : IAuswertungsspeicher
{
    public async Task<IReadOnlyList<GespeicherteAuswertung>> ListeAsync(CancellationToken abbruch = default)
    {
        var rechte = await RechteAsync(abbruch);
        if (ausfuehrung.PersonId is not { } ich || !rechte.Ueberhaupt.Erlaubt)
        {
            return [];
        }

        var vorlagen = await db.Q<Auswertungsvorlage>().AsNoTracking().Where(v => v.BeendetDurchId == null && (v.Geteilt || v.AngelegtDurch.HandelndePersonId == ich))
            .Select(v => new { v.Id, v.Titel, v.AuswertungsfrageId, v.Geteilt, v.Kachel, Eigen = v.AngelegtDurch.HandelndePersonId == ich }).ToListAsync(abbruch);
        var fragen = await BeschreibungenAsync(db.Q<Auswertungsfrage>().Where(f => vorlagen.Select(v => v.AuswertungsfrageId).Contains(f.Id)), abbruch);
        return [.. vorlagen.Where(v => rechte.Fuer(fragen[v.AuswertungsfrageId].Kennzahl).Erlaubt).OrderBy(v => v.Titel, StringComparer.CurrentCulture).Select(v => new GespeicherteAuswertung(v.Id, v.Titel, fragen[v.AuswertungsfrageId], v.Geteilt, v.Kachel, v.Eigen))];
    }

    public async Task<Guid> SpeichernAsync(Guid? id, string titel, Auswertungsbeschreibung beschreibung, bool geteilt, bool kachel, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(beschreibung);
        (await RechteAsync(abbruch)).Fuer(beschreibung.Kennzahl).Sicherstellen();
        db.NeuBeginnen();
        var vorgang = db.NeuerVorgang(id is null ? "Auswertung gespeichert" : "Auswertung geändert", ausfuehrung, zeit);
        var vorlage = id is { } alt ? await EigeneAsync(alt, abbruch) : new();
        (vorlage.Titel, vorlage.AuswertungsfrageId, vorlage.Geteilt, vorlage.Kachel) = (titel, await FrageAsync(beschreibung, vorgang, abbruch), geteilt, kachel);
        if (id is null)
        {
            vorlage.AngelegtVon(vorgang);
            db.Add(vorlage);
        }
        else
        {
            vorlage.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return vorlage.Id;
    }

    public async Task EntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await RechteAsync(abbruch)).Ueberhaupt.Sicherstellen();
        db.NeuBeginnen();
        (await EigeneAsync(id, abbruch)).BeendetVon(db.NeuerVorgang("Auswertung gelöscht", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
    }

    public async Task<IReadOnlyList<Auswertungsbeschreibung>> FruehereAsync(string kennzahl, int tage, CancellationToken abbruch = default)
    {
        var ab = zeit.GetUtcNow().AddDays(-tage);
        return [.. (await BeschreibungenAsync(db.Q<Auswertungsfrage>().Where(f => f.Kennzahl == kennzahl
            && MeineLaeufe().Any(l => l.AuswertungsfrageId == f.Id && l.Ablehnung == null && l.Vorgang.Zeitpunkt >= ab)), abbruch)).Values];
    }

    public async Task FesthaltenAsync(Auswertungsbeschreibung beschreibung, string? ablehnung, CancellationToken abbruch = default)
    {
        // Eine Kachel rechnet bei jedem Öffnen der Startseite; ein Eintrag am Tag genügt
        var tagesbeginn = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(Vereinszeit.Heute(zeit).ToDateTime(TimeOnly.MinValue), Vereinszeit.Zone));
        db.NeuBeginnen();
        var bekannt = await BekannteFrageAsync(beschreibung, abbruch);
        if (bekannt is { } b && await MeineLaeufe().AnyAsync(l => l.AuswertungsfrageId == b && l.Ablehnung == ablehnung && l.Vorgang.Zeitpunkt >= tagesbeginn, abbruch))
        {
            return;
        }

        var vorgang = db.NeuerVorgang(ablehnung is null ? "Auswertung gerechnet" : "Auswertung abgelehnt", ausfuehrung, zeit);
        var lauf = new Auswertungslauf { AuswertungsfrageId = bekannt ?? Anlegen(beschreibung, vorgang), Ablehnung = ablehnung };
        lauf.Durch(vorgang);
        db.Add(lauf);
        await db.SaveChangesAsync(abbruch);
    }

    private Task<Auswertungsrechte> RechteAsync(CancellationToken abbruch) => Auswertungsrechte.LadenAsync(db, ausfuehrung, zeit, mitglieder, abbruch);

    private IQueryable<Auswertungslauf> MeineLaeufe() => db.Q<Auswertungslauf>().Where(l => l.Vorgang.HandelndePersonId == ausfuehrung.PersonId);

    private async Task<Auswertungsvorlage> EigeneAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Auswertungsvorlage>().FirstOrDefaultAsync(v => v.Id == id && v.BeendetDurchId == null && v.AngelegtDurch.HandelndePersonId == ausfuehrung.PersonId, abbruch)
        ?? throw new FachlicherFehler("NICHT_EIGENE_AUSWERTUNG", "Diese Auswertung gibt es nicht mehr, oder sie gehört jemand anderem. Speichern Sie sie als eigene neue.");

    private async Task<Guid> FrageAsync(Auswertungsbeschreibung b, Vorgang vorgang, CancellationToken abbruch) => await BekannteFrageAsync(b, abbruch) ?? Anlegen(b, vorgang);

    private async Task<Guid?> BekannteFrageAsync(Auswertungsbeschreibung b, CancellationToken abbruch)
    {
        var (art, von, bis) = (b.Zeitraum.Art, b.Zeitraum.Von, b.Zeitraum.Bis);
        var aehnliche = await BeschreibungenAsync(db.Q<Auswertungsfrage>().Where(f => f.Kennzahl == b.Kennzahl && f.Zeitraumart == art && f.Von == von && f.Bis == bis && f.Darstellung == b.Darstellung), abbruch);
        return aehnliche.Where(a => a.Value.Auswahl == b.Auswahl && a.Value.Dimensionen.SequenceEqual(b.Dimensionen)).Select(a => (Guid?)a.Key).FirstOrDefault();
    }

    private Guid Anlegen(Auswertungsbeschreibung b, Vorgang vorgang)
    {
        var frage = new Auswertungsfrage { Kennzahl = b.Kennzahl, Zeitraumart = b.Zeitraum.Art, Von = b.Zeitraum.Von, Bis = b.Zeitraum.Bis, Darstellung = b.Darstellung };
        frage.Durch(vorgang);
        db.Add(frage);
        db.AddRange(b.Dimensionen.Select((d, i) => new Frageaufteilung { AuswertungsfrageId = frage.Id, Position = i, Dimension = d }));
        db.AddRange(b.Filter.SelectMany(f => f.Value.Distinct().Select(w => new Fragefilter { AuswertungsfrageId = frage.Id, Dimension = f.Key, Wert = w })));
        return frage.Id;
    }

    private async Task<Dictionary<Guid, Auswertungsbeschreibung>> BeschreibungenAsync(IQueryable<Auswertungsfrage> welche, CancellationToken abbruch)
    {
        var fragen = await welche.AsNoTracking().ToListAsync(abbruch);
        var ids = fragen.Select(f => f.Id).ToList();
        var aufteilungen = (await db.Q<Frageaufteilung>().AsNoTracking().Where(a => ids.Contains(a.AuswertungsfrageId)).ToListAsync(abbruch)).ToLookup(a => a.AuswertungsfrageId);
        var filter = (await db.Q<Fragefilter>().AsNoTracking().Where(a => ids.Contains(a.AuswertungsfrageId)).ToListAsync(abbruch)).ToLookup(a => a.AuswertungsfrageId);
        return fragen.ToDictionary(f => f.Id, f => new Auswertungsbeschreibung(f.Kennzahl, [.. aufteilungen[f.Id].OrderBy(a => a.Position).Select(a => a.Dimension)],
            filter[f.Id].GroupBy(x => x.Dimension).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(x => x.Wert).Order(StringComparer.CurrentCulture)]),
            new(f.Zeitraumart, f.Von, f.Bis), f.Darstellung));
    }
}
