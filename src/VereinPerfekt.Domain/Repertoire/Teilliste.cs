using System.Text.RegularExpressions;

namespace VereinPerfekt.Domain.Repertoire;

/// <param name="Text">Eingabe für <see cref="Teilliste.Lesen"/>; vor dem Anlegen änderbar.</param>
public sealed record Teilvorlage(string Name, Werkart Art, string Text);

public sealed record Teilangabe(string Name, string? Gruppe, bool DarfFehlen);

/// <summary>Stimmen oder Rollen als Liste, je Zeile eine; „Holz:“ beginnt ein Register, „(darf fehlen)“ am Ende heißt verzichtbar (FA-2703).</summary>
public static partial class Teilliste
{
    public static IReadOnlyList<Teilangabe> Lesen(string? text, string? gruppe = null)
    {
        var teile = new List<Teilangabe>();
        foreach (var zeile in (text ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (zeile.EndsWith(':'))
            {
                gruppe = zeile[..^1].Trim() is { Length: > 0 } g ? g : null;
                continue;
            }

            var name = Fehlen().Replace(zeile, "");
            if (name.Length > 0 && !teile.Any(t => string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                teile.Add(new(name, gruppe, name.Length < zeile.Length));
            }
        }

        return teile;
    }

    /// <summary>Übliche Besetzungen als Ausgangspunkt (⚑ mit einem Dirigat abstimmen).</summary>
    public static IReadOnlyList<Teilvorlage> Vorlagen { get; } =
    [
        new("Blasorchester", Werkart.Musik, """
            Holz:
            1. Flöte
            2. Flöte
            Oboe (darf fehlen)
            Fagott (darf fehlen)
            Klarinette in Es (darf fehlen)
            1. Klarinette in B
            2. Klarinette in B
            3. Klarinette in B
            Bassklarinette (darf fehlen)
            1. Altsaxophon
            2. Altsaxophon
            Tenorsaxophon
            Baritonsaxophon (darf fehlen)
            Hohes Blech:
            1. Flügelhorn
            2. Flügelhorn
            1. Trompete in B
            2. Trompete in B
            3. Trompete in B
            Tiefes Blech:
            1. Horn in F
            2. Horn in F
            3. Horn in F (darf fehlen)
            4. Horn in F (darf fehlen)
            1. Tenorhorn
            2. Tenorhorn
            Bariton
            1. Posaune
            2. Posaune
            3. Posaune
            Tuba
            Schlagwerk:
            Kleine Trommel
            Große Trommel und Becken
            Pauken (darf fehlen)
            Stabspiele (darf fehlen)
            """),
        new("Kleine Blasmusik", Werkart.Musik, "Klarinette in Es (darf fehlen)\n1. Klarinette in B\n2. Klarinette in B\n1. Flügelhorn\n2. Flügelhorn\n1. Trompete in B\n2. Trompete in B\n1. Tenorhorn\n2. Tenorhorn\nBariton\n1. Posaune\n2. Posaune\nTuba\nSchlagzeug"),
        new("Gemischter Chor", Werkart.Musik, "Sopran\nAlt\nTenor\nBass\nKlavier (darf fehlen)"),
        new("Blechbläserquintett", Werkart.Musik, "1. Trompete in B\n2. Trompete in B\nHorn in F\nPosaune\nTuba"),
        new("Technik und Helfende", Werkart.Theater, "Technik:\nRegie\nSoufflieren\nLicht\nTon\nMaske\nRequisite"),
    ];

    [GeneratedRegex(@"\s*\(darf fehlen\)$", RegexOptions.IgnoreCase)]
    private static partial Regex Fehlen();
}
