namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>
/// Unveränderliche Tatsache, die ein <see cref="Vorgang"/> festhält (Q-13). Zeitpunkt, handelnde Person, Kanal und Grund stehen nur im Vorgang,
/// nie als eigene Spalten.
/// </summary>
public abstract class Ereignissatz
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid VorgangId { get; set; }

    public Vorgang Vorgang { get; set; } = null!;

    /// <summary>Hängt die Zeile an den Vorgang.</summary>
    public void Durch(Vorgang vorgang)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        (Vorgang, VorgangId) = (vorgang, vorgang.Id);
    }
}

/// <summary>
/// Änderbarer Arbeitsstand (<see cref="Zeitlichkeitsart.Arbeitsdaten"/>): Anlage und letzte Änderung verweisen auf einen Vorgang. Die Datenbank
/// lehnt eine Änderung ohne neuen Vorgang ab (<c>Datenbank.SaveChanges</c>).
/// </summary>
public abstract class Arbeitsdatensatz
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid AngelegtDurchId { get; set; }

    public Vorgang AngelegtDurch { get; set; } = null!;

    public Guid? GeaendertDurchId { get; set; }

    public Vorgang? GeaendertDurch { get; set; }

    /// <summary>Neue Zeile: Anlage durch den Vorgang.</summary>
    public void AngelegtVon(Vorgang vorgang)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        (AngelegtDurch, AngelegtDurchId) = (vorgang, vorgang.Id);
    }

    /// <summary>Bestehende Zeile geändert: letzte Änderung durch den Vorgang.</summary>
    public void GeaendertVon(Vorgang vorgang)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        (GeaendertDurch, GeaendertDurchId) = (vorgang, vorgang.Id);
    }
}

/// <summary>Arbeitsdaten mit fachlichem Ende (widerrufen, abgemeldet, zurückgezogen, erledigt): ein einziges Muster für alle.</summary>
public abstract class BeendbarerArbeitsdatensatz : Arbeitsdatensatz
{
    public Guid? BeendetDurchId { get; set; }

    public Vorgang? BeendetDurch { get; set; }

    public bool Beendet => BeendetDurchId is not null;

    public void BeendetVon(Vorgang vorgang)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        (BeendetDurch, BeendetDurchId) = (vorgang, vorgang.Id);
    }
}
