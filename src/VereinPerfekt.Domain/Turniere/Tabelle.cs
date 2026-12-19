namespace VereinPerfekt.Domain.Turniere;

/// <summary>Kriterien, nach denen eine Tabelle sortiert wird (FA-802). Die Reihenfolge legt das Regelwerk fest.</summary>
public enum Kriterium
{
    Punkte,
    [System.ComponentModel.Description("Tordifferenz")]
    Differenz,
    [System.ComponentModel.Description("erzielte Tore")]
    ErzielteTore,
    Siege,

    /// <summary>Punkte, dann Differenz, dann erzielte Tore nur aus den Spielen der punktgleichen Teilnehmer untereinander.</summary>
    [System.ComponentModel.Description("direkter Vergleich")]
    DirekterVergleich,

    /// <summary>Summe der Punkte aller Gegner (Schach, Schweizer System).</summary>
    Buchholz,

    /// <summary>Summe der Punkte besiegter Gegner plus halbe Punkte der Gegner mit Remis.</summary>
    [System.ComponentModel.Description("Sonneborn-Berger")]
    SonnebornBerger,
}

/// <summary>Regelwerk einer Tabelle je Sportart. Bleibt nach allen Kriterien Gleichstand, entscheidet ein Mensch (Los, FA-806).</summary>
public sealed record Tabellenregeln(
    string Name,
    decimal PunkteSieg,
    decimal PunkteUnentschieden,
    decimal PunkteNiederlage,
    IReadOnlyList<Kriterium> Reihenfolge)
{
    public static Tabellenregeln Fussball { get; } = new("Fußball", 3, 1, 0,
        [Kriterium.Punkte, Kriterium.Differenz, Kriterium.ErzielteTore, Kriterium.DirekterVergleich]);

    public static Tabellenregeln Handball { get; } = new("Handball", 2, 1, 0,
        [Kriterium.Punkte, Kriterium.DirekterVergleich, Kriterium.Differenz, Kriterium.ErzielteTore]);

    /// <summary>Volleyball, Tischtennis, Tennis: „Tore“ sind gewonnene Sätze bzw. Spiele.</summary>
    public static Tabellenregeln Saetze { get; } = new("Sätze", 2, 1, 0,
        [Kriterium.Punkte, Kriterium.Differenz, Kriterium.ErzielteTore, Kriterium.DirekterVergleich]);

    /// <summary>Schach: Sieg 1, Remis ½; Ergebnis wird als 2:0, 1:1 oder 0:2 erfasst.</summary>
    public static Tabellenregeln Schach { get; } = new("Schach", 1, 0.5m, 0,
        [Kriterium.Punkte, Kriterium.Buchholz, Kriterium.SonnebornBerger, Kriterium.DirekterVergleich]);
}

/// <summary>Eine Zeile der Tabelle. <see cref="Gleichstand"/> heißt: Platz teilt sich mit anderen, Entscheidung durch Turnierleitung.</summary>
public sealed record Tabellenzeile(
    Guid Teilnehmer,
    int Platz,
    int Spiele,
    int Siege,
    int Unentschieden,
    int Niederlagen,
    int Tore,
    int Gegentore,
    decimal Punkte,
    decimal Buchholz,
    decimal SonnebornBerger,
    bool Gleichstand,
    bool PerLos = false)
{
    public int Differenz => Tore - Gegentore;
}

