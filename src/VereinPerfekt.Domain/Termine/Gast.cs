using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

/// <summary>
/// Jemand ohne Mitgliedschaft, der bei einer Gruppe mitmacht: aus einem Mitgliedsantrag mit Wunsch „erst Probetraining“ (UC-206) oder spontan mit Namen,
/// genau eins von beiden. Name und Telefon eines Antrags bleiben dort und werden nicht kopiert. Wird mit dem letzten Besuch gelöscht.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Gast : Arbeitsdatensatz
{
    public Guid EinheitId { get; set; }

    public Guid? MitgliedsantragId { get; set; }

    public string? Name { get; set; }

    /// <summary>Freiwillig, für den Notfall.</summary>
    public string? Telefon { get; set; }
}

/// <summary>Ein Gast war bei einem Termin. Zählt in keiner Quote und für keinen Beitrag.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Gastbesuch : Arbeitsdatensatz
{
    public Guid GruppenterminId { get; set; }

    public Guid GastId { get; set; }
}
