using System.ComponentModel;

namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>Was jemand nachweisen kann: für eine Schicht (FA-1401) oder als Übungsleitung (FA-1904).</summary>
public enum Qualifikation
{
    [Description("Hygienebelehrung")]
    Hygienebelehrung,
    [Description("Einweisung Kasse")]
    Kasse,
    [Description("Einweisung Jugendschutz")]
    Jugendschutz,
    [Description("Erste Hilfe")]
    ErsteHilfe,
    [Description("Jugendleitercard (Juleica)")]
    Juleica,
    [Description("Übungsleiter/in oder Trainer/in C")]
    LizenzC,
    [Description("Übungsleiter/in oder Trainer/in B")]
    LizenzB,
    [Description("Trainer/in A")]
    LizenzA,
    [Description("Dirigierabschluss")]
    Dirigieren,
}

/// <summary>Nachweis einer Person, z. B. Hygienebelehrung oder Trainerlizenz, mit Gültigkeit (⚑ prüfen: Fristen der Auffrischung).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId), nameof(Qualifikation))]
public class Qualifikationsnachweis : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Qualifikation Qualifikation { get; set; }
}
