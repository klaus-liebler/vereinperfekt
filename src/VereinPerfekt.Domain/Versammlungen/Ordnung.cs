using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Versammlungen;

public enum Ordnungsart
{
    Satzung,
    Beitragsordnung,
    Jugendordnung,
    [Description("Hallen- und Platzordnung")]
    Hallenordnung,
    Ehrenordnung,
    Finanzordnung,
    [Description("Geschäftsordnung")]
    Geschaeftsordnung,
    Schutzkonzept,
    [Description("andere Ordnung")]
    Andere,
}

/// <summary>Satzung oder Ordnung des Vereins (UC-1301). Der Wortlaut steht in den Fassungen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Ordnung : Arbeitsdatensatz
{
    public Ordnungsart Art { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>Wortlaut einer Ordnung. Änderbar nur als Entwurf; sobald die Fassung gilt, bleibt sie, wie sie beschlossen ist. Beendet = Entwurf verworfen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Ordnungsfassung : BeendbarerArbeitsdatensatz
{
    public Guid OrdnungId { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Damit ist sie beschlossen; Wortlaut, Gremium und Datum stehen dort.</summary>
    public Guid? BeschlussId { get; set; }

    /// <summary>Nur Satzung: Tag der Eintragung im Vereinsregister. Leer bei nicht eingetragenen Vereinen.</summary>
    public DateOnly? EingetragenAm { get; set; }
}

/// <summary>Welche Fassung einer Ordnung wann gilt (FA-1301).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(OrdnungId))]
public class Ordnungsgeltung : BitemporaleVersion
{
    public Guid OrdnungId { get; set; }

    public Guid OrdnungsfassungId { get; set; }
}

/// <param name="Titel">Überschrift, z. B. „§ 9 Einberufung“; leer vor der ersten.</param>
/// <param name="Text">Text darunter.</param>
public sealed record Abschnitt(string Titel, string Text);

public enum Aenderungsart
{
    Gleich,
    Entfallen,
    Neu,
}

/// <param name="Art">Gleich, entfallen oder neu.</param>
/// <param name="Text">Wörter oder ganze Zeile.</param>
public sealed record Textstueck(Aenderungsart Art, string Text);

/// <summary>Gliederung und Vergleich von Fassungen, ohne Künstliche Intelligenz.</summary>
public static class Ordnungstext
{
    /// <summary>Teilt an Zeilen, die mit „§“ oder „#“ beginnen.</summary>
    public static IReadOnlyList<Abschnitt> Abschnitte(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var ergebnis = new List<(string Titel, List<string> Zeilen)> { ("", []) };
        foreach (var zeile in Zeilen(text))
        {
            if (zeile.StartsWith('§') || zeile.StartsWith('#'))
            {
                ergebnis.Add((zeile.TrimStart('#').Trim(), []));
            }
            else
            {
                ergebnis[^1].Zeilen.Add(zeile);
            }
        }

        return ergebnis.Select(a => new Abschnitt(a.Titel, string.Join('\n', a.Zeilen).Trim())).Where(a => a.Titel.Length + a.Text.Length > 0).ToList();
    }

    /// <summary>Vergleich nach Zeilen; ersetzt eine Zeile eine andere, zeigt er die geänderten Wörter.</summary>
    public static IReadOnlyList<IReadOnlyList<Textstueck>> Vergleichen(string alt, string neu)
    {
        var ergebnis = new List<IReadOnlyList<Textstueck>>();
        var (weg, dazu) = (new List<string>(), new List<string>());
        void Abschliessen()
        {
            if (weg.Count == dazu.Count)
            {
                ergebnis.AddRange(weg.Zip(dazu, (a, n) => Zusammenfassen(Folge(a.Split(' '), n.Split(' ')))));
            }
            else
            {
                ergebnis.AddRange(weg.Select(z => (IReadOnlyList<Textstueck>)[new(Aenderungsart.Entfallen, z)]));
                ergebnis.AddRange(dazu.Select(z => (IReadOnlyList<Textstueck>)[new(Aenderungsart.Neu, z)]));
            }

            weg.Clear();
            dazu.Clear();
        }

        foreach (var (art, zeile) in Folge(Zeilen(alt), Zeilen(neu)))
        {
            if (art == Aenderungsart.Gleich)
            {
                Abschliessen();
                ergebnis.Add([new(art, zeile)]);
            }
            else
            {
                (art == Aenderungsart.Neu ? dazu : weg).Add(zeile);
            }
        }

        Abschliessen();
        return ergebnis;
    }

    private static string[] Zeilen(string text) => text.ReplaceLineEndings("\n").Split('\n').Select(z => z.Trim()).Where(z => z.Length > 0).ToArray();

    private static List<Textstueck> Zusammenfassen(List<Textstueck> woerter)
    {
        var ergebnis = new List<Textstueck>();
        foreach (var w in woerter)
        {
            if (ergebnis.Count > 0 && ergebnis[^1].Art == w.Art)
            {
                ergebnis[^1] = w with { Text = $"{ergebnis[^1].Text} {w.Text}" };
            }
            else
            {
                ergebnis.Add(w);
            }
        }

        return ergebnis;
    }

    /// <summary>Längste gemeinsame Teilfolge.</summary>
    private static List<Textstueck> Folge(string[] a, string[] b)
    {
        var laenge = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
            {
                laenge[i, j] = a[i] == b[j] ? laenge[i + 1, j + 1] + 1 : Math.Max(laenge[i + 1, j], laenge[i, j + 1]);
            }
        }

        var ergebnis = new List<Textstueck>();
        var (x, y) = (0, 0);
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y])
            {
                ergebnis.Add(new(Aenderungsart.Gleich, a[x]));
                (x, y) = (x + 1, y + 1);
            }
            else if (y == b.Length || (x < a.Length && laenge[x + 1, y] >= laenge[x, y + 1]))
            {
                ergebnis.Add(new(Aenderungsart.Entfallen, a[x++]));
            }
            else
            {
                ergebnis.Add(new(Aenderungsart.Neu, b[y++]));
            }
        }

        return ergebnis;
    }
}
