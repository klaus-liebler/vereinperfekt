using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Live;

// Öffentlicher Ausschnitt eines Laufs (FA-2309, FA-912); wie beim Turnier eigene Typen, ein Test hält die Feldliste fest.

/// <summary>Einstieg eines Laufs. <paramref name="Art"/> sagt der Seite, dass es kein Turnier ist.</summary>
public sealed record Livelauf(string Art, string Name, string Ort, DateOnly Datum, string Beginn, IReadOnlyList<Livewettbewerb> Wettbewerbe);

/// <param name="Vorlaeufig">Die Leitung hat die Ergebnisse noch nicht freigegeben.</param>
/// <param name="Rangliste">Mit Plätzen; sonst eine Liste nach Startnummer.</param>
public sealed record Livewettbewerb(int Nr, string Name, string Beginn, bool Rangliste, bool Vorlaeufig, int Ergebnisse, IReadOnlyList<Liveklasse> Klassen);

public sealed record Liveklasse(string Paket, string Name);

/// <param name="W">Nummer des Wettbewerbs, nur in den Verzeichnispaketen der Suche.</param>
public sealed record Liveergebnis(int Nr, string Wer, string? Verein, string Klasse, string Ergebnis, int? Gesamt, int? Platz, int? W = null);

public sealed record Liveergebnisse(IReadOnlyList<Liveergebnis> Zeilen);

/// <summary>
/// Schneidet die Ergebnisse eines Laufs in Pakete: <c>start</c>, je Wettbewerb und Klasse <c>w1-W35</c>, gesamt je Wertung <c>w1-Frauen</c>, dazu für
/// die Suche <c>nr-0</c> (je <see cref="NummernJeBlock"/> Startnummern) und <c>name-k</c> (Anfangsbuchstabe des Nachnamens, nur mit Einwilligung).
/// Lange Listen werden geteilt wie der Spielplan.
/// </summary>
public static class Laufzuschnitt
{
    /// <summary>Muss zu <c>web/src/live/lauf.ts</c> passen.</summary>
    public const int NummernJeBlock = 250;

    /// <summary>Liste ohne Plätze: Lauf ohne Zeitwertung oder ohne öffentliche Rangliste.</summary>
    public const string Alle = "alle";

    public static async Task<Livedaten> DatenAsync(Datenbank db, Guid laufId, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var l = await db.Q<Lauf>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == laufId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNTER_LAUF", "Diesen Lauf gibt es nicht (mehr).");
        var v = await db.Q<Veranstaltung>().AsNoTracking().SingleAsync(x => x.Id == l.VeranstaltungId, abbruch);
        var wettbewerbe = await db.Q<Laufwettbewerb>().AsNoTracking().Where(w => w.LaufId == laufId && w.BeendetDurchId == null).OrderBy(w => w.Beginn).ThenBy(w => w.NummerVon).ToListAsync(abbruch);
        var listen = new List<(Laufwettbewerb, IReadOnlyList<Ranglistenzeile>)>();
        foreach (var w in wettbewerbe)
        {
            listen.Add((w, await LaufergebnisDienst.ZeilenAsync(db, w, v.Tag(l).Year, true, abbruch)));
        }

        return Schneiden(l, v, listen);
    }

