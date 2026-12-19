using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Web.Turniere;

/// <summary>Ein Spiel der Gruppenphase mit Feld und Anstoßzeit.</summary>
public sealed record AngesetztesSpiel(int Nummer, string Gruppe, Begegnung Begegnung, int Feld, DateTimeOffset Beginn);

/// <summary>Hinweisfolie für den Monitor (FA-903), z. B. Essensstände oder Fundsachen.</summary>
public sealed record Hinweis(string Titel, string Text);

/// <summary>
/// Vorführturnier im Speicher: erfundene Mannschaften, zwei Gruppen, Halbfinale über Kreuz. Zeigt Live-Erfassung (FA-804) und
/// Monitor (FA-807, Modul 9) ohne Datenbank. Wird mit Iteration I1 durch den Turnierdienst in VereinPerfekt.Application ersetzt.
/// </summary>
public sealed class VorfuehrTurnier
{
    /// <summary>Startwert der Auslosung; steht im Protokoll und macht das Los wiederholbar (FA-806).</summary>
    public const int Startwert = 1909;

    private const int Felder = 2;
    private static readonly TimeSpan Spieldauer = TimeSpan.FromMinutes(12);
    private static readonly TimeSpan Wechselzeit = TimeSpan.FromMinutes(3);

    private readonly Lock sperre = new();
    private readonly Dictionary<int, Spielergebnis> ergebnisse = [];

    public VorfuehrTurnier(TimeProvider zeit)
    {
        ArgumentNullException.ThrowIfNull(zeit);

        Teilnehmer =
        [
            new(Guid.CreateVersion7(), "TuS Lindenbrück I", "TuS Lindenbrück"),
            new(Guid.CreateVersion7(), "SV Auental", "SV Auental"),
            new(Guid.CreateVersion7(), "FC Wiesenau", "FC Wiesenau"),
            new(Guid.CreateVersion7(), "SG Brückenhain", "SG Brückenhain"),
            new(Guid.CreateVersion7(), "TuS Lindenbrück II", "TuS Lindenbrück"),
            new(Guid.CreateVersion7(), "DJK Lehmbeck", "DJK Lehmbeck"),
            new(Guid.CreateVersion7(), "Inklusionsteam Lindenbrück", "TuS Lindenbrück"),
            new(Guid.CreateVersion7(), "SC Auental 09", "SC Auental 09"),
        ];

        var gruppen = Auslosung.InGruppen(Teilnehmer, 2, Startwert);
        Gruppen = gruppen.Select((g, i) => (Name: Auslosung.Gruppenname(i), Teams: g)).ToDictionary(x => x.Name, x => x.Teams);

        // Gruppenspiele abwechselnd auf die Felder verteilen: Runde 1 Gruppe A, Runde 1 Gruppe B, Runde 2 Gruppe A …
        var start = new DateTimeOffset(zeit.GetLocalNow().Date.AddHours(10), zeit.GetLocalNow().Offset);
        var plaene = Gruppen.ToDictionary(g => g.Key, g => Rundenturnier.Spielplan(g.Value.Select(t => t.Id).ToList()));
        var reihe = plaene
            .SelectMany(p => p.Value.Select(b => (Gruppe: p.Key, Begegnung: b)))
            .OrderBy(x => x.Begegnung.Runde).ThenBy(x => x.Gruppe)
            .ToList();
        Spiele = reihe.Select((x, i) => new AngesetztesSpiel(
            i + 1, x.Gruppe, x.Begegnung, i % Felder + 1, start + (Spieldauer + Wechselzeit) * (i / Felder))).ToList();
    }

    /// <summary>Wird nach jeder Ergebnisänderung ausgelöst; Monitor und Erfassung aktualisieren sich daraufhin (Blazor Server).</summary>
    public event Action? Geaendert;

    public IReadOnlyList<Teilnehmer> Teilnehmer { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<Teilnehmer>> Gruppen { get; }

    public IReadOnlyList<AngesetztesSpiel> Spiele { get; }

    public IReadOnlyList<Hinweis> Hinweise { get; } =
    [
        new("Hunger?", "Grillstand am Eingang · Kuchenbuffet in der Halle · Getränke am Vereinsheim"),
        new("Fundsachen", "Liegen gelassen? Fundsachen sind am Turniertisch – oder in der App unter Fundbüro."),
        new("Siegerehrung", "Nach dem Finale auf Feld 1. Alle Mannschaften bekommen eine Urkunde."),
    ];

    public string Name(Guid id) => Teilnehmer.First(t => t.Id == id).Name;

    public Spielergebnis? Ergebnis(int spielnummer)
    {
        lock (sperre)
        {
            return ergebnisse.GetValueOrDefault(spielnummer);
        }
    }

    /// <summary>Trägt ein Ergebnis ein oder korrigiert es. Negative Tore sind nicht möglich.</summary>
    public void Eintragen(int spielnummer, int toreHeim, int toreGast)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(toreHeim);
        ArgumentOutOfRangeException.ThrowIfNegative(toreGast);
        var spiel = Spiele.Single(s => s.Nummer == spielnummer);
        lock (sperre)
        {
            ergebnisse[spielnummer] = new Spielergebnis(spiel.Begegnung.Heim, spiel.Begegnung.Gast, toreHeim, toreGast);
        }

        Geaendert?.Invoke();
    }

    public void Zuruecksetzen()
    {
        lock (sperre)
        {
            ergebnisse.Clear();
        }

        Geaendert?.Invoke();
    }

    public IReadOnlyList<Tabellenzeile> Tabelle(string gruppe)
    {
        var ids = Gruppen[gruppe].Select(t => t.Id).ToList();
        List<Spielergebnis> eigene;
        lock (sperre)
        {
            eigene = Spiele.Where(s => s.Gruppe == gruppe && ergebnisse.ContainsKey(s.Nummer)).Select(s => ergebnisse[s.Nummer]).ToList();
        }

        return Domain.Turniere.Tabelle.Berechnen(ids, eigene, Tabellenregeln.Fussball);
    }

    /// <summary>Halbfinale nach aktuellem Stand (A1–B2, B1–A2); endgültig erst, wenn alle Gruppenspiele gespielt sind.</summary>
    public IReadOnlyList<KoPaarung> HalbfinaleNachStand() =>
        KoBaum.UeberKreuz(Gruppen.Keys.Order().Select(g => (IReadOnlyList<Guid>)Tabelle(g).Select(z => z.Teilnehmer).ToList()).ToList());

    public bool GruppenphaseFertig()
    {
        lock (sperre)
        {
            return Spiele.All(s => ergebnisse.ContainsKey(s.Nummer));
        }
    }

    /// <summary>Die nächsten offenen Spiele je Feld („Als Nächstes auf Feld 2“).</summary>
    public IReadOnlyList<AngesetztesSpiel> NaechsteSpiele(int anzahl)
    {
        lock (sperre)
        {
            return Spiele.Where(s => !ergebnisse.ContainsKey(s.Nummer)).Take(anzahl).ToList();
        }
    }
}
