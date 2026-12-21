using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Sponsoring;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Turniere;

/// <summary>Ein Schritt des Folienplans zur Bearbeitung.</summary>
public sealed record Planschritt(Folienart Art, int DauerSekunden, Folienbedingung Bedingung);

/// <summary>Hinweis zur Anzeige und Pflege.</summary>
public sealed record HinweisAnsicht(Guid Id, string Titel, string Text, string? Ort, DateTimeOffset? SichtbarAb, DateTimeOffset? SichtbarBis, bool SichtbarJetzt);

/// <summary>Fundsachen-Folie (UC-2005): nur unkritische Sachen mit Beschreibung; von Wertsachen und Hilfsmitteln nur, dass es welche gibt.</summary>
public sealed record FundFolie(IReadOnlyList<(Fundkategorie Kategorie, string Beschreibung)> Sachen, int Weitere, bool Wertsachen)
{
    public const int Hoechstzahl = 6;

    public bool Leer => Sachen.Count == 0 && !Wertsachen;
}

/// <summary>Was die Folien neben Spielen und Tabellen zeigen.</summary>
public sealed record Monitorinhalt(IReadOnlyList<HinweisAnsicht> Hinweise, FundFolie Fundsachen, IReadOnlyList<Sponsorlogo> Sponsoren, IReadOnlyList<Servicepunkt> Service);

/// <summary>
/// Monitorinhalte (Modul 9): Hinweisfolien und Folienpläne je Turnier bzw. je Monitor. Lesen ist öffentlich (der Monitor läuft ohne
/// Anmeldung); ändern darf die Turnierleitung.
/// </summary>
public sealed class MonitorDienst(Datenbank db, TurnierDienst turniere, IAusfuehrung ausfuehrung, TimeProvider zeit, Turnierereignisse ereignisse)
{
    public async Task<IReadOnlyList<HinweisAnsicht>> HinweiseAsync(Guid turnierId, bool nurSichtbare, CancellationToken abbruch = default)
    {
        var jetzt = zeit.GetUtcNow();
        var alle = await db.Q<Hinweisfolie>().AsNoTracking().Where(h => h.TurnierId == turnierId).OrderBy(h => h.Reihenfolge).ThenBy(h => h.Id).ToListAsync(abbruch);
        return alle.Where(h => !nurSichtbare || h.Sichtbar(jetzt))
            .Select(h => new HinweisAnsicht(h.Id, h.Titel, h.Text, h.Ort, h.SichtbarAb, h.SichtbarBis, h.Sichtbar(jetzt))).ToList();
    }

    public async Task<NaechsteSchritte> HinweisAnlegenAsync(Guid turnierId, string titel, string text, string? ort, DateTimeOffset? ab = null,
        DateTimeOffset? bis = null, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(titel) || string.IsNullOrWhiteSpace(text))
        {
            throw new FachlicherFehler("TEXT_FEHLT", "Bitte Überschrift und Text der Hinweisfolie angeben.");
        }

        if (ab is not null && bis is not null && bis <= ab)
        {
            throw new FachlicherFehler("ZEITRAUM", "„Sichtbar bis“ muss nach „sichtbar ab“ liegen.");
        }

