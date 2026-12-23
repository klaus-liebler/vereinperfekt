using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Abstimmungen;

namespace VereinPerfekt.Domain.Umfragen;

/// <summary>
/// Meinungsbild oder Terminfindung in einer Einheit (UC-407, FA-408), nie ein verbindlicher Beschluss (dafür <see cref="Versammlungen.Abstimmung"/>). Wer gefragt ist, folgt aus der
/// Einheit und wird nicht gespeichert. Beendet = entfernt; geschlossen = ausgewertet, niemand kann mehr antworten.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Umfrage : BeendbarerArbeitsdatensatz
{
    public Guid EinheitId { get; set; }

    /// <summary>Die Frage.</summary>
    public string Titel { get; set; } = string.Empty;

    public string? Bemerkung { get; set; }

    public Umfrageart Art { get; set; }

    public bool Anonym { get; set; }

    /// <summary>Letzter Tag zum Antworten.</summary>
    public DateOnly Frist { get; set; }

    public Guid? GeschlossenDurchId { get; set; }

    public Vorgang? GeschlossenDurch { get; set; }

    /// <summary>Am Vortag der Frist erinnert.</summary>
    public Guid? ErinnertDurchId { get; set; }

    public Vorgang? ErinnertDurch { get; set; }

    /// <summary>Offen zum Antworten; nach der Frist auch dann nicht, wenn die Automatik noch nicht ausgezählt hat.</summary>
    public bool Laeuft(DateOnly heute) => BeendetDurchId is null && GeschlossenDurchId is null && Frist >= heute;
}

/// <summary>Wählbare Antwort: ein Text oder ein Termin.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Umfragepunkt : Arbeitsdatensatz
{
    public Guid UmfrageId { get; set; }

    public int Reihenfolge { get; set; }

    public string? Bezeichnung { get; set; }

    public DateOnly? Tag { get; set; }

    public TimeOnly? Beginn { get; set; }

    /// <summary>Nur anonym und erst nach dem Ende: Zahl der Stimmen. Die Stimmzettel sind dann gelöscht; leer, wenn zu wenige geantwortet haben.</summary>
    public int? Stimmen { get; set; }

    /// <summary>Terminfindung: Dafür hat sich die Leitung entschieden; höchstens ein Punkt je Umfrage.</summary>
    public Guid? FestgelegtDurchId { get; set; }

    public Vorgang? FestgelegtDurch { get; set; }
}

/// <summary>Antwort eines Mitglieds, änderbar bis zur Frist. Wer für ein Kind geantwortet hat, steht im Vorgang. Anonyme Umfragen nutzen eine <see cref="Versammlungen.Stimmurne"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Umfrageantwort : Arbeitsdatensatz
{
    public Guid UmfragepunktId { get; set; }

    public Guid PersonId { get; set; }

    public Umfragewahl Wahl { get; set; }
}
