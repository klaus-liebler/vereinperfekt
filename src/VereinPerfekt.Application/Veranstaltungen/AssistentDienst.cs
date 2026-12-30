using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Veranstaltungen;

/// <param name="Vorlage">Mitgelieferte Vorlage.</param>
/// <param name="Einheiten">Für wen die angemeldete Person sie anwenden darf.</param>
/// <param name="Passend">Passt zur Art des Vereins.</param>
public sealed record Vorlagenangebot(Veranstaltungsvorlage Vorlage, IReadOnlyList<Einheitsangaben> Einheiten, bool Passend);

/// <param name="Art">Art des Punkts.</param>
/// <param name="Titel">Titel.</param>
/// <param name="Gewaehlt">Kommt auf die Tagesordnung.</param>
/// <param name="Grund">Bei Wahlen: warum das vorgeschlagen wird.</param>
public sealed record Punktvorschlag(Punktart Art, string Titel, bool Gewaehlt, string? Grund = null);

/// <param name="Tagesordnung">Vorschlag, wenn die Vorlage eine Versammlung enthält; vertagte Punkte kommen beim Anlegen dazu.</param>
/// <param name="LetzterEinladungstag">Spätester Tag für die Einladung nach der Ladungsfrist.</param>
/// <param name="AmtszeitFehlt">Für mindestens ein Amt steht die Amtszeit nicht in den Regeln aus der Satzung.</param>
public sealed record Assistentenvorschlag(IReadOnlyList<Punktvorschlag> Tagesordnung, DateOnly? LetzterEinladungstag, bool AmtszeitFehlt);

/// <param name="Vorlage">Schlüssel der Vorlage.</param>
/// <param name="Angaben">Rahmen; bei einer Versammlung braucht er einen Beginn.</param>
/// <param name="Form">Form der Versammlung.</param>
/// <param name="Onlinezugang">Zugang, wenn man online teilnehmen kann.</param>
/// <param name="Tagesordnung">Gewählte Punkte in ihrer Reihenfolge.</param>
/// <param name="Schichten">Helferschichten der Vorlage anlegen.</param>
/// <param name="Checkliste">Aufgaben der Vorlage in die Checkliste stellen.</param>
public sealed record Assistentenauftrag(string Vorlage, Veranstaltungsentwurf Angaben, Versammlungsform Form = Versammlungsform.Praesenz, string? Onlinezugang = null, IReadOnlyList<Punktvorlage>? Tagesordnung = null,
    bool Schichten = true, bool Checkliste = true);

