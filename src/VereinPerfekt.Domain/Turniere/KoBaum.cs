namespace VereinPerfekt.Domain.Turniere;

/// <summary>Paarung im K.o.-Baum. <c>null</c> auf einer Seite bedeutet Freilos: der andere Teilnehmer ist kampflos weiter.</summary>
public sealed record KoPaarung(Guid? A, Guid? B)
{
    public bool Freilos => A is null || B is null;

    public Guid? KampflosWeiter => A is null ? B : B is null ? A : null;
}

/// <summary>K.o.-Baum mit Setzung und Freilosen (FA-803).</summary>
public static class KoBaum
{
    /// <summary>
    /// Erste Runde in Baumreihenfolge: Setzplatz 1 trifft auf den letzten, 1 und 2 können sich erst im Finale treffen.
    /// Ist die Anzahl keine Zweierpotenz, erhalten die bestgesetzten Teilnehmer Freilose.
    /// </summary>
    public static IReadOnlyList<KoPaarung> ErsteRunde(IReadOnlyList<Guid> setzliste)
    {
        ArgumentNullException.ThrowIfNull(setzliste);
        if (setzliste.Count < 2)
        {
            throw new ArgumentException("Für einen K.o.-Baum braucht es mindestens zwei Teilnehmer.", nameof(setzliste));
        }

        var groesse = NaechsteZweierpotenz(setzliste.Count);
        var reihenfolge = Setzreihenfolge(groesse);
        var paarungen = new List<KoPaarung>(groesse / 2);
        for (var i = 0; i < groesse; i += 2)
        {
            paarungen.Add(new KoPaarung(Platz(setzliste, reihenfolge[i]), Platz(setzliste, reihenfolge[i + 1])));
        }

        return paarungen;
    }

    /// <summary>Setzplätze (1-basiert) in der Reihenfolge der Baumpositionen, z. B. für 8: 1, 8, 4, 5, 2, 7, 3, 6.</summary>
    public static IReadOnlyList<int> Setzreihenfolge(int groesse)
    {
        if (groesse < 2 || (groesse & (groesse - 1)) != 0)
        {
            throw new ArgumentException("Die Baumgröße muss eine Zweierpotenz ab 2 sein.", nameof(groesse));
        }

        var liste = new List<int> { 1, 2 };
        while (liste.Count < groesse)
        {
            var summe = liste.Count * 2 + 1;
            liste = liste.SelectMany(s => new[] { s, summe - s }).ToList();
        }

        return liste;
    }

    /// <summary>
    /// Übergang aus der Gruppenphase, wenn je Gruppe die ersten zwei weiterkommen: Gruppensieger sind gesetzt, Zweite werden
    /// über Kreuz zugeordnet, sodass sich Teams derselben Gruppe frühestens im Finale bzw. in der anderen Baumhälfte treffen.
    /// </summary>
    /// <param name="gruppen">Je Gruppe die Platzierung (mindestens zwei Teilnehmer), Gruppen in Reihenfolge A, B, C …</param>
    public static IReadOnlyList<KoPaarung> UeberKreuz(IReadOnlyList<IReadOnlyList<Guid>> gruppen)
    {
        ArgumentNullException.ThrowIfNull(gruppen);
        var g = gruppen.Count;
        if (g < 1 || (g & (g - 1)) != 0)
        {
            throw new ArgumentException("Über Kreuz geht nur mit 1, 2, 4, 8 … Gruppen; sonst Setzliste mit Freilosen verwenden.", nameof(gruppen));
        }

        if (gruppen.Any(x => x.Count < 2))
        {
            throw new ArgumentException("Jede Gruppe braucht mindestens zwei Platzierte.", nameof(gruppen));
        }

        if (g == 1)
        {
            return [new KoPaarung(gruppen[0][0], gruppen[0][1])];
        }

        var reihenfolge = Setzreihenfolge(2 * g);
        var paarungen = new List<KoPaarung>(g);
        for (var i = 0; i < reihenfolge.Count; i += 2)
        {
            var sieger = Math.Min(reihenfolge[i], reihenfolge[i + 1]) - 1;   // Setzplätze 1..g sind die Gruppensieger
            var zweiterAus = (sieger + g / 2) % g;
            paarungen.Add(new KoPaarung(gruppen[sieger][0], gruppen[zweiterAus][1]));
        }

        return paarungen;
    }

    /// <summary>Name einer Runde nach Zahl der Paarungen: 1 Finale, 2 Halbfinale, 4 Viertelfinale, 8 Achtelfinale, sonst 1/n-Finale.</summary>
    public static string Rundenname(int paarungen) => paarungen switch
    {
        1 => "Finale",
        2 => "Halbfinale",
        4 => "Viertelfinale",
        8 => "Achtelfinale",
        > 8 => $"1/{paarungen}-Finale",
        _ => throw new ArgumentOutOfRangeException(nameof(paarungen)),
    };

    private static Guid? Platz(IReadOnlyList<Guid> setzliste, int setzplatz) =>
        setzplatz <= setzliste.Count ? setzliste[setzplatz - 1] : null;

    private static int NaechsteZweierpotenz(int n)
    {
        var p = 2;
        while (p < n)
        {
            p *= 2;
        }

        return p;
    }
}
