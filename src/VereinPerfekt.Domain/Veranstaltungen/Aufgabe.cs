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
/// ihrer Programmpunkte, ein Sponsor, ein Förderantrag oder ein Beschluss. Die Frist ist ein fester Tag oder, bei einer Veranstaltung, eine Zahl von Tagen; den Tag rechnet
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

    /// <summary>Wiedervorlage zu einem Sponsor oder Förderer (FA-2401); wie <see cref="FoerderantragId"/> nur bei einer allgemeinen Aufgabe.</summary>
    public Guid? OrganisationId { get; set; }

    /// <summary>Frist eines Förderantrags (FA-2406).</summary>
    public Guid? FoerderantragId { get; set; }

    /// <summary>Beschluss, den die Aufgabe umsetzt (UC-1304).</summary>
    public Guid? BeschlussId { get; set; }

    /// <summary>Nur und immer bei einer Aufgabe einer Veranstaltung.</summary>
    public Veranstaltungsebene? Ebene { get; set; }

    public int Reihenfolge { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Tage nach der Veranstaltung, negativ = davor (FA-1410).</summary>
    public int? Fristtage { get; set; }

    public DateOnly? FesteFrist { get; set; }

    /// <summary>Statt der Tage: Die Frist folgt der Regel des Vereins für diese Meldung (FA-2710).</summary>
    public Repertoire.Meldeart? Meldeart { get; set; }

    public Rolle? Rolle { get; set; }

    public Guid? PersonId { get; set; }

    /// <summary>Dieselbe Aufgabe der Veranstaltung, aus der dupliziert wurde; wer dort zuständig war, wird hier nur vorgeschlagen (FA-1412).</summary>
    public Guid? VorbildaufgabeId { get; set; }

    public Guid? ErledigtDurchId { get; set; }

    public Vorgang? ErledigtDurch { get; set; }

    /// <summary>Überfällig und schon angemahnt; eine neue Frist oder Zuständigkeit setzt beides zurück.</summary>
    public Guid? ErinnertDurchId { get; set; }

    public Vorgang? ErinnertDurch { get; set; }

    /// <summary>Der Vorstand hat Bescheid bekommen. Ob er die Aufgabe sieht, rechnet <see cref="Aufgabenregeln.Verzug"/>.</summary>
    public Guid? WeitergegebenDurchId { get; set; }

    public Vorgang? WeitergegebenDurch { get; set; }

    public bool Erledigt => ErledigtDurchId is not null;
}

public static class Aufgabenregeln
{
    /// <summary>So früh vor der Frist steht eine Aufgabe auf „Heute“.</summary>
    public const int VorlaufTage = 14;

    public const int HoechstensTage = 730;

    private static readonly CorePerfect.Ablauf.Verzugsregel Regel = new();

    /// <summary>Tage nach der Frist, bis der Vorstand die Aufgabe sieht.</summary>
    public static int WeitergebenNach => Regel.WeitergebenNach;

    /// <summary>Verzug einer offenen Aufgabe (UC-1801). Was sich jemand selbst vorgenommen hat, geht niemanden sonst etwas an.</summary>
    /// <param name="a">Aufgabe.</param>
    /// <param name="frist">Frist laut <see cref="Frist"/>.</param>
    /// <param name="heute">Stichtag.</param>
    /// <param name="angelegtVon">Wer sie angelegt hat.</param>
    /// <param name="ohneZustaendige">Weder eine Person noch jemand mit der Rolle.</param>
    public static CorePerfect.Ablauf.Verzugsstufe Verzug(Aufgabe a, DateOnly? frist, DateOnly heute, Guid? angelegtVon, bool ohneZustaendige)
    {
        ArgumentNullException.ThrowIfNull(a);
        return a.Erledigt || (a.Ebene is null && a.PersonId is { } p && p == angelegtVon) ? CorePerfect.Ablauf.Verzugsstufe.Keiner : Regel.Stufe(frist, heute, ohneZustaendige);
    }

    public static DateOnly? Frist(Aufgabe a, DateOnly? veranstaltungstag, Repertoire.Fristenplan meldefristen)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(meldefristen);
        return a.FesteFrist ?? (veranstaltungstag is not { } tag ? null : a.Meldeart is { } m ? meldefristen.Tag(m, tag) : a.Fristtage is { } t ? tag.AddDays(t) : null);
    }

    /// <summary>Frist als Tage nach der Veranstaltung; ein fester Tag wird umgerechnet (für Vorlagen und Kopien). Folgt sie einer Meldefrist, bleibt sie leer.</summary>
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
