namespace VereinPerfekt.Domain.Turniere;

/// <summary>Eine angesetzte Begegnung einer Runde (FA-801).</summary>
public sealed record Begegnung(int Runde, Guid Heim, Guid Gast);

/// <summary>Ergebnis einer Begegnung. Tore stehen je nach Sportart für Tore, Sätze, Bälle oder Partiepunkte × 2 (Schach).</summary>
public sealed record Spielergebnis(Guid Heim, Guid Gast, int ToreHeim, int ToreGast)
{
    public bool Unentschieden => ToreHeim == ToreGast;

    public bool Beteiligt(Guid teilnehmer) => Heim == teilnehmer || Gast == teilnehmer;

    public Guid Gegner(Guid teilnehmer) => teilnehmer == Heim ? Gast : Heim;

    public int ToreVon(Guid teilnehmer) => teilnehmer == Heim ? ToreHeim : ToreGast;

    public int GegentoreVon(Guid teilnehmer) => teilnehmer == Heim ? ToreGast : ToreHeim;
}

/// <summary>Spielpläne für Rundenturniere (Jeder gegen jeden) nach dem Kreisverfahren der Berger-Tabellen.</summary>
public static class Rundenturnier
{
    /// <summary>
    /// Erzeugt den Spielplan. Bei ungerader Zahl hat je Runde ein Teilnehmer spielfrei. Jeder spielt je Runde höchstens einmal,
    /// jedes Paar trifft genau einmal (mit <paramref name="rueckrunde"/> zweimal mit getauschtem Heimrecht) aufeinander.
    /// Heim und Gast wechseln möglichst ab.
    /// </summary>
    public static IReadOnlyList<Begegnung> Spielplan(IReadOnlyList<Guid> teilnehmer, bool rueckrunde = false)
    {
        ArgumentNullException.ThrowIfNull(teilnehmer);
        if (teilnehmer.Count < 2)
        {
            return [];
        }

        if (teilnehmer.Distinct().Count() != teilnehmer.Count)
        {
            throw new ArgumentException("Ein Teilnehmer ist doppelt gemeldet.", nameof(teilnehmer));
        }

        // Platzhalter für „spielfrei“ bei ungerader Anzahl.
        var plaetze = teilnehmer.Select(t => (Guid?)t).ToList();
        if (plaetze.Count % 2 == 1)
        {
            plaetze.Add(null);
        }

        var n = plaetze.Count;
        var runden = n - 1;
        var plan = new List<Begegnung>(runden * n / 2 * (rueckrunde ? 2 : 1));

        for (var runde = 0; runde < runden; runde++)
        {
            for (var i = 0; i < n / 2; i++)
            {
                var a = plaetze[i];
                var b = plaetze[n - 1 - i];
                if (a is null || b is null)
                {
                    continue;
                }

                // Der feste erste Platz wechselt jede Runde das Heimrecht, die übrigen Paare je nach Position.
                var tauschen = i == 0 ? runde % 2 == 1 : i % 2 == 1;
                plan.Add(tauschen ? new Begegnung(runde + 1, b.Value, a.Value) : new Begegnung(runde + 1, a.Value, b.Value));
            }

            // Kreisverfahren: erster Platz bleibt, die übrigen rücken eine Position weiter.
            var letzter = plaetze[n - 1];
            plaetze.RemoveAt(n - 1);
            plaetze.Insert(1, letzter);
        }

        if (rueckrunde)
        {
            var hinrunde = plan.ToList();
            plan.AddRange(hinrunde.Select(b => new Begegnung(b.Runde + runden, b.Gast, b.Heim)));
        }

        return plan;
    }
}
