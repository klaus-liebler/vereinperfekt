using System.ComponentModel;
using System.ComponentModel.DataAnnotations.Schema;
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

/// <summary>Name, Art, Einordnung und Bezeichnung der regelmäßigen Termine einer Einheit, versioniert (Umbenennung, Umgliederung ab Datum).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Einheitsangaben : BitemporaleVersion
{
    public Guid EinheitId { get; set; }

    public string Name { get; set; } = string.Empty;

    public Einheitsart Art { get; set; }

    /// <summary>Übergeordnete Einheit (Mannschaft → Abteilung → Verein); beim Verein selbst leer.</summary>
    public Guid? UebergeordneteEinheitId { get; set; }

    /// <summary>Welche Wörter hier passen: Sport, Musik, Theater, Partei (FA-237); <c>null</c> = wie in der übergeordneten Einheit. Beim Verein leer, dort sagt es die Grundart (<see cref="Vereinseinstellung.Art"/>).</summary>
    public Vereinsart? Praegung { get; set; }

    /// <summary>So heißen die regelmäßigen Termine hier, Einzahl (FA-235); <c>null</c> = nach der Prägung oder wie in der übergeordneten Einheit, dann auch Mehrzahl und Artikel.</summary>
    public string? Terminname { get; set; }

    public string? Terminmehrzahl { get; set; }

    public Wortartikel? Terminartikel { get; set; }

    /// <summary>Die drei Angaben zusammen; was ohne eigene gilt, sagt <see cref="Terminbegriffe"/>.</summary>
    [NotMapped]
    public Terminbegriff? Termin
    {
        get => this is { Terminname: { } einzahl, Terminmehrzahl: { } mehrzahl, Terminartikel: { } artikel } ? new(einzahl, mehrzahl, artikel) : null;
        set => (Terminname, Terminmehrzahl, Terminartikel) = (value?.Einzahl, value?.Mehrzahl, value?.Artikel);
    }

    /// <summary>Dieselben Angaben für eine neue Version, noch ohne Zeitraum.</summary>
    public Einheitsangaben Neu() => new()
    {
        EinheitId = EinheitId, Name = Name, Art = Art, UebergeordneteEinheitId = UebergeordneteEinheitId, Praegung = Praegung, Terminname = Terminname, Terminmehrzahl = Terminmehrzahl, Terminartikel = Terminartikel,
    };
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
