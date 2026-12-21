using VereinPerfekt.Application.Fremdergebnisse;
using VereinPerfekt.Domain.Fremdergebnisse;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Adapters.Mocks;

/// <summary>Beispielquelle für die Entwicklung (FA-1101): immer dasselbe erfundene Turnier, ohne Netz. „gestoert“ spielt einen Ausfall nach.</summary>
public sealed class MockErgebnisquelle : IErgebnisquelle
{
    public const string Gestoert = "gestoert";

    public Ergebnisquelle Art => Ergebnisquelle.Challonge;

    public string Name => "Challonge (Beispiel)";

    public string? Kennung(string eingabe) => string.IsNullOrWhiteSpace(eingabe) ? null : eingabe.Trim().TrimEnd('/').Split('/')[^1] is { Length: > 2 and <= 60 } k ? k : null;

    public Task<Quellenstand> LadenAsync(string kennung, CancellationToken abbruch = default) => kennung == Gestoert
        ? throw new FachlicherFehler("QUELLE_GESTOERT", "Challonge ist gerade nicht erreichbar oder antwortet anders als erwartet. Der alte Stand bleibt sichtbar.")
        : Task.FromResult(new Quellenstand(
        [
            new(null, null, "SC26 Greven", "SV Auental", 2, 1), new(null, null, "TV Emsauen 08", "SG Brückenhain", 0, 3), new(null, null, "SC26 Greven", "TV Emsauen 08", 4, 0),
            new(null, null, "SV Auental", "SG Brückenhain", 1, 1), new(null, null, "SG Brückenhain", "SC26 Greven", 2, 2), new(null, null, "SV Auental", "TV Emsauen 08", null, null),
        ], [new(1, "SC26 Greven", 3, "7"), new(2, "SG Brückenhain", 3, "5"), new(3, "SV Auental", 2, "1"), new(4, "TV Emsauen 08", 2, "0")]));
}
