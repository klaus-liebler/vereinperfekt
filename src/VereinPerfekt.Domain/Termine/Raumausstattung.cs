using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Domain.Termine;

/// <summary>Wofür ein Raum genutzt wird; je Nutzung passen verschieden viele Menschen hinein.</summary>
public enum Raumnutzung
{
    Training,

    [Description("Wettkampf mit Publikum")]
    Wettkampf,

    Probe,

    [Description("Sitzung mit Tischen")]
    Sitzung,

    [Description("Sitzreihen (Versammlung, Aufführung)")]
    Sitzreihen,

    [Description("Feier, stehend")]
    Feier,
}

/// <summary>Zulässige oder sinnvolle Personenzahl eines Raums bei einer Nutzung (FA-701). Die baurechtliche Höchstzahl trägt der Verein selbst ein (⚑ Bestuhlungsplan).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Raumkapazitaet : BeendbarerArbeitsdatensatz
{
    public Guid RaumId { get; set; }

    public Raumnutzung Nutzung { get; set; }

    public int Personen { get; set; }
}

/// <summary>Merkmal im Ausstattungskatalog des Vereins (FA-701), z. B. „Beamer“ (Ja/Nein), „Boden“ (Auswahl), „Fläche“ (Zahl in m²).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Merkmal : BeendbarerArbeitsdatensatz
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Bleibt, wie er ist, sonst passen eingetragene Werte nicht mehr.</summary>
    public Merkmalstyp Typ { get; set; }

    /// <summary>Nur bei Zahlen, z. B. „m²“.</summary>
    public string? Einheit { get; set; }

    /// <summary>Gilt auch für die Teile eines Raums, wenn dort nichts Eigenes steht: der Hallenboden ja, die Fläche nicht.</summary>
    public bool GiltFuerTeile { get; set; }
}

/// <summary>Wählbarer Wert eines Merkmals vom Typ Auswahl.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Merkmalauswahl : BeendbarerArbeitsdatensatz
{
    public Guid MerkmalId { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>Wert eines Merkmals an einem Raum; je nach Typ ist genau ein Feld gefüllt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Raummerkmal : BeendbarerArbeitsdatensatz
{
    public Guid RaumId { get; set; }

    public Guid MerkmalId { get; set; }

    public bool? JaNein { get; set; }

    public int? Zahl { get; set; }

    public Guid? MerkmalauswahlId { get; set; }

    public string? Text { get; set; }

    public Merkmalswert Wert => new(JaNein, Zahl, MerkmalauswahlId, Text);
}

/// <summary>
/// Raum für etwas anderes als einen Termin einer Gruppe (UC-708): Vorstandssitzung, Feier, Schrauberabend. Leitungen reservieren direkt, Mitglieder fragen an;
/// eine Anfrage hält den Raum schon frei. Beendet = zurückgezogen, abgelehnt oder aufgehoben, der Grund steht im Vorgang.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Raumreservierung : BeendbarerArbeitsdatensatz
{
    public Guid RaumId { get; set; }

    /// <summary>Verantwortlich, z. B. für Schlüssel und Aufräumen; oft, aber nicht immer, wer reserviert hat.</summary>
    public Guid PersonId { get; set; }

    public DateTimeOffset Beginn { get; set; }

    public DateTimeOffset Ende { get; set; }

    /// <summary>Sehen nur die verantwortliche Person und wer Räume verwaltet; im Belegungsplan steht „reserviert“.</summary>
    public string Zweck { get; set; } = string.Empty;

    /// <summary>Wofür der Raum gebraucht wird, wenn es eine Veranstaltung ist (FA-708); ihr Name steht dann im Belegungsplan, soweit alle sie sehen.</summary>
    public Guid? VeranstaltungId { get; set; }

    /// <summary>Leer = noch nicht freigegeben.</summary>
    public Guid? FreigegebenDurchId { get; set; }

    public Vorgang? FreigegebenDurch { get; set; }

    public bool Freigegeben => FreigegebenDurchId is not null || FreigegebenDurch is not null;
}
