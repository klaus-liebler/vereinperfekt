using System.ComponentModel;
using System.Globalization;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Repertoire;

public enum Werkart
{
    Musik,
    Theater,
    Tanz,
    [Description("Vortrag")]
    Vortrag,
}

/// <summary>Was der Verein über den Schutz eingetragen hat; das Programm entscheidet das nie selbst.</summary>
public enum Werkschutz
{
    [Description("geschützt")]
    Geschuetzt,
    [Description("gemeinfrei")]
    Gemeinfrei,
    [Description("frei lizenziert (GEMA-frei)")]
    FreiLizenziert,
}

/// <summary>
/// Fassung eines Werks, die der Verein aufführt (FA-2701): Musikstück, Theaterstück, Choreografie oder Vortrag. Eine andere Bearbeitung ist ein eigenes
/// Werk. Beendet = ausgemustert; in alten Programmen bleibt es stehen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Werk : BeendbarerArbeitsdatensatz
{
    public Werkart Art { get; set; }

    public string Titel { get; set; } = string.Empty;

    public string? Untertitel { get; set; }

    public int? DauerSekunden { get; set; }

    /// <summary>1 (sehr leicht) bis 6 (sehr schwer); leer = nicht eingeschätzt.</summary>
    public int? Schwierigkeit { get; set; }

    /// <summary>Verlag.</summary>
    public Guid? OrganisationId { get; set; }

    public string? Verlagsnummer { get; set; }

    /// <summary>ISMN oder ISBN; welche von beiden, sagt die Nummer selbst.</summary>
    public string? Standardnummer { get; set; }

    public int? Erscheinungsjahr { get; set; }

    public string? Iswc { get; set; }

    public string? GemaWerknummer { get; set; }

    /// <summary>Datensatz im Katalog der DNB, aus dem die Angaben stammen.</summary>
    public string? Katalogkennung { get; set; }

    /// <summary>Leer = noch nicht geklärt.</summary>
    public Werkschutz? Schutz { get; set; }
}

/// <summary>Wer ein Werk geschaffen hat. Keine <see cref="Personen.Person"/>: keine Akte, keine Mitgliedschaft.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Urheber : Arbeitsdatensatz
{
    public string Nachname { get; set; } = string.Empty;

    /// <summary>Leer bei „Volksweise“ und Künstlernamen.</summary>
    public string? Vorname { get; set; }

    public string Anzeigename => Vorname is null ? Nachname : $"{Vorname} {Nachname}";
}

public enum Beitragsart
{
    Komposition,
    Bearbeitung,
    Text,
    [Description("Übersetzung")]
    Uebersetzung,
    Choreografie,
}

/// <summary>Beitrag eines Urhebers zu einem Werk (FA-2702). Beendet = war falsch eingetragen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Werkbeitrag : BeendbarerArbeitsdatensatz
{
    public Guid WerkId { get; set; }

    public Guid UrheberId { get; set; }

    public Beitragsart Art { get; set; }
}

/// <summary>Stimme, Rolle oder Position eines Werks (FA-2703). Beendet = gestrichen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Werkteil : BeendbarerArbeitsdatensatz
{
    public Guid WerkId { get; set; }

    /// <summary>„1. Trompete in B“, „Räuberhauptmann“.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Reihenfolge in der Partitur oder im Personenverzeichnis.</summary>
    public int Position { get; set; }

    /// <summary>Register oder Akt.</summary>
    public string? Gruppe { get; set; }

    /// <summary>Das Werk lässt sich auch ohne diesen Teil aufführen.</summary>
    public bool DarfFehlen { get; set; }
}

public enum Materialform
{
    Normal,
    [Description("Großdruck")]
    Grossdruck,
    Braille,
    [Description("Leichte Sprache")]
    LeichteSprache,
    [Description("zum Anhören")]
    ZumAnhoeren,
}

/// <summary>Ein Inventarstück gehört zu einem ganzen Werk oder zu einem Teil (FA-2704, FA-2717); ein Kostüm kann zu mehreren gehören. Beendet = gelöst.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Werkmaterial : BeendbarerArbeitsdatensatz
{
    public Guid InventarstueckId { get; set; }

    public Guid? WerkId { get; set; }

    public Guid? WerkteilId { get; set; }

    /// <summary>So viele Exemplare liegen vor, z. B. drei Blätter der 1. Klarinette.</summary>
    public int Anzahl { get; set; } = 1;

    public Materialform Form { get; set; }
}

