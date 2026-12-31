using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Sponsoring;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Laeufe;

/// <param name="Bisher">Schon eingetragenes Ergebnis, das diese Zeile ändert.</param>
public sealed record Ergebniszeile(int Zeile, int? Nummer, string? Wettbewerb, string Neu, string? Bisher, string? Fehler, Guid? StartId = null, Zielstand Stand = default, int? ZeitMs = null)
{
    public bool Unveraendert => Fehler is null && Neu == Bisher;
}

/// <param name="Wer">Name mit Einwilligung oder für die Leitung, sonst „Startnr. 101“.</param>
/// <param name="Gesamt">Platz in Frauen/Männer/offen; leer ohne Zeitwertung, bei Kindern in der öffentlichen Fassung und ohne Zielankunft.</param>
public sealed record Ranglistenzeile(Guid StartId, int Nummer, string Wer, bool MitName, string? Verein, string Klasse, Laufwertung Wertung, Startart Startart, Zielstand Stand, int? ZeitMs, int? Gesamt, int? Platz, string? Nachname = null)
{
    public string Ergebnis => LaufergebnisDienst.Text(Stand, ZeitMs);
}

/// <param name="Gueltig">Falsch, sobald das Ergebnis korrigiert oder die Freigabe zurückgenommen ist.</param>
public sealed record Urkundenpruefung(bool Gueltig, string Lauf, DateOnly Datum, string Wettbewerb, string Wer, string Ergebnis, string? Platz);

