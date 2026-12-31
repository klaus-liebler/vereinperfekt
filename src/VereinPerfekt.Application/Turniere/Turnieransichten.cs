using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Turniere;

/// <summary>Zeile der Turnierliste.</summary>
public sealed record TurnierZeile(Guid Id, string Name, DateOnly Datum, string Ort, string Ausrichter, Turnierphase Phase, int Mannschaften, string? Monitorcode);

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
    int? LaufendGast = null,
    int? AbweichendHeim = null,
    int? AbweichendGast = null)
{
    public bool Gespielt => ToreHeim is not null;

    /// <summary>Tatsächlicher Verlauf (FA-816); <see cref="Beginn"/> ist nur der Plan.</summary>
    public Spielverlauf Verlauf { get; init; } = Spielverlauf.Leer;

    /// <summary>Voraussichtlicher Beginn, wenn das Feld hinter dem Plan liegt.</summary>
    public DateTimeOffset? Voraussichtlich { get; init; }

    /// <summary>Angepfiffen (auch wenn gerade unterbrochen), Endstand fehlt noch.</summary>
    public bool Laeuft => !Gespielt && Verlauf.Angepfiffen is not null;

    public bool Unterbrochen => !Gespielt && Verlauf.Unterbrochen;

    /// <summary>Wurde das Ergebnis nachträglich geändert? Ein bestätigter Endstand zählt nicht als Korrektur.</summary>
    public bool Korrigiert => Meldungen > 1;

    /// <summary>Ein Gerät am Feld hat einen anderen Endstand gemeldet; die Turnierleitung muss entscheiden (FA-804).</summary>
    public bool Strittig => AbweichendHeim is not null;

    public bool Besetzt => Heim is not null && Gast is not null;

    /// <summary>„Spiel 7 (A – B)“.</summary>
    public string Kurztext => $"Spiel {Nummer} ({HeimText} – {GastText})";

    /// <summary>„Gruppe A“ bzw. „Halbfinale 1“.</summary>
    public string Runde => Stufe == Spielstufe.Gruppenphase ? $"Gruppe {Gruppe}" : Bezeichnung ?? "Endrunde";
}

/// <summary>Eine Mannschaft mit ihrer Gruppe (falls ausgelost).</summary>
public sealed record MannschaftAnsicht(Guid Id, string Name, string Verein, int Setzplatz, string? Gruppe, string? Bemerkung)
{
    /// <summary>Im Einzelturnier: liegt die Einwilligung vor, den Namen öffentlich zu zeigen (FA-912)? Bei Mannschaften immer ja.</summary>
    public bool NameOeffentlich { get; init; } = true;

