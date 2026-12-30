using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Repertoire;

/// <summary>
/// Erlaubnis des Verlags, ein Werk aufzuführen, mit ihren Bedingungen (FA-2711). Welche Vorstellungen sie deckt, wird gerechnet (<see cref="Rechteregeln.Decken"/>). Der Stand ist der jüngste
/// <see cref="Rechteschritt"/>, ohne Schritt: benötigt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Auffuehrungsrecht : BeendbarerArbeitsdatensatz
{
    public Guid WerkId { get; set; }

    /// <summary>Vertragspartner; steht hier auch, wenn es der Verlag des Werks ist, denn der kann später wechseln, der Vertrag nicht.</summary>
    public Guid? OrganisationId { get; set; }

    /// <summary>Erster erlaubter Tag; leer = offen.</summary>
    public DateOnly? Von { get; set; }

    /// <summary>Letzter erlaubter Tag, einschließlich; leer = offen.</summary>
    public DateOnly? Bis { get; set; }

    /// <summary>Leer = beliebig viele.</summary>
    public int? HoechstensVorstellungen { get; set; }

    /// <summary>Anteil an den Bruttoeinnahmen in Prozent.</summary>
    public decimal? Abgabesatz { get; set; }

    /// <summary>Mindestens so viel je Vorstellung.</summary>
    public int? MindestbetragCent { get; set; }

    public string? Vertragsnummer { get; set; }

    /// <summary>Unterschriebener Vertrag in der Ablage; wer ihn öffnen darf, entscheidet weiter die Ablage.</summary>
    public Guid? DateiId { get; set; }
}

public enum Rechtestand
{
    [Description("benötigt")]
    Benoetigt,
    [Description("angefragt")]
    Angefragt,
    [Description("erteilt")]
    Erteilt,
    [Description("abgelehnt")]
    Abgelehnt,
    [Description("abgerechnet")]
    Abgerechnet,
}

/// <summary>Schritt im Ablauf eines Aufführungsrechts; die Bemerkung steht als Grund im Vorgang.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Rechteschritt : Ereignissatz
{
    public Guid AuffuehrungsrechtId { get; set; }

    public Rechtestand Nach { get; set; }

    /// <summary>Tag der Anfrage, des Vertrags usw.; kann vor dem Eintrag liegen.</summary>
    public DateOnly Am { get; set; }
}

/// <summary>Eine Aufführung des Werks auf einem Programm.</summary>
public sealed record Vorstellung(Guid ProgrammpunktId, DateOnly Datum, TimeOnly? Beginn);

/// <param name="RechtId">Das deckende Recht oder <c>null</c>.</param>
/// <param name="Grund">Warum nichts deckt.</param>
public sealed record Deckung(Vorstellung Vorstellung, Guid? RechtId, string? Grund);

public static class Rechteregeln
{
    /// <summary>
    /// Ein Theaterstück braucht die Erlaubnis des Verlags, solange der Verein es nicht als gemeinfrei oder frei lizenziert eingetragen hat. Musik meldet man der GEMA; braucht ein anderes Werk doch ein
    /// Recht (Musical, Choreografie), trägt der Verein es ein, und ab dann wird geprüft. ⚑
    /// </summary>
    public static bool Benoetigt(Werk werk, bool eingetragen)
    {
        ArgumentNullException.ThrowIfNull(werk);
        return eingetragen || (werk.Art == Werkart.Theater && (werk.Schutz ?? Werkschutz.Geschuetzt) == Werkschutz.Geschuetzt);
    }

    public static bool Gilt(Rechtestand stand) => stand is Rechtestand.Erteilt or Rechtestand.Abgerechnet;

    /// <summary>Welche Schritte als Nächstes möglich sind; zurück geht es bei einem Irrtum.</summary>
    public static IReadOnlyList<Rechtestand> Naechste(Rechtestand stand) => stand switch
    {
        Rechtestand.Benoetigt => [Rechtestand.Angefragt, Rechtestand.Erteilt],
        Rechtestand.Angefragt => [Rechtestand.Erteilt, Rechtestand.Abgelehnt, Rechtestand.Benoetigt],
        Rechtestand.Erteilt => [Rechtestand.Abgerechnet, Rechtestand.Angefragt],
        Rechtestand.Abgelehnt => [Rechtestand.Angefragt],
        _ => [Rechtestand.Erteilt],
    };

    /// <summary>Verteilt die Vorstellungen der Reihe nach auf die Rechte; reicht die Zahl nicht, bleiben die letzten ungedeckt.</summary>
    public static IReadOnlyList<Deckung> Decken(IReadOnlyList<(Auffuehrungsrecht Recht, Rechtestand Stand)> rechte, IEnumerable<Vorstellung> vorstellungen)
    {
        ArgumentNullException.ThrowIfNull(rechte);
        var gueltig = rechte.Where(r => Gilt(r.Stand)).Select(r => r.Recht).OrderBy(r => r.Bis ?? DateOnly.MaxValue).ThenBy(r => r.Id).ToList();
        var verbraucht = gueltig.ToDictionary(r => r.Id, _ => 0);
        return vorstellungen.OrderBy(v => v.Datum).ThenBy(v => v.Beginn).ThenBy(v => v.ProgrammpunktId).Select(v =>
        {
            var amTag = gueltig.Where(r => (r.Von is null || r.Von <= v.Datum) && (r.Bis is null || v.Datum <= r.Bis)).ToList();
            if (amTag.FirstOrDefault(r => r.HoechstensVorstellungen is not { } n || verbraucht[r.Id] < n) is { } recht)
            {
                verbraucht[recht.Id]++;
                return new Deckung(v, recht.Id, null);
            }

            return new Deckung(v, null, amTag.Count > 0 ? "die erlaubte Zahl der Vorstellungen ist überschritten" : gueltig.Count > 0 ? "liegt außerhalb des erlaubten Zeitraums"
                : rechte.Any(r => r.Stand == Rechtestand.Angefragt) ? "das Aufführungsrecht ist angefragt, aber noch nicht erteilt"
                : rechte.Any(r => r.Stand == Rechtestand.Abgelehnt) ? "das Aufführungsrecht ist abgelehnt" : "es gibt noch kein Aufführungsrecht");
        }).ToList();
    }

    /// <summary>Abgabe für eine Vorstellung: Anteil an den Einnahmen, mindestens der Mindestbetrag. <c>null</c>, wenn beides nicht vereinbart ist.</summary>
    public static long? Abgabe(decimal? satz, int? mindestCent, long bruttoCent) =>
        satz is null && mindestCent is null ? null : Math.Max(mindestCent ?? 0, (long)Math.Round(bruttoCent * (satz ?? 0) / 100m, MidpointRounding.AwayFromZero));
}
