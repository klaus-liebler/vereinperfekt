using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Fremdergebnisse;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Fremdergebnisse;

public enum Einfuegeart
{
    Spiele,
    Tabelle,

    /// <summary>Rangliste mit Personen, z. B. ein Schachturnier.</summary>
    Einzelwertung,
}

/// <param name="Bezeichnung">Leer bei einem Auswärtsturnier, es hat schon einen Namen.</param>
public sealed record Wettbewerbsentwurf(string? Bezeichnung, string EigenerName, string? Adresse, Ergebnisquelle Quelle, string? Kennung);

public sealed record Spielzeile(Guid Id, DateOnly? Tag, TimeOnly? Beginn, string Heim, string Gast, int? PunkteHeim, int? PunkteGast, bool Eigenes);

public sealed record Tabellenzeile(int Platz, string Mannschaft, int? Spiele, string? Wertung, bool Eigene);

public sealed record Einzelzeile(Guid PersonId, string Name, int Platz, string? Wertung);

public sealed record Wettbewerbszeile(Guid Id, string Bezeichnung, string Mannschaft, int? Platz, Spielzeile? Letztes, Spielzeile? Naechstes);

/// <param name="StandVom">Letzter gelungener Abruf oder letztes Einfügen.</param>
/// <param name="Stoerung">Meldung, wenn der jüngste Abruf scheiterte; der alte Stand bleibt sichtbar (FA-1105).</param>
public sealed record Wettbewerbsansicht(Guid Id, string Bezeichnung, string Mannschaft, Wettbewerbsentwurf Angaben, string Quellenname, Guid? AuswaertsId, IReadOnlyList<Spielzeile> Spiele,
    IReadOnlyList<Tabellenzeile> Tabelle, IReadOnlyList<Einzelzeile> Einzel, DateTimeOffset? StandVom, string? Stoerung, bool Leiten)
{
    public int? Endplatz { get; init; }

    public int? Teilnehmende { get; init; }

    /// <summary>Entwurf für die Website, nur für die Leitung.</summary>
    public string? Bericht { get; init; }
}

/// <summary>Person der Mannschaft und die Zeile, die nach dem Namen zu ihr passt (FA-1104).</summary>
public sealed record Zuordnung(Guid PersonId, string Name, int? Zeile);

public sealed record Einfuegevorschau(IReadOnlyList<Gelesenesspiel> Spiele, IReadOnlyList<Gelesenezeile> Zeilen, IReadOnlyList<string> Unklar, IReadOnlyList<Zuordnung> Personen);

/// <summary>
/// Ergebnisse, die andere führen (Modul 11): Liga, Pokal und Auswärtsturnier. Text einfügen geht immer; automatisch nur über offizielle Schnittstellen. Spiele und Tabellen
/// lesen alle Angemeldeten, Plätze einzelner Personen nur die Leitung und die Person selbst mit ihrer Familie.
/// </summary>
public sealed class FremdergebnisDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, AuswaertsDienst auswaerts, IEnumerable<IErgebnisquelle> quellen, Postausgang postausgang)
{
    /// <summary>Challonge erlaubt 500 Anfragen im Monat; ein Abruf braucht drei.</summary>
    public const int AbrufeJeTag = 5;

    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<IReadOnlyList<Einheitsangaben>> MannschaftenAsync(CancellationToken abbruch = default) => turniere.EinheitenZumLeitenAsync(abbruch);

    public IReadOnlyList<(Ergebnisquelle Art, string Name)> Quellen =>
        [(Ergebnisquelle.Einfuegen, Anzeige.Text(Ergebnisquelle.Einfuegen)), .. quellen.Select(q => (q.Art, q.Name))];

    // ---------- Lesen ----------

