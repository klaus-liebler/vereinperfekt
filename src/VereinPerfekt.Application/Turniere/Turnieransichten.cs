using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Turniere;

/// <summary>Zeile der Turnierliste.</summary>
public sealed record TurnierZeile(Guid Id, string Name, DateOnly Datum, string Ort, string Ausrichter, Turnierphase Phase, int Mannschaften);

/// <summary>Ein Spiel mit aufgelöster Besetzung und geltendem Ergebnis.</summary>
public sealed record SpielAnsicht(
    Guid Id,
    int Nummer,
    Spielstufe Stufe,
    string? Gruppe,
    string? Bezeichnung,
    int Feld,
    DateTimeOffset Beginn,
    Guid? Heim,
    Guid? Gast,
    string HeimText,
    string GastText,
    int? ToreHeim,
    int? ToreGast,
    int Meldungen,
    int? LaufendHeim = null,
    int? LaufendGast = null)
{
    public bool Gespielt => ToreHeim is not null;

    /// <summary>Am Feld läuft das Spiel mit Zwischenstand, Endstand fehlt noch.</summary>
    public bool Laeuft => !Gespielt && LaufendHeim is not null;

    /// <summary>Eine Korrektur gab es, wenn mehr als ein Endstand gemeldet wurde.</summary>
    public bool Korrigiert => Meldungen > 1;

    public bool Besetzt => Heim is not null && Gast is not null;

    /// <summary>„Gruppe A“ bzw. „Halbfinale 1“.</summary>
    public string Runde => Stufe == Spielstufe.Gruppenphase ? $"Gruppe {Gruppe}" : Bezeichnung ?? "Endrunde";
}

/// <summary>Eine Mannschaft mit ihrer Gruppe (falls ausgelost).</summary>
public sealed record MannschaftAnsicht(Guid Id, string Name, string Verein, int Setzplatz, string? Gruppe, string? Bemerkung);

/// <summary>Vollständiger, zur Laufzeit berechneter Stand eines Turniers (Tabellen und Besetzungen werden nicht gespeichert).</summary>
public sealed record Turnieransicht(
    Guid Id,
    Guid VeranstaltungId,
    string Name,
    string Ort,
    DateOnly Datum,
    TimeOnly Beginn,
    string Ausrichter,
    Regelwerk Regelwerk,
    int Felder,
    int Gruppenanzahl,
    Turnierphase Phase,
    IReadOnlyList<MannschaftAnsicht> Mannschaften,
    int? Startwert,
    string? Losverfahren,
    DateTimeOffset? Losgezeitpunkt,
    IReadOnlyDictionary<string, IReadOnlyList<Tabellenzeile>> Tabellen,
    IReadOnlyList<SpielAnsicht> Spiele,
    IReadOnlyList<(string Bezeichnung, string Heim, string Gast)> EndrundeNachStand,
    IReadOnlyList<Kriterium> Kriterien,
    IReadOnlyList<LosAnsicht> Lose)
{
    private readonly Dictionary<Guid, string> namen = Mannschaften.ToDictionary(m => m.Id, m => m.Name);

    public string Mannschaftsname(Guid id) => namen.GetValueOrDefault(id, "?");

    public bool GruppenphaseFertig => Spiele.Where(s => s.Stufe == Spielstufe.Gruppenphase).All(s => s.Gespielt)
                                       && Spiele.Any(s => s.Stufe == Spielstufe.Gruppenphase);

    /// <summary>Nächste offene Spiele in der Reihenfolge des Plans („Als Nächstes auf Feld 2“).</summary>
    public IReadOnlyList<SpielAnsicht> Naechste(int anzahl) => Spiele.Where(s => !s.Gespielt).Take(anzahl).ToList();
}

/// <summary>Werte für ein neues Turnier (UC-801).</summary>
public sealed record TurnierEntwurf(
    string Name,
    Guid EinheitId,
    DateOnly Datum,
    TimeOnly Beginn,
    string Ort,
    Regelwerk Regelwerk,
    int Felder = 2,
    int SpieldauerMinuten = 12,
    int WechselzeitMinuten = 3,
    int Gruppen = 2,
    bool SpielUmPlatzDrei = true,
    IReadOnlyList<Kriterium>? Kriterien = null,
    DateTimeOffset? Meldeschluss = null,
    Kaderregeln? Ausschreibung = null);

/// <summary>Protokollierter Losentscheid in einer Gruppe.</summary>
public sealed record LosAnsicht(string Gruppe, int Startwert, DateTimeOffset Zeitpunkt, IReadOnlyList<string> Reihenfolge);
