using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Veranstaltungen;

/// <summary>Ebenen einer Veranstaltung (Modul 14), nach denen die Checkliste gegliedert ist.</summary>
public enum Veranstaltungsebene
{
    [Description("Organisation")]
    Organisation,
    [Description("Helfer")]
    Helfer,
    [Description("Catering")]
    Catering,
    [Description("Finanzen")]
    Finanzen,
    [Description("Programm")]
    Programm,
}

/// <summary>
/// Die eine Aufgabentabelle (FA-1805), auch für Checklisten von Veranstaltungen (FA-1409). Höchstens ein Bezug: die Veranstaltung oder einer
/// ihrer Programmpunkte. Die Frist ist ein fester Tag oder, bei einer Veranstaltung, eine Zahl von Tagen; den Tag rechnet
/// <see cref="Aufgabenregeln.Frist"/>. Zuständig ist eine Rolle (Korb), eine Person oder beides: Dann hat die Person die Aufgabe aus dem Korb.
/// Wer zugewiesen, übernommen oder erledigt hat, steht im Vorgang. Beendet = gestrichen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Aufgabe : BeendbarerArbeitsdatensatz
{
    public Guid? VeranstaltungId { get; set; }

    public Guid? ProgrammpunktId { get; set; }

    public Guid? TurnierId { get; set; }

    public Guid? VersammlungId { get; set; }

    public Guid? LaufId { get; set; }

    /// <summary>Nur und immer bei einer Aufgabe einer Veranstaltung.</summary>
    public Veranstaltungsebene? Ebene { get; set; }

    public int Reihenfolge { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Tage nach der Veranstaltung, negativ = davor (FA-1410).</summary>
    public int? Fristtage { get; set; }

    public DateOnly? FesteFrist { get; set; }

    public Rolle? Rolle { get; set; }

    public Guid? PersonId { get; set; }

    /// <summary>Dieselbe Aufgabe der Veranstaltung, aus der dupliziert wurde; wer dort zuständig war, wird hier nur vorgeschlagen (FA-1412).</summary>
    public Guid? VorbildaufgabeId { get; set; }

    public Guid? ErledigtDurchId { get; set; }

    public Vorgang? ErledigtDurch { get; set; }

    public bool Erledigt => ErledigtDurchId is not null;
}

public static class Aufgabenregeln
{
    /// <summary>So früh vor der Frist steht eine Aufgabe auf „Heute“.</summary>
    public const int VorlaufTage = 14;

    public const int HoechstensTage = 730;

    public static DateOnly? Frist(Aufgabe a, DateOnly? veranstaltungstag)
    {
        ArgumentNullException.ThrowIfNull(a);
        return a.FesteFrist ?? (a.Fristtage is { } t ? veranstaltungstag?.AddDays(t) : null);
    }

    /// <summary>Frist als Tage nach der Veranstaltung; ein fester Tag wird umgerechnet (für Vorlagen und Kopien).</summary>
    public static int? Tage(Aufgabe a, DateOnly veranstaltungstag)
    {
        ArgumentNullException.ThrowIfNull(a);
        return a.Fristtage ?? (a.FesteFrist is { } f ? f.DayNumber - veranstaltungstag.DayNumber : null);
    }

    /// <summary>Ohne Frist steht eine Aufgabe immer auf „Heute“, sonst ab zwei Wochen vorher, bis sie erledigt ist.</summary>
    public static bool AufHeute(DateOnly? frist, DateOnly heute) => frist is null || frist <= heute.AddDays(VorlaufTage);

    /// <summary>„14 Tage vorher“, „am Tag selbst“, „2 Tage danach“.</summary>
    public static string Text(int tage) => tage switch
    {
        0 => "am Tag selbst",
        -1 => "1 Tag vorher",
        1 => "1 Tag danach",
        < 0 => $"{-tage} Tage vorher",
        _ => $"{tage} Tage danach",
    };
}