/// <summary>
/// Einstudierung (FA-2706): Ein Posten der Gruppe übernimmt einen Teil des Werks. Wer den Posten besetzt, steht allein in <see cref="Termine.Besetzung"/>.
/// Beendet = nicht mehr so eingeteilt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Postenteil : BeendbarerArbeitsdatensatz
{
    public Guid BesetzungspostenId { get; set; }

    public Guid WerkteilId { get; set; }
}

/// <summary>Nicht das ganze Werk, im Sinne der Musikfolge für die GEMA (FA-2709).</summary>
public enum Ausschnitt
{
    [Description("nur ein sehr kurzer Ausschnitt (Fragment)")]
    Fragment,
    [Description("kurze Ausschnitte verschiedener Werke (Potpourri)")]
    Potpourri,
    [Description("Fragment und Potpourri")]
    Beides,
}

/// <summary>
/// Zeile der Programmfolge eines Konzerts oder einer Vorstellung (FA-2707): ein Werk oder ein freier Punkt (Pause, Begrüßung). Gespielt ist nur, was
/// bestätigt ist (FA-2708). Beendet = gestrichen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Programmfolge : BeendbarerArbeitsdatensatz
{
    public Guid ProgrammpunktId { get; set; }

    public int Position { get; set; }

    public Guid? WerkId { get; set; }

    /// <summary>Freier Punkt ohne Werk.</summary>
    public string? Titel { get; set; }

    /// <summary>Dauer des freien Punkts; beim Werk nur, wenn anders gespielt als am Werk angegeben (z. B. einzelne Sätze).</summary>
    public int? DauerSekunden { get; set; }

    /// <summary>Ensemble, wenn mehrere auftreten.</summary>
    public Guid? EinheitId { get; set; }

    /// <summary>Kam erst am Abend dazu; steht nicht im Programmheft und wird nicht dupliziert.</summary>
    public bool Zugabe { get; set; }

    /// <summary>Zahl der Musizierenden und Singenden bei diesem Werk (FA-2709).</summary>
    public int? Mitwirkende { get; set; }

    /// <summary>Tatsächlich gespielte Sätze eines mehrsätzigen Werks.</summary>
    public string? Saetze { get; set; }

    public Ausschnitt? Ausschnitt { get; set; }

    /// <summary>Vom Tonträger eingespielt statt live.</summary>
    public bool Tontraeger { get; set; }

    /// <summary>Der Tonträger ist veröffentlicht, in der Regel also im Handel erhältlich; nur beim Tonträger.</summary>
    public bool? ImHandel { get; set; }

    public Guid? BestaetigtDurchId { get; set; }

    public Vorgang? BestaetigtDurch { get; set; }
}

public static class Repertoireregeln
{
    public const int SchwierigkeitHoechstens = 6;

    /// <summary>Welche Beiträge eine Angabe brauchen, damit das Werk gemeldet werden kann (FA-2702).</summary>
    public static Beitragsart? Pflichtbeitrag(Werkart art) => art switch
    {
        Werkart.Musik => Beitragsart.Komposition,
        Werkart.Tanz => Beitragsart.Choreografie,
        _ => Beitragsart.Text,
    };

    /// <summary>Liest „3:45“, „1:15:00“, „4“ und „4,5 min“ (Minuten); <c>null</c> = nicht lesbar.</summary>
    public static int? DauerLesen(string? text)
    {
        var s = (text ?? "").Trim().ToLowerInvariant();
        s = new[] { "minuten", "min.", "min", "'" }.FirstOrDefault(s.EndsWith) is { } endung ? s[..^endung.Length].Trim() : s;
        var teile = s.Split(':');
        if (teile.Length is 2 or 3 && teile.All(t => t.Length is 1 or 2 or 3 && t.All(char.IsAsciiDigit)))
        {
            var z = teile.Select(t => int.Parse(t, CultureInfo.InvariantCulture)).ToList();
            return z.Skip(1).Any(t => t > 59) ? null : Gueltig(z.Aggregate(0, (summe, t) => (summe * 60) + t));
        }

        return decimal.TryParse(s.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var minuten) && minuten < 1440 ? Gueltig((int)Math.Round(minuten * 60)) : null;

        static int? Gueltig(int sekunden) => sekunden is > 0 and <= 86_400 ? sekunden : null;
    }

    /// <summary>„3:45“ oder „1:15:00“.</summary>
    public static string Dauer(int sekunden) => sekunden >= 3600
        ? $"{sekunden / 3600}:{sekunden / 60 % 60:00}:{sekunden % 60:00}" : $"{sekunden / 60}:{sekunden % 60:00}";
}
