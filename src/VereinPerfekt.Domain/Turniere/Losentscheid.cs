using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Turniere;

/// <summary>
/// Losentscheid bei Gleichstand nach allen Tabellenkriterien (FA-802, FA-806): Startwert im Protokoll, die gezogene Reihenfolge steht in
/// <see cref="Losentscheidplatz"/>. Unveränderlich; passt der Gleichstand nach einer Korrektur nicht mehr, wird neu gelost.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Losentscheid
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid TurnierId { get; set; }

    public string Gruppe { get; set; } = string.Empty;

    public int Startwert { get; set; }

    public DateTimeOffset Zeitpunkt { get; set; }

    public Guid? HandelndePersonId { get; set; }
}

/// <summary>Gezogener Rang einer Mannschaft in einem Losentscheid (1 = vorne).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Losentscheidplatz
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid LosentscheidId { get; set; }

    public Guid TurniermannschaftId { get; set; }

    public int Rang { get; set; }
}

/// <summary>Reihenfolge der Tabellenkriterien eines Turniers, wenn die Ausschreibung von der Vorgabe der Sportart abweicht (FA-802).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Turnierkriterium
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid TurnierId { get; set; }

    public int Position { get; set; }

    public Kriterium Kriterium { get; set; }
}

/// <summary>Deterministische Losziehung: gleiche Teilnehmer und gleicher Startwert ergeben immer dieselbe Reihenfolge.</summary>
public static class Losziehung
{
    public static IReadOnlyList<Guid> Ziehen(IReadOnlyCollection<Guid> gleichstehende, int startwert)
    {
        ArgumentNullException.ThrowIfNull(gleichstehende);
        var liste = gleichstehende.Order().ToArray();
        new Random(startwert).Shuffle(liste);
        return liste;
    }

    /// <summary>Gängige Reihenfolgen je Regelwerk zur Auswahl beim Anlegen; die erste ist die Vorgabe.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<Kriterium> Reihenfolge)> Varianten(Regelwerk regelwerk)
    {
        var vorgabe = Regelwerke.Regeln(regelwerk).Reihenfolge;
        var direktZuerst = new[] { Kriterium.Punkte, Kriterium.DirekterVergleich }.Concat(vorgabe.Where(k => k is not Kriterium.Punkte and not Kriterium.DirekterVergleich)).ToList();
        var varianten = new List<(string, IReadOnlyList<Kriterium>)> { ("Vorgabe " + Regelwerke.Regeln(regelwerk).Name, vorgabe) };
        if (vorgabe.Contains(Kriterium.DirekterVergleich) && !vorgabe.SequenceEqual(direktZuerst))
        {
            varianten.Add(("Direkter Vergleich vor Tordifferenz", direktZuerst));
        }
        else if (vorgabe.Contains(Kriterium.DirekterVergleich))
        {
            var direktZuletzt = vorgabe.Where(k => k != Kriterium.DirekterVergleich).Append(Kriterium.DirekterVergleich).ToList();
            varianten.Add(("Tordifferenz vor direktem Vergleich", direktZuletzt));
        }

        return varianten;
    }
}
