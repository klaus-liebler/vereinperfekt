using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Versammlungen;

/// <summary>
/// Urne einer geheimen Abstimmung am Handy oder einer anonymen Umfrage (FA-1202, FA-408, WK-1121) mit eigenem Schlüsselpaar. Offen, solange der geheime
/// Schlüssel da ist; mit dem Ende wird er gelöscht, dann kann niemand mehr Stimmzettel ausgeben oder nachmachen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Stimmurne : Arbeitsdatensatz
{
    /// <summary>Entweder Abstimmung oder Umfrage.</summary>
    public Guid? AbstimmungId { get; set; }

    public Guid? UmfrageId { get; set; }

    /// <summary>Prüft die Unterschriften, auch bei der Nachzählung.</summary>
    public byte[] OeffentlicherSchluessel { get; set; } = [];

    /// <summary>Verschlüsselt mit dem Feldschutz; leer = ausgezählt.</summary>
    public byte[]? GeheimerSchluessel { get; set; }

    /// <summary>Bindung des Feldschutzes.</summary>
    public string Bindung => $"Stimmurne:{Id}";
}

/// <summary>
/// Diese Person hat einen Stimmzettel bekommen, mehr weiß die Datenbank nicht. Ohne Vorgang und Zeitpunkt. Der verdeckte Wert und seine Unterschrift bleiben nur bis
/// zum Ende, damit das Handy nach einer verlorenen Antwort dieselbe Unterschrift noch einmal bekommt; zur Nummer auf dem Stimmzettel führen sie nicht.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Stimmvermerk
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid StimmurneId { get; set; }

    public Guid PersonId { get; set; }

    public byte[]? Verdeckt { get; set; }

    public byte[]? Unterschrift { get; set; }
}

/// <summary>
/// Beweis, dass eine Stimme berechtigt war: zufällige Nummer mit der Unterschrift der Urne. Aus der Nummer folgt der Prüfcode. Bewusst ohne Verweis auf den
/// <see cref="Stimmzettel"/>, sonst wüsste, wer Prüfcode und Datenbank kennt, auch die Stimme.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Stimmnachweis
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid StimmurneId { get; set; }

    public byte[] Nummer { get; set; } = [];

    public byte[] Unterschrift { get; set; } = [];
}

/// <summary>Ein Stimmzettel ohne Person, Nummer und Zeitpunkt; die Id ist zufällig statt zeitlich sortierbar.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Stimmzettel
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid StimmurneId { get; set; }
}

/// <summary>Kreuz auf einem Stimmzettel.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Stimmkreuz
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid StimmzettelId { get; set; }

    /// <summary>Entweder die Antwort einer Abstimmung oder einer Umfrage.</summary>
    public Guid? AbstimmungsoptionId { get; set; }

    public Guid? UmfragepunktId { get; set; }
}
