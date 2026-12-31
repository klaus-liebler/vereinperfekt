using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Repertoire;

/// <param name="WerkId">Ein Werk oder …</param>
/// <param name="Titel">… ein freier Punkt.</param>
/// <param name="DauerSekunden">Nur beim freien Punkt.</param>
/// <param name="EinheitId">Ensemble, nur beim Werk.</param>
public sealed record Folgenangaben(Guid? WerkId, string? Titel = null, int? DauerSekunden = null, Guid? EinheitId = null);

public sealed record Folgenzeile(Guid Id, int Position, Guid? WerkId, string Titel, string? Urheber, int? DauerSekunden, Guid? EinheitId, string? Ensemble, bool Zugabe, bool Bestaetigt);

/// <param name="DauerSekunden">Summe der bekannten Dauern ohne Zugaben.</param>
/// <param name="OhneDauer">So viele Punkte haben keine Dauer; die Summe ist dann eine Untergrenze.</param>
/// <param name="Bestaetigt">Es steht fest, was aufgeführt wurde; das Programm ist damit abgeschlossen.</param>
public sealed record Folgenansicht(Guid ProgrammpunktId, Guid VeranstaltungId, string Titel, DateOnly Datum, Freigabe Pflegen, IReadOnlyList<Folgenzeile> Zeilen, int DauerSekunden, int OhneDauer, bool Bestaetigt);

/// <param name="Stand">geplant, gespielt, nicht bestätigt oder abgesagt.</param>
public sealed record Auffuehrungszeile(Guid Id, Guid VeranstaltungId, string Veranstaltung, DateOnly Datum, string? Ort, string? Ensemble, bool Zugabe, string Stand);

/// <summary>Kommendes Konzert oder kommende Vorstellung, die man leitet.</summary>
public sealed record Auffuehrungswahl(Guid ProgrammpunktId, string Titel, string Veranstaltung, DateOnly Datum);

/// <summary>Programmfolge eines Konzerts oder einer Vorstellung (UC-2707, FA-2707). Sehen darf sie, wer die Veranstaltung sieht, pflegen deren Leitung.</summary>
public sealed class ProgrammfolgeDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen)
{
    internal static readonly Programmart[] MitFolge = [Programmart.Konzert, Programmart.Vorstellung];

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Folgenansicht> AnsichtAsync(Guid programmpunktId, CancellationToken abbruch = default)
    {
        var p = await PunktAsync(programmpunktId, abbruch);
        var v = await veranstaltungen.SehenAsync(p.VeranstaltungId, abbruch);
        var zeilen = await db.Q<Programmfolge>().AsNoTracking().Where(f => f.ProgrammpunktId == programmpunktId && f.BeendetDurchId == null).OrderBy(f => f.Position).ToListAsync(abbruch);
        var ids = zeilen.Select(f => f.WerkId).OfType<Guid>().ToList();
        var werke = await db.Q<Werk>().AsNoTracking().Where(w => ids.Contains(w.Id)).ToDictionaryAsync(w => w.Id, abbruch);
        var urheber = (await (from b in db.Q<Werkbeitrag>()
                              join u in db.Q<Urheber>() on b.UrheberId equals u.Id
                              where ids.Contains(b.WerkId) && b.BeendetDurchId == null
                              select new { b.WerkId, b.Art, u.Nachname, u.Vorname }).ToListAsync(abbruch)).ToLookup(b => b.WerkId);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var ansicht = zeilen.Select((f, i) =>
        {
            var w = f.WerkId is { } werk ? werke[werk] : null;
            var wer = w is null ? null : string.Join(", ", urheber[w.Id].OrderBy(b => b.Art).Select(b => b.Vorname is null ? b.Nachname : $"{b.Vorname} {b.Nachname}").Distinct());
            return new Folgenzeile(f.Id, i + 1, f.WerkId, w?.Titel ?? f.Titel!, string.IsNullOrEmpty(wer) ? null : wer, f.DauerSekunden ?? w?.DauerSekunden, f.EinheitId,
                f.EinheitId is { } e ? gruppen.GetValueOrDefault(e, "Gruppe") : null, f.Zugabe, f.BestaetigtDurchId is not null);
        }).ToList();
        var geplant = ansicht.Where(z => !z.Zugabe).ToList();
        return new(programmpunktId, v.Id, p.Titel, v.Tag(p), v.Beendet ? Freigabe.Nein("ABGESAGT", "Diese Veranstaltung ist abgesagt.") : await veranstaltungen.LeitenAsync(v, abbruch), ansicht,
            geplant.Sum(z => z.DauerSekunden ?? 0), geplant.Count(z => z.DauerSekunden is null), ansicht.Any(z => z.Bestaetigt));
    }

