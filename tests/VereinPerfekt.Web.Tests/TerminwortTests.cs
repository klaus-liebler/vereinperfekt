using System.Text.RegularExpressions;

namespace VereinPerfekt.Web.Tests;

/// <summary>
/// Der Verein nennt seine regelmäßigen Termine selbst (FA-235): „Training“ oder „Probe“ darf deshalb nicht fest in Seiten, Meldungen und Mails stehen.
/// Statt des Worts den <c>Terminbegriff</c> des Vereinsprofils nehmen oder „Termin“ schreiben.
/// </summary>
public sealed partial class TerminwortTests
{
    /// <summary>Datei und Textstück → warum das Wort dort fest stehen darf.</summary>
    private static readonly (string Datei, string Stueck, string Grund)[] Ausnahmen =
    [
        ("Vereinsprofil.cs", "new(\"", "Vorgabe je Grundart"),
        ("Terminbegriff.cs", "", "bildet die Formen"),
        ("Checklistenvorlage.cs", "Generalprobe", "feststehender Begriff vor einer Aufführung"),
        ("DublettenDienst.cs", "NeuerVorgang(\"Probe\"", "Probelauf, wird nie gespeichert"),
        ("OrganisationenDienst.cs", "NeuerVorgang(\"Probe\"", "Probelauf, wird nie gespeichert"),
    ];

    [Fact]
    public void Kein_festes_Wort_fuer_die_regelmaessigen_Termine()
    {
        var src = Path.Combine(Wurzel(), "src");
        var funde = new[] { "*.razor", "*.cs", "*.js" }.SelectMany(m => Directory.EnumerateFiles(src, m, SearchOption.AllDirectories))
            .Where(d => !d.Split(Path.DirectorySeparatorChar).Any(o => o is "obj" or "bin" or "Startdaten"))   // Startdaten: Texte eines erfundenen Vereins
            .SelectMany(d => Zeilen(d).Select(z => (Datei: Path.GetFileName(d), z.Nummer, z.Text))).ToList();
        funde.Where(f => !Ausnahmen.Any(a => a.Datei == f.Datei && f.Text.Contains(a.Stueck, StringComparison.Ordinal)))
            .Select(f => $"{f.Datei}:{f.Nummer} {f.Text.Trim()}").ShouldBeEmpty("Terminbegriff aus dem Vereinsprofil verwenden (FA-235)");
        Ausnahmen.Where(a => !funde.Any(f => a.Datei == f.Datei && f.Text.Contains(a.Stueck, StringComparison.Ordinal))).ShouldBeEmpty("Ausnahme ohne Fundstelle, bitte streichen");
    }

    private static IEnumerable<(int Nummer, string Text)> Zeilen(string datei)
    {
        var razor = datei.EndsWith(".razor", StringComparison.Ordinal);
        var code = !razor;
        var nummer = 0;
        foreach (var roh in File.ReadLines(datei))
        {
            nummer++;
            code |= razor && roh.StartsWith("@code", StringComparison.Ordinal);
            var text = Kommentar().Replace(roh, "");
            if ((code ? InZeichenkette() : Wort()).IsMatch(text) && !Anweisung().IsMatch(text))
            {
                yield return (nummer, text);
            }
        }
    }

    [Theory]
    [InlineData("""<h2>Gäste und Probetraining</h2>""", true)]
    [InlineData("""Titel="Training und Proben" """, true)]
    [InlineData("""<a href="regeltermin/belegung">Ferien</a>""", false)]
    [InlineData("""@if (t.Art == Terminart.Training)""", false)]
    [InlineData("""Stichprobe ziehen""", false)]
    public void Erkennt_das_Wort(string zeile, bool fund) => Wort().IsMatch(zeile).ShouldBe(fund);

    private const string Woerter = @"(?<![\w.])(Trainings?|Proben?|Trainings[a-zäöüß]+|Proben[a-zäöüß]+|(Probe|Ersatz)training|(Schnupper|General)probe)(?![\w(]|\.\w)";

    [GeneratedRegex(Woerter)]
    private static partial Regex Wort();

    [GeneratedRegex("[\"`'][^\"`]*" + Woerter + "[^\"`]*[\"`']")]
    private static partial Regex InZeichenkette();

    [GeneratedRegex(@"@\*.*?\*@|(?<![:""])//.*$")]
    private static partial Regex Kommentar();

    [GeneratedRegex(@"^\s*@?(using|inject|namespace|page|inherits)\b")]
    private static partial Regex Anweisung();

    private static string Wurzel()
    {
        var ordner = new DirectoryInfo(AppContext.BaseDirectory);
        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "VereinPerfekt.slnx")))
        {
            ordner = ordner.Parent;
        }

        return ordner?.FullName ?? throw new InvalidOperationException("Projektordner nicht gefunden");
    }
}
