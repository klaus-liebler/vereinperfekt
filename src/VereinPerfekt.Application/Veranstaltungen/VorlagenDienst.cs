using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Veranstaltungen;

/// <param name="Fassung">Nummer der geltenden Fassung.</param>
/// <param name="Benutzt">So viele Veranstaltungen haben eine Fassung dieser Vorlage.</param>
public sealed record Vorlagenzeile(Guid Id, string Name, int Fassung, DateTimeOffset Vom, int Benutzt, IReadOnlyList<Vorlagenpunkt> Punkte);

/// <param name="Vorlagen">Vorlagen des Vereins.</param>
/// <param name="Vorschlaege">Mitgelieferte Listen, die es hier noch nicht als eigene Vorlage gibt.</param>
public sealed record Vorlagenliste(IReadOnlyList<Vorlagenzeile> Vorlagen, IReadOnlyList<(string Name, IReadOnlyList<Vorlagenpunkt> Punkte)> Vorschlaege, bool Pflegen);

public sealed record Anwendungszeile(string Vorlage, int Fassung, DateTimeOffset Am);

/// <summary>
/// Vorlagen für Checklisten (FA-1411). Beim Anwenden werden die Punkte zu eigenständigen Aufgaben kopiert; eine geänderte Checkliste lässt sich als
/// neue Fassung zurückspeichern (UC-1407), alte Fassungen bleiben.
/// </summary>
public sealed class VorlagenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen)
{
    private const int HoechstensPunkte = 200;

    public async Task<Vorlagenliste> ListeAsync(CancellationToken abbruch = default)
    {
        var vorlagen = await db.Q<Checklistenvorlage>().AsNoTracking().Where(v => v.BeendetDurchId == null).ToListAsync(abbruch);
        var ids = vorlagen.Select(v => v.Id).ToList();
        var fassungen = (await db.Q<Checklistenfassung>().AsNoTracking().Include(f => f.Vorgang).Where(f => ids.Contains(f.ChecklistenvorlageId)).ToListAsync(abbruch)).ToLookup(f => f.ChecklistenvorlageId);
        var neueste = ids.Select(id => fassungen[id].MaxBy(f => f.Nummer)!.Id).ToList();
        var punkte = (await db.Q<Checklistenpunkt>().AsNoTracking().Where(p => neueste.Contains(p.ChecklistenfassungId)).OrderBy(p => p.Reihenfolge).ToListAsync(abbruch)).ToLookup(p => p.ChecklistenfassungId);
        var benutzt = await (from a in db.Q<Vorlagenanwendung>()
                             join f in db.Q<Checklistenfassung>() on a.ChecklistenfassungId equals f.Id
                             group a.VeranstaltungId by f.ChecklistenvorlageId into g
                             select new { g.Key, Anzahl = g.Distinct().Count() }).ToDictionaryAsync(x => x.Key, x => x.Anzahl, abbruch);
        var zeilen = vorlagen.Select(v => (V: v, F: fassungen[v.Id].MaxBy(f => f.Nummer)!))
            .Select(x => new Vorlagenzeile(x.V.Id, x.V.Name, x.F.Nummer, x.F.Vorgang.Zeitpunkt, benutzt.GetValueOrDefault(x.V.Id), punkte[x.F.Id].Select(p => new Vorlagenpunkt(p.Ebene, p.Text, p.Fristtage, p.Rolle, p.Meldeart)).ToList()))
            .OrderBy(z => z.Name, StringComparer.CurrentCulture).ToList();
        return new(zeilen, Checklistenvorschlaege.Alle.Where(v => zeilen.All(z => !Gleich(z.Name, v.Name))).ToList(), (await veranstaltungen.EinheitenAsync(abbruch)).Count > 0);
    }

