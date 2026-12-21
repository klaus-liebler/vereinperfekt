using VereinPerfekt.Domain.Fremdergebnisse;

namespace VereinPerfekt.Application.Fremdergebnisse;

/// <summary>Alles, was die Quelle zu einem Wettbewerb kennt.</summary>
public sealed record Quellenstand(IReadOnlyList<Gelesenesspiel> Spiele, IReadOnlyList<Gelesenezeile> Tabelle);

/// <summary>
/// Offizielle Schnittstelle eines Ergebnisdienstes (FA-1101). Ergebnisseiten auszulesen erlauben die geprüften Anbieter nicht (FA-1103); dort fügt ein Mensch den Text ein.
/// </summary>
public interface IErgebnisquelle
{
    Ergebnisquelle Art { get; }

    /// <summary>So heißt die Quelle in der Oberfläche, in der Entwicklung mit dem Zusatz „Beispiel“.</summary>
    string Name { get; }

    /// <summary>Kennung aus einem Link oder der Eingabe; <c>null</c>, wenn es keine sein kann.</summary>
    string? Kennung(string eingabe);

    /// <exception cref="Domain.Gemeinsam.FachlicherFehler">Quelle nicht erreichbar oder Wettbewerb unbekannt.</exception>
    Task<Quellenstand> LadenAsync(string kennung, CancellationToken abbruch = default);
}
