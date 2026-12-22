using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Verein;

/// <summary>Anschrift des eigenen Vereins für Briefkopf und Bescheinigungen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Vereinsanschrift : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public string Strasse { get; set; } = string.Empty;

    public string Postleitzahl { get; set; } = string.Empty;

    public string Ort { get; set; } = string.Empty;
}

/// <summary>Texte, die der Verein selbst formulieren kann; neue Arten kommen hier dazu.</summary>
public enum Textvorlagenart
{
    Spendendank,

    /// <summary>Beliebig viele, je mit Namen (FA-227).</summary>
    Rundschreiben,
}

/// <summary>Eigener Text des Vereins mit Platzhaltern in geschweiften Klammern. Fehlt eine Zeile, gilt die Vorgabe im Fachdienst.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(Art), nameof(Name))]
public class Textvorlage : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public Textvorlagenart Art { get; set; }

    /// <summary>Name der Vorlage bei Arten mit mehreren (Rundschreiben); sonst leer.</summary>
    public string Name { get; set; } = string.Empty;

    public string Betreff { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}
