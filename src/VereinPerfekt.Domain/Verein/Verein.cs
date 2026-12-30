using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Verein;

/// <summary>Art einer Gliederungseinheit; die Bezeichnungen kommen später aus dem Vereinsprofil (Modul 4 „Vereinsprofile“).</summary>
public enum Einheitsart
{
    Verein,
    [Description("Abteilung/Sparte")]
    Abteilung,
    [Description("Mannschaft/Gruppe")]
    Gruppe,
    Ensemble,
    Gremium,
}

/// <summary>Verein, Abteilung, Mannschaft, Ensemble oder Gremium: Bereich für Mitgliedschaften und Rollen (FA-102, FA-202).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Einheit
{
    public Guid Id { get; set; } = Ids.Neu();
}

/// <summary>Name, Art und Einordnung einer Einheit, versioniert (Umbenennung, Umgliederung ab Datum).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Einheitsangaben : BitemporaleVersion
{
    public Guid EinheitId { get; set; }

    public string Name { get; set; } = string.Empty;

    public Einheitsart Art { get; set; }

    /// <summary>Übergeordnete Einheit (Mannschaft → Abteilung → Verein); beim Verein selbst leer.</summary>
    public Guid? UebergeordneteEinheitId { get; set; }
}

public enum Mitgliedsstatus
{
    Aktiv,
    Passiv,
    [Description("fördernd")]
    Foerdernd,
    Ehrenmitglied,
    Ruhend,
}

/// <summary>Mitgliedschaft einer Person im Verein oder einer Abteilung mit Status und Zeitraum (FA-202).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId), nameof(EinheitId))]
public class Mitgliedschaft : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Guid EinheitId { get; set; }

    public Mitgliedsstatus Status { get; set; }
}

/// <summary>Mitgliedsnummer nach Vereinsschema, nie wiederverwendet (FA-203).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Mitgliedsnummer
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid PersonId { get; set; }

    public int Nummer { get; set; }
}

/// <summary>Funktionen, die eine Person in einem Bereich haben kann (Rolle × Bereich, FA-102). Mehrere gleichzeitig (FA-209).</summary>
public enum Rolle
{
    Vorstand,
    [Description("Geschäftsführung")]
    Geschaeftsfuehrung,
    Kassenwart,

    /// <summary>Führt die Barkassen einer Abteilung oder Gruppe und sieht nur diese (FA-308).</summary>
    [Description("Kassenführung der Abteilung")]
    Kassenfuehrung,
    [Description("Kassenprüfung")]
    Kassenpruefung,
    Abteilungsleitung,
    Jugendleitung,
    [Description("Übungsleitung/Trainer")]
    Uebungsleitung,
    [Description("Inklusionsbeauftragte/r")]
    Inklusionsbeauftragte,
    [Description("Kinderschutzbeauftragte/r")]
    Kinderschutzbeauftragte,
    [Description("Gerätewart/Notenwart")]
    Geraetewart,
    [Description("Räume und Inventar (Facility Management)")]
    Objektbetreuung,
    [Description("Vereinsshop")]
    Shop,
    [Description("Sponsoring und Fundraising")]
    Sponsoring,
    Systemverwaltung,

    /// <summary>Mitglied eines Gremiums ohne besonderes Amt, z. B. Beisitz im Festausschuss (FA-230).</summary>
    [Description("Mitglied im Gremium")]
    Gremiumsmitglied,
}

[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId), nameof(EinheitId), nameof(Rolle))]
public class Funktion : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Guid EinheitId { get; set; }

    public Rolle Rolle { get; set; }
}
