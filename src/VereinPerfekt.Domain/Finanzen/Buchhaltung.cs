using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Die vier steuerlichen Bereiche eines gemeinnützigen Vereins (FA-303).</summary>
public enum Sphaere
{
    [Description("Ideeller Bereich")]
    Ideell,
    [Description("Vermögensverwaltung")]
    Vermoegensverwaltung,
    [Description("Zweckbetrieb")]
    Zweckbetrieb,
    [Description("Wirtschaftlicher Geschäftsbetrieb")]
    Wirtschaftlich,
}

/// <summary>
/// Wofür Geld kommt oder geht. Jede Kategorie gehört fest zu einer Sphäre, damit niemand beides widersprüchlich wählen kann; dieselbe Sache in zwei
/// Sphären sind zwei Kategorien (Hallenmiete Training, Hallenmiete Fest). Die Sphäre ändert sich nie, sonst änderten sich alte Jahre mit.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Buchungskategorie : BeendbarerArbeitsdatensatz
{
    public string Name { get; set; } = string.Empty;

    public Sphaere Sphaere { get; set; }

    /// <summary>Einnahmen hier sind Spenden (Modul 21); nur im ideellen Bereich, denn für eine Gegenleistung gibt es keine Zuwendungsbestätigung.</summary>
    public bool FuerSpenden { get; set; }
}

/// <summary>Barkasse (FA-308). Der Bestand wird aus Buchungen und Barzahlungen gerechnet; aufgelöst = beendet.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Barkasse : BeendbarerArbeitsdatensatz
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Abteilung oder Gruppe, deren Kassenführung sie führt; leer = Kasse des Vereins.</summary>
    public Guid? EinheitId { get; set; }
}

/// <summary>
/// Einnahme (positiv) oder Ausgabe (negativ), unveränderlich und fortlaufend nummeriert; berichtigt wird mit einer Stornobuchung. Beiträge stehen
/// nicht hier, sondern als <see cref="Zahlung"/>. Das Geld liegt auf dem Konto (<see cref="KontoumsatzId"/>) oder in einer Barkasse. Mit beidem und
/// ohne Kategorie ist es ein Umbuchen zwischen Konto und Kasse: Der Betrag gilt dann fürs Konto, für die Kasse mit umgekehrtem Vorzeichen.
/// Ohne beides ist kein Geld geflossen: Verzicht auf die Erstattung einer <see cref="Auslage"/>, immer als Paar aus Ausgabe und Spende.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Buchung : Ereignissatz
{
    public int Nummer { get; set; }

    /// <summary>Tag, zu dem die Buchung zählt; auf dem Konto der Buchungstag der Bank.</summary>
    public DateOnly Tag { get; set; }

    public long BetragCent { get; set; }

    /// <summary>Darf beim Kontoumsatz leer sein, dort steht der Verwendungszweck.</summary>
    public string? Text { get; set; }

    public Guid? BuchungskategorieId { get; set; }

    /// <summary>Kostenstelle: Abteilung oder Gruppe; leer = ganzer Verein.</summary>
    public Guid? EinheitId { get; set; }

    /// <summary>Veranstaltung, zu der das Geld gehört (FA-321); leer = keine bestimmte.</summary>
    public Guid? VeranstaltungId { get; set; }

    public Guid? KontoumsatzId { get; set; }

    public Guid? BarkasseId { get; set; }

    /// <summary>Diese Buchung hebt eine andere auf, jede höchstens einmal.</summary>
    public Guid? StornierteBuchungId { get; set; }
}

/// <summary>Beleg zu einer Buchung, einer Auslage oder einer Sachspende, unveränderlich; ein besserer Scan kommt dazu. Der Beleg einer Auslage gehört über <see cref="Auslage.BuchungId"/> auch zu deren Buchung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Buchungsbeleg : Ereignissatz
{
    public const int HoechstensBytes = 5 * 1024 * 1024;

    public Guid? BuchungId { get; set; }

    public Guid? AuslageId { get; set; }

    public Guid? SachspendeId { get; set; }

    public string Dateiname { get; set; } = string.Empty;

    public Dateiformat Format { get; set; }

    public byte[] Inhalt { get; set; } = [];
}

/// <summary>Kassensturz. Der erwartete Bestand steht fest, weil später noch Buchungen dazukommen; gezählt ist die Summe der <see cref="Kassenzaehlung"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Kassensturz : Ereignissatz
{
    public Guid BarkasseId { get; set; }

    public DateOnly Tag { get; set; }

    public long SollCent { get; set; }
}

/// <summary>
/// Übergabe einer Barkasse mit Gegenzeichnung (FA-308): Die abgebende Person zählt (<see cref="KassensturzId"/> nennt Kasse, Tag und Bestand), die übernehmende bestätigt mit ihrem
/// eigenen Konto. Bis dahin ist die Kasse gesperrt. Beendet = abgelehnt oder zurückgenommen, Grund im Vorgang. Wer die Kasse führt, sagt die letzte bestätigte Übergabe.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Kassenuebergabe : BeendbarerArbeitsdatensatz
{
    public Guid KassensturzId { get; set; }

    public Guid AnPersonId { get; set; }

    public Guid? BestaetigtDurchId { get; set; }

    public Vorgang? BestaetigtDurch { get; set; }
}

/// <summary>So oft lag dieser Schein oder diese Münze in der Kasse.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Kassenzaehlung
{
    public static readonly IReadOnlyList<int> Stuecke = [20000, 10000, 5000, 2000, 1000, 500, 200, 100, 50, 20, 10, 5, 2, 1];

    public Guid Id { get; set; } = Ids.Neu();

    public Guid KassensturzId { get; set; }

    public int StueckCent { get; set; }

    public int Anzahl { get; set; }
}
