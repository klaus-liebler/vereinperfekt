using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Veranstaltungen;

public sealed record Schichtentwurf(string Titel, int Tagversatz, TimeOnly Beginn, TimeOnly Ende, string? Ort, int Bedarf, int? Mindestalter, Qualifikation? Qualifikation, string? Bemerkung);

/// <param name="Vertreten">Man selbst, ein Kind oder eine begleitete Person.</param>
/// <param name="NachweisFehlt">Der verlangte Nachweis ist am Tag der Schicht nicht eingetragen.</param>
/// <param name="Minuten">Bestätigte Zeit.</param>
public sealed record Helferzeile(Guid ZusageId, Guid PersonId, string Name, bool Vertreten, bool SuchtErsatz, bool NachweisFehlt, int? Minuten);

/// <param name="Helfer">Die Leitung sieht alle Namen, andere nur sich und die eigene Familie.</param>
/// <param name="Eintragbar">Wen die angemeldete Person hier noch eintragen kann.</param>
public sealed record Schichtzeile(Guid Id, Schichtentwurf Angaben, DateTime Von, DateTime Bis, int Besetzt, int ErsatzGesucht, IReadOnlyList<Helferzeile> Helfer, IReadOnlyList<Personenwahl> Eintragbar, bool Begonnen, bool Vorbei)
{
    public int Frei => Math.Max(0, Angaben.Bedarf - Besetzt);
}

/// <summary>Andere Veranstaltung, die denselben Dienstplan bekommen kann (UC-1405).</summary>
/// <param name="Schichten">So viele Schichten hat sie schon.</param>
/// <param name="Gleich">Heißt genauso, z. B. eine weitere Vorstellung der Spielzeit.</param>
public sealed record Schichtziel(Guid Id, string Name, DateOnly Datum, int Schichten, bool Gleich);

/// <param name="Anfragbar">Einheiten, deren Mitglieder die Leitung um Hilfe bitten kann.</param>
/// <param name="Weitere">Kommende Veranstaltungen, die die Person auch leitet.</param>
public sealed record Schichtplan(IReadOnlyList<Schichtzeile> Schichten, bool Leiten, IReadOnlyList<Einheitsangaben> Anfragbar, DateTimeOffset? LetzteAnfrage, IReadOnlyList<Schichtziel> Weitere)
{
    public int Frei => Schichten.Where(s => !s.Begonnen).Sum(s => s.Frei);
}