/// <summary>Ergebnisse eines Laufs: eintragen, freigeben, Ranglisten und Urkunden (UC-2307, UC-2309, FA-2308).</summary>
public sealed class LaufergebnisDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, LaufDienst laeufe, LaufmeldeDienst meldungen, Turnierereignisse ereignisse, IPdfErzeuger pdf, OeffentlicheAdresse adresse)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public static string Text(Zielstand stand, int? zeitMs) => stand == Zielstand.ImZiel && zeitMs is { } ms ? Laufregeln.Zeit(ms) : Anzeige.Text(stand);

    /// <summary>Jüngstes Ergebnis je Start; wer fehlt, hat noch keines.</summary>
    internal static async Task<Dictionary<Guid, Laufergebnis>> GeltendeAsync(Datenbank db, IReadOnlyCollection<Guid> starts, CancellationToken abbruch) =>
        (await db.Q<Laufergebnis>().AsNoTracking().Include(e => e.Vorgang).Where(e => starts.Contains(e.LaufstartId)).ToListAsync(abbruch))
        .GroupBy(e => e.LaufstartId).ToDictionary(g => g.Key, g => g.OrderBy(e => e.Vorgang.Zeitpunkt).ThenBy(e => e.Id).Last());

    // ---- Eintragen ----

    /// <summary>
    /// Liest „101;42:07“ je Zeile (auch mit Tabulator oder Leerzeichen, z. B. aus Excel oder der Zeitnahme) und zeigt, was eingetragen würde. Statt der
    /// Zeit gehen „im Ziel“, „DNF“, „DNS“ und „DSQ“; ohne Zeitwertung reicht die Startnummer.
    /// </summary>
    public async Task<IReadOnlyList<Ergebniszeile>> PruefenAsync(Guid laufId, string text, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        await laeufe.ZumLeitenAsync(laufId, abbruch);
        var starts = await (from s in db.Q<Laufstart>()
                            join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                            where w.LaufId == laufId && w.BeendetDurchId == null && s.BeendetDurchId == null && s.Startnummer != null
                            select new { s.Id, Nummer = s.Startnummer!.Value, w.Name, w.Zeitwertung }).ToDictionaryAsync(s => s.Nummer, abbruch);
        var bisher = await GeltendeAsync(db, starts.Values.Select(s => s.Id).ToList(), abbruch);
        var gesehen = new HashSet<int>();
        var ergebnis = new List<Ergebniszeile>();
        foreach (var (roh, nr) in text.ReplaceLineEndings("\n").Split('\n').Select((z, i) => (z.Trim(), i + 1)).Where(z => z.Item1.Length > 0))
        {
            var teile = roh.Split([';', '\t', ' '], 2, StringSplitOptions.TrimEntries);
            if (!int.TryParse(teile[0], NumberStyles.None, CultureInfo.InvariantCulture, out var nummer))
            {
                if (nr > 1)   // die erste Zeile darf eine Überschrift sein
                {
                    ergebnis.Add(new(nr, null, null, roh, null, "Vorn fehlt die Startnummer."));
                }

                continue;
            }

            var wert = teile.Length > 1 ? teile[1].Trim(';', ' ', '\t') : "";
            if (!starts.TryGetValue(nummer, out var s))
            {
                ergebnis.Add(new(nr, nummer, null, wert, null, "Diese Startnummer ist nicht vergeben."));
                continue;
            }

            var alt = bisher.GetValueOrDefault(s.Id) is { } b ? Text(b.Stand, b.ZeitMs) : null;
            var (stand, ms, fehler) = Lesen(wert, s.Zeitwertung);
            ergebnis.Add(new(nr, nummer, s.Name, fehler is null ? Text(stand, ms) : wert, alt, fehler ?? (gesehen.Add(nummer) ? null : "Diese Startnummer kommt mehrmals vor."), s.Id, stand, ms));
        }

        return ergebnis;
    }

    private static (Zielstand Stand, int? ZeitMs, string? Fehler) Lesen(string wert, bool zeitwertung)
    {
        Zielstand? stand = wert.ToUpperInvariant() switch
        {
            "DNF" or "NICHT IM ZIEL" => Zielstand.Aufgegeben,
            "DNS" or "NICHT GESTARTET" => Zielstand.NichtGestartet,
            "DSQ" or "DQ" or "DISQUALIFIZIERT" => Zielstand.Disqualifiziert,
            "IM ZIEL" or "FINISHER" => Zielstand.ImZiel,
            _ => null,
        };
        // Im Ziel ohne Zeit geht auch mit Zeitwertung: Die Zeitnahme kann jemanden verpassen, die Urkunde soll es trotzdem geben.
        return stand is { } s ? (s, null, null)
            : !zeitwertung ? (Zielstand.ImZiel, null, null)
            : Laufregeln.ZeitLesen(wert) is { } ms ? (Zielstand.ImZiel, ms, null)
            : (default, null, "Die Zeit fehlt oder ist unlesbar, z. B. 42:07 oder 1:02:33.");
    }

    /// <summary>Trägt geprüfte Zeilen ein. Ändert eine Zeile ein vorhandenes Ergebnis, braucht es einen Grund.</summary>
    public async Task<NaechsteSchritte> EintragenAsync(Guid laufId, string text, string? grund, CancellationToken abbruch = default)
    {
        var (l, v) = await laeufe.ZumLeitenAsync(laufId, abbruch);
        if (v.Tag(l) > Heute)
        {
            throw new FachlicherFehler("NOCH_NICHT", "Ergebnisse gibt es ab dem Lauftag.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(laufId), abbruch);
        var zeilen = await PruefenAsync(laufId, text, abbruch);
        if (zeilen.Count == 0 || zeilen.Any(z => z.Fehler is not null))
        {
            throw new FachlicherFehler("ZEILEN_FEHLERHAFT", zeilen.Count == 0 ? "Bitte mindestens eine Zeile mit Startnummer und Zeit angeben." : "Bitte erst die markierten Zeilen berichtigen; bis dahin wird nichts eingetragen.");
        }

        var neu = zeilen.Where(z => !z.Unveraendert).ToList();
        if (neu.Any(z => z.Bisher is not null) && string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Einige Zeilen ändern ein vorhandenes Ergebnis. Bitte dazu einen Grund angeben.");
        }

        if (neu.Count > 0)
        {
            var vorgang = db.NeuerVorgang(neu.Any(z => z.Bisher is not null) ? "Laufergebnisse korrigiert" : "Laufergebnisse eingetragen", ausfuehrung, zeit, string.IsNullOrWhiteSpace(grund) ? null : grund.Trim());
            foreach (var z in neu)
            {
                var e = new Laufergebnis { LaufstartId = z.StartId!.Value, Stand = z.Stand, ZeitMs = z.ZeitMs };
                e.Durch(vorgang);
                db.Add(e);
            }

            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(laufId);
        return LaufDienst.Schritte(laufId, $"Eingetragen: {neu.Count}{(zeilen.Count > neu.Count ? $", unverändert: {zeilen.Count - neu.Count}" : "")}.");
    }

    public async Task<NaechsteSchritte> FreigebenAsync(Guid laufId, Guid wettbewerbId, bool frei, CancellationToken abbruch = default)
    {
        await laeufe.ZumLeitenAsync(laufId, abbruch);
        var w = await laeufe.WettbewerbAsync(laufId, wettbewerbId, abbruch);
        if (frei && !await db.Q<Laufergebnis>().AnyAsync(e => db.Q<Laufstart>().Any(s => s.Id == e.LaufstartId && s.LaufwettbewerbId == wettbewerbId), abbruch))
        {
            throw new FachlicherFehler("KEINE_ERGEBNISSE", "Für diesen Wettbewerb gibt es noch keine Ergebnisse.");
        }

        var vorgang = db.NeuerVorgang(frei ? "Laufergebnisse freigegeben" : "Freigabe der Laufergebnisse zurückgenommen", ausfuehrung, zeit);
        w.GeaendertVon(vorgang);
        (w.ErgebnisseFreigegebenDurch, w.ErgebnisseFreigegebenDurchId) = (frei ? vorgang : null, frei ? vorgang.Id : null);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(laufId);
        return LaufDienst.Schritte(laufId, frei ? $"„{w.Name}“ ist freigegeben. Teilnehmende können ihre Urkunde jetzt selbst drucken." : $"Die Freigabe von „{w.Name}“ ist zurückgenommen; Urkunden gibt es vorerst nicht.");
    }

    // ---- Ranglisten ----

    /// <summary>Alle Ergebnisse mit Namen und Plätzen, nur für die Leitung.</summary>
    public async Task<IReadOnlyList<Ranglistenzeile>> RanglisteAsync(Guid laufId, Guid wettbewerbId, CancellationToken abbruch = default)
    {
        var (l, v) = await laeufe.ZumLeitenAsync(laufId, abbruch);
        return await ZeilenAsync(db, await laeufe.WettbewerbAsync(laufId, wettbewerbId, abbruch), v.Tag(l).Year, false, abbruch);
    }

    /// <summary>
    /// Plätze rechnen immer über alle; die öffentliche Fassung verschweigt Namen ohne Einwilligung und jeden Platz, der nicht öffentlich sein soll
    /// (Kinder, Wettbewerb ohne Rangliste). Reihenfolge: Platz, dann Startnummer, sonst verriete sie den verschwiegenen Platz.
    /// </summary>
    internal static async Task<List<Ranglistenzeile>> ZeilenAsync(Datenbank db, Laufwettbewerb w, int jahr, bool oeffentlich, CancellationToken abbruch)
    {
        var starts = await db.Q<Laufstart>().AsNoTracking().Where(s => s.LaufwettbewerbId == w.Id && s.BeendetDurchId == null && s.Startnummer != null).ToListAsync(abbruch);
        var ergebnisse = await GeltendeAsync(db, starts.Select(s => s.Id).ToList(), abbruch);
        var freigaben = oeffentlich ? await Startplaetze.NamensfreigabenAsync(db, Startplaetze.DesLaufs(db, w.LaufId), abbruch) : [];
        var plaetze = w.Zeitwertung
            ? Laufregeln.Plaetze(starts.Where(s => ergebnisse.ContainsKey(s.Id)).Select(s => new Wertungszeile(s.Id, s.Wertung, s.Startart, s.Geburtsjahr, ergebnisse[s.Id].Stand, ergebnisse[s.Id].ZeitMs)), jahr)
            : new Dictionary<Guid, Laufplatz>();
        return starts.Where(s => ergebnisse.ContainsKey(s.Id)).Select(s =>
        {
            var e = ergebnisse[s.Id];
            var zeigen = !oeffentlich || Laufregeln.PlatzOeffentlich(w.RanglisteOeffentlich, s.Geburtsjahr, jahr);
            var platz = zeigen ? plaetze.GetValueOrDefault(s.Id) : null;
            var name = s.Nachname is not null && (!oeffentlich || freigaben.GetValueOrDefault(s.Id) is not null);
            // Auch die Zeit verrät bei Kindern den Platz; öffentlich heißt es dann nur „im Ziel“, aufgegeben oder disqualifiziert steht dort nie.
            var stand = zeigen ? e.Stand : Zielstand.ImZiel;
            return (Zeigen: zeigen || e.Stand == Zielstand.ImZiel, Zeile: new Ranglistenzeile(s.Id, s.Startnummer!.Value, name ? $"{s.Vorname} {s.Nachname}" : $"Startnr. {s.Startnummer}", name, name ? s.Verein : null,
                Laufregeln.Klasse(s.Wertung, s.Startart, s.Geburtsjahr, jahr), s.Wertung, s.Startart, stand, zeigen ? e.ZeitMs : null, platz?.Gesamt, platz?.Klasse, name ? s.Nachname : null));
        }).Where(z => z.Zeigen).Select(z => z.Zeile)
            .OrderBy(z => z.Startart).ThenBy(z => z.Wertung).ThenBy(z => z.Gesamt ?? int.MaxValue).ThenBy(z => z.Stand).ThenBy(z => z.Nummer).ToList();
    }

    // ---- Urkunde ----

    /// <summary>Urkunde über den persönlichen Link der Anmeldung.</summary>
    public async Task<byte[]> UrkundeAsync(string code, Guid ergebnisId, CancellationToken abbruch = default)
    {
        var zugang = await meldungen.ZugangAsync(code, abbruch);
        var start = await db.Q<Laufergebnis>().Where(e => e.Id == ergebnisId).Select(e => e.LaufstartId).FirstOrDefaultAsync(abbruch);
        return zugang is { } z && await db.Q<Laufstart>().AnyAsync(s => s.Id == start && s.BestellungId == z.Meldung.Id, abbruch) ? await ErzeugenAsync(start, false, abbruch) : throw KeineUrkunde();
    }

    /// <summary>
    /// Urkunde mit Startnummer und Geburtsjahr. Beides kann raten, wer die Person kennt, deshalb nur mit Einwilligung in den öffentlichen Namen; sonst
    /// führt nur der persönliche Link ans Ziel. Die Absage klingt immer gleich und verrät nicht, woran es liegt.
    /// </summary>
    public async Task<byte[]> UrkundeAsync(string laufCode, int startnummer, int geburtsjahr, CancellationToken abbruch = default)
    {
        var lauf = await LaufmeldeDienst.IdAsync(db, laufCode, abbruch) ?? throw KeineUrkunde();
        var start = await db.Q<Laufstart>().Where(s => s.Startnummer == startnummer && s.Geburtsjahr == geburtsjahr && s.BeendetDurchId == null
                                                       && db.Q<Laufwettbewerb>().Any(w => w.Id == s.LaufwettbewerbId && w.LaufId == lauf)).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(abbruch);
        return start is { } id && (await Startplaetze.NamensfreigabenAsync(db, Startplaetze.DesLaufs(db, lauf), abbruch)).GetValueOrDefault(id) is not null ? await ErzeugenAsync(id, true, abbruch) : throw KeineUrkunde();
    }

    private static FachlicherFehler KeineUrkunde() => new("KEINE_URKUNDE", "Dazu gibt es keine Urkunde. Bitte Startnummer und Geburtsjahr prüfen oder den persönlichen Link aus der Anmeldemail nehmen; dort gibt es die Urkunde in jedem Fall.");

    /// <param name="oeffentlich">Abruf ohne persönlichen Link: bei Kindern und ohne öffentliche Rangliste nur „Finisher“, sonst verriete die Urkunde, was die Liste verschweigt.</param>
    private async Task<byte[]> ErzeugenAsync(Guid startId, bool oeffentlich, CancellationToken abbruch)
    {
        var (s, w, l, v) = await StartAsync(startId, abbruch);
        var e = (await GeltendeAsync(db, [startId], abbruch)).GetValueOrDefault(startId);
        if (w.ErgebnisseFreigegebenDurchId is null || e is not { Stand: Zielstand.ImZiel } || s.Nachname is null)
        {
            throw KeineUrkunde();
        }

        // Die eigene Urkunde nennt den Platz, auch wenn er öffentlich nicht erscheint; nur reine Kinderwettbewerbe bleiben ohne (Q-21).
        var zeile = w.RanglisteOeffentlich ? (await ZeilenAsync(db, w, v.Tag(l).Year, oeffentlich, abbruch)).Find(z => z.StartId == startId) : null;
        var zeitMs = oeffentlich && !Laufregeln.PlatzOeffentlich(w.RanglisteOeffentlich, s.Geburtsjahr, v.Tag(l).Year) ? null : e.ZeitMs;
        var verein = await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        return pdf.Urkunde(new(verein, "Urkunde", $"{s.Vorname} {s.Nachname}", s.Verein,
            $"hat beim {l.Bezeichnung} am {v.Tag(l):dd.MM.yyyy} in „{w.Name}“ das Ziel erreicht.", zeitMs is { } ms ? Laufregeln.Zeit(ms) : "Finisher",
            Platztext(zeile), $"{v.OrtVon(l)}, {v.Tag(l):dd.MM.yyyy}", $"{adresse.Server}/urkunde/{e.Id:N}",
            await db.Q<Domain.Verein.Vereinszeichen>().Where(z => z.EinheitId != null).Select(z => db.Q<Bild>().Where(b => b.Id == z.BildId).Select(b => b.Inhalt).FirstOrDefault()).FirstOrDefaultAsync(abbruch),
            l.Urkundenunterschrift, await SponsoringDienst.BilderAsync(db, v.Tag(l), Domain.Sponsoring.Leistungsart.Urkunde, abbruch)));
    }

    private static string? Platztext(Ranglistenzeile? z) =>
        z is not { Gesamt: { } gesamt, Platz: { } platz } ? null
        : z.Startart == Startart.ZuFuss ? $"Platz {platz} in {z.Klasse}, Platz {gesamt} {(z.Wertung == Laufwertung.Offen ? "in der offenen Wertung" : $"der {Anzeige.Text(z.Wertung)}")}" : $"Platz {platz} in {z.Klasse}";

    /// <summary>Echtheitsprüfung über den QR-Code der Urkunde: zeigt den heutigen Stand, den Namen nur mit Einwilligung.</summary>
    public async Task<Urkundenpruefung?> EchtheitAsync(Guid ergebnisId, CancellationToken abbruch = default)
    {
        var e = await db.Q<Laufergebnis>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == ergebnisId, abbruch);
        if (e is not { Stand: Zielstand.ImZiel })
        {
            return null;
        }

        var (s, w, l, v) = await StartAsync(e.LaufstartId, abbruch);
        var gueltig = w.ErgebnisseFreigegebenDurchId is not null && !s.Beendet && (await GeltendeAsync(db, [s.Id], abbruch))[s.Id].Id == e.Id;
        var zeile = gueltig ? (await ZeilenAsync(db, w, v.Tag(l).Year, true, abbruch)).Find(z => z.StartId == s.Id) : null;
        return new(gueltig, l.Bezeichnung, v.Tag(l), w.Name, zeile?.Wer ?? $"Startnr. {s.Startnummer}", zeile?.Ergebnis ?? "", Platztext(zeile));
    }

    private async Task<(Laufstart Start, Laufwettbewerb Wettbewerb, Lauf Lauf, Veranstaltung Veranstaltung)> StartAsync(Guid id, CancellationToken abbruch)
    {
        var s = await db.Q<Laufstart>().AsNoTracking().SingleAsync(x => x.Id == id, abbruch);
        var w = await db.Q<Laufwettbewerb>().AsNoTracking().SingleAsync(x => x.Id == s.LaufwettbewerbId, abbruch);
        var l = await db.Q<Lauf>().AsNoTracking().SingleAsync(x => x.Id == w.LaufId, abbruch);
        return (s, w, l, await db.Q<Veranstaltung>().AsNoTracking().SingleAsync(x => x.Id == l.VeranstaltungId, abbruch));
    }
}
