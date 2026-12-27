using System.ComponentModel;
using CorePerfect.Tabellen;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Application.Repertoire;

/// <param name="InsInventar">Für jedes neue Werk auch einen Notensatz ins Inventar aufnehmen, mit dem Platz aus der Liste.</param>
/// <param name="Entschieden">Je Zeile: trotz Doppel übernehmen oder auslassen.</param>
public sealed record Listeneinstellungen(IReadOnlyList<Notenfeld> Felder, Werkart Art, bool InsInventar, IReadOnlyDictionary<int, bool> Entschieden);

public enum Listenstand
{
    [Description("neu")]
    Neu,
    [Description("gibt es schon")]
    Vorhanden,
    [Description("ausgelassen")]
    Ausgelassen,
    [Description("Fehler")]
    Fehler,
}

public sealed record Listenzeile(int Nummer, Listenstand Stand, Werkangaben Angaben, string? Lagerplatz, Guid? TrefferId, IReadOnlyList<string> Fehler, IReadOnlyList<string> Hinweise)
{
    public string Urheber => string.Join(", ", Angaben.Beitraege.Select(b => b.Vorname is null ? b.Nachname : $"{b.Vorname} {b.Nachname}").Distinct());
}

public sealed record Listenpruefung(IReadOnlyList<Listenzeile> Zeilen, Freigabe Freigabe)
{
    public int Neu => Zeilen.Count(z => z.Stand == Listenstand.Neu);
}

public sealed record Listenuebersicht(Guid Id, string? Datei, DateTimeOffset Zeitpunkt, string? Wer, int Werke, bool Zurueckgenommen);

