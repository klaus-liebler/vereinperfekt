using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Veranstaltungen;

/// <summary>Was jemand für eine Schicht nachweisen soll (FA-1401).</summary>
public enum Helferqualifikation
{
    [Description("Hygienebelehrung")]
    Hygienebelehrung,
    [Description("Einweisung Kasse")]
    Kasse,
    [Description("Einweisung Jugendschutz")]
    Jugendschutz,
    [Description("Erste Hilfe")]
    ErsteHilfe,
}

/// <summary>
/// Helferschicht einer Veranstaltung (FA-1401): keine Aufgabe, sondern eine Zeit mit mehreren Plätzen. Der Tag zählt ab dem Veranstaltungstag und
/// wandert mit, wenn verlegt wird. Beendet = gestrichen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Schicht : BeendbarerArbeitsdatensatz
{
    public Guid VeranstaltungId { get; set; }

    public string Titel { get; set; } = string.Empty;

    /// <summary>0 = Veranstaltungstag, -1 = Aufbau am Vortag, 1 = Abbau am Tag danach.</summary>
    public int Tagversatz { get; set; }

    public TimeOnly Beginn { get; set; }

    /// <summary>Vor dem Beginn = am nächsten Tag.</summary>
    public TimeOnly Ende { get; set; }

    /// <summary>Leer = Ort der Veranstaltung.</summary>
    public string? Ort { get; set; }

    /// <summary>So viele Personen werden gebraucht.</summary>
    public int Bedarf { get; set; } = 1;

    public int? Mindestalter { get; set; }

    public Helferqualifikation? Qualifikation { get; set; }

    /// <summary>Was mitzubringen ist, wo man sich meldet, ob die Schicht im Sitzen geht.</summary>
    public string? Bemerkung { get; set; }
}

/// <summary>Zusage einer Person für eine Schicht. Beendet = ausgetragen oder abgelöst.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Schichtzusage : BeendbarerArbeitsdatensatz
{
    public Guid SchichtId { get; set; }

    public Guid PersonId { get; set; }

    /// <summary>Sucht seitdem Ersatz (UC-1402); bleibt eingetragen, bis jemand übernimmt.</summary>
    public Guid? ErsatzGesuchtDurchId { get; set; }

    public Vorgang? ErsatzGesuchtDurch { get; set; }

    /// <summary>Am Vortag erinnert.</summary>
    public Guid? ErinnertDurchId { get; set; }

    public Vorgang? ErinnertDurch { get; set; }

    /// <summary>Von der Leitung bestätigte Zeit; 0 = war nicht da, leer = noch nicht bestätigt.</summary>
    public int? GeleisteteMinuten { get; set; }
}

/// <summary>Nachweis einer Person, z. B. Hygienebelehrung, mit Gültigkeit (⚑ prüfen: Fristen der Auffrischung).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId), nameof(Qualifikation))]
public class Helfernachweis : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Helferqualifikation Qualifikation { get; set; }
}

/// <summary>Aufruf an eine Abteilung oder Gruppe, freie Schichten zu übernehmen (FA-1402).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Helferanfrage : Ereignissatz
{
    public Guid VeranstaltungId { get; set; }

    /// <summary>Wessen Mitglieder gefragt wurden; leer = wer beim Vorbild geholfen hat.</summary>
    public Guid? EinheitId { get; set; }
}

public static class Schichtregeln
{
    public const int HoechstbedarfJeSchicht = 200;

    /// <summary>So lange vor der Veranstaltung erinnert „Heute“ die Leitung an freie Plätze.</summary>
    public const int HinweisTage = 14;

    /// <summary>Beginn und Ende in Ortszeit.</summary>
    public static (DateTime Von, DateTime Bis) Zeitraum(Schicht s, DateOnly veranstaltungstag)
    {
        ArgumentNullException.ThrowIfNull(s);
        var tag = veranstaltungstag.AddDays(s.Tagversatz);
        return (tag.ToDateTime(s.Beginn), (s.Ende <= s.Beginn ? tag.AddDays(1) : tag).ToDateTime(s.Ende));
    }

    public static bool Ueberschneidet((DateTime Von, DateTime Bis) a, (DateTime Von, DateTime Bis) b) => a.Von < b.Bis && b.Von < a.Bis;

    public static int Minuten((DateTime Von, DateTime Bis) z) => (int)(z.Bis - z.Von).TotalMinutes;
}