    public async Task<IReadOnlyList<Wettbewerbszeile>> ListeAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        var alle = await db.Q<Fremdwettbewerb>().AsNoTracking().Where(w => w.BeendetDurchId == null).ToListAsync(abbruch);
        var ids = alle.Select(w => w.Id).ToList();
        var spiele = (await db.Q<Fremdspiel>().AsNoTracking().Where(s => ids.Contains(s.FremdwettbewerbId) && s.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(s => s.FremdwettbewerbId);
        var zeilen = new List<Wettbewerbszeile>();
        foreach (var w in alle)
        {
            var (name, mannschaft, _) = await BezugAsync(w, abbruch);
            var eigene = spiele[w.Id].Where(s => Eigen(w, s)).OrderBy(s => s.Tag).ThenBy(s => s.Beginn).ThenBy(s => s.Id).ToList();
            zeilen.Add(new(w.Id, name, mannschaft, w.Endplatz ?? (await TabelleAsync(w, abbruch)).FirstOrDefault(t => t.Eigene)?.Platz,
                eigene.LastOrDefault(s => s.PunkteHeim is not null) is { } l ? Zeile(w, l) : null, eigene.FirstOrDefault(s => s.PunkteHeim is null && s.Tag >= Heute) is { } n ? Zeile(w, n) : null));
        }

        return zeilen.OrderBy(z => z.Mannschaft, StringComparer.CurrentCulture).ThenBy(z => z.Bezeichnung, StringComparer.CurrentCulture).ToList();
    }

    public async Task<Wettbewerbsansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var w = await LadenAsync(id, abbruch);
        var (name, mannschaft, einheit) = await BezugAsync(w, abbruch);
        var leiten = (await turniere.DarfEinheitLeitenAsync(einheit, abbruch)).Erlaubt;
        var spiele = (await db.Q<Fremdspiel>().AsNoTracking().Where(s => s.FremdwettbewerbId == id && s.BeendetDurchId == null).ToListAsync(abbruch))
            .OrderBy(s => s.Tag).ThenBy(s => s.Beginn).ThenBy(s => s.Id).Select(s => Zeile(w, s)).ToList();
        var staende = db.Q<Fremdstand>().AsNoTracking().Where(s => s.FremdwettbewerbId == id);
        var letzter = await staende.OrderByDescending(s => s.Vorgang.Zeitpunkt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(abbruch);
        var vom = await staende.Where(s => s.Fehler == null).MaxAsync(s => (DateTimeOffset?)s.Vorgang.Zeitpunkt, abbruch);
        var auswaertsId = w.VeranstaltungId is null ? null : await db.Q<Auswaertsteilnahme>().Where(a => a.VeranstaltungId == w.VeranstaltungId).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(abbruch);

        var plaetze = await db.Q<Einzelplatzierung>().AsNoTracking().Where(p => p.FremdwettbewerbId == id && p.BeendetDurchId == null).OrderBy(p => p.Platz).ToListAsync(abbruch);
        if (!leiten && plaetze.Count > 0)
        {
            var meine = await auswaerts.VertreteneAsync(ich, abbruch);
            plaetze = plaetze.Where(p => p.PersonId == ich || meine.Contains(p.PersonId)).ToList();
        }

        var namen = await NamenAsync(plaetze.Select(p => p.PersonId).ToList(), abbruch);
        var (platz, von) = w.Endplatz is null ? (await TabelleAsync(w, abbruch)) is { Count: > 0 } tab ? (tab.FirstOrDefault(t => t.Eigene)?.Platz, (int?)tab.Count) : (null, null) : (w.Endplatz, w.Teilnehmende);
        var turnier = w.VeranstaltungId is { } vid ? await db.Q<Veranstaltung>().AsNoTracking().FirstAsync(v => v.Id == vid, abbruch) : null;
        return new(id, name, mannschaft, new(w.Bezeichnung, w.EigenerName, w.Adresse, w.Quelle, w.Kennung), Quellen.FirstOrDefault(q => q.Art == w.Quelle).Name ?? Anzeige.Text(w.Quelle), auswaertsId,
            spiele, await TabelleAsync(w, abbruch), plaetze.Select(p => new Einzelzeile(p.PersonId, namen.GetValueOrDefault(p.PersonId)?.Anzeigename ?? "?", p.Platz, p.Wertung)).ToList(), vom, letzter?.Fehler, leiten)
        {
            Endplatz = w.Endplatz, Teilnehmende = w.Teilnehmende,
            Bericht = !leiten ? null : Ergebnisbericht.Text(new(mannschaft, w.EigenerName, turnier?.Name ?? w.Bezeichnung!, turnier?.ErsterTag, turnier?.Ort, platz, von,
                spiele.Where(s => s.Eigenes).Select(s => new Gelesenesspiel(s.Tag, s.Beginn, s.Heim, s.Gast, s.PunkteHeim, s.PunkteGast)).ToList()), Heute),
        };
    }

    /// <summary>Ergebnisse zu einem Auswärtsturnier, falls schon angelegt.</summary>
    public async Task<Guid?> ZuAuswaertsAsync(Guid auswaertsId, CancellationToken abbruch = default) =>
        await (from a in db.Q<Auswaertsteilnahme>() join w in db.Q<Fremdwettbewerb>() on a.VeranstaltungId equals w.VeranstaltungId where a.Id == auswaertsId && w.BeendetDurchId == null select (Guid?)w.Id)
            .FirstOrDefaultAsync(abbruch);

    /// <summary>Eigene Ligaspiele der genannten Mannschaften für „Heute“ und Kalender-Abo; Turnierspiele deckt der Termin des Turniers ab.</summary>
    internal static async Task<IReadOnlyList<(Fremdspiel Spiel, Fremdwettbewerb Wettbewerb)>> LigaspieleAsync(Datenbank db, IReadOnlyCollection<Guid> einheiten, DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        var alle = await (from s in db.Q<Fremdspiel>().AsNoTracking()
                          join w in db.Q<Fremdwettbewerb>().AsNoTracking() on s.FremdwettbewerbId equals w.Id
                          where s.BeendetDurchId == null && w.BeendetDurchId == null && w.EinheitId != null && einheiten.Contains(w.EinheitId.Value) && s.Tag >= von && s.Tag <= bis
                          select new { s, w }).ToListAsync(abbruch);
        return alle.Where(x => Eigen(x.w, x.s)).Select(x => (x.s, x.w)).ToList();
    }

    // ---------- Pflegen ----------

    public async Task<Ergebnis<Guid>> AnlegenAsync(Guid einheitId, Wettbewerbsentwurf e, CancellationToken abbruch = default)
    {
        await PruefenAsync(einheitId, abbruch);
        return await NeuAsync(new() { EinheitId = einheitId }, e, abbruch);
    }

    public async Task<Ergebnis<Guid>> FuerAuswaertsAsync(Guid auswaertsId, Wettbewerbsentwurf e, CancellationToken abbruch = default)
    {
        var v = await (from a in db.Q<Auswaertsteilnahme>() join x in db.Q<Veranstaltung>() on a.VeranstaltungId equals x.Id where a.Id == auswaertsId select x).FirstOrDefaultAsync(abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Auswärtsturnier gibt es nicht.");
        await PruefenAsync(v.EinheitId, abbruch);
        if (await ZuAuswaertsAsync(auswaertsId, abbruch) is not null)
        {
            throw new FachlicherFehler("SCHON_ANGELEGT", "Die Ergebnisse zu diesem Turnier gibt es schon.");
        }

        return await NeuAsync(new() { VeranstaltungId = v.Id }, e, abbruch);
    }

    public async Task<NaechsteSchritte> AendernAsync(Guid id, Wettbewerbsentwurf e, CancellationToken abbruch = default)
    {
        var w = await ZumPflegenAsync(id, abbruch);
        Uebernehmen(w, e);
        w.GeaendertVon(db.NeuerVorgang("Fremdwettbewerb geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Die Angaben sind geändert.");
    }

    public async Task<NaechsteSchritte> EntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await ZumPflegenAsync(id, abbruch)).BeendetVon(db.NeuerVorgang("Fremdwettbewerb entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Der Wettbewerb ist entfernt. Seine Spiele stehen nicht mehr im Kalender.");
    }

    public async Task<NaechsteSchritte> SpielEntfernenAsync(Guid spielId, CancellationToken abbruch = default)
    {
        var s = await db.Q<Fremdspiel>().FirstOrDefaultAsync(x => x.Id == spielId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Spiel gibt es nicht (mehr).");
        await ZumPflegenAsync(s.FremdwettbewerbId, abbruch);
        s.BeendetVon(db.NeuerVorgang("Fremdes Spiel entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{s.Heim} – {s.Gast} ist entfernt.");
    }

    /// <summary>Ein Spiel von Hand (FA-1003). Steht die Paarung schon da, bekommt sie das Ergebnis.</summary>
    public async Task<NaechsteSchritte> SpielEintragenAsync(Guid id, Gelesenesspiel spiel, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(spiel);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"fremdwettbewerb:{id}", abbruch);
        var w = await ZumPflegenAsync(id, abbruch);
        var (heim, gast) = (Leer(spiel.Heim), Leer(spiel.Gast));
        if (heim is null || gast is null || heim.Length > 100 || gast.Length > 100 || (spiel.Tag is null && w.VeranstaltungId is null)
            || (spiel.PunkteHeim is null) != (spiel.PunkteGast is null) || spiel.PunkteHeim is < 0 or > 999 || spiel.PunkteGast is < 0 or > 999)
        {
            throw new FachlicherFehler("SPIEL_UNVOLLSTAENDIG", "Bitte beide Mannschaften, bei einer Liga den Tag und das Ergebnis für beide Seiten oder gar keins angeben.");
        }

        var vorgang = db.NeuerVorgang("Fremdes Spiel eingetragen", ausfuehrung, zeit);
        Stand(id, vorgang, null);
        await SpieleAsync(id, [spiel with { Heim = heim, Gast = gast }], vollstaendig: false, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{heim} – {gast}{(spiel.PunkteHeim is null ? "" : $" {spiel.PunkteHeim}:{spiel.PunkteGast}")} ist eingetragen.");
    }

    /// <summary>Platz am Ende von Hand; leer = es gilt die Tabelle.</summary>
    public async Task<NaechsteSchritte> EndplatzSetzenAsync(Guid id, int? platz, int? teilnehmende, CancellationToken abbruch = default)
    {
        var w = await ZumPflegenAsync(id, abbruch);
        if (platz is < 1 or > 999 || teilnehmende is > 999 || (platz is null && teilnehmende is not null) || teilnehmende < platz)
        {
            throw new FachlicherFehler("PLATZ", "Bitte den Platz angeben und, wenn bekannt, von wie vielen Mannschaften.");
        }

        (w.Endplatz, w.Teilnehmende) = (platz, teilnehmende);
        w.GeaendertVon(db.NeuerVorgang("Platz bei fremdem Wettbewerb eingetragen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(platz is null ? "Der Platz ist entfernt." : $"Platz {platz}{(teilnehmende is { } n ? $" von {n}" : "")} ist eingetragen.");
    }

    // ---------- Einfügen ----------

    /// <summary>Liest den Text, ohne etwas zu speichern. Namen fremder Personen verlassen die Vorschau nicht.</summary>
    public async Task<Einfuegevorschau> VorschauAsync(Guid id, Einfuegeart art, string? text, CancellationToken abbruch = default)
    {
        var w = await ZumPflegenAsync(id, abbruch);
        if (art == Einfuegeart.Spiele)
        {
            var jahr = w.VeranstaltungId is { } v ? (await db.Q<Veranstaltung>().Where(x => x.Id == v).Select(x => x.ErsterTag).FirstAsync(abbruch)).Year : Heute.Year;
            var spiele = Ergebnistext.Spiele(text, jahr, w.VeranstaltungId is not null);
            return new(spiele.Zeilen, [], spiele.Unklar, []);
        }

        var tabelle = Ergebnistext.Tabelle(text);
        if (art == Einfuegeart.Tabelle)
        {
            return new([], tabelle.Zeilen, tabelle.Unklar, []);
        }

        var (_, _, einheit) = await BezugAsync(w, abbruch);
        var mannschaft = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == einheit && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
        return new([], tabelle.Zeilen, tabelle.Unklar, (await NamenAsync(mannschaft, abbruch)).Values.OrderBy(n => n.Sortiername, StringComparer.CurrentCulture).Select(n =>
        {
            // Nur ein eindeutiger Treffer ist ein Vorschlag
            var passend = Enumerable.Range(0, tabelle.Zeilen.Count).Where(i => Suchtext.GleicherName(tabelle.Zeilen[i].Name, n.Anzeigename)
                || Suchtext.GleicherName(tabelle.Zeilen[i].Name, $"{n.Vorname} {n.Nachname}")).ToList();
            return new Zuordnung(n.PersonId, n.Anzeigename, passend.Count == 1 ? passend[0] : null);
        }).ToList());
    }

    /// <param name="personen">Bei <see cref="Einfuegeart.Einzelwertung"/>: bestätigte Zeile je Person.</param>
    public async Task<NaechsteSchritte> EinfuegenAsync(Guid id, Einfuegeart art, string? text, IReadOnlyDictionary<Guid, int>? personen = null, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"fremdwettbewerb:{id}", abbruch);
        var vorschau = await VorschauAsync(id, art, text, abbruch);
        if (vorschau.Spiele.Count + vorschau.Zeilen.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_GELESEN", "In diesem Text war nichts zu erkennen. Bitte die Zeilen mit Datum, Mannschaften und Ergebnis bzw. mit Platz und Name kopieren.");
        }

        var vorgang = db.NeuerVorgang("Fremdergebnisse eingefügt", ausfuehrung, zeit);
        var stand = Stand(id, vorgang, null);
        var meldung = art switch
        {
            Einfuegeart.Spiele => await SpieleAsync(id, vorschau.Spiele, vollstaendig: false, vorgang, abbruch),
            Einfuegeart.Tabelle => Tabelle(stand, vorschau.Zeilen),
            _ => await EinzelAsync(id, vorschau, personen ?? new Dictionary<Guid, int>(), vorgang, abbruch),
        };
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit(meldung);
    }

    // ---------- Abrufen ----------

    public async Task<NaechsteSchritte> AbrufenAsync(Guid id, CancellationToken abbruch = default)
    {
        var w = await ZumPflegenAsync(id, abbruch);
        if (w.Quelle == Ergebnisquelle.Einfuegen)
        {
            throw new FachlicherFehler("KEINE_SCHNITTSTELLE", "Für diesen Wettbewerb gibt es keine Schnittstelle. Bitte die Ergebnisse einfügen.");
        }

        if (await db.Q<Fremdstand>().AnyAsync(s => s.FremdwettbewerbId == id && s.Vorgang.Zeitpunkt > zeit.GetUtcNow() - Pause, abbruch))
        {
            throw new FachlicherFehler("ZU_FRUEH", "Der letzte Abruf ist keine zehn Minuten her. Bitte etwas warten.");
        }

        if (await FreieAbrufeAsync(abbruch) <= 0)
        {
            throw new FachlicherFehler("KONTINGENT", $"In den letzten 24 Stunden gab es schon {AbrufeJeTag} Abrufe, mehr erlaubt die Quelle nicht. Einfügen geht immer.");
        }

        return await LadenUndSpeichernAsync(w, abbruch) is { } fehler ? NaechsteSchritte.Mit(fehler) : NaechsteSchritte.Mit("Die Ergebnisse sind auf dem neuesten Stand.");
    }

    /// <summary>Automatik: jeder Wettbewerb mit Schnittstelle einmal am Tag, ein Turnier nur am Tag selbst und zwei Tage danach. Ein Fehler stoppt nichts (FA-1105).</summary>
    public async Task<int> FaelligeAbrufenAsync(CancellationToken abbruch = default)
    {
        var (von, seit, arten) = (Heute.AddDays(-2), zeit.GetUtcNow().AddHours(-20), quellen.Select(q => q.Art).ToList());
        var frei = await FreieAbrufeAsync(abbruch);
        var faellig = await db.Q<Fremdwettbewerb>().Where(w => w.BeendetDurchId == null && arten.Contains(w.Quelle)
                && (w.VeranstaltungId == null || db.Q<Veranstaltung>().Any(v => v.Id == w.VeranstaltungId && v.LetzterTag >= von && v.ErsterTag <= Heute))
                && !db.Q<Fremdstand>().Any(s => s.FremdwettbewerbId == w.Id && s.Vorgang.Zeitpunkt > seit))
            .OrderBy(w => db.Q<Fremdstand>().Where(s => s.FremdwettbewerbId == w.Id).Max(s => (DateTimeOffset?)s.Vorgang.Zeitpunkt) ?? DateTimeOffset.UnixEpoch).Take(Math.Max(0, frei)).ToListAsync(abbruch);
        foreach (var w in faellig)
        {
            await LadenUndSpeichernAsync(w, abbruch);
        }

        return faellig.Count;
    }

    private async Task<int> FreieAbrufeAsync(CancellationToken abbruch)
    {
        var ab = zeit.GetUtcNow().AddHours(-24);
        return AbrufeJeTag - await (from s in db.Q<Fremdstand>() join w in db.Q<Fremdwettbewerb>() on s.FremdwettbewerbId equals w.Id
                                    where w.Quelle != Ergebnisquelle.Einfuegen && s.Vorgang.Zeitpunkt >= ab select s.Id).CountAsync(abbruch);
    }

    /// <returns>Meldung der Quelle, wenn der Abruf scheiterte.</returns>
    private async Task<string?> LadenUndSpeichernAsync(Fremdwettbewerb w, CancellationToken abbruch)
    {
        Quellenstand? daten = null;
        string? fehler = null;
        try
        {
            daten = await (quellen.FirstOrDefault(q => q.Art == w.Quelle) ?? throw new FachlicherFehler("QUELLE_FEHLT", "Diese Schnittstelle ist nicht eingerichtet.")).LadenAsync(w.Kennung!, abbruch);
        }
        catch (FachlicherFehler f)
        {
            fehler = f.Message;
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"fremdwettbewerb:{w.Id}", abbruch);
        var vorgang = db.NeuerVorgang("Fremdergebnisse abgerufen", ausfuehrung, zeit);
        var stand = Stand(w.Id, vorgang, fehler);
        if (daten is not null)
        {
            await SpieleAsync(w.Id, daten.Spiele, vollstaendig: true, vorgang, abbruch);
            var bisher = (await TabelleAsync(w, abbruch)).Select(t => (t.Platz, t.Mannschaft, t.Spiele, t.Wertung));
            if (!bisher.SequenceEqual(daten.Tabelle.OrderBy(t => t.Platz).Select(t => (t.Platz, t.Name, t.Spiele, t.Wertung))))
            {
                Tabelle(stand, daten.Tabelle.OrderBy(t => t.Platz).ToList());
            }
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return fehler;
    }

    // ---------- Speichern ----------

    private Fremdstand Stand(Guid wettbewerbId, Vorgang vorgang, string? fehler)
    {
        var s = new Fremdstand { FremdwettbewerbId = wettbewerbId, Fehler = fehler };
        s.Durch(vorgang);
        db.Add(s);
        return s;
    }

    private string Tabelle(Fremdstand stand, IReadOnlyList<Gelesenezeile> zeilen)
    {
        db.AddRange(zeilen.Select(z => new Fremdtabellenzeile { FremdstandId = stand.Id, Platz = z.Platz, Mannschaft = z.Name, Spiele = z.Spiele, Wertung = z.Wertung }));
        return $"Die Tabelle mit {zeilen.Count} Mannschaften ist übernommen.";
    }

    /// <param name="vollstaendig">Die Quelle liefert alles: Was fehlt, gibt es nicht mehr. Beim Einfügen bleiben andere Spiele stehen.</param>
    private async Task<string> SpieleAsync(Guid id, IReadOnlyList<Gelesenesspiel> gelesen, bool vollstaendig, Vorgang vorgang, CancellationToken abbruch)
    {
        var bekannt = (await db.Q<Fremdspiel>().Where(s => s.FremdwettbewerbId == id && s.BeendetDurchId == null).ToListAsync(abbruch)).OrderBy(s => s.Tag).ThenBy(s => s.Id).ToList();
        var paare = Ergebnistext.Abgleichen(gelesen, bekannt);
        var (neu, geaendert) = (0, 0);
        var verlegt = new List<Guid>();
        foreach (var (n, b) in paare)
        {
            if (b is null)
            {
                var s = new Fremdspiel { FremdwettbewerbId = id, Tag = n.Tag, Beginn = n.Beginn, Heim = n.Heim, Gast = n.Gast, PunkteHeim = n.PunkteHeim, PunkteGast = n.PunkteGast };
                s.AngelegtVon(vorgang);
                db.Add(s);
                neu++;
                continue;
            }

            // Eingefügter Text ohne Ergebnis oder Uhrzeit löscht nichts Bekanntes
            var (beginn, heim, gast) = vollstaendig ? (n.Beginn, n.PunkteHeim, n.PunkteGast) : (n.Beginn ?? b.Beginn, n.PunkteHeim ?? b.PunkteHeim, n.PunkteGast ?? b.PunkteGast);
            if ((b.Tag, b.Beginn, b.PunkteHeim, b.PunkteGast) != (n.Tag, beginn, heim, gast))
            {
                if ((b.Tag, b.Beginn) != (n.Tag, beginn))
                {
                    verlegt.Add(b.Id);
                }

                (b.Tag, b.Beginn, b.PunkteHeim, b.PunkteGast) = (n.Tag, beginn, heim, gast);
                b.GeaendertVon(vorgang);
                geaendert++;
            }
        }

        if (vollstaendig)
        {
            // Wer eingeladen ist, sieht den Termin als ausgefallen; er verschwindet nicht einfach
            bekannt.Except(paare.Select(p => p.Bekannt).OfType<Fremdspiel>()).ToList().ForEach(s => s.BeendetVon(vorgang));
        }

        await VerlegteOeffnenAsync(verlegt, abbruch);
        return $"{neu} neue Spiele, {geaendert} geändert. Spiele mit Datum stehen im Kalender der Mannschaft.";
    }

    /// <summary>Verlegte Spiele, zu denen eingeladen ist (UC-716): Bisherige Antworten sind wieder offen, die Leitung bekommt den Hinweis, neu zu fragen. Von selbst geht nichts an die Mannschaft.</summary>
    private async Task VerlegteOeffnenAsync(IReadOnlyCollection<Guid> spiele, CancellationToken abbruch)
    {
        var eingeladen = await db.Q<Domain.Termine.Einladung>().Where(e => e.FremdspielId != null && spiele.Contains(e.FremdspielId.Value)).Select(e => e.FremdspielId!.Value).Distinct().ToListAsync(abbruch);
        if (eingeladen.Count == 0)
        {
            return;
        }

        await db.SaveChangesAsync(abbruch);   // Tag und Uhrzeit müssen für die Nachricht schon stimmen
        var vorgang = Domain.Gemeinsam.Vorgang.Neu("Antworten nach Verlegung wieder offen", zeit.GetUtcNow(), Kanal.Automatik, regel: "Ligaspiel verlegt (UC-716)");
        db.Add(vorgang);
        var antworten = await Termine.Rueckmeldungen.LetzteJeZielAsync(db, eingeladen, abbruch);
        foreach (var z in (await Termine.Einladungsziele.SpieleAsync(db, Heute, eingeladen, abbruch)).Where(z => z.Datum >= Heute))
        {
            foreach (var (_, person) in antworten.Where(a => a.Key.Ziel == z.Id && a.Value.Antwort is not null).Select(a => a.Key))
            {
                var r = new Domain.Termine.Rueckmeldung { FremdspielId = z.Id, PersonId = person };
                r.Durch(vorgang);
                db.Add(r);
            }

            await Termine.AntwortDienst.LeitungMeldenAsync(db, postausgang, zeit, z.EinheitId, null, "Spiel verlegt", $"{z.Gruppe}, {z.Titel} ist jetzt {z.Kurz}. Die bisherigen Antworten gelten nicht mehr, bitte neu fragen.",
                "Neu fragen in VereinPerfekt", Termine.AntwortDienst.Seite(z), "Ligaspiel verlegt (UC-716)", abbruch);
        }
    }

    private async Task<string> EinzelAsync(Guid id, Einfuegevorschau vorschau, IReadOnlyDictionary<Guid, int> personen, Vorgang vorgang, CancellationToken abbruch)
    {
        if (personen.Count == 0 || personen.Any(p => p.Value < 0 || p.Value >= vorschau.Zeilen.Count || vorschau.Personen.All(x => x.PersonId != p.Key)) || personen.Values.Distinct().Count() != personen.Count)
        {
            throw new FachlicherFehler("ZUORDNUNG", "Bitte mindestens einer Person der Mannschaft eine Zeile zuordnen, jede Zeile höchstens einmal.");
        }

        foreach (var alt in await db.Q<Einzelplatzierung>().Where(p => p.FremdwettbewerbId == id && p.BeendetDurchId == null).ToListAsync(abbruch))
        {
            alt.BeendetVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);   // je Person nur ein geltender Platz
        foreach (var (person, zeile) in personen)
        {
            var p = new Einzelplatzierung { FremdwettbewerbId = id, PersonId = person, Platz = vorschau.Zeilen[zeile].Platz, Wertung = vorschau.Zeilen[zeile].Wertung };
            p.AngelegtVon(vorgang);
            db.Add(p);
        }

        return $"{personen.Count} Platzierungen sind übernommen. Die anderen Namen sind nicht gespeichert.";
    }

    // ---------- Hilfen ----------

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private async Task PruefenAsync(Guid einheitId, CancellationToken abbruch) => (await turniere.DarfEinheitLeitenAsync(einheitId, abbruch)).Sicherstellen();

    private async Task<Fremdwettbewerb> LadenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Fremdwettbewerb>().FirstOrDefaultAsync(w => w.Id == id && w.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Wettbewerb gibt es nicht (mehr).");

    private async Task<Fremdwettbewerb> ZumPflegenAsync(Guid id, CancellationToken abbruch)
    {
        var w = await LadenAsync(id, abbruch);
        await PruefenAsync((await BezugAsync(w, abbruch)).EinheitId, abbruch);
        return w;
    }

    private async Task<(string Name, string Mannschaft, Guid EinheitId)> BezugAsync(Fremdwettbewerb w, CancellationToken abbruch)
    {
        var v = w.VeranstaltungId is { } id ? await db.Q<Veranstaltung>().AsNoTracking().FirstAsync(x => x.Id == id, abbruch) : null;
        var einheit = v?.EinheitId ?? w.EinheitId!.Value;
        return (v is null ? w.Bezeichnung! : $"{v.Name}, {v.Zeitraum()}", await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheit).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "?", einheit);
    }

    private async Task<Ergebnis<Guid>> NeuAsync(Fremdwettbewerb w, Wettbewerbsentwurf e, CancellationToken abbruch)
    {
        Uebernehmen(w, e);
        w.AngelegtVon(db.NeuerVorgang("Fremdwettbewerb angelegt", ausfuehrung, zeit));
        db.Add(w);
        await db.SaveChangesAsync(abbruch);
        return new(w.Id, NaechsteSchritte.Mit(w.Quelle == Ergebnisquelle.Einfuegen ? "Angelegt. Jetzt Spielplan oder Tabelle einfügen." : "Angelegt. Jetzt die Ergebnisse abrufen; danach geschieht das täglich von selbst."));
    }

    private void Uebernehmen(Fremdwettbewerb w, Wettbewerbsentwurf e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (name, eigen, adresse) = (Leer(e.Bezeichnung), Leer(e.EigenerName), Leer(e.Adresse));
        if (eigen is null || eigen.Length > 100 || name?.Length > 150 || (w.VeranstaltungId is null && name is null))
        {
            throw new FachlicherFehler("ANGABEN_FEHLEN", "Bitte angeben, wie der Wettbewerb und wie die eigene Mannschaft dort heißt.");
        }

        if (adresse is not null && (adresse.Length > 500 || !Uri.TryCreate(adresse, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")))
        {
            throw new FachlicherFehler("ADRESSE", "Bitte die ganze Adresse der Ergebnisseite angeben, sie beginnt mit https://.");
        }

        string? kennung = null;
        if (e.Quelle != Ergebnisquelle.Einfuegen)
        {
            var quelle = quellen.FirstOrDefault(q => q.Art == e.Quelle) ?? throw new FachlicherFehler("QUELLE_FEHLT", "Diese Schnittstelle ist nicht eingerichtet.");
            kennung = quelle.Kennung(e.Kennung ?? adresse ?? "") ?? throw new FachlicherFehler("KENNUNG", $"Bitte den Link zum Turnier bei {quelle.Name} angeben.");
        }

        (w.Bezeichnung, w.EigenerName, w.Adresse, w.Quelle, w.Kennung) = (w.VeranstaltungId is null ? name : null, eigen, adresse, e.Quelle, kennung);
    }

    private static string? Leer(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool Ist(Fremdwettbewerb w, string name) => string.Equals(w.EigenerName, name, StringComparison.OrdinalIgnoreCase);

    private static bool Eigen(Fremdwettbewerb w, Fremdspiel s) => Ist(w, s.Heim) || Ist(w, s.Gast);

    private static Spielzeile Zeile(Fremdwettbewerb w, Fremdspiel s) => new(s.Id, s.Tag, s.Beginn, s.Heim, s.Gast, s.PunkteHeim, s.PunkteGast, Eigen(w, s));

    /// <summary>Tabelle aus dem jüngsten Stand, der eine hat.</summary>
    private async Task<IReadOnlyList<Tabellenzeile>> TabelleAsync(Fremdwettbewerb w, CancellationToken abbruch)
    {
        var stand = await db.Q<Fremdstand>().Where(s => s.FremdwettbewerbId == w.Id && db.Q<Fremdtabellenzeile>().Any(z => z.FremdstandId == s.Id))
            .OrderByDescending(s => s.Vorgang.Zeitpunkt).ThenByDescending(s => s.Id).Select(s => s.Id).FirstOrDefaultAsync(abbruch);
        return (await db.Q<Fremdtabellenzeile>().AsNoTracking().Where(z => z.FremdstandId == stand).OrderBy(z => z.Platz).ThenBy(z => z.Id).ToListAsync(abbruch))
            .Select(z => new Tabellenzeile(z.Platz, z.Mannschaft, z.Spiele, z.Wertung, Ist(w, z.Mannschaft))).ToList();
    }

    private async Task<Dictionary<Guid, Personenname>> NamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch) =>
        (await db.Gueltig<Personenname>(Heute).Where(n => ids.Contains(n.PersonId)).ToListAsync(abbruch)).GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First());
}