/// <summary>Berechnet Tabellen zur Laufzeit aus den Ergebnissen; nichts davon wird gespeichert (Regel „abgeleitete Werte zur Laufzeit“).</summary>
public static class Tabelle
{
    /// <summary>
    /// Wendet Losentscheide auf eine berechnete Tabelle an: Ein Gleichstand, dessen Teilnehmer genau einer gelosten Reihenfolge entsprechen,
    /// wird in dieser Reihenfolge aufgelöst. Passt die Menge nicht mehr (z. B. nach einer Ergebniskorrektur), bleibt der Gleichstand stehen
    /// und muss neu gelost werden.
    /// </summary>
    public static IReadOnlyList<Tabellenzeile> LosAnwenden(IReadOnlyList<Tabellenzeile> zeilen, IEnumerable<IReadOnlyList<Guid>> lose)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        ArgumentNullException.ThrowIfNull(lose);
        var ergebnis = zeilen.ToList();
        foreach (var los in lose)
        {
            var menge = los.ToHashSet();
            var gruppe = ergebnis.Where(z => z.Gleichstand && menge.Contains(z.Teilnehmer)).ToList();
            if (gruppe.Count != menge.Count || gruppe.Select(z => z.Platz).Distinct().Count() != 1
                || ergebnis.Count(z => z.Gleichstand && z.Platz == gruppe[0].Platz) != menge.Count)
            {
                continue;
            }

            var platz = gruppe[0].Platz;
            var start = ergebnis.FindIndex(z => z.Platz == platz);
            for (var i = 0; i < los.Count; i++)
            {
                var z = gruppe.Single(x => x.Teilnehmer == los[i]);
                ergebnis[start + i] = z with { Platz = platz + i, Gleichstand = false, PerLos = true };
            }
        }

