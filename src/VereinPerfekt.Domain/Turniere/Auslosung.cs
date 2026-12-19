namespace VereinPerfekt.Domain.Turniere;

/// <summary>Teilnehmer eines Turniers (Mannschaft oder Einzelperson). <see cref="Verein"/> dient dazu, Vereinskollegen zu trennen.</summary>
public sealed record Teilnehmer(Guid Id, string Name, string? Verein = null);

/// <summary>
/// Deterministischer, wiederholbarer Losvorgang (FA-806): Gleicher Startwert und gleiche Setzliste ergeben immer dieselben Gruppen.
/// Startwert und Ergebnis gehören ins Protokoll.
/// </summary>
public static class Auslosung
{
    /// <summary>
    /// Lost in Gruppen nach Lostöpfen: Topf 1 sind die ersten <paramref name="anzahlGruppen"/> der Setzliste, Topf 2 die nächsten usw.
    /// Aus jedem Topf kommt höchstens ein Teilnehmer in jede Gruppe. Teilnehmer desselben Vereins werden möglichst getrennt.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Teilnehmer>> InGruppen(IReadOnlyList<Teilnehmer> setzliste, int anzahlGruppen, int startwert)
    {
        ArgumentNullException.ThrowIfNull(setzliste);
        ArgumentOutOfRangeException.ThrowIfLessThan(anzahlGruppen, 1);
        if (setzliste.Count < anzahlGruppen)
        {
            throw new ArgumentException("Es gibt weniger Teilnehmer als Gruppen.", nameof(setzliste));
        }

        var zufall = new Random(startwert);
        var gruppen = Enumerable.Range(0, anzahlGruppen).Select(_ => new List<Teilnehmer>()).ToList();

        foreach (var topf in setzliste.Chunk(anzahlGruppen))
        {
            var gemischt = topf.ToArray();
            zufall.Shuffle(gemischt);

            var frei = Enumerable.Range(0, anzahlGruppen).ToList();
            // Wer die wenigsten passenden Gruppen hat, wird zuerst platziert, damit die Vereinstrennung möglichst aufgeht.
            foreach (var t in gemischt.OrderBy(t => frei.Count(g => Passt(gruppen[g], t))))
            {
                var ziel = frei.FirstOrDefault(g => Passt(gruppen[g], t), frei[0]);
                gruppen[ziel].Add(t);
                frei.Remove(ziel);
            }
        }

        return gruppen;
    }

    /// <summary>Buchstabe einer Gruppe: 0 → „A“, 25 → „Z“, 26 → „AA“.</summary>
    public static string Gruppenname(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var name = string.Empty;
        index++;
        while (index > 0)
        {
            index--;
            name = (char)('A' + index % 26) + name;
            index /= 26;
        }

        return name;
    }

    private static bool Passt(List<Teilnehmer> gruppe, Teilnehmer t) =>
        t.Verein is null || gruppe.TrueForAll(x => !string.Equals(x.Verein, t.Verein, StringComparison.OrdinalIgnoreCase));
}
