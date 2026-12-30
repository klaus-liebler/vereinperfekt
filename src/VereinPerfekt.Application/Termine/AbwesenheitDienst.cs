using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Application.Termine;

/// <summary>
/// Abwesenheit einmal melden (UC-709, WK-1118) für sich und wen man vertritt: sagt die Termine über die Fachdienste ab, lässt Vertretungen der Reihe nach fragen und zeigt die
/// eigenen Aufgaben so lange auch der Vertretung. Eine Absage entsteht hier nie anders als auf „Heute“.
/// </summary>
public sealed partial class AbwesenheitDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, HeuteDienst termine, AuswaertsDienst auswaerts, AnwesenheitDienst anwesenheit, AntwortDienst antworten,
    EinladungsDienst einladungen, AufgabenDienst aufgaben, VertretungDienst vertretungen, Postausgang postausgang, Turniere.TurnierDienst turniere) : IAbwesenheitsquelle
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    /// <summary>Für wen gemeldet werden darf: wie beim Absagen eines einzelnen Termins, die eigene Person zuerst.</summary>
    private async Task<IReadOnlyList<Vertretungsvorschlag>> PersonenAsync(Guid ich, CancellationToken abbruch)
    {
        var ids = await auswaerts.VertreteneAsync(ich, abbruch);
        if (ids.Count == 0)
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Abmelden können sich Volljährige selbst; für Kinder machen das die Eltern oder eine Begleitperson.");
        }

        return (await Versammlungsrechte.NamenAsync(db, Heute, ids, abbruch)).Select(n => new Vertretungsvorschlag(n.Key, n.Key == ich ? "Ich" : n.Value))
            .OrderBy(p => p.Id != ich).ThenBy(p => p.Name, StringComparer.CurrentCulture).ToList();
    }

    public async Task<MeineAbwesenheiten> MeineAbwesenheitenAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var personen = await PersonenAsync(ich, abbruch);
        var ids = personen.Select(p => p.Id).ToList();
        var alle = await db.Q<Abwesenheit>().AsNoTracking().Where(a => ids.Contains(a.PersonId) && a.BeendetDurchId == null && a.Bis >= Heute).OrderBy(a => a.Von).ThenBy(a => a.Id).ToListAsync(abbruch);
        var waehlbar = ids.Contains(ich) ? await VertretungenAsync(ich, abbruch) : [];
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, alle.Select(a => a.VertretendePersonId).OfType<Guid>().Distinct().ToList(), abbruch);
        var gruppen = alle.Any(a => a.EinheitId is not null) ? await db.Gueltig<Domain.Verein.Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch) : [];
        var zeilen = new List<Abwesenheitszeile>();
        foreach (var a in alle)
        {
            var wer = a.PersonId == ich ? null : personen.First(p => p.Id == a.PersonId).Name;
            wer = a.EinheitId is { } e ? $"{(wer is null ? "" : $"{wer}, ")}nur {gruppen.GetValueOrDefault(e, "eine Gruppe")}, von der Leitung eingetragen" : wer;
            zeilen.Add(new(a.Id, wer, a.Von, a.Bis, a.VertretendePersonId is { } v ? namen.GetValueOrDefault(v) : null,
                (await GeltendeAbsagenAsync(a, abbruch)).Count, a.PersonId == ich && a.EinheitId is null ? await vertretungen.StandAsync(a, abbruch) : []));
        }

        return new(zeilen, personen, waehlbar);
    }

    /// <summary>Aufgaben hat nur, wer eine Funktion hat; nur dann stellt sich die Frage nach einer Vertretung.</summary>
    private async Task<IReadOnlyList<Vertretungsvorschlag>> VertretungenAsync(Guid ich, CancellationToken abbruch)
    {
        var alle = await aufgaben.AlleAsync(abbruch);
        return alle.Any(p => p.Id == ich) || await EigeneAufgaben(ich).AnyAsync(abbruch) ? alle.Where(p => p.Id != ich).Select(p => new Vertretungsvorschlag(p.Id, p.Name)).ToList() : [];
    }

    private IQueryable<Domain.Veranstaltungen.Aufgabe> EigeneAufgaben(Guid ich) =>
        db.Q<Domain.Veranstaltungen.Aufgabe>().Where(a => a.PersonId == ich && a.BeendetDurchId == null && a.ErledigtDurchId == null);

    private sealed record Folge(BetroffenerTermin Anzeige, Termin Termin, Guid PersonId);

    public async Task<Abwesenheitsvorschau> AbwesenheitVorschauAsync(IReadOnlyList<Guid> personen, DateOnly von, DateOnly bis, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        await PruefenAsync(ich, personen, von, bis, abbruch);
        var (folgen, zuVertreten) = await FolgenAsync(ich, personen, von, bis, abbruch);
        return new(folgen.ConvertAll(f => f.Anzeige), personen.Contains(ich) ? await EigeneAufgaben(ich).CountAsync(abbruch) : 0, await vertretungen.VorschlaegeAsync(ich, zuVertreten, abbruch));
    }

    private async Task PruefenAsync(Guid ich, IReadOnlyList<Guid> personen, DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        Abwesenheitsregeln.Pruefen(von, bis, Heute).Sicherstellen();
        var erlaubt = await PersonenAsync(ich, abbruch);
        if (personen.Count == 0 || personen.Any(p => erlaubt.All(e => e.Id != p)))
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Bitte wählen, wer nicht da ist: Sie selbst oder Menschen, die Sie vertreten.");
        }

        var doppelt = await db.Q<Abwesenheit>().Where(a => personen.Contains(a.PersonId) && a.EinheitId == null && a.BeendetDurchId == null && a.Von <= bis && a.Bis >= von).FirstOrDefaultAsync(abbruch);
        if (doppelt is not null)
        {
            throw new FachlicherFehler("SCHON_GEMELDET", $"Für {(doppelt.PersonId == ich ? "Sie" : erlaubt.First(e => e.Id == doppelt.PersonId).Name)} ist vom {doppelt.Von:dd.MM.} bis {doppelt.Bis:dd.MM.yyyy} schon eine Abwesenheit gemeldet. "
                + "Zum Ändern bitte erst „Doch da“ wählen.");
        }
    }

    private async Task<(List<Folge> Folgen, List<Terminvorkommen> ZuVertreten)> FolgenAsync(Guid ich, IReadOnlyList<Guid> personen, DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        var folgen = new List<Folge>();
        var geleitet = personen.Contains(ich) ? (await VertretungDienst.GeleiteteAsync(db, ich, von, bis, zeit, null, abbruch)).ToDictionary(g => g.Termin.Schluessel) : [];
        var mitleitung = await Versammlungsrechte.NamenAsync(db, Heute, geleitet.Values.Select(g => g.Mit).OfType<Guid>().Distinct().ToList(), abbruch);
        var gefunden = await GefundenAsync(geleitet.Values.Select(g => g.Termin.Abweichung?.Id).OfType<Guid>().ToList(), abbruch);
        var zuVertreten = new List<Terminvorkommen>();
        foreach (var t in (await termine.TermineAsync(ich, von < Heute ? Heute : von, bis, abbruch)).Where(t => t.Ausfall is null))
        {
            var titel = t.Mannschaft.Length > 0 && t.Mannschaft != "?" ? $"{t.Titel} {t.Mannschaft}" : t.Titel;
            void Hinzu(Guid person, string? wen, Abwesenheitsfolge folge, string? zusatz = null) => folgen.Add(new(new(t.Datum, t.Beginn, titel + zusatz, wen, folge, t.Link), t, person));

            var leite = t.Schluessel is { } s ? geleitet.GetValueOrDefault(s) : null;
            if (leite is { Mit: { } mit })
            {
                Hinzu(ich, null, Abwesenheitsfolge.VonHand, $" – {mitleitung.GetValueOrDefault(mit, "jemand")} leitet mit, bitte Bescheid geben");
            }
            else if (leite is not null && !(leite.Termin.Abweichung is { } g && gefunden.Contains(g.Id)))
            {
                Hinzu(ich, null, Abwesenheitsfolge.Vertreten);
                zuVertreten.Add(leite.Termin);
            }
            else if (leite is null && personen.Contains(ich) && (t.Vertretung || (t.Geleitet && t.Art == Terminart.Auswaertsturnier)))
            {
                Hinzu(ich, null, Abwesenheitsfolge.VonHand, t.Vertretung ? " – Sie vertreten hier" : " – Sie leiten");
            }

            foreach (var p in t.Personen.Where(p => personen.Contains(p.PersonId) && p.Antwort != Antwort.Absage && !(p.Ich && leite is not null)))
            {
                if (p.DarfAntworten || p.Antwort == Antwort.Zusage)
                {
                    Hinzu(p.PersonId, personen.Count > 1 || !p.Ich ? p.Ich ? "ich" : p.Vorname : null, p.DarfAntworten ? Abwesenheitsfolge.Absagen : Abwesenheitsfolge.VonHand);
                }
            }
        }

        return (folgen, zuVertreten);
    }

    private async Task<HashSet<Guid>> GefundenAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch) =>
        (await db.Q<Vertretungsanfrage>().Where(a => ids.Contains(a.GruppenterminId) && a.BeendetDurchId == null && a.Antwort == Antwort.Zusage).Select(a => a.GruppenterminId).ToListAsync(abbruch)).ToHashSet();

    public async Task<NaechsteSchritte> AbwesenheitMeldenAsync(Abwesenheitsangabe angabe, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angabe);
        var ich = Angemeldet();
        db.NeuBeginnen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        await PruefenAsync(ich, angabe.Personen, angabe.Von, angabe.Bis, abbruch);
        var selbst = angabe.Personen.Contains(ich);
        if (angabe.VertretungId is { } wer && (!selbst || (await VertretungenAsync(ich, abbruch)).All(v => v.Id != wer)))
        {
            throw new FachlicherFehler("PERSON_PASST_NICHT", "Aufgaben übernehmen können Volljährige mit einer Funktion im Verein.");
        }

        var (folgen, zuVertreten) = await FolgenAsync(ich, angabe.Personen, angabe.Von, angabe.Bis, abbruch);
        var reihe = angabe.Reihenfolge.Distinct().ToList();
        if (reihe.Count > 0 && (!selbst || reihe.Except((await vertretungen.VorschlaegeAsync(ich, zuVertreten, abbruch)).Select(v => v.Id)).Any()))
        {
            throw new FachlicherFehler("NICHT_FRAGBAR", "Jemand auf der Liste kann inzwischen nicht mehr vertreten. Bitte den Zeitraum noch einmal wählen.");
        }

        var vorgang = db.NeuerVorgang("Abwesenheit gemeldet", ausfuehrung, zeit);
        var neu = angabe.Personen.Distinct().ToDictionary(p => p, p => new Abwesenheit { PersonId = p, Von = angabe.Von, Bis = angabe.Bis, TermineAbsagen = angabe.Absagen, VertretendePersonId = p == ich ? angabe.VertretungId : null });
        foreach (var a in neu.Values)
        {
            a.AngelegtVon(vorgang);
            db.Add(a);
        }

        if (selbst)
        {
            db.AddRange(reihe.Select((p, i) => new Abwesenheitsreihe { AbwesenheitId = neu[ich].Id, PersonId = p, Position = i + 1 }));
        }

        if (selbst && angabe.VertretungId is { } vertretung)
        {
            var name = (await Versammlungsrechte.NamenAsync(db, Heute, [ich], abbruch)).GetValueOrDefault(ich, "?");
            var text = $"{name} ist vom {angabe.Von:dd.MM.} bis {angabe.Bis:dd.MM.yyyy} nicht da. So lange sehen Sie die Aufgaben von {name} mit und können sie abhaken.";
            foreach (var (person, mail) in await postausgang.MailadressenAsync([vertretung], abbruch))
            {
                postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, "Vertretung bei Aufgaben", $"{text}\n\nAufgaben in VereinPerfekt: aufgaben", "Vertretung");
            }

            await postausgang.PushEinstellenAsync(vorgang, [vertretung], "Vertretung bei Aufgaben", $"Vom {angabe.Von:dd.MM.} bis {angabe.Bis:dd.MM.} sehen Sie weitere Aufgaben.", "aufgaben", "Vertretung", abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        var abgesagt = 0;
        foreach (var f in folgen.Where(f => angabe.Absagen && f.Anzeige.Folge == Abwesenheitsfolge.Absagen))
        {
            await AntwortenAsync(f.Termin.Schluessel, f.Termin.Id, f.Termin.Art == Terminart.Veranstaltung, f.PersonId, Antwort.Absage, neu[f.PersonId].Id, abbruch);
            abgesagt++;
        }

        var gefragt = selbst ? await vertretungen.SuchenAsync(neu[ich], abbruch) : 0;
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        var teile = new[]
        {
            "Die Abwesenheit ist gemeldet.",
            abgesagt switch { 0 => null, 1 => "1 Termin ist abgesagt.", _ => $"{abgesagt} Termine sind abgesagt." },
            zuVertreten.Count == 0 ? null : gefragt > 0 ? "Die Suche nach einer Vertretung läuft; den Stand sehen Sie hier." : "Für geleitete Termine wird niemand gefragt; bitte selbst jemanden suchen.",
        };
        return NaechsteSchritte.Mit(string.Join(" ", teile.OfType<string>()), new Folgeschritt("Nächste Termine", "/", true));
    }

    /// <summary>Über denselben Fachdienst wie eine einzelne Antwort, damit Rechte, Mitfahrbörse und Zweitbesetzung gleich behandelt werden.</summary>
    /// <param name="ziel">Kennung des Ziels; bei Trainings zählt der Schlüssel.</param>
    /// <param name="fest">Das Ziel ist eine Veranstaltung mit eigener Einladung (Fest).</param>
    private Task<NaechsteSchritte> AntwortenAsync(Terminschluessel? training, Guid ziel, bool fest, Guid person, Antwort antwort, Guid? abwesenheit, CancellationToken abbruch, Automatikauftrag? auftrag = null) =>
        training is { } s ? anwesenheit.AntwortenAsync(s, person, antwort, null, abbruch, abwesenheit, auftrag)
        : !fest ? antworten.AngemeldetAsync(ziel, person, antwort, null, abbruch, abwesenheit, auftrag)
        : einladungen.AntwortenAsync(ziel, person, antwort, null, null, abbruch, abwesenheit, auftrag);

    /// <summary>
    /// Automatik, stündlich und nur tagsüber: sagt auch Termine ab, die erst nach der Meldung angelegt oder in den Zeitraum verlegt wurden, mit dem Recht der
    /// Person, die gemeldet hat. Wer nach der Meldung selbst geantwortet hat, will es so; das bleibt. Liefert die Zahl der Absagen.
    /// </summary>
    public async Task<int> NachtraeglichAbsagenAsync(CancellationToken abbruch = default)
    {
        if (Vereinszeit.Lokal(zeit.GetUtcNow()).Hour is < 8 or >= 21)
        {
            return 0;
        }

        await VerlegteLoesenAsync(abbruch);
        var meldungen = await db.Q<Abwesenheit>().AsNoTracking().Where(a => a.TermineAbsagen && a.BeendetDurchId == null && a.Bis >= Heute && a.AngelegtDurch.HandelndePersonId != null)
            .OrderBy(a => a.Id).Select(a => a.Id).ToListAsync(abbruch);
        var abgesagt = 0;
        foreach (var id in meldungen)
        {
            db.NeuBeginnen();
            await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
            await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
            // Unter der Sperre noch einmal: Vielleicht heißt es inzwischen „doch da“
            if (await db.Q<Abwesenheit>().AsNoTracking().Include(a => a.AngelegtDurch).FirstOrDefaultAsync(a => a.Id == id && a.BeendetDurchId == null, abbruch) is { } a)
            {
                abgesagt += await NachtraeglichAbsagenAsync(a, abbruch);
            }

            if (transaktion is not null)
            {
                await transaktion.CommitAsync(abbruch);
            }
        }

        return abgesagt;
    }

    private async Task VerlegteLoesenAsync(CancellationToken abbruch)
    {
        db.NeuBeginnen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        await Abwesenheitsverlegung.LoesenAsync(db, postausgang, zeit, null, abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }
    }

    /// <summary>Wo die Absage aus dieser Meldung noch die letzte Antwort ist.</summary>
    private async Task<List<Rueckmeldung>> GeltendeAbsagenAsync(Abwesenheit a, CancellationToken abbruch)
    {
        var id = a.Id;
        var alle = await db.Q<Rueckmeldung>().AsNoTracking().Include(r => r.Vorgang).Where(r => r.PersonId == a.PersonId
            && db.Q<Rueckmeldung>().Any(x => x.AbwesenheitId == id && x.GruppenterminId == r.GruppenterminId && x.AuswaertsteilnahmeId == r.AuswaertsteilnahmeId && x.VeranstaltungId == r.VeranstaltungId && x.ProgrammpunktId == r.ProgrammpunktId
                && x.TurniermannschaftId == r.TurniermannschaftId && x.FremdspielId == r.FremdspielId)).ToListAsync(abbruch);
        return alle.GroupBy(r => r.ZielId()).Select(g => g.OrderBy(r => r.Vorgang.Zeitpunkt).ThenBy(r => r.Id).Last()).Where(r => r.AbwesenheitId == id && r.Antwort == Antwort.Absage).ToList();
    }

    private async Task<int> NachtraeglichAbsagenAsync(Abwesenheit a, CancellationToken abbruch)
    {
        var auftrag = new Automatikauftrag(a.AngelegtDurch.HandelndePersonId!.Value, "Abwesenheit gemeldet: auch später angelegte Termine absagen");
        // Eigene Antworten: weder die Absagen aus einer Meldung noch eine von der Automatik wieder geöffnete Frage (leer)
        var seither = await db.Q<Rueckmeldung>().AsNoTracking().Where(r => r.PersonId == a.PersonId && r.Antwort != null && r.AbwesenheitId == null && r.Vorgang.Zeitpunkt > a.AngelegtDurch.Zeitpunkt).ToListAsync(abbruch);
        var ids = seither.Select(r => r.GruppenterminId).OfType<Guid>().ToList();
        var beantwortet = (await db.Q<Gruppentermin>().Where(g => ids.Contains(g.Id)).Select(g => new { g.Id, g.RegelterminId, g.Datum }).ToListAsync(abbruch))
            .Select(g => g.RegelterminId is { } regel ? new Terminschluessel(regel, g.Datum) : new Terminschluessel(g.Id, null)).ToHashSet();
        if (a.EinheitId is not null)
        {
            return await GruppeAbsagenAsync(a, beantwortet, auftrag, abbruch);
        }

        var andere = seither.Where(r => r.GruppenterminId is null).Select(r => r.ZielId()).ToHashSet();
        var abgesagt = 0;
        foreach (var f in (await FolgenAsync(auftrag.PersonId, [a.PersonId], a.Von, a.Bis, abbruch)).Folgen.Where(f => f.Anzeige.Folge == Abwesenheitsfolge.Absagen))
        {
            if (f.Termin.Schluessel is { } s ? beantwortet.Contains(s) : andere.Contains(f.Termin.Id))
            {
                continue;
            }

            try
            {
                await AntwortenAsync(f.Termin.Schluessel, f.Termin.Id, f.Termin.Art == Terminart.Veranstaltung, f.PersonId, Antwort.Absage, a.Id, abbruch, auftrag);
                abgesagt++;
            }
            catch (FachlicherFehler)
            {
                // z. B. gerade begonnen; die Prüfungen liegen vor dem ersten Schreiben, die übrigen Termine gehen weiter
            }
        }

        return abgesagt;
    }

    public async Task<NaechsteSchritte> AbwesenheitZurueckziehenAsync(Guid id, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        db.NeuBeginnen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var erlaubt = (await PersonenAsync(ich, abbruch)).Select(p => p.Id).ToHashSet();
        var a = await db.Q<Abwesenheit>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null && x.Bis >= Heute, abbruch);
        if (a is null || (!erlaubt.Contains(a.PersonId) && !(a.EinheitId is { } e && (await Terminplanlader.DarfLeitenAsync(turniere, e, abbruch)).Erlaubt)))
        {
            throw new FachlicherFehler("UNBEKANNT", "Diese Abwesenheit ist vorbei oder schon zurückgezogen.");
        }

        var vorgang = db.NeuerVorgang("Abwesenheit zurückgezogen", ausfuehrung, zeit);
        a.BeendetVon(vorgang);
        var bescheid = await vertretungen.AufhebenAsync(a, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);

        var (wieder, nicht) = (0, 0);
        var jetzt = Vereinszeit.Lokal(zeit.GetUtcNow());
        // Selbst gemeldet und von der Leitung eingetragen können sich überschneiden: Was die andere Meldung noch abdeckt, bleibt abgesagt
        var andere = await db.Q<Abwesenheit>().AsNoTracking().Where(x => x.PersonId == a.PersonId && x.Id != id && x.BeendetDurchId == null && x.TermineAbsagen && x.Bis >= Heute).ToListAsync(abbruch);
        foreach (var r in await GeltendeAbsagenAsync(a, abbruch))
        {
            try
            {
                Terminschluessel? s = r.GruppenterminId is { } g ? await db.Q<Gruppentermin>().Where(x => x.Id == g).Select(x => new { x.Id, x.RegelterminId, x.Datum }).FirstAsync(abbruch) is var x && x.RegelterminId is { } regel
                    ? new(regel, x.Datum) : new(g, null) : null;
                if (s is { } termin && await Terminplanlader.FindenAsync(db, Heute, termin, abbruch) is var v
                    && (v.BeginntAm <= jetzt || andere.Any(x => x.Von <= v.Datum && v.Datum <= x.Bis && (x.EinheitId is null || x.EinheitId == v.EinheitId))))
                {
                    continue;   // schon vorbei: da gibt es nichts zurückzunehmen
                }

                await AntwortenAsync(s, r.ZielId(), r.VeranstaltungId is not null, a.PersonId, Antwort.Zusage, null, abbruch);
                wieder++;
            }
            catch (FachlicherFehler)
            {
                nicht++;   // z. B. schon begonnen
            }
        }

        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit(string.Join(" ", new[]
        {
            "Die Abwesenheit ist zurückgezogen.",
            wieder switch { 0 => null, 1 => "1 Termin ist wieder zugesagt.", _ => $"{wieder} Termine sind wieder zugesagt." },
            nicht > 0 ? $"{nicht} {(nicht == 1 ? "Termin ließ" : "Termine ließen")} sich nicht mehr ändern; bitte die Leitung ansprechen." : null,
            bescheid > 0 ? "Wer die Vertretung zugesagt hatte, bekommt Bescheid." : null,
        }.OfType<string>()), new Folgeschritt("Nächste Termine", "/", true));
    }
}
