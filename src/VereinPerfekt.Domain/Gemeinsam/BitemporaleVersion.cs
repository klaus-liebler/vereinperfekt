namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>
/// Eine Version mit zwei Zeitachsen (wie VhsPerfekt und SchulPerfekt FK-00):
/// <list type="bullet">
/// <item><b>Gültigkeit</b> (fachlich, in Tagen): <see cref="GueltigVon"/> inklusive bis <see cref="GueltigBis"/> exklusive, <c>null</c> = offen.</item>
/// <item><b>Wissen</b> (System): ab dem Zeitpunkt des erfassenden Vorgangs bis zum Zeitpunkt des ersetzenden Vorgangs.</item>
/// </list>
/// Versionen werden nie geändert oder gelöscht, nur ersetzt (<see cref="ErsetztDurchId"/>). Änderungen laufen über <see cref="Zeitachse"/>.
/// </summary>
public abstract class BitemporaleVersion
{
    public Guid Id { get; set; } = Ids.Neu();

    public DateOnly GueltigVon { get; set; }

    public DateOnly? GueltigBis { get; set; }

    public Guid ErfasstDurchId { get; set; }

    public Vorgang ErfasstDurch { get; set; } = null!;

    public Guid? ErsetztDurchId { get; set; }

    public Vorgang? ErsetztDurch { get; set; }

    public Erfassungsart Erfassungsart { get; set; }

    public bool IstAktuell => ErsetztDurchId is null;

    public bool GiltAm(DateOnly tag) => GueltigVon <= tag && (GueltigBis is null || tag < GueltigBis);

    /// <summary>Überschneidet sich die Gültigkeit mit [von, bis)?</summary>
    public bool Ueberschneidet(DateOnly von, DateOnly? bis) =>
        (bis is null || GueltigVon < bis) && (GueltigBis is null || von < GueltigBis);

    /// <summary>Flache Kopie mit neuer Id, ohne Wissenszeit (für Abgrenzungen und Rücknahmen).</summary>
    public BitemporaleVersion KopieOhneWissen()
    {
        var kopie = (BitemporaleVersion)MemberwiseClone();
        kopie.Id = Ids.Neu();
        kopie.ErfasstDurch = null!;
        kopie.ErfasstDurchId = Guid.Empty;
        kopie.ErsetztDurch = null;
        kopie.ErsetztDurchId = null;
        return kopie;
    }
}
