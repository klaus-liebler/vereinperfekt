using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Sponsoring;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Turniere;

/// <summary>Ein Schritt des Folienplans zur Bearbeitung.</summary>
public sealed record Planschritt(Folienart Art, int DauerSekunden, Folienbedingung Bedingung);

/// <summary>Hinweis zur Anzeige und Pflege.</summary>
public sealed record HinweisAnsicht(Guid Id, string Titel, string Text, string? Ort, DateTimeOffset? SichtbarAb, DateTimeOffset? SichtbarBis, bool SichtbarJetzt)
{
    public Guid? BildId { get; init; }

    public string? Bildtext { get; init; }

    public string? Planfeld { get; init; }
}

/// <summary>Bild, wie es die Folien zeigen.</summary>
public sealed record Folienbild(Guid Id, string Alternativtext);

/// <summary>Fundsachen-Folie (UC-2005): nur unkritische Sachen mit Beschreibung; von Wertsachen und Hilfsmitteln nur, dass es welche gibt.</summary>
public sealed record FundFolie(IReadOnlyList<(Fundkategorie Kategorie, string Beschreibung)> Sachen, int Weitere, bool Wertsachen)
{
    /// <summary>Fotos der gezeigten Sachen, soweit es welche gibt.</summary>
    public IReadOnlyList<Folienbild> Bilder { get; init; } = [];

    public const int Hoechstzahl = 6;

    public bool Leer => Sachen.Count == 0 && !Wertsachen;
}

/// <summary>Was die Folien neben Spielen und Tabellen zeigen.</summary>
public sealed record Monitorinhalt(IReadOnlyList<HinweisAnsicht> Hinweise, FundFolie Fundsachen, IReadOnlyList<Sponsorlogo> Sponsoren, IReadOnlyList<Servicepunkt> Service, Folienbild? Lageplan = null);

/// <summary>
/// Monitorinhalte (Modul 9): Hinweisfolien und Folienpläne je Turnier bzw. je Feldmonitor. Lesen ist öffentlich (der Monitor läuft ohne
/// Anmeldung); ändern darf die Turnierleitung.
/// </summary>
public sealed class MonitorDienst(Datenbank db, TurnierDienst turniere, IAusfuehrung ausfuehrung, TimeProvider zeit, Turnierereignisse ereignisse)
{
    public async Task<IReadOnlyList<HinweisAnsicht>> HinweiseAsync(Guid turnierId, bool nurSichtbare, CancellationToken abbruch = default)
    {
        var jetzt = zeit.GetUtcNow();
        var alle = await db.Q<Hinweisfolie>().AsNoTracking().Where(h => h.TurnierId == turnierId).OrderBy(h => h.Reihenfolge).ThenBy(h => h.Id).ToListAsync(abbruch);
        var texte = await Bilder.TexteAsync(db, alle.Select(h => h.BildId), abbruch);
        return alle.Where(h => !nurSichtbare || h.Sichtbar(jetzt))
            .Select(h => new HinweisAnsicht(h.Id, h.Titel, h.Text, h.Ort, h.SichtbarAb, h.SichtbarBis, h.Sichtbar(jetzt)) { BildId = h.BildId, Bildtext = h.BildId is { } b ? texte[b] : null, Planfeld = h.Planfeld }).ToList();
    }

    public async Task<NaechsteSchritte> HinweisAnlegenAsync(Guid turnierId, string titel, string text, string? ort, DateTimeOffset? ab = null,
        DateTimeOffset? bis = null, string? planfeld = null, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (ab is not null && bis is not null && bis <= ab)
        {
            throw new FachlicherFehler("ZEITRAUM", "„Sichtbar bis“ muss nach „sichtbar ab“ liegen.");
        }

        var naechste = await db.Q<Hinweisfolie>().Where(h => h.TurnierId == turnierId).Select(h => (int?)h.Reihenfolge).MaxAsync(abbruch) ?? 0;
        var hinweis = new Hinweisfolie { TurnierId = turnierId, Reihenfolge = naechste + 1, SichtbarAb = ab, SichtbarBis = bis };
        Fuellen(hinweis, titel, text, ort, planfeld);
        hinweis.AngelegtVon(db.NeuerVorgang("Hinweisfolie angelegt", ausfuehrung, zeit));
        db.Add(hinweis);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Hinweis „{titel.Trim()}“ ist auf den Monitoren.");
    }

