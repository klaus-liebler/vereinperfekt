using System.ComponentModel;
using System.Globalization;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Geldbeträge stehen überall in Cent.</summary>
public static class Geld
{
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    public static string Text(long cent) => (cent / 100m).ToString("#,##0.00", Deutsch) + " €";
}

public enum Beitragszeitraum
{
    [Description("jährlich")]
    Jahr,
    [Description("halbjährlich")]
    Halbjahr,
    [Description("vierteljährlich")]
    Quartal,
}

/// <summary>
/// Regeln der Beitragsordnung (FA-301, FA-310), versioniert. Beträge gelten je Jahr und werden auf den Zeitraum umgerechnet. Die Sätze stehen
/// in <see cref="Beitragssatz"/>.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Beitragsordnung : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public Beitragszeitraum Zeitraum { get; set; }

    /// <summary>Wer mitten im Zeitraum ein- oder austritt, zahlt nur die angefangenen Monate; sonst den ganzen Zeitraum.</summary>
    public bool Anteilig { get; set; }

    public long AufnahmegebuehrCent { get; set; }

    /// <summary>Höchstbetrag aller Abteilungsbeiträge je Person und Jahr; <c>null</c> = keiner.</summary>
    public long? AbteilungenHoechstensCent { get; set; }

    /// <summary>Höchstbetrag je Haushalt und Jahr ohne Aufnahmegebühr, ab zwei Mitgliedern; <c>null</c> = keiner.</summary>
    public long? FamilieHoechstensCent { get; set; }
}

/// <summary>
/// Jahresbeitrag ab einem Alter für einen Mitgliedsstatus, versioniert. Beim Verein ist es der Grundbeitrag, bei einer Abteilung oder Gruppe der
/// Zusatzbeitrag. Eine Stufe endet, wo die nächste beginnt; so kann es keine Lücke und keine Überschneidung geben.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(Status), nameof(AbAlter))]
public class Beitragssatz : BitemporaleVersion
{
    public Guid EinheitId { get; set; }

    public Mitgliedsstatus Status { get; set; }

    public int AbAlter { get; set; }

    public long JahresbetragCent { get; set; }
}

public enum Ermaessigungsart
{
    [Description("Schule")]
    Schule,
    [Description("Studium")]
    Studium,
    [Description("Ausbildung")]
    Ausbildung,
    [Description("Freiwilligendienst")]
    Freiwilligendienst,
    [Description("ohne Einkommen")]
    OhneEinkommen,
    [Description("Rente")]
    Rente,

    /// <summary>Im Einzelfall entschieden; der Prozentsatz steht an der Person.</summary>
    [Description("Härtefall")]
    Haertefall,
}

/// <summary>Ermäßigung in Prozent des Beitrags für alle mit diesem Grund, versioniert. Den Härtefall gibt es hier nicht.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(Art))]
public class Ermaessigungssatz : BitemporaleVersion
{
    public Guid EinheitId { get; set; }

    public Ermaessigungsart Art { get; set; }

    public int Prozent { get; set; }
}

/// <summary>Teile des Beitrags, für die der Verein eine Ermäßigung gelten lassen kann (Klaus, 20.12.2026).</summary>
public enum Beitragsteil
{
    [Description("Grundbeitrag")]
    Grundbeitrag,
    [Description("Abteilungen und Gruppen")]
    Abteilungen,
    [Description("Aufnahmegebühr")]
    Aufnahmegebuehr,
}

/// <summary>
/// Die Ermäßigung (auch der Härtefall) gilt für diesen Beitragsteil. Eine Zeile je Teil, versioniert. Hat eine Ermäßigung keine Zeile, hat der Verein
/// nichts eingeschränkt und sie gilt für alle Teile.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(Art), nameof(Teil))]
public class Ermaessigungsteil : BitemporaleVersion
{
    public Guid EinheitId { get; set; }

    public Ermaessigungsart Art { get; set; }

    public Beitragsteil Teil { get; set; }
}

/// <summary>
/// Ermäßigung einer Person, solange der Nachweis gilt (<c>GueltigBis</c> = Ablauf; danach wieder der normale Beitrag). Den Grund sieht nur die
/// Kasse (Q-26).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId))]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Ermaessigung : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Ermaessigungsart Art { get; set; }

    /// <summary>Nur beim Härtefall.</summary>
    public int? Prozent { get; set; }
}

/// <summary>Wer für ein Mitglied zahlt, falls es nicht die Regel ist (Erwachsene selbst, Minderjährige die Eltern).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId))]
public class Beitragszahler : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Guid ZahlerPersonId { get; set; }
}
