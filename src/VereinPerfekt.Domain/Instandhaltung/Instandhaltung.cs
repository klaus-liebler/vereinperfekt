using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Domain.Instandhaltung;

/// <summary>
/// Gemeldeter Schaden oder fehlendes Teil an einem Gegenstand oder in einem Raum (UC-1603, UC-1606). Wie weit er ist, sagt der letzte <see cref="Mangelschritt"/>;
/// beendet = behoben oder abgelehnt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Mangel : BeendbarerArbeitsdatensatz
{
    public Guid? InventarstueckId { get; set; }

    public Guid? RaumId { get; set; }

    public string Text { get; set; } = string.Empty;

    public Dringlichkeit Dringlichkeit { get; set; }

    /// <summary>Bis zur Reparatur nicht benutzen. Einen Gegenstand sperrt das sofort, einen Raum erst eine <see cref="Termine.Raumsperre"/> der Zuständigen.</summary>
    public bool NichtBenutzen { get; set; }

    /// <summary>Freiwillig bei einer Meldung ohne Anmeldung, für Rückfragen; sehen nur die Zuständigen, gelöscht wird er mit den Fotos.</summary>
    public string? Kontakt { get; set; }
}

/// <summary>Foto zur Meldung; sehen nur wer gemeldet hat und die Zuständigen, gelöscht wird es mit der Aufbewahrungsfrist nach der Erledigung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Mangelbild : Arbeitsdatensatz
{
    public Guid MangelId { get; set; }

    public Guid BildId { get; set; }
}

/// <summary>
/// Wer sich um ein Objekt oder einen Bereich kümmert (UC-1607): genau ein Raum, ein Gegenstand, eine Raumart oder eine Inventarkategorie. Steht nirgends jemand,
/// gilt die Rolle „Räume und Inventar“, sonst Geschäftsführung und Vorstand (<see cref="Zustaendigkeit"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Betreuung : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    public Guid? RaumId { get; set; }

    public Guid? InventarstueckId { get; set; }

    public Termine.Raumart? Raumart { get; set; }

    public Inventar.Inventarkategorie? Kategorie { get; set; }
}

/// <summary>Schritt im Ablauf eines Mangels (<see cref="Mangelablauf"/>); die Bemerkung („an die Stadt gegeben“) steht als Grund im Vorgang. Ohne Schritt: gemeldet.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Mangelschritt : Ereignissatz
{
    public Guid MangelId { get; set; }

    public Mangelstatus Nach { get; set; }
}

/// <summary>Wiederkehrende Wartung oder Prüfung eines Gegenstands oder Raums (UC-1604), z. B. Elektroprüfung alle 24 Monate. Wann die nächste fällig ist, wird gerechnet.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Prueffrist : BeendbarerArbeitsdatensatz
{
    public Guid? InventarstueckId { get; set; }

    public Guid? RaumId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Monate { get; set; }

    /// <summary>Fällig, solange noch keine Prüfung eingetragen ist.</summary>
    public DateOnly ErstesMal { get; set; }

    /// <summary>„Jedes Jahr am 1. März“: Der Termin bleibt, auch wenn früher oder später geprüft wird. Sonst zählt der Abstand ab der letzten Prüfung.</summary>
    public bool FesterStichtag { get; set; }

    public Pruefintervall Intervall => new(Monate, ErstesMal, FesterStichtag);
}

/// <summary>Durchgeführte Prüfung; wer sie gemacht hat und was auffiel, steht als Grund im Vorgang. Nicht bestanden sperrt bis zur bestandenen Nachprüfung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Pruefung : Ereignissatz
{
    public Guid PrueffristId { get; set; }

    public DateOnly GeprueftAm { get; set; }

    public bool Bestanden { get; set; }
}
