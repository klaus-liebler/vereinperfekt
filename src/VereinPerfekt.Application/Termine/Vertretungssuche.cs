using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Ein Termin, den die abwesende Person leitet. <paramref name="Mit"/>: wer ihn außer ihr leitet und da ist; dann braucht es keine Vertretung.</summary>
internal sealed record GeleiteterTermin(Terminvorkommen Termin, Guid? Mit);

/// <summary>Bei Abwesenheit fragt das System mögliche Vertretungen der Reihe nach (UC-709); wer wann dran ist, sagt <see cref="Anfragekette"/> aus coreperfect.</summary>
public sealed partial class VertretungDienst
{
    private static Kettenanfrage Anfrage(Vertretungsanfrage a) =>
        new(a.PersonId, a.AngelegtDurch.Zeitpunkt, a.Antwort switch { Antwort.Zusage => !a.Beendet, Antwort.Absage => false, _ => a.Beendet ? false : null });

    /// <summary>Kommende Termine im Zeitraum, die die Person als Übungsleitung leitet, ohne ausgefallene.</summary>
    internal static async Task<IReadOnlyList<GeleiteterTermin>> GeleiteteAsync(Datenbank db, Guid person, DateOnly von, DateOnly bis, TimeProvider zeit, Terminplan? plan, CancellationToken abbruch)
    {
        var heute = Vereinszeit.Heute(zeit);
        von = von < heute ? heute : von;
        var leitungen = await db.Q<Funktion>().AsNoTracking().Where(f => f.ErsetztDurchId == null && f.Rolle == Rolle.Uebungsleitung && f.GueltigVon <= bis && (f.GueltigBis == null || f.GueltigBis > von)).ToListAsync(abbruch);
        var gruppen = leitungen.Where(f => f.PersonId == person).Select(f => f.EinheitId).ToHashSet();
        if (gruppen.Count == 0 || bis < von)
        {
            return [];
        }

        var fehlen = await db.Q<Abwesenheit>().AsNoTracking().Where(a => a.EinheitId == null && a.BeendetDurchId == null && a.Von <= bis && a.Bis >= von).ToListAsync(abbruch);
        return (plan ?? await Terminplanlader.LadenAsync(db, heute, von, abbruch)).Vorkommen(von, bis, gruppen)
            .Where(v => v.Ausfall is null && !Rueckmeldungen.Begonnen(v, zeit) && leitungen.Any(f => f.PersonId == person && f.EinheitId == v.EinheitId && f.GiltAm(v.Datum)))
            .Select(v => new GeleiteterTermin(v, leitungen.Where(f => f.PersonId != person && f.EinheitId == v.EinheitId && f.GiltAm(v.Datum) && !fehlen.Any(a => a.PersonId == f.PersonId && a.Von <= v.Datum && v.Datum <= a.Bis))
                .Select(f => (Guid?)f.PersonId).FirstOrDefault())).ToList();
    }

    /// <summary>
    /// Wer an den Terminen gefragt werden kann, in der vorgeschlagenen Reihenfolge: zuerst wer die Gruppe schon vertreten hat, dann wer an den meisten Terminen Zeit hat, dann
    /// die eigene Abteilung.
    /// </summary>
    internal async Task<IReadOnlyList<Vertretungsvorschlag>> VorschlaegeAsync(Guid leitung, IReadOnlyCollection<Terminvorkommen> termine, CancellationToken abbruch)
    {
        if (termine.Count == 0)
        {
            return [];
        }

        var plan = await Terminplanlader.LadenAsync(db, Heute, termine.Min(v => v.Datum).AddDays(-1), abbruch);
        var gruppen = termine.Select(v => v.EinheitId).ToHashSet();
        var bewaehrt = (await db.Q<Vertretungsanfrage>().Where(a => a.Antwort == Antwort.Zusage && db.Q<Gruppentermin>().Any(g => g.Id == a.GruppenterminId
            && ((g.EinheitId != null && gruppen.Contains(g.EinheitId.Value)) || db.Q<Regeltermin>().Any(r => r.Id == g.RegelterminId && gruppen.Contains(r.EinheitId))))).Select(a => a.PersonId).ToListAsync(abbruch)).ToHashSet();
        var oben = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch);
        var abteilungen = gruppen.Select(g => oben.GetValueOrDefault(g)).OfType<Guid>().ToHashSet();
        var nahe = (await db.Gueltig<Funktion>(Heute).Where(f => Leitend.Contains(f.Rolle)).ToListAsync(abbruch))
            .Where(f => abteilungen.Contains(f.EinheitId) || (oben.GetValueOrDefault(f.EinheitId) is { } o && abteilungen.Contains(o))).Select(f => f.PersonId).ToHashSet();
        var alle = new List<Vertretungskandidat>();
        foreach (var v in termine)
        {
            alle.AddRange(await KandidatenAsync(v, [leitung], abbruch, plan));
        }