/// <summary>
/// Übernimmt eine Notenliste aus Excel oder CSV (UC-2702, FA-2715) wie der Mitgliederimport: zuordnen, prüfen, in einem Vorgang übernehmen, zurücknehmen.
/// Eigene Tabellen braucht er nicht: Der Vorgang trägt den Dateinamen als Grund, und was er angelegt hat, verweist auf ihn.
/// </summary>
public sealed class NotenlistenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, WerkDienst werke)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfAsync(CancellationToken abbruch = default) => werke.DarfPflegenAsync(abbruch);

    /// <summary>Liest CSV oder Excel, ohne etwas zu speichern.</summary>
    public async Task<Tabelle> LesenAsync(string dateiname, byte[] inhalt, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        try
        {
            var tabelle = Tabellenleser.Lesen(dateiname, inhalt);
            return tabelle.Zeilen.Count > 0 ? tabelle : throw new FachlicherFehler("DATEI_LEER", "In der Datei stehen nur Überschriften.");
        }
        catch (Tabellenfehler f)
        {
            throw new FachlicherFehler("DATEI_UNLESBAR", f.Message);
        }
    }

    public static IReadOnlyList<Notenfeld> Vorschlagen(Tabelle tabelle)
    {
        ArgumentNullException.ThrowIfNull(tabelle);
        return Zuordnung.Vorschlagen(tabelle.Spalten, Notenliste.Bezeichnungen);
    }

    /// <summary>Vorschau: was mit jeder Zeile geschieht. Speichert nichts.</summary>
    public async Task<Listenpruefung> PruefenAsync(Tabelle tabelle, Listeneinstellungen e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(tabelle);
        ArgumentNullException.ThrowIfNull(e);
        (await DarfAsync(abbruch)).Sicherstellen();
        if (e.Felder.Count != tabelle.Spalten.Count || !Enum.IsDefined(e.Art) || e.Felder.Any(f => !Enum.IsDefined(f)))
        {
            throw new FachlicherFehler("ZUORDNUNG", "Bitte zu jeder Spalte wählen, was darin steht.");
        }

        if (e.Felder.Where(f => f != Notenfeld.Ignorieren).GroupBy(f => f).FirstOrDefault(g => g.Count() > 1) is { } doppelt)
        {
            return new([], Freigabe.Nein("ZUORDNUNG", $"„{Anzeige.Text(doppelt.Key)}“ ist zwei Spalten zugeordnet. Bitte nur einer."));
        }

        if (!e.Felder.Contains(Notenfeld.Titel))
        {
            return new([], Freigabe.Nein("ZUORDNUNG", "Bitte sagen, in welcher Spalte der Titel steht."));
        }

        var bekannt = (await werke.KurzlisteAsync(abbruch)).Where(w => w.Art == e.Art).Select(w => (Titel: Zuordnung.Schluessel(w.Titel), Id: (Guid?)w.Id)).ToList();
        var ids = bekannt.Select(b => b.Id!.Value).ToList();
        var urheber = (await (from b in db.Q<Werkbeitrag>() join u in db.Q<Urheber>() on b.UrheberId equals u.Id where ids.Contains(b.WerkId) && b.BeendetDurchId == null select new { b.WerkId, u.Nachname }).ToListAsync(abbruch))
            .ToLookup(x => x.WerkId, x => Zuordnung.Schluessel(x.Nachname));
        var gesehen = bekannt.GroupBy(b => b.Titel).ToDictionary(g => g.Key, g => g.Select(b => (b.Id, Zeile: 0, Namen: urheber[b.Id!.Value].ToHashSet())).ToList());
        var excel = tabelle.Herkunft.StartsWith("Excel", StringComparison.Ordinal);
        var zeilen = new List<Listenzeile>();
        foreach (var z in tabelle.Zeilen)
        {
            var (angaben, platz, fehler, hinweise) = Notenliste.Zeile(e.Felder, z, e.Art, excel, Heute.Year + 1);
            if (fehler.Count > 0)
            {
                zeilen.Add(new(z.Nummer, Listenstand.Fehler, angaben, platz, null, fehler, hinweise));
                continue;
            }

            // Gleicher Titel und mindestens ein gemeinsamer Name; fehlen Namen auf einer Seite, reicht der Titel
            var schluessel = Zuordnung.Schluessel(angaben.Titel);
            var namen = angaben.Beitraege.Select(b => Zuordnung.Schluessel(b.Nachname)).ToHashSet();
            var alle = gesehen.TryGetValue(schluessel, out var l) ? l : gesehen[schluessel] = [];
            var gleich = alle.Where(x => x.Namen.Count == 0 || namen.Count == 0 || x.Namen.Overlaps(namen)).ToList();
            if (gleich.Count > 0)
            {
                hinweise.Insert(0, gleich[0].Zeile > 0 ? $"Steht schon in Zeile {gleich[0].Zeile}." : "Steht schon im Repertoire. Ist es eine andere Bearbeitung, bitte trotzdem übernehmen.");
            }

            var entschieden = e.Entschieden.TryGetValue(z.Nummer, out var ja) ? (bool?)ja : null;
            var stand = entschieden switch { true => Listenstand.Neu, false => Listenstand.Ausgelassen, null => gleich.Count > 0 ? Listenstand.Vorhanden : Listenstand.Neu };
            if (stand == Listenstand.Neu)
            {
                alle.Add((null, z.Nummer, namen));
            }

            zeilen.Add(new(z.Nummer, stand, angaben, platz, gleich.Select(x => x.Id).FirstOrDefault(i => i is not null), fehler, hinweise));
        }

        return new(zeilen, zeilen.Any(z => z.Stand == Listenstand.Neu) ? Freigabe.Ja : Freigabe.Nein("NICHTS_NEU", "In dieser Datei ist nichts, was neu anzulegen wäre."));
    }

    public async Task<NaechsteSchritte> UebernehmenAsync(Tabelle tabelle, Listeneinstellungen e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(tabelle);
        ArgumentNullException.ThrowIfNull(e);
        (await DarfAsync(abbruch)).Sicherstellen();
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, Notenlistenruecknahme.Art_, async _ =>
        {
            await db.SperrenAsync(InventarDienst.Sperre, abbruch);
            var pruefung = await PruefenAsync(tabelle, e, abbruch);
            pruefung.Freigabe.Sicherstellen();
            var neu = pruefung.Zeilen.Where(z => z.Stand == Listenstand.Neu).ToList();
            var vorgang = Vorgang.Neu(Notenlistenruecknahme.Art_, zeit.GetUtcNow(), Kanal.Import, ausfuehrung.PersonId, WerkDienst.Kurz(tabelle.Dateiname, 200));
            db.Add(vorgang);
            var verlage = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in neu.Select(z => z.Angaben.Verlag).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                verlage[name] = (await OrganisationsDienst.FindenOderAnlegenAsync(db, name, vorgang, abbruch)).Id;
            }

            var urheber = (await db.Q<Urheber>().AsNoTracking().OrderBy(u => u.Id).ToListAsync(abbruch)).GroupBy(u => Schluessel(u.Nachname, u.Vorname)).ToDictionary(g => g.Key, g => g.First().Id);
            var nummer = e.InsInventar ? await db.Q<Inventarstueck>().MaxAsync(s => (int?)s.Nummer, abbruch) ?? 0 : 0;
            foreach (var z in neu)
            {
                var a = z.Angaben;
                var w = Repertoirespeicher.Anlegen(db, new Werk
                {
                    Art = a.Art, Titel = VersammlungsDienst.Kurz(a.Titel, "Bitte den Titel angeben"), Untertitel = a.Untertitel, DauerSekunden = a.DauerSekunden, Schwierigkeit = a.Schwierigkeit,
                    OrganisationId = a.Verlag is { } v ? verlage[v] : null, Verlagsnummer = a.Verlagsnummer, Standardnummer = a.Standardnummer, Erscheinungsjahr = a.Erscheinungsjahr, Iswc = a.Iswc, GemaWerknummer = a.GemaWerknummer,
                }, vorgang);
                foreach (var (art, id) in a.Beitraege.Select(b => (b.Art, Id: UrheberId(b))).Distinct().ToList())
                {
                    Repertoirespeicher.Anlegen(db, new Werkbeitrag { WerkId = w.Id, UrheberId = id, Art = art }, vorgang);
                }

                if (e.InsInventar)
                {
                    var s = Repertoirespeicher.Anlegen(db, new Inventarstueck { Nummer = ++nummer, Bezeichnung = w.Titel, Kategorie = Inventarkategorie.Noten, Teile = 1, Lagerplatz = z.Lagerplatz, Ausleihbar = true }, vorgang);
                    Repertoirespeicher.Anlegen(db, new Werkmaterial { InventarstueckId = s.Id, WerkId = w.Id }, vorgang);
                }
            }

            return NaechsteSchritte.Mit($"Übernommen: {neu.Count} {(neu.Count == 1 ? "Werk" : "Werke")}{(e.InsInventar ? ", samt Material im Inventar" : "")}.", new Folgeschritt("Zum Repertoire", "/repertoire", true));

            Guid UrheberId(Beitragsangabe b)
            {
                var k = Schluessel(b.Nachname!, b.Vorname);
                return urheber.TryGetValue(k, out var id) ? id : urheber[k] = Repertoirespeicher.Anlegen(db, new Urheber { Nachname = b.Nachname!, Vorname = b.Vorname }, vorgang).Id;
            }
        }, abbruch);

        static string Schluessel(string nachname, string? vorname) => $"{nachname}|{vorname}".ToLowerInvariant();
    }

    /// <summary>Bisherige Übernahmen, neueste zuerst.</summary>
    public async Task<IReadOnlyList<Listenuebersicht>> LetzteAsync(CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        var laeufe = await db.Q<Vorgang>().AsNoTracking().Where(v => v.Art == Notenlistenruecknahme.Art_).OrderByDescending(v => v.Zeitpunkt).Take(20).ToListAsync(abbruch);
        var ids = laeufe.Select(l => l.Id).ToList();
        var zurueck = await db.Q<Vorgang>().Where(v => v.NimmtZurueckId != null && ids.Contains(v.NimmtZurueckId.Value)).Select(v => v.NimmtZurueckId!.Value).ToListAsync(abbruch);
        var je = await db.Q<Werk>().Where(w => ids.Contains(w.AngelegtDurchId)).GroupBy(w => w.AngelegtDurchId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N, abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, laeufe.Select(l => l.HandelndePersonId).OfType<Guid>().Distinct().ToList(), abbruch);
        return laeufe.Select(l => new Listenuebersicht(l.Id, l.Grund, l.Zeitpunkt, l.HandelndePersonId is { } p ? namen.GetValueOrDefault(p) : null, je.GetValueOrDefault(l.Id), zurueck.Contains(l.Id))).ToList();
    }

    public async Task<NaechsteSchritte> ZuruecknehmenAsync(Guid vorgangId, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, Aenderungsprotokoll.Ruecknahme, async ruecknahme =>
        {
            var v = await db.Q<Vorgang>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == vorgangId && x.Art == Notenlistenruecknahme.Art_, abbruch) ?? throw Repertoirespeicher.Unbekannt();
            if (await db.Q<Vorgang>().AnyAsync(x => x.NimmtZurueckId == vorgangId, abbruch))
            {
                throw new FachlicherFehler("SCHON_ZURUECK", "Diese Übernahme ist schon zurückgenommen.");
            }

            ruecknahme.Value.NimmtZurueckId = vorgangId;
            await new Notenlistenruecknahme(db).ZuruecknehmenAsync(v, ruecknahme.Value, abbruch);
            return NaechsteSchritte.Mit("Die Übernahme ist zurückgenommen; die Werke stehen nicht mehr im Repertoire.");
        }, abbruch, "Notenliste zurückgenommen");
    }
}

