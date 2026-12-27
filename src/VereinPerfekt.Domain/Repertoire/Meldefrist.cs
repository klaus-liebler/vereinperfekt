using System.ComponentModel;
using CorePerfect.Kalender;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Repertoire;

/// <summary>Was vor oder nach einer Aufführung bei anderen zu erledigen ist, jeweils mit eigener Frist (FA-2710).</summary>
public enum Meldeart
{
    [Description("Veranstaltung bei der GEMA anmelden")]
    Veranstaltung,
    [Description("Musikfolge bei der GEMA einreichen")]
    Musikfolge,
    [Description("Aufführungsrecht beim Verlag anfragen")]
    Auffuehrungsrecht,
}

/// <summary>
/// Vom Verein eingetragene Frist für eine Meldung. Fehlt eine Zeile, gilt die Vorgabe (<see cref="Fristenplan.Vorgabe"/>). Bezug ist der Tag der Aufführung, beim Aufführungsrecht die
/// erste Probe. Der Tag selbst wird immer gerechnet, nie gespeichert.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(Art))]
public class Meldefrist : BitemporaleVersion
{
    public Meldeart Art { get; set; }

    /// <summary>Tage nach dem Bezugstag, negativ = davor.</summary>
    public int Tage { get; set; }

    public bool Arbeitstage { get; set; }
}

/// <param name="Tage">Tage nach dem Bezugstag, negativ = davor.</param>
/// <param name="Eingetragen">Vom Verein eingetragen, nicht nur Vorgabe.</param>
public sealed record Fristregel(int Tage, bool Arbeitstage, bool Eingetragen)
{
    /// <summary>„6 Wochen“ bleiben 42 Tage: „21 Arbeitstage danach“, „14 Tage vorher“.</summary>
    public string Text => Tage == 0 ? "am Tag selbst" : $"{Math.Abs(Tage)} {(Arbeitstage ? "Arbeitstag" : "Tag")}{(Math.Abs(Tage) == 1 ? "" : "e")} {(Tage < 0 ? "vorher" : "danach")}";
}

/// <summary>Rechnet Fristen aus den Regeln des Vereins; es zählt die Regel, die am Bezugstag gilt.</summary>
/// <param name="regeln">Alle nicht ersetzten Versionen.</param>
/// <param name="land">Für die Feiertage.</param>
public sealed class Fristenplan(IReadOnlyList<Meldefrist> regeln, Bundesland? land)
{
    public const int HoechstensTage = 365;

    /// <summary>
    /// Übliche Werte, ⚑ prüfen (Stand der Recherche in Modul 27): Musikfolge spätestens 21 Arbeitstage nach dem Konzert (die strengere der beiden bekannten Fristen), Anfrage beim Verlag sechs Wochen vor der
    /// ersten Probe. Für die Anmeldung der Veranstaltung ist keine feste Zahl belegt; drei Wochen vorher lässt Zeit für Rückfragen.
    /// </summary>
    public static Fristregel Vorgabe(Meldeart art) => art switch
    {
        Meldeart.Veranstaltung => new(-21, false, false),
        Meldeart.Musikfolge => new(21, true, false),
        _ => new(-42, false, false),
    };

    public Fristregel Regel(Meldeart art, DateOnly am) => regeln.FirstOrDefault(r => r.Art == art && r.GiltAm(am)) is { } r ? new(r.Tage, r.Arbeitstage, true) : Vorgabe(art);

    public DateOnly Tag(Meldeart art, DateOnly bezug)
    {
        var r = Regel(art, bezug);
        return r.Arbeitstage ? CorePerfect.Kalender.Arbeitstage.Verschieben(bezug, r.Tage, land) : bezug.AddDays(r.Tage);
    }
}

public enum Meldestand
{
    [Description("erledigt")]
    Erledigt,
    [Description("nicht nötig")]
    NichtNoetig,
    /// <summary>Der letzte Vermerk war ein Irrtum.</summary>
    [Description("offen")]
    Offen,
}

/// <summary>Leere Excel-Vorlage aus dem GEMA-Portal, vom Verein hochgeladen (FA-2709). Es gilt die jüngste.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Meldevorlage : Ereignissatz
{
    /// <summary>Wie sie in der Datei steht, z. B. „1.1“.</summary>
    public string Version { get; set; } = string.Empty;

    public byte[] Inhalt { get; set; } = [];
}

/// <summary>Vermerk, dass ein Konzert oder eine Vorstellung bei der GEMA gemeldet ist (FA-2709). Der jüngste je Art gilt; ohne Vermerk ist die Meldung offen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Musikmeldung : Ereignissatz
{
    public Guid ProgrammpunktId { get; set; }

    /// <summary>Nie <see cref="Meldeart.Auffuehrungsrecht"/>; dessen Stand steht am Aufführungsrecht.</summary>
    public Meldeart Art { get; set; }

    public Meldestand Stand { get; set; }

    /// <summary>Tag der Meldung, nur bei „erledigt“; kann vor dem Vermerk liegen.</summary>
    public DateOnly? Am { get; set; }

    /// <summary>Vorgangsnummer der GEMA.</summary>
    public string? Kennung { get; set; }
}
