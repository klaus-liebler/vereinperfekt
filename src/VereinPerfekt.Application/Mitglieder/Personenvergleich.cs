using Webkern.Suche;
using Webkern.Tabellen;

namespace VereinPerfekt.Application.Mitglieder;

public enum Uebereinstimmung
{
    Keine,

    /// <summary>Könnte dieselbe Person sein: Das entscheidet ein Mensch.</summary>
    Moeglich,

    Sicher,
}

/// <summary>Sind zwei Angaben dieselbe Person? Feste Regeln für Aufnahme und Import (FA-219), nie automatisches Zusammenführen.</summary>
public static class Personenvergleich
{
    public sealed record Angaben(string Vorname, string Nachname, DateOnly? Geburtsdatum);

    public static Uebereinstimmung Vergleichen(Angaben a, Angaben b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var (vorA, vorB) = (Woerter(a.Vorname), Woerter(b.Vorname));
        var (nachA, nachB) = (Zuordnung.Schluessel(a.Nachname), Zuordnung.Schluessel(b.Nachname));
        if (vorA.Count == 0 || vorB.Count == 0)
        {
            return Uebereinstimmung.Keine;
        }

        // „Anna Maria“ und „Anna“ sind dieselbe, „Anna Maria“ und „Anna Lena“ vielleicht
        var vornameGleich = vorA.Zip(vorB).All(p => p.First == p.Second);
        var vornameAehnlich = Aehnlich(vorA[0], vorB[0]);
        var gleicherName = vornameGleich && nachA == nachB;
        if (a.Geburtsdatum is not { } x || b.Geburtsdatum is not { } y)
        {
            return gleicherName ? Uebereinstimmung.Moeglich : Uebereinstimmung.Keine;
        }

        if (x != y)
        {
            return gleicherName && Vertippt(x, y) ? Uebereinstimmung.Moeglich : Uebereinstimmung.Keine;
        }

        return gleicherName ? Uebereinstimmung.Sicher
            : vorA[0] == vorB[0]   // gleicher Tag und Vorname, anderer Nachname: vielleicht geheiratet
              || (vornameAehnlich && (Aehnlich(nachA, nachB) || Woerter(a.Nachname).Intersect(Woerter(b.Nachname)).Any())) ? Uebereinstimmung.Moeglich
            : Uebereinstimmung.Keine;
    }

    private static List<string> Woerter(string text) => text.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Select(Zuordnung.Schluessel).Where(w => w.Length > 0).ToList();

    private static bool Aehnlich(string a, string b) =>
        a == b || (Math.Min(a.Length, b.Length) >= 4 && (Unscharf.Klang(a) == Unscharf.Klang(b) || Unscharf.Abstand(a, b) <= (Math.Min(a.Length, b.Length) >= 8 ? 2 : 1)));

    /// <summary>Tag und Monat vertauscht oder eine der drei Angaben anders.</summary>
    private static bool Vertippt(DateOnly x, DateOnly y) =>
        (x.Day == y.Month && x.Month == y.Day && x.Year == y.Year) || (x.Day == y.Day ? 1 : 0) + (x.Month == y.Month ? 1 : 0) + (x.Year == y.Year ? 1 : 0) == 2;
}
