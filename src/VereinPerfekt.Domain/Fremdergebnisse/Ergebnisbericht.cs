using System.Globalization;
using System.Text;

namespace VereinPerfekt.Domain.Fremdergebnisse;

/// <param name="Turniertag">Gesetzt bei einem Turnier, sonst ist es eine Liga.</param>
/// <param name="Von">Von wie vielen Mannschaften.</param>
/// <param name="Spiele">Alle bekannten Spiele der eigenen Mannschaft.</param>
public sealed record Berichtsangaben(string Mannschaft, string EigenerName, string Wettbewerb, DateOnly? Turniertag, string? Ort, int? Platz, int? Von, IReadOnlyList<Gelesenesspiel> Spiele);

/// <summary>Entwurf eines Berichts für die Website (UC-1102): feste Sätze aus den eingetragenen Ergebnissen, ohne Namen von Personen. Ein Mensch ergänzt und veröffentlicht ihn.</summary>
public static class Ergebnisbericht
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static string Paarung(Gelesenesspiel s) => $"{s.Heim} – {s.Gast} {s.PunkteHeim}:{s.PunkteGast}";

    /// <returns>Leer, solange es nichts zu berichten gibt.</returns>
    public static string? Text(Berichtsangaben a, DateOnly heute)
    {
        ArgumentNullException.ThrowIfNull(a);
        var gespielt = a.Spiele.Where(s => s is { PunkteHeim: not null, PunkteGast: not null }).ToList();
        if (gespielt.Count == 0 && a.Platz is null)
        {
            return null;
        }

        var (siege, remis, niederlagen, eigene, andere) = (0, 0, 0, 0, 0);
        foreach (var s in gespielt)
        {
            var heim = string.Equals(s.Heim, a.EigenerName, StringComparison.OrdinalIgnoreCase);
            var (wir, sie) = heim ? (s.PunkteHeim!.Value, s.PunkteGast!.Value) : (s.PunkteGast!.Value, s.PunkteHeim!.Value);
            (eigene, andere) = (eigene + wir, andere + sie);
            siege += wir > sie ? 1 : 0;
            remis += wir == sie ? 1 : 0;
            niederlagen += wir < sie ? 1 : 0;
        }

        static string Zahl(int n, string eins, string viele) => n == 1 ? $"ein{(eins == "Niederlage" ? "e" : "")} {eins}" : $"{n} {viele}";
        var bilanz = string.Join(", ", new[] { siege > 0 ? Zahl(siege, "Sieg", "Siege") : null, remis > 0 ? Zahl(remis, "Unentschieden", "Unentschieden") : null, niederlagen > 0 ? Zahl(niederlagen, "Niederlage", "Niederlagen") : null }.OfType<string>());
        var platz = a.Platz is { } p ? $"Platz {p}{(a.Von is { } v ? $" von {v}" : "")}" : null;
        var text = new StringBuilder();
        if (a.Turniertag is { } tag)
        {
            text.AppendLine(platz is null ? $"{a.Mannschaft} beim Turnier „{a.Wettbewerb}“" : $"{a.Mannschaft}: {platz} beim Turnier „{a.Wettbewerb}“").AppendLine();
            text.Append($"Am {tag.ToString("d. MMMM yyyy", De)} hat unsere Mannschaft „{a.Mannschaft}“ am Turnier „{a.Wettbewerb}“{(a.Ort is { } o ? $" ({o})" : "")} teilgenommen{(platz is null ? "" : $" und {platz} erreicht")}.");
            text.AppendLine(gespielt.Count == 0 ? "" : $" Die Bilanz: {bilanz} ({eigene}:{andere}).");
            if (gespielt.Count > 0)
            {
                text.AppendLine().AppendLine("Unsere Spiele:");
                gespielt.ForEach(s => text.AppendLine($"- {Paarung(s)}"));
            }
        }
        else
        {
            var letztes = gespielt.OrderBy(s => s.Tag).ThenBy(s => s.Beginn).LastOrDefault();
            text.AppendLine(letztes is null ? $"{a.Mannschaft}: {platz} in der {a.Wettbewerb}" : $"{a.Mannschaft}: {Paarung(letztes)}").AppendLine();
            if (letztes is not null)
            {
                text.AppendLine($"{(letztes.Tag is { } t ? $"Am {t.ToString("d. MMMM", De)} endete" : "Zuletzt endete")} das Spiel {letztes.Heim} gegen {letztes.Gast} mit {letztes.PunkteHeim}:{letztes.PunkteGast}. Bisher in diesem Wettbewerb („{a.Wettbewerb}“): {bilanz} ({eigene}:{andere}).");
            }

            if (platz is not null)
            {
                text.AppendLine($"Damit steht unsere Mannschaft auf {platz}.");
            }

            if (a.Spiele.Where(s => s.PunkteHeim is null && s.Tag >= heute).OrderBy(s => s.Tag).ThenBy(s => s.Beginn).FirstOrDefault() is { } n)
            {
                text.AppendLine($"Das nächste Spiel: {n.Heim} gegen {n.Gast} am {n.Tag!.Value.ToString("dddd, d. MMMM", De)}{(n.Beginn is { } b ? $" um {b:HH:mm} Uhr" : "")}.");
            }
        }

        if (a.Platz is <= 3 && a.Turniertag is not null)
        {
            text.AppendLine().AppendLine("Herzlichen Glückwunsch!");
        }

        return text.ToString().TrimEnd();
    }
}
