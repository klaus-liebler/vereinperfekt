using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Versammlungen;

/// <summary>
/// Ein Mitglied ist da, selbst oder vertreten durch eine bevollmächtigte Person (UC-1203). Beendet = gegangen oder Vollmacht erloschen; wer wiederkommt,
/// bekommt eine neue Zeile. So ist für jeden Zeitpunkt bekannt, wer da war.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Versammlungsteilnahme : BeendbarerArbeitsdatensatz
{
    public Guid VersammlungId { get; set; }

    public Guid PersonId { get; set; }

    public Guid? BevollmaechtigtePersonId { get; set; }

    public bool Online { get; set; }
}

public enum Abstimmungsverfahren
{
    [Description("Handzeichen")]
    Handzeichen,
    [Description("Stimmzettel aus Papier")]
    Papier,
    [Description("am Handy, geheim")]
    Elektronisch,
}

public enum Mehrheit
{
    [Description("mehr Ja als Nein")]
    Einfach,
    [Description("zwei Drittel")]
    ZweiDrittel,
    [Description("drei Viertel")]
    DreiViertel,
    [Description("einstimmig")]
    Einstimmig,
}

/// <summary>
/// Abstimmung oder Wahl zu einem Tagesordnungspunkt, offen ab der Anlage bis <see cref="GeschlossenDurchId"/>. Mit <see cref="Sitze"/> ist es eine Wahl,
/// dann steht in <see cref="Rolle"/> das Amt. Beendet = verworfen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Abstimmung : BeendbarerArbeitsdatensatz
{
    public Guid TagesordnungspunktId { get; set; }

    /// <summary>Wortlaut des Beschlusses; bei einer Wahl, was gewählt wird.</summary>
    public string Text { get; set; } = string.Empty;

    public Abstimmungsverfahren Verfahren { get; set; }

    public Mehrheit Mehrheit { get; set; }

    public int? Sitze { get; set; }

    /// <summary>Amt, das die Gewählten in der Einheit <see cref="EinheitId"/> bekommen; leer = Wahl ohne Rolle im Programm.</summary>
    public Rolle? Rolle { get; set; }

    public Guid? EinheitId { get; set; }

    public Guid? GeschlossenDurchId { get; set; }

    public Vorgang? GeschlossenDurch { get; set; }
}

public enum Optionsart
{
    Ja,
    Nein,
    Enthaltung,
    Person,
}

/// <summary>Wählbare Antwort mit der Zahl der Stimmen nach dem Ende. Bewerberinnen und Bewerber nehmen die Wahl an oder nicht.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Abstimmungsoption : Arbeitsdatensatz
{
    public Guid AbstimmungId { get; set; }

    public int Reihenfolge { get; set; }

    public Optionsart Art { get; set; }

    public Guid? PersonId { get; set; }

    public int? Stimmen { get; set; }

    public bool? Angenommen { get; set; }
}

/// <summary>Wer am Handy abgestimmt hat, ohne Zeitpunkt und ohne Verweis auf den Stimmzettel (FA-1202).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Stimmvermerk
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AbstimmungId { get; set; }

    public Guid PersonId { get; set; }
}

/// <summary>
/// Stimme ohne Person und Zeitpunkt (FA-1202). Die Id ist zufällig statt zeitlich sortierbar. Beim Ende der Abstimmung bleibt nur die Zahl je Antwort;
/// die Stimmzettel werden gelöscht, damit auch die Reihenfolge der Speicherung nichts mehr verrät.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Stimmzettel
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AbstimmungsoptionId { get; set; }
}

/// <param name="Option">Antwort oder Person.</param>
/// <param name="Art">Art der Antwort.</param>
/// <param name="Stimmen">Gezählte Stimmen.</param>
public sealed record Stimmenzahl(Guid Option, Optionsart Art, int Stimmen);