        return alle.GroupBy(k => k.PersonId).Select(g => (g.First().Name, g.First().Gruppen, Id: g.Key, Frei: g.Count(k => k.Termine.Count == 0))).Where(k => k.Frei > 0)
            .OrderByDescending(k => bewaehrt.Contains(k.Id)).ThenByDescending(k => k.Frei).ThenByDescending(k => nahe.Contains(k.Id)).ThenBy(k => k.Name, StringComparer.CurrentCulture)
            .Select(k => new Vertretungsvorschlag(k.Id, k.Name, k.Gruppen + (k.Frei < termine.Count ? $"; kann an {k.Frei} von {termine.Count} Terminen" : ""))).ToList();
    }

    /// <summary>Fragt für alle laufenden Abwesenheiten weiter, wo die Wartezeit um ist (Automatik, stündlich, nur tagsüber).</summary>
    public async Task<int> WeiterfragenAsync(CancellationToken abbruch = default)
    {
        if (Vereinszeit.Lokal(zeit.GetUtcNow()).Hour is < 8 or >= 21)
        {
            return 0;
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var gefragt = 0;
        foreach (var a in await db.Q<Abwesenheit>().Where(a => a.BeendetDurchId == null && a.Bis >= Heute && db.Q<Abwesenheitsreihe>().Any(r => r.AbwesenheitId == a.Id)).ToListAsync(abbruch))
        {
            gefragt += await SuchenAsync(a, abbruch);
        }

        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return gefragt;
    }

    /// <summary>Fragt je Termin die nächste Person, wenn sie dran ist. Läuft unter der Sperre des Aufrufers und speichert.</summary>
    internal async Task<int> SuchenAsync(Abwesenheit abwesenheit, CancellationToken abbruch)
    {
        var reihe = await db.Q<Abwesenheitsreihe>().Where(r => r.AbwesenheitId == abwesenheit.Id).OrderBy(r => r.Position).Select(r => r.PersonId).ToListAsync(abbruch);
        if (reihe.Count == 0 || abwesenheit.Beendet)
        {
            return 0;
        }

        var plan = await Terminplanlader.LadenAsync(db, Heute, (abwesenheit.Von < Heute ? Heute : abwesenheit.Von).AddDays(-1), abbruch);
        var termine = (await GeleiteteAsync(db, abwesenheit.PersonId, abwesenheit.Von, abwesenheit.Bis, zeit, plan, abbruch)).Where(t => t.Mit is null).Select(t => t.Termin).ToList();
        var ids = termine.Select(v => v.Abweichung?.Id).OfType<Guid>().ToList();
        var bisher = (await db.Q<Vertretungsanfrage>().Include(a => a.AngelegtDurch).Where(a => ids.Contains(a.GruppenterminId)).ToListAsync(abbruch)).ToLookup(a => a.GruppenterminId);
        var name = await NameAsync(abwesenheit.PersonId, abbruch);
        Vorgang? vorgang = null;
        Vorgang Einmal() => vorgang ??= db.AutomatikVorgang("Vertretung angefragt", "Abwesenheit gemeldet: der Reihe nach fragen", zeit);
        var gefragt = 0;
        foreach (var v in termine)
        {
            var anfragen = v.Abweichung is { } g ? bisher[g.Id].ToList() : [];
            var frei = (await KandidatenAsync(v, [abwesenheit.PersonId], abbruch, plan)).Where(k => k.Termine.Count == 0).Select(k => k.PersonId).ToHashSet();
            var (stand, naechste) = Anfragekette.Stand(reihe, anfragen.ConvertAll(Anfrage), frei.Contains, zeit.GetUtcNow(), Vereinszeit.Zeitpunkt(v.BeginntAm));
            if (stand == Kettenstand.Fragen)
            {
                var termin = (await Terminplanlader.GruppenterminAsync(db, v.Schluessel, Einmal(), abbruch)).Termin;
                var a = new Vertretungsanfrage { GruppenterminId = termin.Id, PersonId = naechste!.Value, AbwesenheitId = abwesenheit.Id };
                a.AngelegtVon(Einmal());
                db.Add(a);
                var wann = await WannAsync(v, abbruch);
                await Vertretungen.BenachrichtigenAsync(postausgang, Einmal(), [a.PersonId], "Vertretung gesucht",
                    $"{name} ist nicht da. Können Sie {wann} übernehmen?\n\nBitte zusagen oder ablehnen; ohne Antwort fragen wir bald die nächste Person.", $"{wann}. Bitte zusagen oder ablehnen.", v.Schluessel, abbruch);
                gefragt++;
            }
            else if (stand == Kettenstand.Erschoepft && anfragen.Count > 0 && anfragen.All(a => a.ErfolglosDurchId is null))
            {
                var letzte = anfragen.OrderBy(a => a.AngelegtDurch.Zeitpunkt).ThenBy(a => a.Id).Last();
                letzte.ErfolglosDurch = Einmal();
                letzte.ErfolglosDurchId = Einmal().Id;
                letzte.GeaendertVon(Einmal());
                var wann = await WannAsync(v, abbruch);
                await Vertretungen.BenachrichtigenAsync(postausgang, Einmal(), await ZustaendigeAsync(db, v.EinheitId, abwesenheit.PersonId, Heute, abbruch), "Noch keine Vertretung",
                    $"Für {wann} hat noch niemand zugesagt; alle auf der Liste sind gefragt. Bitte selbst jemanden suchen oder den Termin absagen.", $"{wann}: Niemand hat zugesagt.", v.Schluessel, abbruch);
            }
        }

        await db.SaveChangesAsync(abbruch);
        return gefragt;
    }

    /// <summary>Wer sich kümmert, wenn niemand vertreten kann: die abwesende Leitung selbst und die Abteilungsleitung darüber, wenn sie da ist (WK-1110).</summary>
    private static async Task<HashSet<Guid>> ZustaendigeAsync(Datenbank db, Guid einheit, Guid leitung, DateOnly heute, CancellationToken abbruch)
    {
        var um = await VeranstaltungsDienst.EinheitenUmAsync(db, heute, einheit, abbruch);
        var oben = await db.Gueltig<Funktion>(heute).Where(f => f.Rolle == Rolle.Abteilungsleitung && um.Contains(f.EinheitId)
            && !db.Q<Abwesenheit>().Any(a => a.PersonId == f.PersonId && a.EinheitId == null && a.BeendetDurchId == null && a.Von <= heute && a.Bis >= heute)).Select(f => f.PersonId).ToListAsync(abbruch);
        return [leitung, .. oben];
    }

    /// <summary>Stand der Suche je Termin, für „Meine Abwesenheiten“.</summary>
    internal async Task<IReadOnlyList<Vertretungsstand>> StandAsync(Abwesenheit abwesenheit, CancellationToken abbruch)
    {
        var termine = (await GeleiteteAsync(db, abwesenheit.PersonId, abwesenheit.Von, abwesenheit.Bis, zeit, null, abbruch)).Where(t => t.Mit is null).Select(t => t.Termin).ToList();
        var ids = termine.Select(v => v.Abweichung?.Id).OfType<Guid>().ToList();
        var anfragen = (await db.Q<Vertretungsanfrage>().AsNoTracking().Where(a => ids.Contains(a.GruppenterminId) && a.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(a => a.GruppenterminId);
        var namen = await NamenAsync(anfragen.SelectMany(g => g).Select(a => a.PersonId).ToHashSet(), abbruch);
        var ergebnis = new List<Vertretungsstand>();
        foreach (var v in termine)
        {
            var hier = v.Abweichung is { } g ? anfragen[g.Id].ToList() : [];
            var zusage = hier.FirstOrDefault(a => a.Antwort == Antwort.Zusage);
            var offen = hier.Where(a => a.Antwort is null).Select(a => namen.GetValueOrDefault(a.PersonId, "?")).ToList();
            ergebnis.Add(new(await WannAsync(v, abbruch), $"regeltermin/termin/{v.Schluessel}",
                zusage is not null ? Kettenstand.Gefunden : offen.Count > 0 ? Kettenstand.Wartet : Kettenstand.Erschoepft,
                zusage is not null ? namen.GetValueOrDefault(zusage.PersonId) : offen.Count > 0 ? string.Join(", ", offen) : null));
        }

        return ergebnis;
    }

    /// <summary>„Heute“: kommende Termine, für die sich keine Vertretung gefunden hat, für die Leitung und die Abteilungsleitung.</summary>
    internal static async Task<IReadOnlyList<ZuTun>> OhneVertretungAsync(Datenbank db, Guid ich, TimeProvider zeit, CancellationToken abbruch)
    {
        var heute = Vereinszeit.Heute(zeit);
        var ohne = await db.Q<Vertretungsanfrage>().AsNoTracking().Where(a => a.ErfolglosDurchId != null && db.Q<Abwesenheit>().Any(x => x.Id == a.AbwesenheitId && x.BeendetDurchId == null && x.Bis >= heute)
            && !db.Q<Vertretungsanfrage>().Any(b => b.GruppenterminId == a.GruppenterminId && b.BeendetDurchId == null && b.Antwort == Antwort.Zusage))
            .Select(a => new { a.GruppenterminId, Leitung = db.Q<Abwesenheit>().First(x => x.Id == a.AbwesenheitId).PersonId }).ToListAsync(abbruch);
        var ergebnis = new List<ZuTun>();
        if (ohne.Count > 0)
        {
            var leitungen = ohne.DistinctBy(o => o.GruppenterminId).ToDictionary(o => o.GruppenterminId, o => o.Leitung);
            foreach (var v in (await Terminplanlader.LadenAsync(db, heute, heute, abbruch)).Vorkommen(heute, heute.AddDays(Abwesenheitsregeln.HoechstensTage))
                         .Where(v => v.Abweichung is { } g && leitungen.ContainsKey(g.Id) && v.Ausfall is null && !Rueckmeldungen.Begonnen(v, zeit)))
            {
                if ((await ZustaendigeAsync(db, v.EinheitId, leitungen[v.Abweichung!.Id], heute, abbruch)).Contains(ich))
                {
                    var name = await db.Gueltig<Einheitsangaben>(heute).Where(e => e.EinheitId == v.EinheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
                    ergebnis.Add(new($"Noch keine Vertretung: {name}, {v.Datum:dd.MM.} {v.Beginn:HH:mm} Uhr", $"regeltermin/termin/{v.Schluessel}"));
                }
            }
        }

        return ergebnis;
    }

    /// <summary>„Doch da“: Anfragen aus der Abwesenheit entfallen; wer schon zugesagt hatte, erfährt es. Ohne zu speichern.</summary>
    internal async Task<int> AufhebenAsync(Abwesenheit abwesenheit, Vorgang vorgang, CancellationToken abbruch)
    {
        var anfragen = await db.Q<Vertretungsanfrage>().Where(a => a.AbwesenheitId == abwesenheit.Id && a.BeendetDurchId == null).ToListAsync(abbruch);
        if (anfragen.Count == 0)
        {
            return 0;
        }

        var kommende = (await GeleiteteAsync(db, abwesenheit.PersonId, abwesenheit.Von, abwesenheit.Bis, zeit, null, abbruch)).Select(t => t.Termin).Where(v => v.Abweichung is not null).ToDictionary(v => v.Abweichung!.Id);
        anfragen.RemoveAll(a => !kommende.ContainsKey(a.GruppenterminId));
        foreach (var a in anfragen)
        {
            a.BeendetVon(vorgang);
            if (a.Antwort == Antwort.Zusage)
            {
                var v = kommende[a.GruppenterminId];
                var wann = await WannAsync(v, abbruch);
                await Vertretungen.BenachrichtigenAsync(postausgang, vorgang, [a.PersonId], "Vertretung nicht mehr nötig", $"Die Vertretung für {wann} ist nicht mehr nötig. Danke für die Zusage!", wann, v.Schluessel, abbruch);
            }
        }

        return anfragen.Count(a => a.Antwort == Antwort.Zusage);
    }
}