    public async Task<NaechsteSchritte> HinweisAendernAsync(Guid hinweisId, string titel, string text, string? ort, string? planfeld, CancellationToken abbruch = default)
    {
        var h = await HinweisAsync(hinweisId, abbruch);
        Fuellen(h, titel, text, ort, planfeld);
        h.GeaendertVon(db.NeuerVorgang("Hinweisfolie geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(h.TurnierId);
        return NaechsteSchritte.Mit($"Hinweis „{h.Titel}“ ist geändert.");
    }

    /// <summary>Bild zur Folie; ohne Inhalt wird es entfernt.</summary>
    public async Task<NaechsteSchritte> HinweisBildAsync(Guid hinweisId, byte[]? inhalt, string? alternativtext, CancellationToken abbruch = default)
    {
        var h = await HinweisAsync(hinweisId, abbruch);
        var vorgang = db.NeuerVorgang("Bild der Hinweisfolie geändert", ausfuehrung, zeit);
        var alt = h.BildId;
        h.BildId = Bilder.Neu(db, vorgang, inhalt, alternativtext);
        h.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await AufraeumenAsync(alt, abbruch);
        ereignisse.Melden(h.TurnierId);
        return NaechsteSchritte.Mit(inhalt is null ? "Das Bild ist entfernt." : $"Das Bild steht auf der Folie „{h.Titel}“.");
    }

    /// <summary>Lageplan des Geländes für alle Hinweisfolien des Turniers.</summary>
    public async Task<NaechsteSchritte> LageplanAsync(Guid turnierId, byte[]? inhalt, string? alternativtext, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var (t, _) = await turniere.LadenAsync(turnierId, true, abbruch);
        var vorgang = db.NeuerVorgang("Lageplan geändert", ausfuehrung, zeit);
        var alt = t.LageplanId;
        t.LageplanId = Bilder.Neu(db, vorgang, inhalt, alternativtext);
        t.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await AufraeumenAsync(alt, abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit(inhalt is null ? "Der Lageplan ist entfernt." : "Der Lageplan ist gespeichert. Bitte prüfen, ob die Felder der Hinweise noch stimmen.");
    }

    public async Task<Folienbild?> LageplanAsync(Guid turnierId, CancellationToken abbruch = default) =>
        await (from t in db.Q<Turnier>() join b in db.Q<Bild>() on t.LageplanId equals b.Id where t.Id == turnierId select new Folienbild(b.Id, b.Alternativtext)).FirstOrDefaultAsync(abbruch);

    /// <summary>Bild einer Folie, öffentlich: nur, was gerade auf einem Monitor stehen darf.</summary>
    public async Task<(Dateiformat Format, byte[] Inhalt)?> BildAsync(Guid bildId, CancellationToken abbruch = default)
    {
        var jetzt = zeit.GetUtcNow();
        return await db.Q<Turnier>().AnyAsync(t => t.LageplanId == bildId, abbruch)
               || await db.Q<Hinweisfolie>().AnyAsync(h => h.BildId == bildId && (h.SichtbarAb == null || h.SichtbarAb <= jetzt) && (h.SichtbarBis == null || h.SichtbarBis > jetzt), abbruch)
               || await FundfotoAsync(bildId, abbruch)
            ? await Bilder.LadenAsync(db, bildId, abbruch) : null;
    }

    /// <summary>Fotos von Fundsachen nur, wenn die Turnierleitung die Folie „Fundsachen“ in den Plan genommen hat.</summary>
    private async Task<bool> FundfotoAsync(Guid bildId, CancellationToken abbruch) =>
        await db.Q<Fundsache>().AsNoTracking().FirstOrDefaultAsync(s => s.BildId == bildId && !db.Q<Fundsachenausgabe>().Any(a => a.FundsacheId == s.Id)
            && db.Q<Turnier>().Any(t => t.VeranstaltungId == s.VeranstaltungId && db.Q<Folienplanschritt>().Any(f => f.TurnierId == t.Id && f.Art == Folienart.Fundsachen)), abbruch) is { } sache && !Fundregeln.Wertsache(sache.Kategorie);

    /// <summary>Eine kopierte Veranstaltung teilt sich die Bilder mit der alten; gelöscht wird erst das letzte.</summary>
    private async Task AufraeumenAsync(Guid? bild, CancellationToken abbruch)
    {
        if (bild is { } b && !await db.Q<Hinweisfolie>().AnyAsync(h => h.BildId == b, abbruch) && !await db.Q<Turnier>().AnyAsync(t => t.LageplanId == b, abbruch))
        {
            await Bilder.LoeschenAsync(db, b, abbruch);
        }
    }

    private static void Fuellen(Hinweisfolie h, string titel, string text, string? ort, string? planfeld)
    {
        if (string.IsNullOrWhiteSpace(titel) || string.IsNullOrWhiteSpace(text))
        {
            throw new FachlicherFehler("TEXT_FEHLT", "Bitte Überschrift und Text der Hinweisfolie angeben.");
        }

        var feld = Lageplanfeld.Lesen(planfeld);
        if (feld is null && !string.IsNullOrWhiteSpace(planfeld))
        {
            throw new FachlicherFehler("PLANFELD", "Das Feld im Lageplan besteht aus einem Buchstaben von A bis J und einer Zahl von 1 bis 10, z. B. C4.");
        }

        (h.Titel, h.Text, h.Ort, h.Planfeld) = (titel.Trim(), text.Trim(), string.IsNullOrWhiteSpace(ort) ? null : ort.Trim(), feld);
    }

    private async Task<Hinweisfolie> HinweisAsync(Guid id, CancellationToken abbruch)
    {
        var h = await db.Q<Hinweisfolie>().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Hinweis gibt es nicht.");
        (await turniere.DarfLeitenAsync(h.TurnierId, abbruch)).Sicherstellen();
        return h;
    }

    /// <summary>Zeigt einen ausgeblendeten Hinweis wieder, ohne Enddatum.</summary>
    public async Task<NaechsteSchritte> HinweisZeigenAsync(Guid hinweisId, CancellationToken abbruch = default)
    {
        var h = await HinweisAsync(hinweisId, abbruch);
        (h.SichtbarAb, h.SichtbarBis) = (null, null);
        h.GeaendertVon(db.NeuerVorgang("Hinweisfolie eingeblendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(h.TurnierId);
        return NaechsteSchritte.Mit($"Hinweis „{h.Titel}“ ist wieder auf den Monitoren.");
    }

    /// <summary>Blendet einen Hinweis ab jetzt aus (der Eintrag bleibt für die Nachvollziehbarkeit).</summary>
    public async Task<NaechsteSchritte> HinweisAusblendenAsync(Guid hinweisId, CancellationToken abbruch = default)
    {
        var h = await HinweisAsync(hinweisId, abbruch);
        var vorgang = db.NeuerVorgang("Hinweisfolie ausgeblendet", ausfuehrung, zeit);
        h.SichtbarBis = vorgang.Zeitpunkt;
        h.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(h.TurnierId);
        return NaechsteSchritte.Mit($"Hinweis „{h.Titel}“ ist ausgeblendet.");
    }

    /// <summary>Plan eines Monitors: eigener Plan, sonst der des Turniers, sonst die Vorgabe. <c>Eigener</c> sagt, woher er kommt.</summary>
    public async Task<(IReadOnlyList<Planschritt> Schritte, bool Eigener)> PlanAsync(Guid turnierId, int? feld, CancellationToken abbruch = default)
    {
        var schritte = await db.Q<Folienplanschritt>().AsNoTracking()
            .Where(f => f.TurnierId == turnierId && (f.Feld == feld || f.Feld == null))
            .ToListAsync(abbruch);
        var eigene = schritte.Where(f => f.Feld == feld).OrderBy(f => f.Position).ToList();
        var gewaehlt = eigene.Count > 0 ? eigene : schritte.Where(f => f.Feld == null).OrderBy(f => f.Position).ToList();
        return gewaehlt.Count > 0
            ? (gewaehlt.Select(f => new Planschritt(f.Art, f.DauerSekunden, f.Bedingung)).ToList(), eigene.Count > 0)
            : (Folienplan.Vorgabe.Select(v => new Planschritt(v.Art, v.Dauer, v.Bedingung)).ToList(), false);
    }

    /// <summary>Folien für den Monitor jetzt (Bedingungen und sichtbare Hinweise berücksichtigt).</summary>
    public async Task<(IReadOnlyList<Folie> Folien, Monitorinhalt Inhalt)> FolienAsync(Guid turnierId, int? feld,
        Turnierphase phase, CancellationToken abbruch = default)
    {
        var (plan, _) = await PlanAsync(turnierId, feld, abbruch);
        var hinweise = await HinweiseAsync(turnierId, true, abbruch);
        var fund = await FundsachenAsync(turnierId, abbruch);
        var sponsoren = await SponsoringDienst.LogosAsync(db, Vereinszeit.Heute(zeit), Domain.Sponsoring.Leistungsart.Monitor, abbruch);
        var service = await GastserviceDienst.PunkteAsync(db, await db.Q<Turnier>().Where(t => t.Id == turnierId).Select(t => t.VeranstaltungId).FirstOrDefaultAsync(abbruch), abbruch);
        return (Folienplan.Folgen(plan.Select(p => (p.Art, p.DauerSekunden, p.Bedingung)).ToList(), phase, hinweise.Count, !fund.Leer, sponsoren.Count > 0, service.Count > 0, live: true), new(hinweise, fund, sponsoren, service, hinweise.Any(h => h.Planfeld is not null) ? await LageplanAsync(turnierId, abbruch) : null));
    }

    /// <summary>
    /// Offene Fundsachen der Veranstaltung dieses Turniers für den Monitor. Öffentlich sichtbar, deshalb ohne Fundort und Aufbewahrungsort (wer die Sache
    /// abholt, kann den Fundort nennen) und bei Wertsachen und Hilfsmitteln auch ohne Kategorie (FA-2002, diskret).
    /// </summary>
    public async Task<FundFolie> FundsachenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var offen = await db.Q<Fundsache>().AsNoTracking()
            .Where(s => db.Q<Turnier>().Any(t => t.Id == turnierId && t.VeranstaltungId == s.VeranstaltungId)
                        && !db.Q<Fundsachenausgabe>().Any(a => a.FundsacheId == s.Id))
            .OrderByDescending(s => s.GefundenAm).ToListAsync(abbruch);
        var zeigbar = offen.Where(s => !Fundregeln.Wertsache(s.Kategorie)).ToList();
        var texte = await Bilder.TexteAsync(db, zeigbar.Take(FundFolie.Hoechstzahl).Select(s => s.BildId), abbruch);
        return new FundFolie(zeigbar.Take(FundFolie.Hoechstzahl).Select(s => (s.Kategorie, s.Beschreibung)).ToList(),
            Math.Max(0, zeigbar.Count - FundFolie.Hoechstzahl), zeigbar.Count < offen.Count) { Bilder = zeigbar.Take(FundFolie.Hoechstzahl).Where(s => s.BildId is not null).Select(s => new Folienbild(s.BildId!.Value, texte[s.BildId.Value])).ToList() };
    }

    /// <summary>Setzt den Plan des Turniers (<paramref name="feld"/> leer) oder eines Monitors; ein leerer Plan stellt die Vorgabe wieder her.</summary>
    public async Task<NaechsteSchritte> PlanSetzenAsync(Guid turnierId, int? feld, IReadOnlyList<Planschritt> schritte, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(schritte);
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (feld is { } n && !await db.Q<Turnier>().AnyAsync(t => t.Id == turnierId && n >= 1 && n <= t.Felder, abbruch))
        {
            throw new FachlicherFehler("UNBEKANNT", "Diesen Monitor gibt es in diesem Turnier nicht.");
        }

        if (schritte.Any(s => s.DauerSekunden is < 3 or > 300))
        {
            throw new FachlicherFehler("DAUER", "Eine Folie steht 3 bis 300 Sekunden.");
        }

        var vorgang = db.NeuerVorgang(schritte.Count == 0 ? "Folienplan zurückgesetzt" : "Folienplan gesetzt", ausfuehrung, zeit);
        db.RemoveRange(await db.Q<Folienplanschritt>().Where(f => f.TurnierId == turnierId && f.Feld == feld).ToListAsync(abbruch));
        await db.SaveChangesAsync(abbruch);   // erst löschen, dann neu: eindeutige Positionen
        foreach (var (s, i) in schritte.Select((s, i) => (s, i)))
        {
            var schritt = new Folienplanschritt
            {
                TurnierId = turnierId, Feld = feld, Position = i + 1, Art = s.Art, DauerSekunden = s.DauerSekunden, Bedingung = s.Bedingung,
            };
            schritt.AngelegtVon(vorgang);
            db.Add(schritt);
        }

        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit(schritte.Count == 0
            ? feld is null ? "Folienplan auf die Vorgabe zurückgesetzt." : "Der Monitor folgt wieder dem Plan des Turniers."
            : $"Folienplan mit {schritte.Count} Schritten gespeichert; die Monitore übernehmen ihn sofort.");
    }
}
