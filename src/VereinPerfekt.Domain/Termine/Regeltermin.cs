using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

public enum Raumart
{
    Halle,
    [Description("Hallenteil")]
    Hallenteil,
    Platz,
    Feld,
    Bahn,
    Proberaum,
    [Description("Bühne")]
    Buehne,
    [Description("sonstiger Raum")]
    Raum,
}

/// <summary>Halle, Hallenteil, Platz, Proberaum, Bühne …: alles, was eine Gruppe belegen kann (FA-701).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Raum
{
    public Guid Id { get; set; } = Ids.Neu();

    /// <summary>Öffentlicher Code auf dem Etikett mit QR-Code (<c>/o/{code}</c>); kein Geheimnis und kein Recht.</summary>
    public string Code { get; set; } = CorePerfect.Ressourcen.Objektcode.Neu();
}

/// <summary>Name, Einordnung und Barrierefreiheit eines Raums, versioniert. Teilflächen (Drittelhalle) verweisen auf den Raum, zu dem sie gehören.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(RaumId))]
public class Raumangaben : BitemporaleVersion
{
    public Guid RaumId { get; set; }

    public string Name { get; set; } = string.Empty;

    public Raumart Art { get; set; }

    public Guid? UebergeordneterRaumId { get; set; }

    /// <summary>Anschrift; bei Teilflächen leer, dann gilt die des übergeordneten Raums.</summary>
    public string? Adresse { get; set; }

    /// <summary>Stufenlos erreichbar; leer = nicht bekannt (bei Teilflächen gilt dann die Angabe des übergeordneten Raums).</summary>
    public bool? Stufenlos { get; set; }

    /// <summary>Rollstuhlgerechtes WC; leer = nicht bekannt.</summary>
    public bool? RollstuhlWc { get; set; }

    /// <summary>Was sonst beim Hinkommen hilft: Eingang, Aufzug, Parkplatz, Höranlage.</summary>
    public string? Hinweis { get; set; }
}

public enum Wochentag
{
    Montag,
    Dienstag,
    Mittwoch,
    Donnerstag,
    Freitag,
    Samstag,
    Sonntag,
}

/// <summary>Wöchentlicher Termin einer Gruppe: Training, Probe, Sitzung (FA-702). Die Gruppe wechselt nie; alles andere steht in den Angaben.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Regeltermin
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid EinheitId { get; set; }
}

/// <summary>
/// Tag, Uhrzeit und Raum eines Regeltermins ab einem Datum; die Gültigkeit ist zugleich die Saison. Die einzelnen Termine werden nicht
/// gespeichert, sondern berechnet (<see cref="Terminplan"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(RegelterminId))]
public class Regelterminangaben : BitemporaleVersion
{
    public Guid RegelterminId { get; set; }

    public Wochentag Wochentag { get; set; }

    public TimeOnly Beginn { get; set; }

    public TimeOnly Ende { get; set; }

    /// <summary>Leer = noch offen oder außerhalb (Waldlauf).</summary>
    public Guid? RaumId { get; set; }

    /// <summary>Findet auch in den Ferien der Gruppe statt (<see cref="Ferienzeit"/>).</summary>
    public bool AuchInFerien { get; set; }
}

/// <summary>
/// Ein einzelner Termin, über den etwas bekannt ist: entweder ein Zusatztermin der Gruppe oder die Abweichung eines Regeltermins an einem Tag
/// (verlegt, anderer Raum). Fällt er aus, ist er beendet; warum, steht im Vorgang. Leere Angaben einer Abweichung heißen „wie im Regeltermin“.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Gruppentermin : BeendbarerArbeitsdatensatz
{
    /// <summary>Regeltermin, von dem dieser Tag abweicht; leer beim Zusatztermin.</summary>
    public Guid? RegelterminId { get; set; }

    /// <summary>Gruppe des Zusatztermins; bei einer Abweichung leer, weil der Regeltermin sie nennt.</summary>
    public Guid? EinheitId { get; set; }

    /// <summary>Tag des Zusatztermins bzw. der Tag, an dem der Regeltermin eigentlich stattfände.</summary>
    public DateOnly Datum { get; set; }

    /// <summary>Auf diesen Tag verlegt (nur bei Regelterminen).</summary>
    public DateOnly? NeuesDatum { get; set; }

    public TimeOnly? Beginn { get; set; }

    public TimeOnly? Ende { get; set; }

    public Guid? RaumId { get; set; }

    /// <summary>Für die Gruppe sichtbar, z. B. „Bitte Hallenschuhe mitbringen“.</summary>
    public string? Hinweis { get; set; }

    /// <summary>Findet doch statt: hebt den Ausfall auf.</summary>
    public void FindetStatt(Vorgang vorgang)
    {
        (BeendetDurch, BeendetDurchId) = (null, null);
        GeaendertVon(vorgang);
    }
}

/// <summary>Zeitraum mit Anlass, in dem Termine ausfallen; gemeinsame Angaben von <see cref="Ferienzeit"/> und <see cref="Raumsperre"/>.</summary>
public abstract class Ausfallzeit : BeendbarerArbeitsdatensatz
{
    /// <summary>Anlass, für alle sichtbar: „Weihnachtsferien“, „Hallenboden wird erneuert“.</summary>
    public string Bezeichnung { get; set; } = string.Empty;

    public DateOnly Von { get; set; }

    /// <summary>Letzter Tag, einschließlich.</summary>
    public DateOnly Bis { get; set; }

    public bool Umfasst(DateOnly tag) => Von <= tag && tag <= Bis;
}

/// <summary>Ferien einer Einheit, gelten auch für ihre Gruppen: Regeltermine fallen aus. Mit Räumen haben sie nichts zu tun (Klaus, 21.12.2026).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Ferienzeit : Ausfallzeit
{
    public Guid EinheitId { get; set; }

    /// <summary>UID aus der Kalenderdatei, um den Eintrag beim nächsten Import wiederzuerkennen; leer, wenn von Hand eingetragen.</summary>
    public string? Importkennung { get; set; }
}

/// <summary>Gesperrter Raum; gilt auch für seine Teile und das Ganze, zu dem er gehört.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Raumsperre : Ausfallzeit
{
    public Guid RaumId { get; set; }

    /// <summary>Gesperrt wegen dieses Mangels; ist er behoben, endet die Sperre von selbst. Leer = anderer Anlass.</summary>
    public Guid? MangelId { get; set; }
}
