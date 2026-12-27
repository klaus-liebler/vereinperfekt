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
public sealed record Folgenansicht(Guid ProgrammpunktId, Guid VeranstaltungId, string Titel, DateOnly Datum, Freigabe Pflegen, IReadOnlyList<Folgenzeile> Zeilen, int DauerSekunden, int OhneDauer);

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
        var ansicht = zeilen.Select(f =>
        {
            var w = f.WerkId is { } i ? werke[i] : null;
            var wer = w is null ? null : string.Join(", ", urheber[w.Id].OrderBy(b => b.Art).Select(b => b.Vorname is null ? b.Nachname : $"{b.Vorname} {b.Nachname}").Distinct());
            return new Folgenzeile(f.Id, f.Position, f.WerkId, w?.Titel ?? f.Titel!, string.IsNullOrEmpty(wer) ? null : wer, w is null ? f.DauerSekunden : w.DauerSekunden, f.EinheitId,
                f.EinheitId is { } e ? gruppen.GetValueOrDefault(e, "Gruppe") : null, f.Zugabe, f.BestaetigtDurchId is not null);
        }).ToList();
        var geplant = ansicht.Where(z => !z.Zugabe).ToList();
        return new(programmpunktId, v.Id, p.Titel, v.Datum, v.Beendet ? Freigabe.Nein("ABGESAGT", "Diese Veranstaltung ist abgesagt.") : await veranstaltungen.LeitenAsync(v, abbruch), ansicht,
            geplant.Sum(z => z.DauerSekunden ?? 0), geplant.Count(z => z.DauerSekunden is null));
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
            var f = new Programmfolge { ProgrammpunktId = programmpunktId, Position = (await db.Q<Programmfolge>().Where(x => x.ProgrammpunktId == programmpunktId && x.BeendetDurchId == null).MaxAsync(x => (int?)x.Position, abbruch) ?? 0) + 1 };
            var titel = await UebernehmenAsync(f, angaben, abbruch);
            Repertoirespeicher.Anlegen(db, f, vorgang.Value);
            return $"„{titel}“ steht im Programm.";
        }, abbruch);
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

            (f.WerkId, f.Titel, f.DauerSekunden, f.EinheitId) = (null, VersammlungsDienst.Kurz(a.Titel, "Bitte ein Werk wählen oder den freien Punkt benennen"), a.DauerSekunden, null);
            return f.Titel;
        }

        // Ein inzwischen ausgemustertes Werk darf in seiner Zeile stehen bleiben
        var w = await db.Q<Werk>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.BeendetDurchId == null || x.Id == f.WerkId), abbruch) ?? throw WerkDienst.Unbekannt();
        if (a.EinheitId is { } e && !await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(x => x.EinheitId == e && x.Art != Einheitsart.Verein && x.Art != Einheitsart.Gremium, abbruch))
        {
            throw new FachlicherFehler("GRUPPE_UNBEKANNT", "Diese Gruppe gibt es nicht.");
        }

        (f.WerkId, f.Titel, f.DauerSekunden, f.EinheitId) = (id, null, null, a.EinheitId);
        return w.Titel;
    }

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

    private Task<NaechsteSchritte> SpeichernAsync(Programmpunkt p, Func<Lazy<Vorgang>, Task<string>> aktion, CancellationToken abbruch) =>
        Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Programmfolge geändert", async vorgang => NaechsteSchritte.Mit(await aktion(vorgang), new Folgeschritt("Zum Programm", $"/veranstaltungen/programm/{p.Id}", true)), abbruch);
}
