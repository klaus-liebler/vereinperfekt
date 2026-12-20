using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Verein;

/// <summary>
/// Einheit des Vereins in einem Verband (FA-1702): der Verein im Landessportbund, eine Abteilung in ihrem Fachverband. Grundlage der jährlichen Bestandsmeldung.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(OrganisationId))]
public class Verbandszugehoerigkeit : BitemporaleVersion
{
    public Guid EinheitId { get; set; }

    /// <summary>Der Verband.</summary>
    public Guid OrganisationId { get; set; }

    /// <summary>Nummer des Vereins beim Verband.</summary>
    public string? Vereinsnummer { get; set; }

    /// <summary>Schlüssel des Fachverbands oder der Sportart in der Meldung an den Landessportbund („Funktionscode“ des DOSB).</summary>
    public string? Fachcode { get; set; }
}

/// <summary>
/// Die Zahlen dieses Stichtags sind an den Verband gegangen. Sie werden nicht kopiert: Aus Stichtag und Zeitpunkt des Vorgangs entstehen sie jederzeit wieder genau so (FA-1701).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Bestandsmeldung : Ereignissatz
{
    public Guid OrganisationId { get; set; }

    public DateOnly Stichtag { get; set; }
}

/// <summary>Wofür geehrt wird (FA-1703). Geändert wird durch Beenden und neu Anlegen, damit frühere Ehrungen ihre Regel behalten.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Ehrungsregel : BeendbarerArbeitsdatensatz
{
    public string Bezeichnung { get; set; } = string.Empty;

    public int Jahre { get; set; }

    /// <summary>Jahre in diesem Amt; leer = Jahre der Mitgliedschaft im Verein.</summary>
    public Rolle? Rolle { get; set; }

    /// <summary>Verband, der ehrt; leer = der Verein selbst.</summary>
    public Guid? OrganisationId { get; set; }

    /// <summary>Zeiten vor einer Unterbrechung zählen mit, die Unterbrechung selbst nicht.</summary>
    public bool MitUnterbrechung { get; set; }
}

/// <summary>Verliehene Ehrung, nach Regel oder aus besonderem Anlass; beendet = irrtümlich eingetragen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Ehrung : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    public Guid? EhrungsregelId { get; set; }

    /// <summary>Nur bei Ehrungen ohne Regel, z. B. „Ehrennadel für das Jugendzeltlager“.</summary>
    public string? Anlass { get; set; }

    /// <summary>Tag der Verleihung.</summary>
    public DateOnly Tag { get; set; }
}

/// <summary>Einwilligung, dass die eigene Leitung den Geburtstag sieht, oder ihr Widerruf (UC-1704). Es gilt der letzte Eintrag.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Geburtstagsfreigabe : Ereignissatz
{
    public Guid PersonId { get; set; }

    public bool Erteilt { get; set; }

    /// <summary>Fassung des Textes, dem zugestimmt wurde; leer beim Widerruf.</summary>
    public string? Fassung { get; set; }
}

public static class Ehrungsregeln
{
    /// <summary>Vorschlag für Vereine ohne eigene Ehrungsordnung ⚑.</summary>
    public static readonly IReadOnlyList<int> Ueblich = [25, 40, 50, 60, 70, 75];

    /// <summary>Fassung des Textes zur Geburtstagsliste ⚑.</summary>
    public const string Geburtstagsfassung = "2026-12";

    /// <summary>Tag, an dem die Jahre voll sind, oder <c>null</c>.</summary>
    /// <param name="zeiten">Gültige Zeiträume [von, bis), Überschneidungen erlaubt.</param>
    public static DateOnly? ErreichtAm(IEnumerable<(DateOnly Von, DateOnly? Bis)> zeiten, int jahre, bool mitUnterbrechung)
    {
        var bloecke = new List<(DateOnly Von, DateOnly? Bis)>();
        foreach (var z in zeiten.OrderBy(z => z.Von))
        {
            if (bloecke.Count > 0 && (bloecke[^1].Bis is not { } ende || z.Von <= ende))
            {
                bloecke[^1] = (bloecke[^1].Von, bloecke[^1].Bis is null || z.Bis is null ? null : z.Bis > bloecke[^1].Bis ? z.Bis : bloecke[^1].Bis);
            }
            else
            {
                bloecke.Add(z);
            }
        }

        if (!mitUnterbrechung)
        {
            bloecke = bloecke.TakeLast(1).ToList();
        }

        var luecke = 0;
        for (var i = 0; i < bloecke.Count; i++)
        {
            luecke += i == 0 ? 0 : bloecke[i].Von.DayNumber - bloecke[i - 1].Bis!.Value.DayNumber;
            var voll = bloecke[0].Von.AddDays(luecke).AddYears(jahre);
            if (bloecke[i].Bis is not { } bis || voll < bis)
            {
                return voll;
            }
        }

        return null;
    }
}

/// <summary>Altersgruppen der Sportverbände ⚑; für die Altersstruktur.</summary>
public enum Altersgruppe
{
    [Description("bis 6")]
    Bis6,
    [Description("7 bis 14")]
    Bis14,
    [Description("15 bis 18")]
    Bis18,
    [Description("19 bis 26")]
    Bis26,
    [Description("27 bis 40")]
    Bis40,
    [Description("41 bis 60")]
    Bis60,
    [Description("über 60")]
    Ueber60,
}

public static class Altersgruppen
{
    public static Altersgruppe Von(int alter) => alter switch
    {
        <= 6 => Altersgruppe.Bis6,
        <= 14 => Altersgruppe.Bis14,
        <= 18 => Altersgruppe.Bis18,
        <= 26 => Altersgruppe.Bis26,
        <= 40 => Altersgruppe.Bis40,
        <= 60 => Altersgruppe.Bis60,
        _ => Altersgruppe.Ueber60,
    };
}