/// <summary>Nimmt eine übernommene Notenliste zurück, auch aus dem Änderungsprotokoll: Werke, Material und Inventarstücke daraus sind beendet. Geht nur, solange nichts daran hängt.</summary>
public sealed class Notenlistenruecknahme(Datenbank db) : IFachlicheRuecknahme
{
    internal const string Art_ = "Notenliste übernommen";

    public string Art => Art_;

    public async Task ZuruecknehmenAsync(Vorgang vorgang, Vorgang ruecknahme, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        ArgumentNullException.ThrowIfNull(ruecknahme);
        var werke = await db.Q<Werk>().Where(w => w.AngelegtDurchId == vorgang.Id && w.BeendetDurchId == null).ToListAsync(abbruch);
        var stuecke = await db.Q<Inventarstueck>().Where(s => s.AngelegtDurchId == vorgang.Id && s.BeendetDurchId == null).ToListAsync(abbruch);
        var (w, s) = (werke.Select(x => x.Id).ToList(), stuecke.Select(x => x.Id).ToList());
        var teile = await db.Q<Werkteil>().Where(t => w.Contains(t.WerkId)).Select(t => t.Id).ToListAsync(abbruch);
        var material = await db.Q<Werkmaterial>().Where(m => m.BeendetDurchId == null && (s.Contains(m.InventarstueckId) || m.WerkId != null && w.Contains(m.WerkId.Value) || m.WerkteilId != null && teile.Contains(m.WerkteilId.Value))).ToListAsync(abbruch);
        var grund = await db.Q<Programmfolge>().AnyAsync(f => f.WerkId != null && w.Contains(f.WerkId.Value) && f.BeendetDurchId == null, abbruch) ? "Ein Werk daraus steht schon auf einem Programm."
            : await db.Q<Postenteil>().AnyAsync(p => teile.Contains(p.WerkteilId) && p.BeendetDurchId == null, abbruch)
              || await db.Q<Probenabschnitt>().AnyAsync(a => a.WerkId != null && w.Contains(a.WerkId.Value) && a.BeendetDurchId == null, abbruch) ? "Ein Werk daraus wird schon geprobt."
            : await db.Q<Ausleihe>().AnyAsync(a => a.BeendetDurchId == null && (s.Contains(a.InventarstueckId) || a.WerkteilId != null && teile.Contains(a.WerkteilId.Value)), abbruch) ? "Material daraus ist verliehen."
            : material.Any(m => s.Contains(m.InventarstueckId) && !(m.WerkId is { } i && w.Contains(i) || m.WerkteilId is { } t && teile.Contains(t))) ? "Material daraus gehört inzwischen auch zu einem anderen Werk."
            : null;
        if (grund is not null)
        {
            throw new FachlicherFehler("IN_GEBRAUCH", $"{grund} Bitte einzelne Werke ausmustern, statt die ganze Liste zurückzunehmen.");
        }

        material.ForEach(m => m.BeendetVon(ruecknahme));
        stuecke.ForEach(x => x.BeendetVon(ruecknahme));
        werke.ForEach(x => x.BeendetVon(ruecknahme));
    }
}
