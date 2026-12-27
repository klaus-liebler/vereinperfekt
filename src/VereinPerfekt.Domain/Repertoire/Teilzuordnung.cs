using System.Text.RegularExpressions;

namespace VereinPerfekt.Domain.Repertoire;

/// <summary>Welcher Posten einer Gruppe welchen Teil eines Werks übernehmen kann (FA-2706) und ob es mit den Leuten aufgeht (UC-2704). Nur ein Vorschlag; es entscheidet die Leitung.</summary>
public static partial class Teilzuordnung
{
    /// <summary>
    /// Über gleiche Namen: „1. Trompete in B“ passt zum Posten „Trompete 1“ und, wenn es den nicht gibt, zu „Trompete“. Hat nur der Posten eine Nummer („1. Tuba“, „2. Tuba“),
    /// übernehmen alle den einen Teil. Die Stimmung („in B“) zählt nicht.
    /// </summary>
    public static IReadOnlyList<(Guid TeilId, Guid PostenId)> Vorschlagen(IEnumerable<(Guid Id, string Name)> teile, IEnumerable<(Guid Id, string Name)> posten)
    {
        var jeWort = posten.Select(p => (p.Id, S: Schluessel(p.Name))).Where(p => p.S.Worte.Length > 0).ToLookup(p => p.S.Worte, p => (p.Id, p.S.Nummern));
        return teile.SelectMany(t =>
        {
            var s = Schluessel(t.Name);
            var gleich = jeWort[s.Worte].ToList();
            var genau = gleich.Where(p => p.Nummern == s.Nummern).ToList();
            var passend = genau.Count > 0 ? genau : gleich.Where(p => s.Nummern.Length == 0 || p.Nummern.Length == 0).ToList();
            return passend.Select(p => (t.Id, p.Id));
        }).ToList();
    }

    /// <summary>Lässt sich jedem Teil jemand zuordnen? Beim Theater darf eine Person mehrere Rollen übernehmen, sonst zählt jede nur einmal.</summary>
    /// <param name="moegliche">Je Teil, der nicht fehlen darf: wer ihn übernehmen kann.</param>
    public static bool GehtAuf(IReadOnlyList<IReadOnlyCollection<Guid>> moegliche, bool mehrfach)
    {
        ArgumentNullException.ThrowIfNull(moegliche);
        if (mehrfach || moegliche.Any(m => m.Count == 0))
        {
            return moegliche.All(m => m.Count > 0);
        }

        // Paare bilden; ist jemand schon vergeben, weicht der andere Teil nach Möglichkeit aus
        var vergeben = new Dictionary<Guid, int>();
        return Enumerable.Range(0, moegliche.Count).All(i => Vergeben(i, []));

        bool Vergeben(int teil, HashSet<Guid> versucht)
        {
            foreach (var person in moegliche[teil])
            {
                if (versucht.Add(person) && (!vergeben.TryGetValue(person, out var bisher) || Vergeben(bisher, versucht)))
                {
                    vergeben[person] = teil;
                    return true;
                }
            }

            return false;
        }
    }

    private static (string Worte, string Nummern) Schluessel(string name)
    {
        var teile = Stuecke().Matches(Stimmung().Replace(name.ToLowerInvariant(), " ").Replace("saxofon", "saxophon", StringComparison.Ordinal)).Select(m => m.Value).Where(w => w != "stimme").ToList();
        return (string.Join(' ', teile.Where(w => !char.IsDigit(w[0])).Order(StringComparer.Ordinal)), string.Join(' ', teile.Where(w => char.IsDigit(w[0]))));
    }

    [GeneratedRegex(@"\bin\s+(b|es|f|c|a|as|des|d|g)\b")]
    private static partial Regex Stimmung();

    [GeneratedRegex(@"\d+|[^\W\d_]+")]
    private static partial Regex Stuecke();
}