    public static Livedaten Schneiden(Lauf lauf, Veranstaltung veranstaltung, IReadOnlyList<(Laufwettbewerb Wettbewerb, IReadOnlyList<Ranglistenzeile> Zeilen)> listen)
    {
        ArgumentNullException.ThrowIfNull(lauf);
        ArgumentNullException.ThrowIfNull(veranstaltung);
        ArgumentNullException.ThrowIfNull(listen);
        var pakete = new Dictionary<string, byte[]>();
        var oeffentlich = new HashSet<string>();
        var suche = new List<(Ranglistenzeile Quelle, Liveergebnis Live)>();
        var kopf = new List<Livewettbewerb>();
        foreach (var ((w, zeilen), i) in listen.Select((x, i) => (x, i)))
        {
            var nr = i + 1;
            var rangliste = w is { Zeitwertung: true, RanglisteOeffentlich: true };
            var gruppen = rangliste
                ? zeilen.Where(z => z is { Startart: Startart.ZuFuss, Gesamt: not null }).GroupBy(z => z.Wertung).OrderBy(g => g.Key).Select(g => (Name: Wertungsname(g.Key), Zeilen: g.ToList()))
                    .Concat(zeilen.GroupBy(z => z.Klasse).OrderBy(g => g.First().Startart).ThenBy(g => g.First().Wertung).ThenByDescending(g => g.Key.Contains('U', StringComparison.Ordinal)).ThenBy(g => g.Key, StringComparer.Ordinal)
                        .Select(g => (Name: g.Key, Zeilen: g.ToList()))).ToList()
                : [(Name: Alle, Zeilen: zeilen.OrderBy(z => z.Nummer).ToList())];
            foreach (var (name, liste) in gruppen)
            {
                Livezuschnitt.Teilen(pakete, Paket(nr, name), liste.Select(z => Live(z)).ToList(), (teil, _) => new Liveergebnisse(teil));
            }

            kopf.Add(new(nr, w.Name, Uhrzeit(w.Beginn), rangliste, w.ErgebnisseFreigegebenDurchId is null, zeilen.Count(z => z.Stand == Zielstand.ImZiel),
                gruppen.Where(g => g.Zeilen.Count > 0).Select(g => new Liveklasse(Paket(nr, g.Name), g.Name)).ToList()));
            suche.AddRange(zeilen.Select(z => (z, Live(z) with { W = nr })));
            oeffentlich.UnionWith(zeilen.Where(z => z.MitName).Select(z => $"{z.Nummer} {z.Wer} {z.Verein}"));
            if (rangliste)
            {
                oeffentlich.Add($"Rangliste {w.Id}");
            }
        }

        foreach (var g in suche.OrderBy(z => z.Live.Nr).GroupBy(z => (z.Live.Nr - 1) / NummernJeBlock))
        {
            Livezuschnitt.Teilen(pakete, $"nr-{g.Key}", g.Select(z => z.Live).ToList(), (teil, _) => new Liveergebnisse(teil));
        }

        foreach (var g in suche.Where(z => z.Quelle.MitName).OrderBy(z => z.Live.Nr).GroupBy(z => Buchstabe(z.Quelle.Nachname!)))
        {
            Livezuschnitt.Teilen(pakete, $"name-{g.Key}", g.Select(z => z.Live).ToList(), (teil, _) => new Liveergebnisse(teil));
        }

        pakete["start"] = Livezuschnitt.Bytes(new Livelauf("lauf", lauf.Bezeichnung, veranstaltung.OrtVon(lauf), veranstaltung.Tag(lauf),
            Uhrzeit(listen.Count > 0 ? listen.Min(x => x.Wettbewerb.Beginn) : veranstaltung.Beginn ?? default), kopf));
        return new(lauf.LiveTaktSekunden, oeffentlich, pakete);
    }

    private static Liveergebnis Live(Ranglistenzeile z) => new(z.Nummer, z.Wer, z.Verein, z.Klasse, z.Ergebnis, z.Startart == Startart.ZuFuss ? z.Gesamt : null, z.Platz);

    private static string Uhrzeit(TimeOnly zeit) => zeit.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Wertungsname(Laufwertung w) => w == Laufwertung.Offen ? "offene Wertung" : Anzeige.Text(w);

    private static string Paket(int wettbewerb, string name) => $"w{wettbewerb}-{Suchtext.Normalisieren(name).Replace(' ', '-')}";

    /// <summary>a bis z, sonst „andere“; die Seite rechnet genauso.</summary>
    private static string Buchstabe(string nachname) => Suchtext.Normalisieren(nachname) is [>= 'a' and <= 'z' and var b, ..] ? $"{b}" : "andere";
}