        var naechste = await db.Q<Hinweisfolie>().Where(h => h.TurnierId == turnierId).Select(h => (int?)h.Reihenfolge).MaxAsync(abbruch) ?? 0;
        var hinweis = new Hinweisfolie
        {
            TurnierId = turnierId, Titel = titel.Trim(), Text = text.Trim(), Ort = string.IsNullOrWhiteSpace(ort) ? null : ort.Trim(),
            Reihenfolge = naechste + 1, SichtbarAb = ab, SichtbarBis = bis,
        };
        hinweis.AngelegtVon(db.NeuerVorgang("Hinweisfolie angelegt", ausfuehrung, zeit));
        db.Add(hinweis);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Hinweis „{titel.Trim()}“ ist auf den Monitoren.");
    }

    /// <summary>Blendet einen Hinweis ab jetzt aus (der Eintrag bleibt für die Nachvollziehbarkeit).</summary>
    public async Task<NaechsteSchritte> HinweisAusblendenAsync(Guid hinweisId, CancellationToken abbruch = default)
    {
        var h = await db.Q<Hinweisfolie>().FirstOrDefaultAsync(x => x.Id == hinweisId, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Hinweis gibt es nicht.");
        (await turniere.DarfLeitenAsync(h.TurnierId, abbruch)).Sicherstellen();
        var vorgang = db.NeuerVorgang("Hinweisfolie ausgeblendet", ausfuehrung, zeit);
        h.SichtbarBis = vorgang.Zeitpunkt;
        h.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(h.TurnierId);
        return NaechsteSchritte.Mit($"Hinweis „{h.Titel}“ ist ausgeblendet.");
    }

    /// <summary>Plan eines Monitors: eigener Plan, sonst der des Turniers, sonst die Vorgabe. <c>Eigener</c> sagt, woher er kommt.</summary>
    public async Task<(IReadOnlyList<Planschritt> Schritte, bool Eigener)> PlanAsync(Guid turnierId, Guid? geraetId, CancellationToken abbruch = default)
    {
        var schritte = await db.Q<Folienplanschritt>().AsNoTracking()
            .Where(f => f.TurnierId == turnierId && (f.ZugangslinkId == geraetId || f.ZugangslinkId == null))
            .ToListAsync(abbruch);
        var eigene = schritte.Where(f => f.ZugangslinkId == geraetId).OrderBy(f => f.Position).ToList();
        var gewaehlt = eigene.Count > 0 ? eigene : schritte.Where(f => f.ZugangslinkId == null).OrderBy(f => f.Position).ToList();
        return gewaehlt.Count > 0
            ? (gewaehlt.Select(f => new Planschritt(f.Art, f.DauerSekunden, f.Bedingung)).ToList(), eigene.Count > 0)
            : (Folienplan.Vorgabe.Select(v => new Planschritt(v.Art, v.Dauer, v.Bedingung)).ToList(), false);
    }

    /// <summary>Folien für den Monitor jetzt (Bedingungen und sichtbare Hinweise berücksichtigt).</summary>
    public async Task<(IReadOnlyList<Folie> Folien, Monitorinhalt Inhalt)> FolienAsync(Guid turnierId, Guid? geraetId,
        Turnierphase phase, CancellationToken abbruch = default)
    {
        var (plan, _) = await PlanAsync(turnierId, geraetId, abbruch);
        var hinweise = await HinweiseAsync(turnierId, true, abbruch);
        var fund = await FundsachenAsync(turnierId, abbruch);
        var sponsoren = await SponsoringDienst.LogosAsync(db, Vereinszeit.Heute(zeit), abbruch);
        var service = await GastserviceDienst.PunkteAsync(db, await db.Q<Turnier>().Where(t => t.Id == turnierId).Select(t => t.VeranstaltungId).FirstOrDefaultAsync(abbruch), abbruch);
        return (Folienplan.Folgen(plan.Select(p => (p.Art, p.DauerSekunden, p.Bedingung)).ToList(), phase, hinweise.Count, !fund.Leer, sponsoren.Count > 0, service.Count > 0), new(hinweise, fund, sponsoren, service));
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
        return new FundFolie(zeigbar.Take(FundFolie.Hoechstzahl).Select(s => (s.Kategorie, s.Beschreibung)).ToList(),
            Math.Max(0, zeigbar.Count - FundFolie.Hoechstzahl), zeigbar.Count < offen.Count);
    }

    /// <summary>Setzt den Plan des Turniers (<paramref name="geraetId"/> leer) oder eines Monitors; ein leerer Plan stellt die Vorgabe wieder her.</summary>
    public async Task<NaechsteSchritte> PlanSetzenAsync(Guid turnierId, Guid? geraetId, IReadOnlyList<Planschritt> schritte, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(schritte);
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (geraetId is { } g && !await db.Q<Zugangslink>().AnyAsync(x => x.Id == g && x.TurnierId == turnierId && x.Art == Zugangslinkart.Monitor, abbruch))
        {
            throw new FachlicherFehler("UNBEKANNT", "Diesen Monitor gibt es in diesem Turnier nicht.");
        }

        if (schritte.Any(s => s.DauerSekunden is < 3 or > 300))
        {
            throw new FachlicherFehler("DAUER", "Eine Folie steht 3 bis 300 Sekunden.");
        }

        var vorgang = db.NeuerVorgang(schritte.Count == 0 ? "Folienplan zurückgesetzt" : "Folienplan gesetzt", ausfuehrung, zeit);
        db.RemoveRange(await db.Q<Folienplanschritt>().Where(f => f.TurnierId == turnierId && f.ZugangslinkId == geraetId).ToListAsync(abbruch));
        await db.SaveChangesAsync(abbruch);   // erst löschen, dann neu: eindeutige Positionen
        foreach (var (s, i) in schritte.Select((s, i) => (s, i)))
        {
            var schritt = new Folienplanschritt
            {
                TurnierId = turnierId, ZugangslinkId = geraetId, Position = i + 1, Art = s.Art, DauerSekunden = s.DauerSekunden, Bedingung = s.Bedingung,
            };
            schritt.AngelegtVon(vorgang);
            db.Add(schritt);
        }

        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit(schritte.Count == 0
            ? geraetId is null ? "Folienplan auf die Vorgabe zurückgesetzt." : "Der Monitor folgt wieder dem Plan des Turniers."
            : $"Folienplan mit {schritte.Count} Schritten gespeichert; die Monitore übernehmen ihn sofort.");
    }
}