        return ergebnis;
    }

    /// <summary>Gleichstände nach allen Kriterien (je Platz die beteiligten Teilnehmer), z. B. für den Losentscheid.</summary>
    public static IReadOnlyList<IReadOnlyList<Guid>> Gleichstaende(IReadOnlyList<Tabellenzeile> zeilen) =>
        zeilen.Where(z => z.Gleichstand).GroupBy(z => z.Platz).OrderBy(g => g.Key)
            .Select(g => (IReadOnlyList<Guid>)g.Select(z => z.Teilnehmer).ToList()).ToList();

    public static IReadOnlyList<Tabellenzeile> Berechnen(
        IReadOnlyCollection<Guid> teilnehmer,
        IReadOnlyCollection<Spielergebnis> ergebnisse,
        Tabellenregeln regeln)
    {
        ArgumentNullException.ThrowIfNull(teilnehmer);
        ArgumentNullException.ThrowIfNull(ergebnisse);
        ArgumentNullException.ThrowIfNull(regeln);

        var bekannt = teilnehmer.ToHashSet();
        var fremd = ergebnisse.FirstOrDefault(e => !bekannt.Contains(e.Heim) || !bekannt.Contains(e.Gast));
        if (fremd is not null)
        {
            throw new ArgumentException("Ein Ergebnis gehört zu einem Teilnehmer außerhalb dieser Tabelle.", nameof(ergebnisse));
        }

        var punkte = teilnehmer.ToDictionary(t => t, t => PunkteAus(t, ergebnisse, regeln));
        var werte = teilnehmer.ToDictionary(t => t, t => Werte(t, ergebnisse, regeln, punkte));

        var gruppen = Ordnen(teilnehmer.ToList(), 0, regeln, ergebnisse, werte);

        var zeilen = new List<Tabellenzeile>(teilnehmer.Count);
        var platz = 1;
        foreach (var gruppe in gruppen)
        {
            // Innerhalb eines Gleichstands stabil in der Meldereihenfolge anzeigen.
            foreach (var t in teilnehmer.Where(gruppe.Contains))
            {
                var w = werte[t];
                zeilen.Add(w with { Platz = platz, Gleichstand = gruppe.Count > 1 });
            }

            platz += gruppe.Count;
        }

        return zeilen;
    }

    private static decimal PunkteAus(Guid t, IEnumerable<Spielergebnis> ergebnisse, Tabellenregeln regeln) =>
        ergebnisse.Where(e => e.Beteiligt(t)).Sum(e => PunkteFuer(t, e, regeln));

    private static decimal PunkteFuer(Guid t, Spielergebnis e, Tabellenregeln regeln)
    {
        var eigene = e.ToreVon(t);
        var gegner = e.GegentoreVon(t);
        return eigene > gegner ? regeln.PunkteSieg : eigene == gegner ? regeln.PunkteUnentschieden : regeln.PunkteNiederlage;
    }

    private static Tabellenzeile Werte(
        Guid t, IReadOnlyCollection<Spielergebnis> ergebnisse, Tabellenregeln regeln, IReadOnlyDictionary<Guid, decimal> punkte)
    {
        var eigene = ergebnisse.Where(e => e.Beteiligt(t)).ToList();
        var siege = eigene.Count(e => e.ToreVon(t) > e.GegentoreVon(t));
        var remis = eigene.Count(e => e.Unentschieden);
        var buchholz = eigene.Sum(e => punkte[e.Gegner(t)]);
        var sonnebornBerger = eigene.Sum(e =>
            e.ToreVon(t) > e.GegentoreVon(t) ? punkte[e.Gegner(t)] : e.Unentschieden ? punkte[e.Gegner(t)] / 2 : 0);

        return new Tabellenzeile(
            t, 0, eigene.Count, siege, remis, eigene.Count - siege - remis,
            eigene.Sum(e => e.ToreVon(t)), eigene.Sum(e => e.GegentoreVon(t)),
            punkte[t], buchholz, sonnebornBerger, false);
    }

    /// <summary>Teilt die Teilnehmer rekursiv nach den Kriterien in Gruppen gleicher Werte, beste Gruppe zuerst.</summary>
    private static List<List<Guid>> Ordnen(
        List<Guid> menge, int index, Tabellenregeln regeln,
        IReadOnlyCollection<Spielergebnis> ergebnisse, IReadOnlyDictionary<Guid, Tabellenzeile> werte)
    {
        if (menge.Count <= 1 || index >= regeln.Reihenfolge.Count)
        {
            return [menge];
        }

        var kriterium = regeln.Reihenfolge[index];
        var schluessel = Schluessel(kriterium, menge, regeln, ergebnisse, werte);

        var gruppen = menge
            .GroupBy(t => schluessel[t])
            .OrderByDescending(g => g.Key)
            .Select(g => g.ToList())
            .ToList();

        // Hat das Kriterium nichts getrennt, gleich mit dem nächsten weitermachen.
        return gruppen.SelectMany(g => Ordnen(g, index + 1, regeln, ergebnisse, werte)).ToList();
    }

    private static Dictionary<Guid, Wert> Schluessel(
        Kriterium kriterium, List<Guid> menge, Tabellenregeln regeln,
        IReadOnlyCollection<Spielergebnis> ergebnisse, IReadOnlyDictionary<Guid, Tabellenzeile> werte)
    {
        if (kriterium == Kriterium.DirekterVergleich)
        {
            var unter = menge.ToHashSet();
            var direkt = ergebnisse.Where(e => unter.Contains(e.Heim) && unter.Contains(e.Gast)).ToList();
            return menge.ToDictionary(t => t, t =>
            {
                var spiele = direkt.Where(e => e.Beteiligt(t)).ToList();
                return new Wert(
                    spiele.Sum(e => PunkteFuer(t, e, regeln)),
                    spiele.Sum(e => e.ToreVon(t) - e.GegentoreVon(t)),
                    spiele.Sum(e => e.ToreVon(t)));
            });
        }

        return menge.ToDictionary(t => t, t => new Wert(kriterium switch
        {
            Kriterium.Punkte => werte[t].Punkte,
            Kriterium.Differenz => werte[t].Differenz,
            Kriterium.ErzielteTore => werte[t].Tore,
            Kriterium.Siege => werte[t].Siege,
            Kriterium.Buchholz => werte[t].Buchholz,
            Kriterium.SonnebornBerger => werte[t].SonnebornBerger,
            _ => throw new ArgumentOutOfRangeException(nameof(kriterium), kriterium, null),
        }, 0, 0));
    }

    private readonly record struct Wert(decimal A, decimal B, decimal C) : IComparable<Wert>
    {
        public int CompareTo(Wert andere)
        {
            var c = A.CompareTo(andere.A);
            if (c != 0)
            {
                return c;
            }

            c = B.CompareTo(andere.B);
            return c != 0 ? c : C.CompareTo(andere.C);
        }
    }
}
