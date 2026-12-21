using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Turniere;

public enum Ablaufart
{
    Anpfiff,
    Unterbrechung,
    Fortsetzung,

    /// <summary>Entsteht mit dem ersten Endstand.</summary>
    Abpfiff,

    /// <summary>Aus Versehen angepfiffen: Das Spiel gilt wieder als nicht begonnen.</summary>
    Ruecknahme,
}

/// <summary>
/// Was auf dem Feld wirklich geschah (UC-812, FA-816). Die Zeit im <see cref="Spiel"/> ist nur der Plan; Spielzeit, „läuft“ und Verzug ergeben sich hieraus.
/// Wer es gemeldet hat und wann es auf dem Server ankam, steht im <see cref="Vorgang"/>.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Spielablauf : Ereignissatz
{
    public Guid SpielId { get; set; }

    public Ablaufart Art { get; set; }

    /// <summary>Tatsächlicher Zeitpunkt; ohne Netz früher als der Vorgang.</summary>
    public DateTimeOffset Geschehen { get; set; }
}

/// <summary>Berechneter Verlauf eines Spiels.</summary>
/// <param name="Angepfiffen">Tatsächlicher Beginn.</param>
/// <param name="Beendet">Tatsächliches Ende.</param>
/// <param name="LaeuftSeit">Seit wann die Uhr ohne Unterbrechung läuft; leer = sie steht.</param>
/// <param name="Bisher">Spielzeit bis zum letzten Anhalten.</param>
public sealed record Spielverlauf(DateTimeOffset? Angepfiffen, DateTimeOffset? Beendet, DateTimeOffset? LaeuftSeit, TimeSpan Bisher)
{
    public static Spielverlauf Leer { get; } = new(null, null, null, TimeSpan.Zero);

    public bool Unterbrochen => Angepfiffen is not null && Beendet is null && LaeuftSeit is null;

    public TimeSpan Spielzeit(DateTimeOffset jetzt) => Bisher + (LaeuftSeit is { } seit && jetzt > seit ? jetzt - seit : TimeSpan.Zero);

    /// <summary>„7:42“.</summary>
    public string Uhr(DateTimeOffset jetzt)
    {
        var z = Spielzeit(jetzt);
        return $"{(int)z.TotalMinutes}:{z.Seconds:00}";
    }

    public static Spielverlauf Berechnen(IEnumerable<(Ablaufart Art, DateTimeOffset Geschehen)> ereignisse)
    {
        ArgumentNullException.ThrowIfNull(ereignisse);
        return ereignisse.Aggregate(Leer, (v, e) => e.Art switch
        {
            Ablaufart.Anpfiff when v.Angepfiffen is null => new(e.Geschehen, null, e.Geschehen, TimeSpan.Zero),
            Ablaufart.Unterbrechung when v.LaeuftSeit is not null => v with { LaeuftSeit = null, Bisher = v.Spielzeit(e.Geschehen) },
            Ablaufart.Fortsetzung when v.Unterbrochen => v with { LaeuftSeit = e.Geschehen },
            Ablaufart.Abpfiff when v is { Angepfiffen: not null, Beendet: null } => v with { LaeuftSeit = null, Bisher = v.Spielzeit(e.Geschehen), Beendet = e.Geschehen },
            Ablaufart.Ruecknahme when v.Beendet is null => Leer,
            _ => v,
        });
    }
}

public sealed record Feldspiel(Guid Id, DateTimeOffset Plan, bool Gespielt, Spielverlauf Verlauf);

/// <summary>Voraussichtlicher Beginn der nächsten Spiele, wenn ein Feld hinter dem Plan liegt (FA-816). Nur Anzeige: Der Plan bleibt, wie er ist.</summary>
public static class Spielverzug
{
    /// <summary>Kleinere Abweichungen bleiben still.</summary>
    private static readonly TimeSpan Ab = TimeSpan.FromMinutes(3);

    /// <summary>Liegt das Feld weiter zurück, wird gar nicht gespielt; eine Vorhersage wäre geraten.</summary>
    private static readonly TimeSpan Bis = TimeSpan.FromHours(3);

    private static readonly long Raster = TimeSpan.FromMinutes(5).Ticks;

    /// <param name="spiele">Alle Spiele eines Felds.</param>
    /// <param name="dauer">Spieldauer.</param>
    /// <param name="wechsel">Wechselzeit zwischen zwei Spielen.</param>
    /// <param name="jetzt">Jetzt.</param>
    /// <returns>Je verspätetem Spiel der voraussichtliche Beginn, auf fünf Minuten aufgerundet.</returns>
    public static IReadOnlyDictionary<Guid, DateTimeOffset> Berechnen(IEnumerable<Feldspiel> spiele, TimeSpan dauer, TimeSpan wechsel, DateTimeOffset jetzt)
    {
        ArgumentNullException.ThrowIfNull(spiele);
        var liste = spiele.OrderBy(s => s.Plan).ToList();
        var ergebnis = new Dictionary<Guid, DateTimeOffset>();
        var frei = jetzt;
        if (liste.FirstOrDefault(s => !s.Gespielt && s.Verlauf.Angepfiffen is not null) is { } laufend)
        {
            var rest = dauer - laufend.Verlauf.Spielzeit(jetzt);
            frei = jetzt + (rest > TimeSpan.Zero ? rest : TimeSpan.Zero) + wechsel;
        }
        else if (liste.Max(s => s.Verlauf.Beendet) is { } ende && ende + wechsel > jetzt)
        {
            frei = ende + wechsel;
        }

        foreach (var s in liste.Where(s => !s.Gespielt && s.Verlauf.Angepfiffen is null))
        {
            var beginn = s.Plan > frei ? s.Plan : frei;
            var spaet = beginn - s.Plan;
            if (spaet > Bis)
            {
                break;
            }

            if (spaet >= Ab)
            {
                ergebnis[s.Id] = new DateTimeOffset((beginn.Ticks + Raster - 1) / Raster * Raster, beginn.Offset);
            }

            frei = beginn + dauer + wechsel;
        }

        return ergebnis;
    }
}