    public async Task<IReadOnlyList<Auffuehrungswahl>> KommendeAsync(CancellationToken abbruch = default)
    {
        var jeId = (await veranstaltungen.ListeAsync(abbruch)).Kommende.Where(v => v.Leite && !v.Abgesagt).ToDictionary(v => v.Id);
        var ids = jeId.Keys.ToList();
        return (await db.Q<Programmpunkt>().Where(p => ids.Contains(p.VeranstaltungId) && p.BeendetDurchId == null && MitFolge.Contains(p.Art)).Select(p => new { p.Id, p.Titel, p.VeranstaltungId, p.Beginn }).ToListAsync(abbruch))
            .OrderBy(p => jeId[p.VeranstaltungId].Datum).ThenBy(p => p.Beginn).Select(p => new Auffuehrungswahl(p.Id, p.Titel, jeId[p.VeranstaltungId].Name, jeId[p.VeranstaltungId].Datum)).ToList();
    }

    /// <summary>Gruppen, die ein Werk aufführen können.</summary>
    public async Task<IReadOnlyList<(Guid Id, string Name)>> EnsemblesAsync(CancellationToken abbruch = default) =>
        (await db.Gueltig<Einheitsangaben>(Heute).Where(x => x.Art != Einheitsart.Verein && x.Art != Einheitsart.Gremium).Select(x => new { x.EinheitId, x.Name }).ToListAsync(abbruch))
        .Select(x => (x.EinheitId, x.Name)).OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList();

    /// <summary>Wann ein Werk auf dem Programm stand oder steht, neueste zuerst; nur Veranstaltungen, die man sehen darf.</summary>
    public async Task<IReadOnlyList<Auffuehrungszeile>> JeWerkAsync(Guid werkId, CancellationToken abbruch = default)
    {
        var zeilen = await (from f in db.Q<Programmfolge>()
                            join p in db.Q<Programmpunkt>() on f.ProgrammpunktId equals p.Id
                            where f.WerkId == werkId && f.BeendetDurchId == null && p.BeendetDurchId == null
                            select new { f.Id, p.VeranstaltungId, f.EinheitId, f.Zugabe, Gespielt = f.BestaetigtDurchId != null }).ToListAsync(abbruch);
        if (zeilen.Count == 0)
        {
            return [];
        }

        var liste = await veranstaltungen.ListeAsync(abbruch);
        var jeId = liste.Kommende.Concat(liste.Vergangene).ToDictionary(v => v.Id);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        return zeilen.Where(z => jeId.ContainsKey(z.VeranstaltungId)).Select(z => (z, V: jeId[z.VeranstaltungId]))
            .Select(x => new Auffuehrungszeile(x.z.Id, x.V.Id, x.V.Name, x.V.Datum, x.V.Ort, x.z.EinheitId is { } e ? gruppen.GetValueOrDefault(e, "Gruppe") : null, x.z.Zugabe,
                x.z.Gespielt ? "gespielt" : x.V.Abgesagt ? "abgesagt" : x.V.Datum >= Heute ? "geplant" : "nicht bestätigt"))
            .OrderByDescending(x => x.Datum).ToList();
    }