    /// <summary>Welche Vorlagen in der Checkliste einer Veranstaltung stecken.</summary>
    public async Task<IReadOnlyList<Anwendungszeile>> AngewendetAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        return (await (from a in db.Q<Vorlagenanwendung>()
                       join f in db.Q<Checklistenfassung>() on a.ChecklistenfassungId equals f.Id
                       join v in db.Q<Checklistenvorlage>() on f.ChecklistenvorlageId equals v.Id
                       where a.VeranstaltungId == veranstaltungId
                       orderby a.Vorgang.Zeitpunkt
                       select new { v.Name, f.Nummer, a.Vorgang.Zeitpunkt }).ToListAsync(abbruch)).Select(x => new Anwendungszeile(x.Name, x.Nummer, x.Zeitpunkt)).ToList();
    }

    /// <summary>Mitgelieferte Liste als eigene Vorlage übernehmen.</summary>
    public async Task<NaechsteSchritte> VorschlagUebernehmenAsync(string name, CancellationToken abbruch = default)
    {
        await SicherstellenAsync(abbruch);
        if ((await ListeAsync(abbruch)).Vorschlaege.FirstOrDefault(v => v.Name == name) is not { Name: not null } vorschlag)
        {
            throw new FachlicherFehler("UNBEKANNT", "Diese Liste gibt es nicht oder nicht mehr als Vorschlag.");
        }

        var vorgang = db.NeuerVorgang("Checklistenvorlage angelegt", ausfuehrung, zeit);
        Fassung(Anlegen(vorschlag.Name, vorgang).Id, 1, vorschlag.Punkte, vorgang);
        await db.SaveChangesAsync(abbruch);
        return Schritte($"„{name}“ ist jetzt eine Vorlage Ihres Vereins.");
    }

    /// <summary>Checkliste einer Veranstaltung als Vorlage speichern: neu mit Namen oder als nächste Fassung einer bestehenden. Personen kommen nie mit.</summary>
    public async Task<NaechsteSchritte> AusVeranstaltungAsync(Guid veranstaltungId, Guid? vorlageId, string? name, CancellationToken abbruch = default)
    {
        await SicherstellenAsync(abbruch);
        var v = await veranstaltungen.LadenAsync(veranstaltungId, abbruch);
        (await veranstaltungen.LeitenAsync(v, abbruch)).Sicherstellen();
        var punkte = (await Aufgabenbezug.AufgabenAsync(db, veranstaltungId, abbruch)).Select(a => new Vorlagenpunkt(a.Ebene!.Value, a.Text, Aufgabenregeln.Tage(a, v.ErsterTag), a.Rolle, a.Meldeart)).ToList();
        if (punkte.Count == 0)
        {
            throw new FachlicherFehler("CHECKLISTE_LEER", "Die Checkliste ist noch leer.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync("Checklistenvorlagen", abbruch);   // gegen doppelte Namen und Nummern
        var vorgang = db.NeuerVorgang("Checkliste als Vorlage gespeichert", ausfuehrung, zeit);
        Checklistenvorlage vorlage;
        if (vorlageId is { } id)
        {
            vorlage = await LadenAsync(id, abbruch);
        }
        else
        {
            name = VersammlungsDienst.Kurz(name, "Bitte der Vorlage einen Namen geben");
            if ((await db.Q<Checklistenvorlage>().Where(x => x.BeendetDurchId == null).Select(x => x.Name).ToListAsync(abbruch)).Any(n => Gleich(n, name)))
            {
                throw new FachlicherFehler("NAME_VERGEBEN", "Eine Vorlage mit diesem Namen gibt es schon. Wählen Sie sie aus, dann entsteht eine neue Fassung.");
            }

            vorlage = Anlegen(name, vorgang);
        }

        var nummer = (await db.Q<Checklistenfassung>().Where(f => f.ChecklistenvorlageId == vorlage.Id).MaxAsync(f => (int?)f.Nummer, abbruch) ?? 0) + 1;
        Fassung(vorlage.Id, nummer, punkte, vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return VeranstaltungsDienst.Schritte(veranstaltungId, $"Gespeichert als Vorlage „{vorlage.Name}“, Fassung {nummer}.");
    }

    /// <summary>Vorlage direkt anlegen oder ändern: Alle Punkte zusammen ergeben eine neue Fassung; ändert sich nur der Name, bleibt es bei der geltenden.</summary>
    /// <param name="vorlageId">Leer = neue Vorlage.</param>
    /// <param name="fassung">Fassung, die beim Öffnen galt; hat inzwischen jemand gespeichert, wird nichts überschrieben.</param>
    public async Task<NaechsteSchritte> SpeichernAsync(Guid? vorlageId, int fassung, string? name, IReadOnlyList<Vorlagenpunkt> punkte, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(punkte);
        await SicherstellenAsync(abbruch);
        name = VersammlungsDienst.Kurz(name, "Bitte der Vorlage einen Namen geben");
        if (punkte.Count is 0 or > HoechstensPunkte)
        {
            throw new FachlicherFehler("PUNKTE_UNGUELTIG", $"Eine Vorlage braucht mindestens einen und höchstens {HoechstensPunkte} Punkte.");
        }

        punkte = [.. punkte.Select(p => p with { Text = VersammlungsDienst.Kurz(p.Text, "Bitte bei jedem Punkt sagen, was zu tun ist") })];
        if (punkte.Any(p => !Enum.IsDefined(p.Ebene) || p.Rolle is { } r && !Enum.IsDefined(r) || p.Fristtage is not null && p.Meldeart is not null || p.Fristtage is < -Aufgabenregeln.HoechstensTage or > Aufgabenregeln.HoechstensTage
                             || p.Meldeart is { } m && (!Enum.IsDefined(m) || m == Domain.Repertoire.Meldeart.Auffuehrungsrecht)))
        {
            throw new FachlicherFehler("FRIST_UNGUELTIG", $"Bitte höchstens {Aufgabenregeln.HoechstensTage} Tage vor oder nach der Veranstaltung angeben.");
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync("Checklistenvorlagen", abbruch);
        if ((await db.Q<Checklistenvorlage>().Where(x => x.BeendetDurchId == null && x.Id != vorlageId).Select(x => x.Name).ToListAsync(abbruch)).Any(n => Gleich(n, name)))
        {
            throw new FachlicherFehler("NAME_VERGEBEN", "Eine Vorlage mit diesem Namen gibt es schon.");
        }

        var vorgang = db.NeuerVorgang(vorlageId is null ? "Checklistenvorlage angelegt" : "Checklistenvorlage geändert", ausfuehrung, zeit);
        var nummer = 1;
        if (vorlageId is { } id)
        {
            var vorlage = await LadenAsync(id, abbruch);
            var gilt = await db.Q<Checklistenfassung>().Where(f => f.ChecklistenvorlageId == id).OrderByDescending(f => f.Nummer).FirstAsync(abbruch);
            if (gilt.Nummer != fassung)
            {
                throw new FachlicherFehler("INZWISCHEN_GEAENDERT", $"Inzwischen gibt es Fassung {gilt.Nummer}. Bitte die Vorlage neu öffnen, damit nichts verloren geht.");
            }

            var bisher = await db.Q<Checklistenpunkt>().AsNoTracking().Where(p => p.ChecklistenfassungId == gilt.Id).OrderBy(p => p.Reihenfolge).Select(p => new Vorlagenpunkt(p.Ebene, p.Text, p.Fristtage, p.Rolle, p.Meldeart)).ToListAsync(abbruch);
            var neueFassung = !bisher.SequenceEqual(punkte);
            if (!neueFassung && vorlage.Name == name)
            {
                return Schritte("Es hat sich nichts geändert.");
            }

            if (vorlage.Name != name)
            {
                vorlage.Name = name;
                vorlage.GeaendertVon(vorgang);
            }

            nummer = neueFassung ? gilt.Nummer + 1 : 0;
            if (neueFassung)
            {
                Fassung(id, nummer, punkte, vorgang);
            }
        }
        else
        {
            Fassung(Anlegen(name, vorgang).Id, nummer, punkte, vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        await (transaktion?.CommitAsync(abbruch) ?? Task.CompletedTask);
        return Schritte(nummer == 0 ? $"Die Vorlage heißt jetzt „{name}“." : $"Gespeichert als „{name}“, Fassung {nummer}. Bestehende Checklisten bleiben, wie sie sind.");
    }

    /// <summary>Punkte der geltenden Fassung in die Checkliste kopieren; zum zweiten Mal nur ausdrücklich.</summary>
    public async Task<NaechsteSchritte> AnwendenAsync(Guid veranstaltungId, Guid vorlageId, Guid? punktId, bool nochmal, CancellationToken abbruch = default)
    {
        await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var vorlage = await LadenAsync(vorlageId, abbruch);
        if (!nochmal && await (from a in db.Q<Vorlagenanwendung>()
                               join f in db.Q<Checklistenfassung>() on a.ChecklistenfassungId equals f.Id
                               where a.VeranstaltungId == veranstaltungId && f.ChecklistenvorlageId == vorlageId
                               select a).AnyAsync(abbruch))
        {
            throw new FachlicherFehler("SCHON_ANGEWENDET", $"„{vorlage.Name}“ steckt schon in dieser Checkliste, die Punkte stünden doppelt da. Kreuzen Sie „noch einmal“ an, wenn Sie das möchten.");
        }

        var fassung = await db.Q<Checklistenfassung>().Where(f => f.ChecklistenvorlageId == vorlageId).OrderByDescending(f => f.Nummer).FirstAsync(abbruch);
        var punkte = await db.Q<Checklistenpunkt>().AsNoTracking().Where(p => p.ChecklistenfassungId == fassung.Id).OrderBy(p => p.Reihenfolge).ToListAsync(abbruch);
        var vorgang = db.NeuerVorgang("Checklistenvorlage angewendet", ausfuehrung, zeit);
        var reihenfolge = (await Aufgabenbezug.AufgabenAsync(db, veranstaltungId, abbruch)).LastOrDefault()?.Reihenfolge ?? 0;
        foreach (var p in punkte)
        {
            var a = new Aufgabe { Ebene = p.Ebene, Text = p.Text, Fristtage = p.Fristtage, Meldeart = p.Meldeart, Rolle = p.Rolle, Reihenfolge = ++reihenfolge };
            await Aufgabenbezug.SetzenAsync(db, a, veranstaltungId, punktId, abbruch);
            a.AngelegtVon(vorgang);
            db.Add(a);
        }

        var anwendung = new Vorlagenanwendung { VeranstaltungId = veranstaltungId, ChecklistenfassungId = fassung.Id };
        anwendung.Durch(vorgang);
        db.Add(anwendung);
        await db.SaveChangesAsync(abbruch);
        return VeranstaltungsDienst.Schritte(veranstaltungId, $"{punkte.Count} Punkte aus „{vorlage.Name}“ stehen in der Checkliste.");
    }

    /// <summary>Nicht mehr anbieten; Checklisten daraus bleiben, wie sie sind.</summary>
    public async Task<NaechsteSchritte> EntfernenAsync(Guid vorlageId, CancellationToken abbruch = default)
    {
        await SicherstellenAsync(abbruch);
        var v = await LadenAsync(vorlageId, abbruch);
        v.BeendetVon(db.NeuerVorgang("Checklistenvorlage entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte($"„{v.Name}“ wird nicht mehr angeboten.");
    }

    private static bool Gleich(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    private Checklistenvorlage Anlegen(string name, Vorgang vorgang)
    {
        var v = new Checklistenvorlage { Name = name };
        v.AngelegtVon(vorgang);
        db.Add(v);
        return v;
    }

    private void Fassung(Guid vorlage, int nummer, IReadOnlyList<Vorlagenpunkt> punkte, Vorgang vorgang)
    {
        var f = new Checklistenfassung { ChecklistenvorlageId = vorlage, Nummer = nummer };
        f.Durch(vorgang);
        db.Add(f);
        db.AddRange(punkte.Select((p, i) => new Checklistenpunkt { ChecklistenfassungId = f.Id, Reihenfolge = i + 1, Ebene = p.Ebene, Text = p.Text, Fristtage = p.Fristtage, Meldeart = p.Meldeart, Rolle = p.Rolle }));
    }

    private async Task<Checklistenvorlage> LadenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Checklistenvorlage>().FirstOrDefaultAsync(v => v.Id == id && v.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Vorlage gibt es nicht mehr.", abhilfe: new("Vorlagen", "veranstaltungen/vorlagen"));

    /// <summary>Vorlagen gehören dem ganzen Verein; pflegen kann sie, wer Veranstaltungen anlegen darf.</summary>
    private async Task SicherstellenAsync(CancellationToken abbruch)
    {
        if ((await veranstaltungen.EinheitenAsync(abbruch)).Count == 0)
        {
            throw new FachlicherFehler("NICHT_ANLEGEN", "Vorlagen pflegt, wer Veranstaltungen anlegen darf.", "Vorstand, Geschäftsführung, Leitung einer Abteilung oder Gruppe");
        }
    }

    private static NaechsteSchritte Schritte(string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Vorlagen", "/veranstaltungen/vorlagen", true));
}
