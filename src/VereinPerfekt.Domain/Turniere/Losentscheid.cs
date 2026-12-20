using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Turniere;

/// <summary>Reihenfolge der Tabellenkriterien eines Turniers, wenn die Ausschreibung von der Vorgabe der Sportart abweicht (FA-802).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Turnierkriterium : Arbeitsdatensatz
{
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