    /// <summary>Fügt am Ende ein Werk oder einen freien Punkt an.</summary>
    public async Task<NaechsteSchritte> AnfuegenAsync(Guid programmpunktId, Folgenangaben angaben, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        var punkt = await ZumPflegenAsync(programmpunktId, abbruch);
        return await SpeichernAsync(punkt, async vorgang =>
        {
            var alle = await OffeneAsync(programmpunktId, abbruch);
            var f = new Programmfolge { ProgrammpunktId = programmpunktId, Position = (alle.LastOrDefault()?.Position ?? 0) + 1 };
            var titel = await UebernehmenAsync(f, angaben, abbruch);
            Repertoirespeicher.Anlegen(db, f, vorgang.Value);
            return $"„{titel}“ steht im Programm.";
        }, abbruch);
    }

    /// <summary>
    /// Hält fest, was wirklich aufgeführt wurde (UC-2708, FA-2708): Nicht Angehaktes wird gestrichen, Zugaben kommen dazu. Nur Bestätigtes steht in der Musikfolge und unter „zuletzt aufgeführt“.
    /// </summary>
    /// <param name="aufgefuehrt">Zeilen des Programms, die drankamen.</param>
    /// <param name="zugaben">Werke, die dazukamen, in ihrer Reihenfolge.</param>
    /// <param name="mitwirkende">Zahl der Mitwirkenden für alle Werke, für die Meldung an die GEMA; je Werk später änderbar.</param>
    public async Task<NaechsteSchritte> BestaetigenAsync(Guid programmpunktId, IReadOnlyCollection<Guid> aufgefuehrt, IReadOnlyList<Guid> zugaben, int? mitwirkende, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(aufgefuehrt);
        ArgumentNullException.ThrowIfNull(zugaben);
        MusikfolgeDienst.AnzahlPruefen(mitwirkende);
        var punkt = await ZumPflegenAsync(programmpunktId, abbruch);
        if (await db.Q<Veranstaltung>().Where(v => v.Id == punkt.VeranstaltungId).Select(v => v.ErsterTag.AddDays(punkt.Tagversatz)).SingleAsync(abbruch) > Heute)
        {
            throw new FachlicherFehler("NOCH_NICHT_AUFGEFUEHRT", "Bestätigen lässt sich das erst ab dem Tag der Aufführung.");
        }

        return await SpeichernAsync(punkt, async vorgang =>
        {
            var alle = await OffeneAsync(programmpunktId, abbruch);
            if (aufgefuehrt.Except(alle.Select(f => f.Id)).Any())
            {
                throw Repertoirespeicher.Unbekannt();
            }

            if (aufgefuehrt.Count + zugaben.Count == 0)
            {
                throw new FachlicherFehler("NICHTS_AUFGEFUEHRT", "Bitte mindestens einen Eintrag ankreuzen. Ist die Aufführung ausgefallen, sagen Sie die Veranstaltung ab.");
            }

            foreach (var f in alle)
            {
                if (aufgefuehrt.Contains(f.Id))
                {
                    (f.BestaetigtDurch, f.BestaetigtDurchId) = (vorgang.Value, vorgang.Value.Id);
                    f.Mitwirkende = f.WerkId is null ? null : mitwirkende ?? f.Mitwirkende;
                    f.GeaendertVon(vorgang.Value);
                }
                else
                {
                    f.BeendetVon(vorgang.Value);
                }
            }

            var position = alle.LastOrDefault()?.Position ?? 0;
            foreach (var werk in zugaben)
            {
                var f = new Programmfolge { ProgrammpunktId = programmpunktId, Position = ++position, Zugabe = true, BestaetigtDurch = vorgang.Value, BestaetigtDurchId = vorgang.Value.Id };
                await UebernehmenAsync(f, new(werk), abbruch);
                f.Mitwirkende = mitwirkende;
                Repertoirespeicher.Anlegen(db, f, vorgang.Value);
            }

            return $"Bestätigt: {Anzahl(aufgefuehrt.Count, "Eintrag", "Einträge")}{(zugaben.Count > 0 ? $" und {Anzahl(zugaben.Count, "Zugabe", "Zugaben")}" : "")}.";
        }, abbruch, "Aufführung bestätigt");
    }

