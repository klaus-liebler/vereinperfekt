namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>
/// Mindestgruppengröße in Auswertungen über Personen (WK-1212): Gruppen mit 1 bis 4 Personen bekommen keine Zahl, bei Gesundheitsdaten 1 bis 9.
/// Damit sich eine verdeckte Zahl nicht aus einer sichtbaren Summe zurückrechnen lässt, wird dann auch die nächstkleinere sichtbare verdeckt
/// (zweite Verdeckung). Null bleibt sichtbar: Sie beschreibt niemanden.
/// </summary>
public static class Kleingruppen
{
    public const int Personen = 5;

    /// <summary>Gesundheits- und Förderbedarfsdaten (Teilhabeprofil).</summary>
    public const int Besonders = 10;

    /// <param name="summeBekannt">Die Summe der Werte steht anderswo (Zeilen- oder Gesamtsumme).</param>
    /// <returns>Je Wert, ob er verdeckt wird.</returns>
    public static bool[] Verdeckt(IReadOnlyList<int> werte, bool summeBekannt, int mindestens = Personen)
    {
        ArgumentNullException.ThrowIfNull(werte);
        var verdeckt = werte.Select(w => w > 0 && w < mindestens).ToArray();
        if (summeBekannt && verdeckt.Count(v => v) == 1)
        {
            var naechste = Enumerable.Range(0, werte.Count).Where(i => !verdeckt[i] && werte[i] > 0).OrderBy(i => werte[i]).Cast<int?>().FirstOrDefault();
            if (naechste is { } i)
            {
                verdeckt[i] = true;
            }
        }

        return verdeckt;
    }

    /// <summary>Die Werte mit <c>null</c> statt der verdeckten Zahl.</summary>
    public static int?[] Zeigen(IReadOnlyList<int> werte, bool summeBekannt, int mindestens = Personen)
    {
        var v = Verdeckt(werte, summeBekannt, mindestens);
        return [.. werte.Select((w, i) => v[i] ? null : (int?)w)];
    }

    /// <summary>Einzelne Zahl ohne bekannte Summe.</summary>
    public static int? Zeigen(int wert, int mindestens = Personen) => wert > 0 && wert < mindestens ? null : wert;
}