/// <summary>
/// Arbeitseinsätze (UC-1401, UC-1402, FA-1401, FA-1402): Schichten mit Bedarf, Zusagen für sich und die Familie, Ersatzsuche, Anfragen, Erinnerung
/// am Vortag und bestätigte Stunden. Wer hilft, sieht nur die Leitung; alle anderen sehen freie Plätze.
/// </summary>
public sealed partial class SchichtDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen, AuswaertsDienst familie, Postausgang postausgang, IFeldschutz schutz, OeffentlicheAdresse adresse)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private DateTime Jetzt => Vereinszeit.Lokal(zeit.GetUtcNow());

    // ---- Lesen ----

    public async Task<Schichtplan> PlanAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var v = await veranstaltungen.SehenAsync(veranstaltungId, abbruch);
        return await PlanAsync(v, ich, (await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt, abbruch);
    }

    private async Task<Schichtplan> PlanAsync(Veranstaltung v, Guid ich, bool leiten, CancellationToken abbruch)
    {
        var veranstaltungId = v.Id;
        var schichten = (await db.Q<Schicht>().AsNoTracking().Where(s => s.VeranstaltungId == veranstaltungId && s.BeendetDurchId == null).ToListAsync(abbruch))
            .Select(s => (S: s, Z: Schichtregeln.Zeitraum(s, v.ErsterTag))).OrderBy(x => x.Z.Von).ThenBy(x => x.Z.Bis).ThenBy(x => x.S.Titel, StringComparer.CurrentCulture).ToList();
        var ids = schichten.Select(x => x.S.Id).ToList();
        var zusagen = (await db.Q<Schichtzusage>().AsNoTracking().Where(z => ids.Contains(z.SchichtId) && z.BeendetDurchId == null).OrderBy(z => z.Id).ToListAsync(abbruch)).ToLookup(z => z.SchichtId);
        var vertreten = await familie.VertreteneAsync(ich, abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, zusagen.SelectMany(g => g).Where(z => leiten || vertreten.Contains(z.PersonId)).Select(z => z.PersonId).Concat(vertreten).Distinct().ToList(), abbruch);
        var nachweise = leiten || vertreten.Count > 0 ? await NachweiseAsync(zusagen.SelectMany(g => g).Select(z => z.PersonId).Distinct().ToList(), abbruch) : [];
        var geburt = await GeburtAsync(vertreten, abbruch);
        var jetzt = Jetzt;
        var zeilen = schichten.Select(x =>
        {
            var (s, z) = x;
            var dabei = zusagen[s.Id].ToList();
            var ersatz = dabei.Count(d => d.ErsatzGesuchtDurchId is not null);
            var offen = !v.Beendet && z.Von > jetzt && (dabei.Count < s.Bedarf || ersatz > 0);
            return new Schichtzeile(s.Id, new(s.Titel, s.Tagversatz, s.Beginn, s.Ende, s.Ort, s.Bedarf, s.Mindestalter, s.Qualifikation, s.Bemerkung), z.Von, z.Bis, dabei.Count, ersatz,
                dabei.Where(d => leiten || vertreten.Contains(d.PersonId)).Select(d => new Helferzeile(d.Id, d.PersonId, namen.GetValueOrDefault(d.PersonId, "?"), vertreten.Contains(d.PersonId), d.ErsatzGesuchtDurchId is not null,
                    s.Qualifikation is { } q && !Gilt(nachweise, d.PersonId, q, DateOnly.FromDateTime(z.Von)), d.GeleisteteMinuten)).OrderBy(h => h.Name, StringComparer.CurrentCulture).ToList(),
                offen ? vertreten.Where(p => dabei.All(d => d.PersonId != p) && AltGenug(s, geburt.GetValueOrDefault(p), z.Von)).Select(p => new Personenwahl(p, namen.GetValueOrDefault(p, "?"))).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList() : [],
                z.Von <= jetzt, z.Bis <= jetzt);
        }).ToList();
        return new(zeilen, leiten && !v.Beendet, leiten ? await AnfragbarAsync(v, abbruch) : [],
            leiten ? await db.Q<Helferanfrage>().Where(a => a.VeranstaltungId == veranstaltungId).MaxAsync(a => (DateTimeOffset?)a.Vorgang.Zeitpunkt, abbruch) : null,
            leiten && !v.Beendet && zeilen.Count > 0 ? await WeitereAsync(v, abbruch) : []);
    }

    private async Task<IReadOnlyList<Schichtziel>> WeitereAsync(Veranstaltung v, CancellationToken abbruch)
    {
        var andere = (await veranstaltungen.ListeAsync(abbruch)).Kommende.Where(z => z.Leite && !z.Abgesagt && z.Id != v.Id).ToList();
        var ids = andere.Select(z => z.Id).ToList();
        var anzahl = await db.Q<Schicht>().Where(s => ids.Contains(s.VeranstaltungId) && s.BeendetDurchId == null).GroupBy(s => s.VeranstaltungId).ToDictionaryAsync(g => g.Key, g => g.Count(), abbruch);
        return [.. andere.Select(z => new Schichtziel(z.Id, z.Name, z.Datum, anzahl.GetValueOrDefault(z.Id), z.Name == v.Name)).OrderByDescending(z => z.Gleich).ThenBy(z => z.Datum)];
    }

    // ---- Plan pflegen ----

    public async Task<NaechsteSchritte> AnlegenAsync(Guid veranstaltungId, Schichtentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var v = await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var s = new Schicht { VeranstaltungId = veranstaltungId };
        Uebernehmen(s, e, v);
        s.AngelegtVon(db.NeuerVorgang("Schicht angelegt", ausfuehrung, zeit));
        db.Add(s);
        return await FertigAsync(veranstaltungId, $"„{s.Titel}“ steht im Schichtplan.", abbruch);
    }

    /// <summary>
    /// Derselbe Dienstplan für weitere Veranstaltungen, z. B. alle Vorstellungen einer Spielzeit (UC-1405). Zusagen wandern nicht mit; was dort schon mit gleichem Titel zur gleichen Zeit
    /// steht, bleibt, wie es ist. Alles oder nichts.
    /// </summary>
    public async Task<NaechsteSchritte> UebertragenAsync(Guid veranstaltungId, IReadOnlyCollection<Guid> ziele, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(ziele);
        await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var an = ziele.Where(z => z != veranstaltungId).Distinct().ToList();
        if (an.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_GEWAEHLT", "Bitte mindestens eine andere Veranstaltung wählen.");
        }

        var plan = await db.Q<Schicht>().AsNoTracking().Where(s => s.VeranstaltungId == veranstaltungId && s.BeendetDurchId == null).OrderBy(s => s.Id).ToListAsync(abbruch);
        var vorhanden = (await db.Q<Schicht>().AsNoTracking().Where(s => an.Contains(s.VeranstaltungId) && s.BeendetDurchId == null).ToListAsync(abbruch)).Select(s => (s.VeranstaltungId, s.Titel, s.Tagversatz, s.Beginn)).ToHashSet();
        var vorgang = db.NeuerVorgang("Dienstplan übernommen", ausfuehrung, zeit);
        var neu = 0;
        foreach (var ziel in an)
        {
            var v = await veranstaltungen.ZumLeitenAsync(ziel, abbruch);
            if (v.LetzterTag < Heute)
            {
                throw new FachlicherFehler("VORBEI", $"„{v.Name}“ ({v.Zeitraum()}) ist schon vorbei.");
            }

            foreach (var s in plan.Where(s => !vorhanden.Contains((ziel, s.Titel, s.Tagversatz, s.Beginn))))
            {
                var kopie = new Schicht { VeranstaltungId = ziel, Titel = s.Titel, Tagversatz = s.Tagversatz, Beginn = s.Beginn, Ende = s.Ende, Ort = s.Ort, Bedarf = s.Bedarf, Mindestalter = s.Mindestalter, Qualifikation = s.Qualifikation, Bemerkung = s.Bemerkung };
                kopie.AngelegtVon(vorgang);
                db.Add(kopie);
                neu++;
            }
        }

        return await FertigAsync(veranstaltungId, neu == 0 ? "Dort stehen alle Schichten schon." : $"{(neu == 1 ? "1 Schicht ist" : $"{neu} Schichten sind")} angelegt, verteilt auf {(an.Count == 1 ? "1 Veranstaltung" : $"{an.Count} Veranstaltungen")}. Mitglieder können sich dort sofort eintragen.", abbruch);
    }

    /// <summary>Ändern; verschiebt sich die Zeit, erfahren es alle, die zugesagt haben.</summary>
    public async Task<NaechsteSchritte> AendernAsync(Guid schichtId, Schichtentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (s, v) = await ZumLeitenAsync(schichtId, abbruch);
        var vorher = Schichtregeln.Zeitraum(s, v.ErsterTag);
        Uebernehmen(s, e, v);
        var vorgang = db.NeuerVorgang("Schicht geändert", ausfuehrung, zeit);
        s.GeaendertVon(vorgang);
        var neu = Schichtregeln.Zeitraum(s, v.ErsterTag);
        var informiert = neu == vorher ? 0 : await BenachrichtigenAsync(db, postausgang, vorgang, Heute, await HelferAsync(db, [s.Id], abbruch), v.Id, "Schicht verschoben",
            $"Die Schicht „{s.Titel}“ bei „{v.Name}“ ist jetzt {Wann(neu)}. Wenn Sie da nicht können, tragen Sie sich bitte aus.", abbruch);
        return await FertigAsync(v.Id, "Die Schicht ist geändert." + Informiert(informiert), abbruch);
    }

    public async Task<NaechsteSchritte> StreichenAsync(Guid schichtId, CancellationToken abbruch = default)
    {
        var (s, v) = await ZumLeitenAsync(schichtId, abbruch);
        var vorgang = db.NeuerVorgang("Schicht gestrichen", ausfuehrung, zeit);
        s.BeendetVon(vorgang);
        var informiert = await BenachrichtigenAsync(db, postausgang, vorgang, Heute, await HelferAsync(db, [s.Id], abbruch), v.Id, "Schicht entfällt", $"Die Schicht „{s.Titel}“ bei „{v.Name}“ ({Wann(Schichtregeln.Zeitraum(s, v.ErsterTag))}) entfällt.", abbruch);
        return await FertigAsync(v.Id, $"„{s.Titel}“ ist gestrichen." + Informiert(informiert), abbruch);
    }

    // ---- Zusagen ----

    /// <summary>
    /// Für sich, ein Kind oder eine begleitete Person zusagen; die Leitung trägt auch andere Volljährige ein. Ist die Schicht voll, aber jemand sucht
    /// Ersatz, wird diese Person abgelöst.
    /// </summary>
    public Task<NaechsteSchritte> EintragenAsync(Guid schichtId, Guid personId, CancellationToken abbruch = default) => EintragenAsync(schichtId, personId, null, abbruch);

    private async Task<NaechsteSchritte> EintragenAsync(Guid schichtId, Guid personId, Zugangslink? link, CancellationToken abbruch)
    {
        var ich = link?.PersonId ?? Angemeldet();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Helfer {personId}", abbruch);      // gegen zwei überlappende Zusagen derselben Person
        await db.SperrenAsync($"Schicht {schichtId}", abbruch);    // gegen mehr Zusagen als Plätze
        var (s, v) = await LadenAsync(schichtId, abbruch);
        if (link is null)
        {
            await veranstaltungen.SehenAsync(v.Id, abbruch);
        }
        else if (link.VeranstaltungId != v.Id)
        {
            throw Ungueltig();
        }

        var vertreten = (await familie.VertreteneAsync(ich, abbruch)).Contains(personId);
        if (!vertreten && !(link is null && (await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt && (await veranstaltungen.WaehlbareAsync(v, abbruch)).Any(p => p.Id == personId)))
        {
            throw new FachlicherFehler("NICHT_FUER_ANDERE", "Eintragen können Sie sich selbst und Ihre Kinder. Andere Volljährige trägt die Veranstaltungsleitung ein.", "Veranstaltungsleitung");
        }

        var zeitraum = Schichtregeln.Zeitraum(s, v.ErsterTag);
        if (v.Beendet || zeitraum.Von <= Jetzt)
        {
            throw new FachlicherFehler("SCHICHT_BEGONNEN", "Für diese Schicht kann man sich nicht mehr eintragen.");
        }

        if (!AltGenug(s, (await GeburtAsync([personId], abbruch)).GetValueOrDefault(personId), zeitraum.Von))
        {
            throw new FachlicherFehler("ZU_JUNG", $"Für diese Schicht muss man mindestens {s.Mindestalter} Jahre alt sein.");
        }

        var dabei = await db.Q<Schichtzusage>().Where(z => z.SchichtId == schichtId && z.BeendetDurchId == null).OrderBy(z => z.Id).ToListAsync(abbruch);
        if (dabei.Any(z => z.PersonId == personId))
        {
            throw new FachlicherFehler("SCHON_DABEI", "Diese Person ist schon eingetragen.");
        }

        var tag = v.Tag(s);
        var andere = await (from z in db.Q<Schichtzusage>()
                            join x in db.Q<Schicht>() on z.SchichtId equals x.Id
                            join r in db.Q<Veranstaltung>() on x.VeranstaltungId equals r.Id
                            where z.PersonId == personId && z.BeendetDurchId == null && x.BeendetDurchId == null && r.BeendetDurchId == null && r.ErsterTag.AddDays(x.Tagversatz) >= tag.AddDays(-1) && r.ErsterTag.AddDays(x.Tagversatz) <= tag.AddDays(1)
                            select new { x, r }).AsNoTracking().ToListAsync(abbruch);
        if (andere.FirstOrDefault(a => Schichtregeln.Ueberschneidet(Schichtregeln.Zeitraum(a.x, a.r.ErsterTag), zeitraum)) is { } doppelt)
        {
            throw new FachlicherFehler("UEBERSCHNEIDUNG", $"Zur selben Zeit ist schon „{doppelt.x.Titel}“ bei „{doppelt.r.Name}“ zugesagt.");
        }

        var vorgang = db.NeuerVorgang("Für Schicht zugesagt", ausfuehrung, zeit, zugangslink: link?.Id);
        if (dabei.Count >= s.Bedarf)
        {
            var abgeloest = dabei.Where(z => z.ErsatzGesuchtDurchId is not null).OrderBy(z => z.ErsatzGesuchtDurchId).FirstOrDefault() ?? throw new FachlicherFehler("SCHICHT_VOLL", "Diese Schicht ist inzwischen voll. Vielleicht passt eine andere?");
            abgeloest.BeendetVon(vorgang);
            await db.SaveChangesAsync(abbruch);
            await BenachrichtigenAsync(db, postausgang, vorgang, Heute, [abgeloest.PersonId], v.Id, "Ersatz gefunden", $"Für „{s.Titel}“ bei „{v.Name}“ ({Wann(zeitraum)}) springt jemand ein. Sie sind ausgetragen.", abbruch);
        }

        var neu = new Schichtzusage { SchichtId = schichtId, PersonId = personId };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        if (!vertreten)
        {
            await BenachrichtigenAsync(db, postausgang, vorgang, Heute, [personId], v.Id, "Für eine Schicht eingetragen", $"Die Veranstaltungsleitung hat Sie für „{s.Titel}“ bei „{v.Name}“ eingetragen, {Wann(zeitraum)}. Wenn das nicht passt, tragen Sie sich bitte aus.", abbruch);
        }

        var nachweis = s.Qualifikation is { } q && !Gilt(await NachweiseAsync([personId], abbruch), personId, q, DateOnly.FromDateTime(zeitraum.Von))
            ? $" Für diese Schicht braucht es: {Anzeige.Text(q)}. Bitte melden Sie sich dazu bei der Veranstaltungsleitung." : "";
        var fertig = await FertigAsync(v.Id, $"Danke! Eingetragen für „{s.Titel}“, {Wann(zeitraum)}.{nachweis}", abbruch);
        await transaktion.CommitAsync(abbruch);
        return fertig;
    }

    /// <summary>Austragen bis zum Beginn; die Leitung erfährt es.</summary>
    public Task<NaechsteSchritte> AustragenAsync(Guid zusageId, CancellationToken abbruch = default) => AustragenAsync(zusageId, null, abbruch);

    private async Task<NaechsteSchritte> AustragenAsync(Guid zusageId, Zugangslink? link, CancellationToken abbruch)
    {
        var (z, s, v, vertreten) = await ZusageAsync(zusageId, abbruch, link);
        VorBeginn(s, v);
        var vorgang = db.NeuerVorgang("Aus Schicht ausgetragen", ausfuehrung, zeit, zugangslink: link?.Id);
        z.BeendetVon(vorgang);
        var wann = Wann(Schichtregeln.Zeitraum(s, v.ErsterTag));
        if (vertreten)
        {
            var leitung = (await LeitendeAsync(v, abbruch)).Where(p => p != (link?.PersonId ?? ausfuehrung.PersonId)).ToList();
            await postausgang.PushEinstellenAsync(vorgang, leitung, "Helfer fehlt", $"„{s.Titel}“ bei „{v.Name}“: Jemand hat sich ausgetragen.", Link(v.Id), "Schicht", abbruch);
        }
        else
        {
            await BenachrichtigenAsync(db, postausgang, vorgang, Heute, [z.PersonId], v.Id, "Schicht entfällt für Sie", $"Die Veranstaltungsleitung hat Sie aus „{s.Titel}“ bei „{v.Name}“ ({wann}) ausgetragen.", abbruch);
        }

        return await FertigAsync(v.Id, $"Ausgetragen aus „{s.Titel}“, {wann}.", abbruch);
    }

    /// <summary>Ersatz suchen oder doch selbst kommen. Wer sucht, bleibt eingetragen, bis jemand übernimmt.</summary>
    public async Task<NaechsteSchritte> ErsatzSuchenAsync(Guid zusageId, bool sucht, CancellationToken abbruch = default)
    {
        var (z, s, v, _) = await ZusageAsync(zusageId, abbruch);
        VorBeginn(s, v);
        if (z.ErsatzGesuchtDurchId is not null != sucht)
        {
            var vorgang = db.NeuerVorgang(sucht ? "Ersatz für Schicht gesucht" : "Kein Ersatz mehr nötig", ausfuehrung, zeit);
            z.ErsatzGesuchtDurch = sucht ? vorgang : null;
            z.ErsatzGesuchtDurchId = sucht ? vorgang.Id : null;
            z.GeaendertVon(vorgang);
        }

        return await FertigAsync(v.Id, sucht ? "Der Platz ist als „Ersatz gesucht“ sichtbar. Bis jemand übernimmt, zählt Ihre Zusage weiter." : "Ihre Zusage gilt wieder fest.", abbruch);
    }

    // ---- Leitung: Anfragen, Nachweise, Stunden ----

    /// <summary>Bittet die Mitglieder einer Einheit um Hilfe oder, ohne Einheit, alle vom letzten Mal, außer wer schon dabei ist (FA-1402). Höchstens einmal am Tag je Gruppe.</summary>
    public async Task<NaechsteSchritte> AnfragenAsync(Guid veranstaltungId, Guid? einheitId, CancellationToken abbruch = default)
    {
        var v = await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        if (einheitId is null ? v.VorbildveranstaltungId is null : (await AnfragbarAsync(v, abbruch)).All(e => e.EinheitId != einheitId))
        {
            throw new FachlicherFehler("EINHEIT_UNGUELTIG", "Fragen können Sie die veranstaltende Einheit und ihre Gruppen.");
        }

        var frei = (await PlanAsync(veranstaltungId, abbruch)).Schichten.Where(s => !s.Begonnen && (s.Frei > 0 || s.ErsatzGesucht > 0)).ToList();
        if (frei.Count == 0)
        {
            throw new FachlicherFehler("ALLES_BESETZT", "Alle Schichten sind besetzt.");
        }

        var gestern = zeit.GetUtcNow().AddDays(-1);
        if (await db.Q<Helferanfrage>().AnyAsync(a => a.VeranstaltungId == veranstaltungId && a.EinheitId == einheitId && a.Vorgang.Zeitpunkt > gestern, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEFRAGT", "Diese Gruppe haben Sie in den letzten 24 Stunden schon gefragt.");
        }

        var vorgang = db.NeuerVorgang("Helfer angefragt", ausfuehrung, zeit);
        var a = new Helferanfrage { VeranstaltungId = veranstaltungId, EinheitId = einheitId };
        a.Durch(vorgang);
        db.Add(a);
        var dabei = await HelferAsync(db, (await db.Q<Schicht>().Where(s => s.VeranstaltungId == veranstaltungId && s.BeendetDurchId == null).Select(s => s.Id).ToListAsync(abbruch)), abbruch);
        var gefragt = einheitId is null ? await VorjahreshelferAsync(db, v, (await veranstaltungen.WaehlbareAsync(v, abbruch)).Select(p => p.Id).ToList(), Heute, abbruch) : (await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == einheitId && m.Status != Mitgliedsstatus.Ruhend).Select(m => m.PersonId).Distinct().ToListAsync(abbruch)).Except(dabei).ToList();
        var (anzahl, _) = await Familienpost.ZustellenAsync(db, postausgang, vorgang, Heute, gefragt, Link(v.Id), $"Helfer gesucht: {v.Name}",
            $"Für „{v.Name}“ {v.ImSatz()} fehlen noch Helferinnen und Helfer:\n\n{string.Join("\n", frei.Select(s => $"– {s.Angaben.Titel}, {Wann((s.Von, s.Bis))}: {(s.Frei > 0 ? $"{s.Frei} frei" : "Ersatz gesucht")}"))}\n\nEintragen können Sie sich in VereinPerfekt unter „Veranstaltungen“. Jede Stunde hilft.", Termine.Einladungspost.Helferanlass, abbruch, p => Linkabsatz(vorgang, v.Id, p));
        return await FertigAsync(veranstaltungId, anzahl == 0 ? "Niemand aus dieser Gruppe ist per Mail oder Handy erreichbar." : anzahl == 1 ? "1 Person ist angefragt." : $"{anzahl} Personen sind angefragt.", abbruch);
    }

    /// <summary>Nachweis einer eingetragenen Person festhalten (gesehen von der Leitung).</summary>
    public async Task<NaechsteSchritte> NachweisEintragenAsync(Guid zusageId, DateOnly ab, DateOnly? bis, CancellationToken abbruch = default)
    {
        var (z, s, v, _) = await ZusageAsync(zusageId, abbruch);
        (await veranstaltungen.LeitenAsync(v, abbruch)).Sicherstellen();
        if (s.Qualifikation is not { } q || ab > Heute || bis < ab)
        {
            throw new FachlicherFehler("DATUM_UNGUELTIG", "Bitte den Tag der Belehrung angeben, nicht in der Zukunft, und das Ende danach.");
        }

        await Finanzen.VerguetungsDienst.EintragenAsync(db, z.PersonId, q, ab, bis, db.NeuerVorgang("Nachweis eingetragen", ausfuehrung, zeit, "Nachweis gesehen"), abbruch);
        return await FertigAsync(v.Id, $"Nachweis „{Anzeige.Text(q)}“ ist eingetragen.", abbruch);
    }

    /// <summary>Geleistete Zeit einer Person bestätigen; 0 = war nicht da.</summary>
    public async Task<NaechsteSchritte> ZeitBestaetigenAsync(Guid zusageId, int minuten, CancellationToken abbruch = default)
    {
        var (z, s, v, _) = await ZusageAsync(zusageId, abbruch);
        (await veranstaltungen.LeitenAsync(v, abbruch)).Sicherstellen();
        if (minuten is < 0 or > 1440 || Schichtregeln.Zeitraum(s, v.ErsterTag).Von > Jetzt)
        {
            throw new FachlicherFehler("ZEIT_UNGUELTIG", "Bestätigen lassen sich höchstens 24 Stunden und erst, wenn die Schicht begonnen hat.");
        }

        z.GeleisteteMinuten = minuten;
        z.GeaendertVon(db.NeuerVorgang("Einsatzzeit bestätigt", ausfuehrung, zeit));
        return await FertigAsync(v.Id, "Die Zeit ist bestätigt.", abbruch);
    }

    /// <summary>Alle noch offenen Zeiten beendeter Schichten wie geplant bestätigen.</summary>
    public async Task<NaechsteSchritte> AlleBestaetigenAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        var v = await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var offen = await (from z in db.Q<Schichtzusage>()
                           join s in db.Q<Schicht>() on z.SchichtId equals s.Id
                           where s.VeranstaltungId == veranstaltungId && s.BeendetDurchId == null && z.BeendetDurchId == null && z.GeleisteteMinuten == null
                           select new { z, s }).ToListAsync(abbruch);
        offen = offen.Where(x => Schichtregeln.Zeitraum(x.s, v.ErsterTag).Bis <= Jetzt).ToList();
        if (offen.Count > 0)
        {
            var vorgang = db.NeuerVorgang("Einsatzzeiten wie geplant bestätigt", ausfuehrung, zeit);
            foreach (var x in offen)
            {
                x.z.GeleisteteMinuten = Schichtregeln.Minuten(Schichtregeln.Zeitraum(x.s, v.ErsterTag));
                x.z.GeaendertVon(vorgang);
            }
        }

        return await FertigAsync(veranstaltungId, offen.Count == 0 ? "Es gibt keine offenen Zeiten beendeter Schichten." : offen.Count == 1 ? "1 Einsatz ist wie geplant bestätigt." : $"{offen.Count} Einsätze sind wie geplant bestätigt.", abbruch);
    }

    // ---- Automatik und andere Dienste ----

    /// <summary>Erinnert am Vortag an die Schicht (UC-1402), jede Zusage einmal. Läuft stündlich, schreibt aber nur tagsüber.</summary>
    public async Task<int> ErinnernAsync(CancellationToken abbruch = default)
    {
        if (Jetzt.Hour is < 9 or >= 20)
        {
            return 0;
        }

        var morgen = Heute.AddDays(1);
        var offen = await (from z in db.Q<Schichtzusage>()
                            join s in db.Q<Schicht>() on z.SchichtId equals s.Id
                            join v in db.Q<Veranstaltung>() on s.VeranstaltungId equals v.Id
                            where z.BeendetDurchId == null && z.ErinnertDurchId == null && s.BeendetDurchId == null && v.BeendetDurchId == null && v.ErsterTag.AddDays(s.Tagversatz) == morgen
                            select new { z, s, v }).ToListAsync(abbruch);
        if (offen.Count == 0)
        {
            return 0;
        }

        var vorgang = db.AutomatikVorgang("An Schicht erinnert", "Erinnerung am Vortag", zeit);
        foreach (var g in offen.GroupBy(x => x.s.Id))
        {
            var (s, v) = (g.First().s, g.First().v);
            await BenachrichtigenAsync(db, postausgang, vorgang, Heute, g.Select(x => x.z.PersonId).ToList(), v.Id, $"Morgen: {s.Titel}",
                $"Morgen ist die Schicht „{s.Titel}“ bei „{v.Name}“: {Wann(Schichtregeln.Zeitraum(s, v.ErsterTag))}, {s.Ort ?? v.Ort}.{(s.Bemerkung is { } b ? $" {b}" : "")}", abbruch);
            foreach (var x in g)
            {
                (x.z.ErinnertDurch, x.z.ErinnertDurchId) = (vorgang, vorgang.Id);
            }
        }

        await db.SaveChangesAsync(abbruch);
        return offen.Count;
    }

    /// <summary>Verlegt oder abgesagt: Wer zugesagt hat, bekommt Bescheid. Rückgabe: erreichte Personen.</summary>
    internal static async Task<int> AlleHelferAsync(Datenbank db, Postausgang postausgang, Vorgang vorgang, DateOnly heute, Veranstaltung v, string betreff, string text, CancellationToken abbruch) =>
        await BenachrichtigenAsync(db, postausgang, vorgang, heute,
            await HelferAsync(db, await db.Q<Schicht>().Where(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null).Select(s => s.Id).ToListAsync(abbruch), abbruch), v.Id, betreff, text, abbruch);

    /// <summary>Freie Plätze in den nächsten zwei Wochen, für die benannte Leitung; ohne benannte Leitung für die Person, die angelegt hat (Startseite).</summary>
    internal static async Task<IReadOnlyList<(Veranstaltung V, int Frei)>> UnterbesetztAsync(Datenbank db, Guid person, DateOnly heute, CancellationToken abbruch)
    {
        var bis = heute.AddDays(Schichtregeln.HinweisTage);
        var meine = await db.Q<Veranstaltung>().AsNoTracking().Where(v => v.BeendetDurchId == null && v.LetzterTag >= heute && v.ErsterTag <= bis
            && (db.Q<Veranstaltungsleitung>().Any(l => l.VeranstaltungId == v.Id && l.BeendetDurchId == null)
                ? db.Q<Veranstaltungsleitung>().Any(l => l.VeranstaltungId == v.Id && l.BeendetDurchId == null && l.PersonId == person) : v.AngelegtDurch.HandelndePersonId == person)).ToListAsync(abbruch);
        var ids = meine.Select(v => v.Id).ToList();
        // Was bei einer laufenden Veranstaltung schon vorbei ist, braucht niemanden mehr
        var plaetze = await db.Q<Schicht>().Where(s => ids.Contains(s.VeranstaltungId) && s.BeendetDurchId == null && db.Q<Veranstaltung>().Any(v => v.Id == s.VeranstaltungId && v.ErsterTag.AddDays(s.Tagversatz) >= heute))
            .Select(s => new { s.VeranstaltungId, s.Bedarf, Besetzt = db.Q<Schichtzusage>().Count(z => z.SchichtId == s.Id && z.BeendetDurchId == null) }).ToListAsync(abbruch);
        return meine.Select(v => (v, plaetze.Where(p => p.VeranstaltungId == v.Id).Sum(p => Math.Max(0, p.Bedarf - p.Besetzt)))).Where(x => x.Item2 > 0).ToList();
    }

    // ---- Helfer ----

    /// <summary>Wer beim Vorbild geholfen hat und noch dazugehört, aber hier noch nicht zugesagt hat.</summary>
    internal static async Task<List<Guid>> VorjahreshelferAsync(Datenbank db, Veranstaltung v, IReadOnlyCollection<Guid> waehlbar, DateOnly heute, CancellationToken abbruch)
    {
        IQueryable<Guid> Helfende(Guid? veranstaltung) => db.Q<Schichtzusage>().Where(z => z.BeendetDurchId == null && db.Q<Schicht>().Any(s => s.Id == z.SchichtId && s.VeranstaltungId == veranstaltung && s.BeendetDurchId == null)).Select(z => z.PersonId);
        var hier = Helfende(v.Id);
        var mitglieder = db.Gueltig<Mitgliedschaft>(heute).Where(m => m.Status != Mitgliedsstatus.Ruhend).Select(m => m.PersonId);
        return await Helfende(v.VorbildveranstaltungId).Where(p => !hier.Contains(p) && (waehlbar.Contains(p) || mitglieder.Contains(p))).Distinct().ToListAsync(abbruch);
    }

    internal static string Link(Guid veranstaltung) => $"veranstaltungen/{veranstaltung}#schichten";

    private static string Wann((DateTime Von, DateTime Bis) z) => $"{z.Von:dd.MM.yyyy}, {z.Von:HH:mm} bis {z.Bis:HH:mm} Uhr";

    private static string Informiert(int anzahl) => anzahl == 0 ? "" : anzahl == 1 ? " 1 Person ist benachrichtigt." : $" {anzahl} Personen sind benachrichtigt.";

    private static Task<List<Guid>> HelferAsync(Datenbank db, IReadOnlyCollection<Guid> schichten, CancellationToken abbruch) =>
        db.Q<Schichtzusage>().Where(z => schichten.Contains(z.SchichtId) && z.BeendetDurchId == null).Select(z => z.PersonId).Distinct().ToListAsync(abbruch);

    /// <summary>Mail und Mitteilung an die Personen; für Minderjährige an die Zustellberechtigten.</summary>
    internal static Task<int> BenachrichtigenAsync(Datenbank db, Postausgang postausgang, Vorgang vorgang, DateOnly heute, IReadOnlyCollection<Guid> personen, Guid veranstaltung, string betreff, string text, CancellationToken abbruch,
        string anlass = "Schicht") =>
        Familienpost.AnAsync(db, postausgang, vorgang, heute, personen, anlass == "Schicht" ? Link(veranstaltung) : $"veranstaltungen/{veranstaltung}", betreff, text, anlass, abbruch);

    private async Task<List<Guid>> LeitendeAsync(Veranstaltung v, CancellationToken abbruch)
    {
        var benannt = await db.Q<Veranstaltungsleitung>().Where(l => l.VeranstaltungId == v.Id && l.BeendetDurchId == null).Select(l => l.PersonId).ToListAsync(abbruch);
        return benannt.Count > 0 ? benannt : await db.Q<Vorgang>().Where(x => x.Id == v.AngelegtDurchId && x.HandelndePersonId != null).Select(x => x.HandelndePersonId!.Value).ToListAsync(abbruch);
    }

    /// <summary>Die veranstaltende Einheit und alles darunter, ohne Gremien.</summary>
    private Task<IReadOnlyList<Einheitsangaben>> AnfragbarAsync(Veranstaltung v, CancellationToken abbruch) => EinladungsDienst.EinheitenUnterAsync(db, Heute, v.EinheitId, abbruch);

    private async Task<List<Qualifikationsnachweis>> NachweiseAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        await db.Q<Qualifikationsnachweis>().AsNoTracking().Where(n => personen.Contains(n.PersonId)).ToListAsync(abbruch);

    private static bool Gilt(List<Qualifikationsnachweis> nachweise, Guid person, Qualifikation q, DateOnly tag) =>
        nachweise.Where(n => n.PersonId == person && n.Qualifikation == q).AlsStichtag(tag).Any();

    private async Task<Dictionary<Guid, DateOnly?>> GeburtAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        await db.Gueltig<Personenkern>(Heute).Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => (DateOnly?)k.Geburtsdatum, abbruch);

    private static bool AltGenug(Schicht s, DateOnly? geburt, DateTime von) => s.Mindestalter is not { } ab || (geburt is { } g && Lebensalter.Alter(g, DateOnly.FromDateTime(von)) >= ab);

    private static void Uebernehmen(Schicht s, Schichtentwurf e, Veranstaltung v)
    {
        if (e.Beginn == e.Ende || e.Bedarf is < 1 or > Schichtregeln.HoechstbedarfJeSchicht || e.Tagversatz < -Schichtregeln.AufbauTage || e.Tagversatz >= v.Tage + Schichtregeln.AufbauTage || e.Mindestalter is < 0 or > 99 || (e.Qualifikation is { } q && !Enum.IsDefined(q)) || e.Ort?.Length > 200 || e.Bemerkung?.Length > 1000)
        {
            throw new FachlicherFehler("SCHICHT_UNVOLLSTAENDIG", $"Bitte Beginn und Ende und einen Bedarf zwischen 1 und {Schichtregeln.HoechstbedarfJeSchicht} angeben.");
        }

        (s.Titel, s.Tagversatz, s.Beginn, s.Ende, s.Ort, s.Bedarf, s.Mindestalter, s.Qualifikation, s.Bemerkung) =
            (VersammlungsDienst.Kurz(e.Titel, "Bitte sagen, was zu tun ist, z. B. „Grill“"), e.Tagversatz, e.Beginn, e.Ende, VersammlungsDienst.Leer(e.Ort), e.Bedarf, e.Mindestalter, e.Qualifikation, VersammlungsDienst.Leer(e.Bemerkung));
    }

    private void VorBeginn(Schicht s, Veranstaltung v)
    {
        if (Schichtregeln.Zeitraum(s, v.ErsterTag).Von <= Jetzt)
        {
            throw new FachlicherFehler("SCHICHT_BEGONNEN", "Die Schicht hat schon begonnen. Bitte sprechen Sie mit der Veranstaltungsleitung.");
        }
    }

    private async Task<(Schicht S, Veranstaltung V)> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var s = await db.Q<Schicht>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Schicht gibt es nicht mehr.");
        return (s, await veranstaltungen.LadenAsync(s.VeranstaltungId, abbruch));
    }

    private async Task<(Schicht S, Veranstaltung V)> ZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var (s, v) = await LadenAsync(id, abbruch);
        await veranstaltungen.ZumLeitenAsync(v.Id, abbruch);
        return (s, v);
    }

    /// <summary>Geltende Zusage, die man ändern darf: die eigene, die der Familie oder als Veranstaltungsleitung jede.</summary>
    private async Task<(Schichtzusage Z, Schicht S, Veranstaltung V, bool Vertreten)> ZusageAsync(Guid id, CancellationToken abbruch, Zugangslink? link = null)
    {
        var z = await db.Q<Schichtzusage>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Zusage gibt es nicht mehr.");
        var (s, v) = await LadenAsync(z.SchichtId, abbruch);
        var vertreten = (await familie.VertreteneAsync(link?.PersonId ?? Angemeldet(), abbruch)).Contains(z.PersonId);
        return (vertreten && (link is null || link.VeranstaltungId == v.Id)) || (link is null && (await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt) ? (z, s, v, vertreten) : throw new FachlicherFehler("UNBEKANNT", "Diese Zusage gibt es nicht mehr.");
    }

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private async Task<NaechsteSchritte> FertigAsync(Guid veranstaltung, string meldung, CancellationToken abbruch)
    {
        await db.SaveChangesAsync(abbruch);
        return VeranstaltungsDienst.Schritte(veranstaltung, meldung);
    }
}
