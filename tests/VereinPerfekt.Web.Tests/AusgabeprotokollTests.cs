using System.Text.RegularExpressions;

namespace VereinPerfekt.Web.Tests;

/// <summary>
/// Jeder Export mit Personendaten landet im Protokoll (FA-225). Tabellen erledigt coreperfect; Dateien müssen über <c>TeilhabeDateien.AntwortenAsync</c>
/// oder <c>AlsPersonAsync</c> laufen, die eine Entscheidung verlangen (Name der Ausgabe oder <c>null</c>). Dieser Test findet Dateien, die daran vorbeigehen.
/// </summary>
public partial class AusgabeprotokollTests
{
    /// <summary>Dateien ohne Personendaten oder für die Person selbst, die nicht über die beiden Helfer laufen: Datei → Anzahl, mit Grund.</summary>
    private static readonly Dictionary<string, int> Ausnahmen = new(StringComparer.Ordinal)
    {
        ["Antwortschnittstelle.cs"] = 3,   // eigener Termin als Kalenderdatei über den Antwort-Link, sonst nur kurze Meldungen an den Service Worker
        ["Einlassschnittstelle.cs"] = 1,   // eigene Eintrittskarten der Käuferin, öffentlicher Link mit Code
        ["Kalenderdateien.cs"] = 1,         // eigenes Kalender-Abo
        ["Laufdateien.cs"] = 2,           // eigene Rechnung über den persönlichen Link, leere Vorlage für Gruppen
        ["Liveschnittstelle.cs"] = 2,       // Live-Seite und öffentlicher Stand ohne Personendaten
        ["Regieschnittstelle.cs"] = 3,      // Regiepult und Klänge
        ["Anwendung.cs"] = 2,               // Gesundheitsprüfung und Vorführung
    };

    private static string Wurzel()
    {
        var ordner = new DirectoryInfo(AppContext.BaseDirectory);
        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "VereinPerfekt.slnx")))
        {
            ordner = ordner.Parent;
        }

        return ordner.ShouldNotBeNull().FullName;
    }

    [GeneratedRegex(@"Results\.(File|Bytes|Stream|Text)\(")]
    private static partial Regex Datei();

    [GeneratedRegex(@"\.Map(Get|Post|Put|Delete)\(")]
    private static partial Regex Endpunkt();

    [Fact]
    public void Jede_Datei_entscheidet_ueber_das_Protokoll()
    {
        var web = Path.Combine(Wurzel(), "src", "VereinPerfekt.Web");
        var ohne = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var datei in Directory.EnumerateFiles(web, "*.cs", SearchOption.AllDirectories).Where(d => !d.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                                                                                             && !d.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(datei);
            foreach (Match m in Datei().Matches(text))
            {
                // Vom letzten Endpunkt bis zur Datei: läuft sie über einen der beiden Helfer?
                var start = Endpunkt().Matches(text[..m.Index]).LastOrDefault()?.Index ?? 0;
                var stueck = text[start..m.Index];
                if (!stueck.Contains("AntwortenAsync(schutz, kontext, ", StringComparison.Ordinal) && !stueck.Contains("AlsPersonAsync(kontext, ", StringComparison.Ordinal))
                {
                    ohne[Path.GetFileName(datei)] = ohne.GetValueOrDefault(Path.GetFileName(datei)) + 1;
                }
            }
        }

        ohne.OrderBy(x => x.Key).ShouldBe(Ausnahmen.OrderBy(x => x.Key),
            "Neue Datei-Ausgabe? Über TeilhabeDateien.AntwortenAsync/AlsPersonAsync mit Namen fürs Protokoll (oder null ohne Personendaten) leiten, sonst hier mit Grund eintragen.");
    }

    [Fact]
    public void Seiten_speichern_Dateien_nur_ueber_die_Datentabelle()
    {
        var web = Path.Combine(Wurzel(), "src", "VereinPerfekt.Web");
        Directory.EnumerateFiles(web, "*.razor", SearchOption.AllDirectories).Where(d => File.ReadAllText(d).Contains("coreperfect.speichern", StringComparison.Ordinal))
            .Select(Path.GetFileName).ShouldBeEmpty("Downloads aus Seiten gehen am Ausgabeprotokoll vorbei; Datentabelle oder einen Endpunkt mit Protokoll nehmen.");
    }
}