    /// <summary>Nimmt die Bestätigung zurück: Gestrichenes steht wieder im Programm, Zugaben bleiben als solche stehen.</summary>
    public async Task<NaechsteSchritte> BestaetigungAufhebenAsync(Guid programmpunktId, CancellationToken abbruch = default)
    {
        var punkt = await ZumPflegenAsync(programmpunktId, abbruch);
        return await SpeichernAsync(punkt, async vorgang =>
        {
            var alle = await db.Q<Programmfolge>().Where(f => f.ProgrammpunktId == programmpunktId).ToListAsync(abbruch);
            var wann = alle.Where(f => f.BeendetDurchId is null).Select(f => f.BestaetigtDurchId).OfType<Guid>().Distinct().ToList();
            if (wann.Count == 0)
            {
                throw new FachlicherFehler("NICHT_BESTAETIGT", "Hier ist noch nichts bestätigt.");
            }

            foreach (var f in alle.Where(f => f.BeendetDurchId is { } b ? wann.Contains(b) : f.BestaetigtDurchId is not null))
            {
                (f.BestaetigtDurch, f.BestaetigtDurchId, f.BeendetDurch, f.BeendetDurchId) = (null, null, null, null);
                f.GeaendertVon(vorgang.Value);
            }

            return "Die Bestätigung ist zurückgenommen. Bitte noch einmal bestätigen, was aufgeführt wurde.";
        }, abbruch, "Bestätigung der Aufführung zurückgenommen");
    }

    /// <summary>Ändert eine Zeile und reiht sie an der gewünschten Stelle ein.</summary>
    public async Task<NaechsteSchritte> AendernAsync(Guid zeileId, Folgenangaben angaben, int position, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        var punkt = await ZumPflegenAsync(await PunktDerZeileAsync(zeileId, abbruch), abbruch);
        return await SpeichernAsync(punkt, async vorgang =>
        {
            var alle = await db.Q<Programmfolge>().Where(x => x.ProgrammpunktId == punkt.Id && x.BeendetDurchId == null).OrderBy(x => x.Position).ToListAsync(abbruch);
            var f = Aenderbar(alle, zeileId);
            var titel = await UebernehmenAsync(f, angaben, abbruch);
            f.GeaendertVon(vorgang.Value);
            alle.Remove(f);
            alle.Insert(Math.Clamp(position - 1, 0, alle.Count), f);
            for (var i = 0; i < alle.Count; i++)
            {
                if (alle[i].Position != i + 1)
                {
                    alle[i].Position = i + 1;
                    alle[i].GeaendertVon(vorgang.Value);
                }
            }

            return $"„{titel}“ ist gespeichert.";
        }, abbruch);
    }

    public async Task<NaechsteSchritte> StreichenAsync(Guid zeileId, CancellationToken abbruch = default)
    {
        var punkt = await ZumPflegenAsync(await PunktDerZeileAsync(zeileId, abbruch), abbruch);
        return await SpeichernAsync(punkt, async vorgang =>
        {
            Aenderbar(await db.Q<Programmfolge>().Where(x => x.Id == zeileId && x.BeendetDurchId == null).ToListAsync(abbruch), zeileId).BeendetVon(vorgang.Value);
            return "Der Eintrag ist aus dem Programm genommen.";
        }, abbruch);
    }

    // ---- Helfer ----

    private static string Anzahl(int n, string einzahl, string mehrzahl) => n == 1 ? $"1 {einzahl}" : $"{n} {mehrzahl}";