/// <summary>
/// Veranstaltungen aus mitgelieferten Vorlagen anlegen (UC-1413, FA-1418), bei Versammlungen mit Vorschlägen für fällige Wahlen (UC-1210, FA-1208). Der
/// Assistent ruft nur die vorhandenen Dienste auf; deren Rechte und Prüfungen gelten.
/// </summary>
public sealed class AssistentDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen, VersammlungsDienst versammlungen, SchichtDienst schichten, VorlagenDienst vorlagen)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>Vorlagen, die die angemeldete Person anwenden darf, die zur Art des Vereins passenden zuerst.</summary>
    public async Task<IReadOnlyList<Vorlagenangebot>> VorlagenAsync(CancellationToken abbruch = default)
    {
        var veranstalten = await veranstaltungen.EinheitenAsync(abbruch);
        var einberufen = (await versammlungen.EinheitenAsync(abbruch)).Select(e => e.EinheitId).ToHashSet();
        var art = (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Vorlage.Art;
        return Veranstaltungsvorlagen.Mitgeliefert
            .Select(v => new Vorlagenangebot(v, veranstalten.Where(e => v.Einheiten.Contains(e.Art) && (v.Tagesordnung is null || einberufen.Contains(e.EinheitId))).OrderBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture).ToList(),
                v.Arten.Count == 0 || v.Arten.Contains(art)))
            .Where(a => a.Einheiten.Count > 0).OrderBy(a => a.Passend ? 0 : 1).ToList();
    }

    /// <summary>Tagesordnung und Fristen für eine Vorlage mit Versammlung; ohne Versammlung leer.</summary>
    public async Task<Assistentenvorschlag> VorschlagAsync(string schluessel, Guid einheitId, DateOnly datum, CancellationToken abbruch = default)
    {
        var v = Vorlage(schluessel);
        if (v.Tagesordnung is not { } punkte)
        {
            return new([], null, false);
        }

        (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, einheitId, abbruch)).Sicherstellen();
        var regeln = await Versammlungsrechte.RegelnAsync(db, einheitId, datum, abbruch);
        var wahlen = v.MitWahlen ? await WahlenAsync(einheitId, datum, regeln, abbruch) : [];
        var einzeln = wahlen.Select(w => new Punktvorschlag(Punktart.Wahl, $"Wahl: {Anzeige.Text(w.Rolle)}{(w.Plaetze > 1 ? $" ({w.Plaetze} Plätze)" : "")}", w.Vorausgewaehlt, w.Grund)).ToList();
        var fehlt = wahlen.Any(w => w.RegelFehlt);
        var tagesordnung = punkte.SelectMany(p => p.Art != Punktart.Wahl || !v.MitWahlen
            ? [new(p.Art, p.Titel, true)]
            // Der allgemeine Punkt bleibt nur, wenn unklar ist, was gewählt wird.
            : wahlen.Any(w => w.Vorausgewaehlt) ? einzeln : einzeln.Append(new(p.Art, p.Titel, fehlt, einzeln.Count == 0 ? "Nach den Amtszeiten im Programm steht keine Wahl an." : null))).ToList();
        return new(tagesordnung, regeln.LetzterEinladungstag(datum), fehlt);
    }

    /// <summary>Legt alles in einem Schritt an; schlägt etwas fehl, entsteht nichts.</summary>
    public async Task<(Guid Id, NaechsteSchritte Schritte)> AnlegenAsync(Assistentenauftrag a, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(a);
        var v = Vorlage(a.Vorlage);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        try
        {
            var (id, schritte) = v.Tagesordnung is null ? await veranstaltungen.AnlegenAsync(a.Angaben, abbruch) : await VersammlungAsync(v, a, abbruch);
            var beginn = a.Angaben.Datum.ToDateTime(a.Angaben.Beginn ?? v.Beginn);
            foreach (var p in v.Programm)
            {
                await veranstaltungen.ProgrammpunktAnlegenAsync(id, new(p.Art, p.Titel, TimeOnly.FromDateTime(beginn.AddMinutes(p.MinutenNachBeginn)), null, null), abbruch);
            }

            foreach (var s in a.Schichten ? v.Schichten : [])
            {
                var von = beginn.AddMinutes(s.MinutenNachBeginn);
                await schichten.AnlegenAsync(id, new(s.Titel, DateOnly.FromDateTime(von).DayNumber - a.Angaben.Datum.DayNumber, TimeOnly.FromDateTime(von), TimeOnly.FromDateTime(von.AddMinutes(s.DauerMinuten)), null, s.Bedarf, null, null, null), abbruch);
            }

            if (a.Checkliste && v.Checkliste is { } liste)
            {
                await ChecklisteAsync(id, liste, abbruch);
            }

            await transaktion.CommitAsync(abbruch);
            return (id, v.Turnier ? NaechsteSchritte.Mit($"„{a.Angaben.Name.Trim()}“ ist angelegt. Jetzt fehlt noch das Turnier.", new Folgeschritt("Turnier einrichten", $"/turniere/neu?veranstaltung={id}", true), new Folgeschritt("Zur Veranstaltung", $"/veranstaltungen/{id}")) : schritte);
        }
        catch
        {
            db.NeuBeginnen();   // nichts Halbes vormerken, wenn es jemand gleich noch einmal versucht
            throw;
        }
    }

    private async Task<(Guid Id, NaechsteSchritte Schritte)> VersammlungAsync(Veranstaltungsvorlage v, Assistentenauftrag a, CancellationToken abbruch)
    {
        var punkte = a.Tagesordnung ?? (await VorschlagAsync(v.Schluessel, a.Angaben.EinheitId, a.Angaben.Datum, abbruch)).Tagesordnung.Where(p => p.Gewaehlt).Select(p => new Punktvorlage(p.Art, p.Titel)).ToList();
        if (punkte.Count == 0)
        {
            throw new FachlicherFehler("TAGESORDNUNG_LEER", "Bitte mindestens einen Punkt für die Tagesordnung auswählen.");
        }

        var (id, schritte) = await versammlungen.AnlegenAsync(new(a.Angaben.EinheitId, a.Angaben.Name, a.Angaben.Datum, a.Angaben.Beginn ?? v.Beginn, a.Angaben.Ort, a.Form, a.Onlinezugang), punkte, null, abbruch);
        var rahmen = await db.Q<Versammlung>().Where(x => x.Id == id).Select(x => x.VeranstaltungId).SingleAsync(abbruch);
        return (rahmen, schritte);
    }

    /// <summary>Die Vorlage des Vereins mit diesem Namen geht der mitgelieferten vor; gibt es noch keine, wird die mitgelieferte übernommen.</summary>
    private async Task ChecklisteAsync(Guid id, string name, CancellationToken abbruch)
    {
        async Task<Guid?> SuchenAsync() => (await vorlagen.ListeAsync(abbruch)).Vorlagen.FirstOrDefault(z => string.Equals(z.Name, name, StringComparison.CurrentCultureIgnoreCase))?.Id;
        if (await SuchenAsync() is not { } vorlage)
        {
            await vorlagen.VorschlagUebernehmenAsync(name, abbruch);
            vorlage = (await SuchenAsync())!.Value;
        }

        await vorlagen.AnwendenAsync(id, vorlage, null, false, abbruch);
    }

    /// <summary>
    /// Amtszeiten beginnen mit der letzten Wahl: Bei einer Wiederwahl läuft die Funktion weiter, deshalb zählt auch eine angenommene Wahl in einer
    /// früheren Versammlung.
    /// </summary>
    private async Task<IReadOnlyList<Wahlvorschlag>> WahlenAsync(Guid einheitId, DateOnly datum, Satzungsregeln regeln, CancellationToken abbruch)
    {
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToListAsync(abbruch);
        var art = einheiten.FirstOrDefault(e => e.EinheitId == einheitId)?.Art ?? throw new FachlicherFehler("UNBEKANNT", "Diese Einheit gibt es nicht.");
        var ziele = einheiten.Where(e => art == Einheitsart.Verein ? e.Art is Einheitsart.Verein or Einheitsart.Gremium : e.EinheitId == einheitId).Select(e => e.EinheitId).ToList();
        var funktionen = await db.Gueltig<Funktion>(Heute).AsNoTracking().Where(f => ziele.Contains(f.EinheitId)).ToListAsync(abbruch);
        var wahlen = await (from o in db.Q<Abstimmungsoption>()
                            join a in db.Q<Abstimmung>() on o.AbstimmungId equals a.Id
                            join p in db.Q<Tagesordnungspunkt>() on a.TagesordnungspunktId equals p.Id
                            join s in db.Q<Versammlung>() on p.VersammlungId equals s.Id
                            join v in db.Q<Veranstaltung>() on s.VeranstaltungId equals v.Id
                            where o.Angenommen == true && a.BeendetDurchId == null && a.Rolle != null && a.EinheitId != null && ziele.Contains(a.EinheitId!.Value)
                            select new { o.PersonId, a.Rolle, a.EinheitId, v.Datum }).ToListAsync(abbruch);
        var inhaber = funktionen.Select(f => new Amtsdauer(f.Rolle, f.PersonId,
            wahlen.Where(w => w.PersonId == f.PersonId && w.Rolle == f.Rolle && w.EinheitId == f.EinheitId).Select(w => w.Datum).Append(f.GueltigVon).Max(), f.GueltigBis)).ToList();
        var ruecktritte = (await db.Q<Funktion>().Where(f => ziele.Contains(f.EinheitId) && f.ErsetztDurchId == null && f.GueltigBis != null && f.ErfasstDurch.Art == GliederungsDienst.Ruecktritt).Select(f => new { f.Rolle, f.PersonId, f.GueltigBis }).ToListAsync(abbruch))
            .Where(f => !funktionen.Any(x => x.PersonId == f.PersonId && x.Rolle == f.Rolle && (x.GueltigBis is null || x.GueltigBis > f.GueltigBis))).Select(f => (f.Rolle, f.GueltigBis!.Value)).ToList();
        // Ein eingetragener Rücktritt ist kein Ende der Amtszeit, sonst zählte derselbe Platz zweimal
        inhaber = inhaber.Where(i => !ruecktritte.Any(r => r.Rolle == i.Rolle && r.Value == i.Endet && i.Endet <= datum)).ToList();
        return Wahlregeln.Vorschlaege(art, datum, inhaber, regeln, ruecktritte);
    }

    private static Veranstaltungsvorlage Vorlage(string schluessel) =>
        Veranstaltungsvorlagen.Mitgeliefert.FirstOrDefault(v => v.Schluessel == schluessel) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Vorlage gibt es nicht.");
}
