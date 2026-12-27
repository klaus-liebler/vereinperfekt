using CorePerfect.Kataloge;
using CorePerfect.Suche;
using VereinPerfekt.Application.Repertoire;

namespace VereinPerfekt.Adapters.Mocks;

/// <summary>Beispielkatalog für Entwicklung und Tests (FA-2714): wenige erfundene Ausgaben, ohne Netz. „gestoert“ spielt einen Ausfall nach.</summary>
public sealed class MockWerkkatalog : IWerkkatalog
{
    public const string Gestoert = "gestoert";

    private static readonly Katalogtreffer[] Noten =
    [
        new("BEISPIEL-1", "Auentaler Heimatmarsch", "Marsch", "Musik: Nele Beispiel. Arr.: Ole Muster", [new("Beispiel", "Nele", Katalogrolle.Komposition), new("Muster", "Ole", Katalogrolle.Bearbeitung)],
            "Musikverlag Auental", "MV 1204", 2018, null, "1 Partitur (8 Seiten), 26 Stimmen", ["Für Blasorchester."]),
        new("BEISPIEL-2", "Auentaler Heimatmarsch", null, "Nele Beispiel; für Akkordeonorchester", [], "Musikverlag Auental", "MV 877", 2004, null, "9 Stimmen in Umschlag", []),
        new("BEISPIEL-3", "Abend am Fluss", "Konzertwalzer", "Mia Muster", [new("Muster", "Mia", Katalogrolle.Komposition)], "Notenhaus Beispiel", "22-16", 1999, "9790000000001", "52 Stimmen in Umschlag", ["Für Blasorchester."]),
    ];

    private static readonly Katalogtreffer[] Texte =
    [
        new("BEISPIEL-4", "Der verschwundene Kuchen", "Komödie in drei Akten", "Mia Muster", [new("Muster", "Mia", Katalogrolle.Text)], "Theaterverlag Auental", null, 2021, "9780000000002", "84 Seiten", []),
    ];

    public string Name => "Beispielkatalog";

    public Task<IReadOnlyList<Katalogtreffer>> SuchenAsync(Katalogbestand bestand, string titel, string? urheber, CancellationToken abbruch = default) => titel == Gestoert
        ? throw new KatalogException("Der Katalog ist gerade nicht erreichbar.")
        : Task.FromResult<IReadOnlyList<Katalogtreffer>>((bestand == Katalogbestand.Noten ? Noten : Texte).Where(t => Unscharf.Bewertung(titel, $"{t.Titel} {t.Untertitel}") > 0
            && (urheber is null || Unscharf.Bewertung(urheber, t.Verantwortlich) > 0)).ToList());
}
