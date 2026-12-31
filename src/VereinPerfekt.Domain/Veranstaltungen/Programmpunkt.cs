using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Veranstaltungen;

/// <summary>Art eines Programmpunkts ohne eigene Tabelle; Turnier, Lauf und Versammlung haben eigene.</summary>
public enum Programmart
{
    [Description("Ehrungen")]
    Ehrungen,
    [Description("Geselliges")]
    Geselliges,
    Konzert,
    [Description("Vorstellung")]
    Vorstellung,
    [Description("Sonstiges")]
    Sonstiges,
}

/// <summary>
/// Teil des Programms einer Veranstaltung (FA-1408), z. B. Konzert, Ehrungen oder Imbiss. Programmpunkte mit eigenen Regeln
/// (<see cref="Turniere.Turnier"/>, <see cref="Laeufe.Lauf"/>, <see cref="Versammlungen.Versammlung"/>) stehen in ihrer Tabelle. Beendet = gestrichen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Programmpunkt : BeendbarerArbeitsdatensatz, ITagespunkt
{
    public Guid VeranstaltungId { get; set; }

    /// <summary>Tag der Veranstaltung: 0 = erster Tag (<see cref="ITagespunkt"/>).</summary>
    public int Tagversatz { get; set; }

    public Programmart Art { get; set; }

    public string Titel { get; set; } = string.Empty;

    public TimeOnly? Beginn { get; set; }

    /// <summary>Vor dem Beginn = am nächsten Tag.</summary>
    public TimeOnly? Ende { get; set; }

    /// <summary>Leer = Ort der Veranstaltung.</summary>
    public string? Ort { get; set; }
}

/// <summary>Wer die Veranstaltung leitet, zusätzlich zur Leitung der verantwortlichen Einheit (Festausschuss, Bühnenleitung).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Veranstaltungsleitung : BeendbarerArbeitsdatensatz
{
    public Guid VeranstaltungId { get; set; }

    public Guid PersonId { get; set; }
}