    /// <summary>Wappen, Farbe und Schlachtruf des Vereins (FA-815); leer ohne Verein und solange der Name verborgen ist.</summary>
    public Domain.Verein.Zeichenansicht? Zeichen { get; init; }
}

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

    /// <summary>Ob Tabellen und was sich daraus ergibt öffentlich zu sehen sind (FA-912); die Turnierleitung sieht sie immer.</summary>
    public bool RanglisteOeffentlich { get; init; } = true;

    /// <summary>Teilnehmende sind einzelne Personen; in der öffentlichen Ansicht steht ohne Einwilligung nur die Startnummer.</summary>
    public bool Einzelturnier { get; init; }

    public int LiveTaktSekunden { get; init; } = Liveregeln.TaktVorgabe;

    public int SpieldauerMinuten { get; init; }

    /// <summary>Startgeld je neuer Meldung eines Gastvereins (FA-819); leer = keins.</summary>
    public int? StartgeldCent { get; init; }

    /// <summary>
    /// Spiele, die nach einem Rückzug nicht stattfinden (FA-820); sie stehen nicht in <see cref="Spiele"/>. In der Endrunde kommt die andere Mannschaft
    /// ohne Spiel weiter.
    /// </summary>
    public IReadOnlyList<SpielAnsicht> Entfallen { get; init; } = [];

    /// <summary>Sieger des Finales, auch kampflos; leer, solange es nicht entschieden ist.</summary>
    public Guid? Turniersieger { get; init; }

    /// <summary>Zurückgezogen, steht aber noch in Tabelle und Endrunde.</summary>
    public IReadOnlySet<Guid> Zurueckgezogen { get; init; } = new HashSet<Guid>();

    /// <summary>Kurzer Code der Monitoradressen (FA-901); leer, wenn sie nach dem Turnier aufgeräumt sind.</summary>
    public string? Monitorcode { get; init; }

    public string Mannschaftsname(Guid id) => namen.GetValueOrDefault(id, "?");

    public Domain.Verein.Zeichenansicht? Zeichen(Guid? id) => id is { } m ? Mannschaften.FirstOrDefault(x => x.Id == m)?.Zeichen : null;

    public bool GruppenphaseFertig => Spiele.Where(s => s.Stufe == Spielstufe.Gruppenphase).All(s => s.Gespielt)
                                       && Spiele.Any(s => s.Stufe == Spielstufe.Gruppenphase);

    /// <summary>
    /// Was der Monitor eines Felds groß zeigt (FA-915): das laufende Spiel, sonst den letzten Endstand, mindestens drei Minuten lang und bis kurz vor dem
    /// nächsten Anpfiff, dann das nächste Spiel; dazu das Spiel danach.
    /// </summary>
    public (SpielAnsicht? Spiel, SpielAnsicht? Danach) AmFeld(int feld, DateTimeOffset jetzt)
    {
        var hier = Spiele.Where(s => s.Feld == feld).OrderBy(s => s.Beginn).ThenBy(s => s.Nummer).ToList();
        var offen = hier.Where(s => !s.Gespielt).ToList();
        var letztes = hier.Where(s => s.Gespielt).MaxBy(s => s.Verlauf.Beendet ?? s.Beginn);
        var bleibt = letztes is not null && (offen.Count == 0 || jetzt < offen[0].Beginn.AddMinutes(-1) || jetzt < letztes.Verlauf.Beendet?.AddMinutes(3));
        var spiel = offen.FirstOrDefault(s => s.Laeuft) ?? (bleibt ? letztes : offen.FirstOrDefault());
        return (spiel, offen.FirstOrDefault(s => s != spiel));
    }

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
    Kaderregeln? Ausschreibung = null,
    bool Einzelturnier = false,
    Guid? VeranstaltungId = null);

/// <summary>Modus, Felder und Zeiten eines angelegten Turniers (FA-818).</summary>
public sealed record Turnierplan(Regelwerk Regelwerk, bool Einzelturnier, int Gruppen, bool SpielUmPlatzDrei, int Felder, TimeOnly Beginn, int SpieldauerMinuten, int WechselzeitMinuten, int Tagversatz = 0, string? Ort = null)
{
    /// <summary>Nur beim Lesen: woraus sich Tag und Ort wählen lassen.</summary>
    public Veranstaltungen.Tagesrahmen? Rahmen { get; init; }
}

/// <summary>Protokollierter Losentscheid in einer Gruppe.</summary>
public sealed record LosAnsicht(string Gruppe, int Startwert, DateTimeOffset Zeitpunkt, IReadOnlyList<string> Reihenfolge);

/// <summary>Was ein Gerät am Feld zu einer Meldung mitschickt (FA-804).</summary>
/// <param name="Kennung">Vom Gerät vergebene Id der Meldung; bleibt beim Nachsenden gleich.</param>
/// <param name="Alter">Zeit seit der Eingabe, vom Gerät gemessen (unabhängig davon, ob dessen Uhr stimmt).</param>
public sealed record Geraetesendung(Guid Kennung, TimeSpan Alter)
{
    public string? Hinweis => Alter >= TimeSpan.FromMinutes(1) ? $"Ohne Netz erfasst, {(int)Math.Min(Alter.TotalMinutes, 99999)} Minuten später nachgesendet" : null;
}