/// <param name="Angenommen">Beschluss gefasst oder Blockwahl gelungen; bei einer Wahl zwischen mehreren: alle Sitze besetzt.</param>
/// <param name="Gewaehlt">Optionen der gewählten Personen.</param>
/// <param name="Stichwahl">Zwischen diesen Personen ist noch einmal zu wählen.</param>
/// <param name="Offen">Sitze, um die es in der Stichwahl geht.</param>
public sealed record Abstimmungsergebnis(bool Angenommen, IReadOnlyList<Guid> Gewaehlt, IReadOnlyList<Guid> Stichwahl, int Offen);

/// <summary>Auswertung nach festen Regeln; Enthaltungen zählen nicht mit (⚑ prüfen: § 32 Abs. 1 BGB, Satzung).</summary>
public static class Abstimmungsregeln
{
    /// <summary>So lange lässt sich ein gezähltes Ergebnis ohne Begründung berichtigen (FA-1206).</summary>
    public static readonly TimeSpan KorrekturOhneGrund = TimeSpan.FromMinutes(30);

    public static bool Erreicht(Mehrheit mehrheit, int ja, int nein) => ja > 0 && mehrheit switch
    {
        Mehrheit.Einfach => ja > nein,
        Mehrheit.ZweiDrittel => 3 * ja >= 2 * (ja + nein),
        Mehrheit.DreiViertel => 4 * ja >= 3 * (ja + nein),
        _ => nein == 0,
    };

    /// <summary>Gibt es höchstens so viele Bewerbungen wie Sitze, wird über alle gemeinsam mit Ja oder Nein abgestimmt.</summary>
    public static bool Blockwahl(int bewerbungen, int sitze) => bewerbungen <= sitze;

    /// <param name="stimmen">Alle Antworten mit ihren Stimmen; Personen einer Blockwahl ohne.</param>
    /// <param name="mehrheit">Nötige Mehrheit der Ja-Stimmen.</param>
    /// <param name="sitze">Leer bei Sachabstimmungen.</param>
    /// <param name="relativ">Bei einem Sitz genügt die höchste Stimmenzahl; sonst braucht es mehr als die Hälfte der Stimmen für Personen.</param>
    public static Abstimmungsergebnis Auswerten(IReadOnlyList<Stimmenzahl> stimmen, Mehrheit mehrheit, int? sitze, bool relativ)
    {
        ArgumentNullException.ThrowIfNull(stimmen);
        int Zahl(Optionsart art) => stimmen.Where(s => s.Art == art).Sum(s => s.Stimmen);
        var personen = stimmen.Where(s => s.Art == Optionsart.Person).ToList();
        if (sitze is not { } n || Blockwahl(personen.Count, n))
        {
            var ja = Erreicht(mehrheit, Zahl(Optionsart.Ja), Zahl(Optionsart.Nein));
            return new(ja, ja ? personen.Select(p => p.Option).ToList() : [], [], 0);
        }

        var reihe = personen.Where(p => p.Stimmen > 0).OrderByDescending(p => p.Stimmen).ToList();
        if (reihe.Count == 0)
        {
            return new(false, [], personen.Select(p => p.Option).ToList(), n);
        }

        if (n == 1 && !relativ && 2 * reihe[0].Stimmen <= reihe.Sum(p => p.Stimmen))
        {
            // Stichwahl zwischen den beiden mit den meisten Stimmen, bei Gleichstand auf Platz zwei auch mit allen dort
            var grenze = reihe[Math.Min(1, reihe.Count - 1)].Stimmen;
            return new(false, [], reihe.Where(p => p.Stimmen >= grenze).Select(p => p.Option).ToList(), 1);
        }

        if (reihe.Count <= n)
        {
            return new(reihe.Count == n, reihe.Select(p => p.Option).ToList(), [], n - reihe.Count);
        }

        // Gleichstand an der Grenze: Nur um die strittigen Sitze wird noch einmal gewählt
        var letzte = reihe[n - 1].Stimmen;
        if (reihe[n].Stimmen < letzte)
        {
            return new(true, reihe.Take(n).Select(p => p.Option).ToList(), [], 0);
        }

        var sicher = reihe.Where(p => p.Stimmen > letzte).Select(p => p.Option).ToList();
        return new(false, sicher, reihe.Where(p => p.Stimmen == letzte).Select(p => p.Option).ToList(), n - sicher.Count);
    }
}
