using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Abstimmungen;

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

/// <summary>
/// Diese Person stimmt bei einer Abstimmung nicht mit, weder selbst noch mit Vollmacht für andere (§ 34 BGB ⚑), z. B. wer entlastet wird. Steht mit der Eröffnung fest, also
/// bevor ein Stimmzettel ausgegeben wird, und sagt nichts darüber, wie jemand gestimmt hat.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Stimmausschluss : Ereignissatz
{
    public Guid AbstimmungId { get; set; }

    public Guid PersonId { get; set; }
}

public enum Optionsart
{
    Ja,
    Nein,
    Enthaltung,
    Person,

    /// <summary>Vorschlagsliste einer Listenwahl; ihre Personen verweisen mit <see cref="Abstimmungsoption.ListeId"/> darauf.</summary>
    Liste,
}

/// <summary>
/// Antwort mit der Zahl der Stimmen nach dem Ende. Bewerberinnen und Bewerber nehmen die Wahl an oder nicht; bei einer Listenwahl stehen sie in der Reihenfolge ihrer Liste.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Abstimmungsoption : Arbeitsdatensatz
{
    public Guid AbstimmungId { get; set; }

    public int Reihenfolge { get; set; }

    public Optionsart Art { get; set; }

    public Guid? PersonId { get; set; }

    /// <summary>Nur bei einer Person der Listenwahl: ihre Liste.</summary>
    public Guid? ListeId { get; set; }

    /// <summary>Nur bei einer Liste.</summary>
    public string? Listenname { get; set; }

    public int? Stimmen { get; set; }

    public bool? Angenommen { get; set; }
}

/// <param name="Option">Antwort oder Person.</param>
/// <param name="Art">Art der Antwort.</param>
/// <param name="Stimmen">Gezählte Stimmen.</param>
/// <param name="Liste">Bei einer Person der Listenwahl: ihre Liste.</param>
public sealed record Stimmenzahl(Guid Option, Optionsart Art, int Stimmen, Guid? Liste = null);

/// <param name="Angenommen">Beschluss gefasst oder Blockwahl gelungen; bei einer Wahl zwischen mehreren: alle Sitze besetzt.</param>
/// <param name="Gewaehlt">Optionen der gewählten Personen.</param>
/// <param name="Stichwahl">Zwischen diesen Personen ist noch einmal zu wählen.</param>
/// <param name="Offen">Sitze, um die es in der Stichwahl geht.</param>
public sealed record Abstimmungsergebnis(bool Angenommen, IReadOnlyList<Guid> Gewaehlt, IReadOnlyList<Guid> Stichwahl, int Offen);

/// <summary>Auswertung nach festen Regeln; Enthaltungen zählen nicht mit (⚑ prüfen: § 32 Abs. 1 BGB, Satzung).</summary>
public static class Abstimmungsregeln
{
    /// <summary>So lange lässt sich ein gezähltes Ergebnis ohne Begründung berichtigen (FA-1206).</summary>
    public static readonly TimeSpan KorrekturOhneGrund = CorePerfect.Ablauf.Korrekturfrist.Vorgabe;

    public static bool Erreicht(Mehrheit mehrheit, int ja, int nein) => Mehrheitsregel.Erreicht(mehrheit switch
    {
        Mehrheit.Einfach => CorePerfect.Abstimmungen.Mehrheit.Einfach,
        Mehrheit.ZweiDrittel => CorePerfect.Abstimmungen.Mehrheit.ZweiDrittel,
        Mehrheit.DreiViertel => CorePerfect.Abstimmungen.Mehrheit.DreiViertel,
        _ => CorePerfect.Abstimmungen.Mehrheit.Einstimmig,
    }, ja, nein);

    /// <summary>Gibt es höchstens so viele Bewerbungen wie Sitze, wird über alle gemeinsam mit Ja oder Nein abgestimmt.</summary>
    public static bool Blockwahl(int bewerbungen, int sitze) => bewerbungen <= sitze;

    /// <summary>So viele Sitze braucht ein Mindestanteil, aufgerundet; erst bei zwei Sitzen, weil sich einer nicht teilen lässt (⚑ prüfen: Satzung).</summary>
    public static int NoetigeSitze(int sitze, int prozent) => sitze < 2 ? 0 : (sitze * prozent + 99) / 100;

    /// <param name="stimmen">Alle Antworten mit ihren Stimmen in ihrer Reihenfolge; Personen einer Block- oder Listenwahl ohne.</param>
    /// <param name="mehrheit">Nötige Mehrheit der Ja-Stimmen.</param>
    /// <param name="sitze">Leer bei Sachabstimmungen.</param>
    /// <param name="relativ">Bei einem Sitz genügt die höchste Stimmenzahl; sonst braucht es mehr als die Hälfte der Stimmen für Personen.</param>
    public static Abstimmungsergebnis Auswerten(IReadOnlyList<Stimmenzahl> stimmen, Mehrheit mehrheit, int? sitze, bool relativ)
    {
        ArgumentNullException.ThrowIfNull(stimmen);
        int Zahl(Optionsart art) => stimmen.Where(s => s.Art == art).Sum(s => s.Stimmen);
        var personen = stimmen.Where(s => s.Art == Optionsart.Person).ToList();
        if (sitze is { } plaetze && stimmen.Any(s => s.Art == Optionsart.Liste))
        {
            var listen = Wahlauswertung.NachListen(stimmen.Where(s => s.Art == Optionsart.Liste).Select(l => new Listenstimmen(l.Stimmen, personen.Where(p => p.Liste == l.Option).Select(p => p.Option).ToList())).ToList(), plaetze);
            return new(listen.OffeneSitze == 0, listen.Gewaehlt, listen.Strittig, listen.OffeneSitze);
        }

        if (sitze is not { } n || Blockwahl(personen.Count, n))
        {
            var ja = Erreicht(mehrheit, Zahl(Optionsart.Ja), Zahl(Optionsart.Nein));
            return new(ja, ja ? personen.Select(p => p.Option).ToList() : [], [], 0);
        }

        var wahl = Wahlauswertung.Auswerten(personen.Select(p => new Personenstimmen(p.Option, p.Stimmen)).ToList(), n, relativ);
        return new(wahl.OffeneSitze == 0, wahl.Gewaehlt, wahl.Strittig, wahl.OffeneSitze);
    }
}