    /// <summary>Das Programm in seiner Reihenfolge, solange es nicht bestätigt ist.</summary>
    private async Task<List<Programmfolge>> OffeneAsync(Guid programmpunktId, CancellationToken abbruch)
    {
        var alle = await db.Q<Programmfolge>().Where(x => x.ProgrammpunktId == programmpunktId && x.BeendetDurchId == null).OrderBy(x => x.Position).ToListAsync(abbruch);
        return alle.All(f => f.BestaetigtDurchId is null) ? alle : throw new FachlicherFehler("SCHON_BESTAETIGT", "Hier ist schon bestätigt, was aufgeführt wurde. Nehmen Sie die Bestätigung zuerst zurück.");
    }

    private static Programmfolge Aenderbar(List<Programmfolge> alle, Guid id)
    {
        var f = alle.FirstOrDefault(x => x.Id == id) ?? throw Repertoirespeicher.Unbekannt();
        return f.BestaetigtDurchId is null ? f : throw new FachlicherFehler("SCHON_BESTAETIGT", "Dieser Eintrag ist schon als gespielt bestätigt.");
    }

    private async Task<string> UebernehmenAsync(Programmfolge f, Folgenangaben a, CancellationToken abbruch)
    {
        if (a.WerkId is not { } id)
        {
            if (a.DauerSekunden is < 1 or > 86_400)
            {
                throw new FachlicherFehler("DAUER", "Bitte die Dauer prüfen (höchstens 24 Stunden).");
            }

            Leeren(f);
            (f.WerkId, f.Titel, f.DauerSekunden, f.EinheitId) = (null, VersammlungsDienst.Kurz(a.Titel, "Bitte ein Werk wählen oder den freien Punkt benennen"), a.DauerSekunden, null);
            return f.Titel;
        }

        // Ein inzwischen ausgemustertes Werk darf in seiner Zeile stehen bleiben
        var w = await db.Q<Werk>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.BeendetDurchId == null || x.Id == f.WerkId), abbruch) ?? throw WerkDienst.Unbekannt();
        if (a.EinheitId is { } e && !await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(x => x.EinheitId == e && x.Art != Einheitsart.Verein && x.Art != Einheitsart.Gremium, abbruch))
        {
            throw new FachlicherFehler("GRUPPE_UNBEKANNT", "Diese Gruppe gibt es nicht.");
        }

        if (f.WerkId != id)
        {
            Leeren(f);
        }

        (f.WerkId, f.Titel, f.EinheitId) = (id, null, a.EinheitId);
        return w.Titel;
    }

    /// <summary>Angaben zur Meldung gehören zum Werk, das vorher in der Zeile stand.</summary>
    private static void Leeren(Programmfolge f) => (f.DauerSekunden, f.Mitwirkende, f.Saetze, f.Ausschnitt, f.Tontraeger, f.ImHandel) = (null, null, null, null, false, null);

    private async Task<Programmpunkt> PunktAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Programmpunkt>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.BeendetDurchId == null && MitFolge.Contains(p.Art), abbruch)
        ?? throw new FachlicherFehler("KEINE_AUFFUEHRUNG", "Eine Programmfolge haben nur Konzerte und Vorstellungen.");

    private async Task<Guid> PunktDerZeileAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Programmfolge>().Where(f => f.Id == id && f.BeendetDurchId == null).Select(f => (Guid?)f.ProgrammpunktId).FirstOrDefaultAsync(abbruch) ?? throw Repertoirespeicher.Unbekannt();

    private async Task<Programmpunkt> ZumPflegenAsync(Guid id, CancellationToken abbruch)
    {
        var p = await PunktAsync(id, abbruch);
        await veranstaltungen.ZumLeitenAsync(p.VeranstaltungId, abbruch);
        return p;
    }

    private Task<NaechsteSchritte> SpeichernAsync(Programmpunkt p, Func<Lazy<Vorgang>, Task<string>> aktion, CancellationToken abbruch, string art = "Programmfolge geändert") =>
        Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, art, async vorgang => NaechsteSchritte.Mit(await aktion(vorgang), new Folgeschritt("Zum Programm", $"/veranstaltungen/programm/{p.Id}", true)), abbruch);
}
