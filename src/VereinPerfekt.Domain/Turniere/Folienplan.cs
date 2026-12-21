using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Turniere;

/// <summary>
/// Hinweisfolie für Monitore (UC-903, FA-903): Essensstände, Fundsachen, Siegerehrung, Sponsoren. Sichtbar im Zeitraum; „Ausblenden“
/// setzt das Ende auf jetzt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Hinweisfolie : Arbeitsdatensatz
{
    public Guid TurnierId { get; set; }

    public string Titel { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    /// <summary>Ort auf dem Gelände, z. B. „Eingang Halle“ (Lageplan folgt).</summary>
    public string? Ort { get; set; }

    public int Reihenfolge { get; set; }

    public DateTimeOffset? SichtbarAb { get; set; }

    public DateTimeOffset? SichtbarBis { get; set; }

    public bool Sichtbar(DateTimeOffset jetzt) => (SichtbarAb is null || SichtbarAb <= jetzt) && (SichtbarBis is null || jetzt < SichtbarBis);
}

public enum Folienart
{
    Tabellen,
    [Description("Jetzt und als Nächstes")]
    AlsNaechstes,
    [Description("Letzte Ergebnisse")]
    LetzteErgebnisse,
    Endrunde,
    [Description("Hinweisfolien (je eine Folie)")]
    Hinweise,

    /// <summary>Beim Turnier Gefundenes (UC-2005); erscheint nur, wenn etwas zu zeigen ist. Bewusst nicht in der Vorgabe.</summary>
    [Description("Fundsachen vom Turnier")]
    Fundsachen,

    /// <summary>Logos der Sponsoren, denen das vertraglich zusteht (UC-2404); erscheint nur, wenn es welche gibt.</summary>
    Sponsoren,

    /// <summary>Fundbüro, Menü, Antrag und Ruheraum mit QR-Code (FA-914).</summary>
    [Description("Service für Gäste (QR-Codes)")]
    Service,
}

public enum Folienbedingung
{
    Immer,
    [Description("nur während der Gruppenphase")]
    NurGruppenphase,
    [Description("nur in der Endrunde")]
    NurEndrunde,
}

/// <summary>
/// Schritt im Folienplan (FA-902). Ohne <see cref="ZugangslinkId"/> gilt er für alle Monitore des Turniers, die keinen eigenen Plan
/// haben; mit Id nur für diesen Monitor.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Folienplanschritt : Arbeitsdatensatz
{
    public Guid TurnierId { get; set; }

    public Guid? ZugangslinkId { get; set; }

    public int Position { get; set; }

    public Folienart Art { get; set; }

    public int DauerSekunden { get; set; } = 10;

    public Folienbedingung Bedingung { get; set; }
}

/// <summary>Wie ein Inhalt neben dem Spielstand eines Feldmonitors Platz findet (FA-915).</summary>
public enum Formfaktor
{
    /// <summary>Kommt von unten, der Spielstand wird niedriger.</summary>
    Quer,

    /// <summary>Kommt von rechts, der Spielstand wird schmaler.</summary>
    Hoch,
}

/// <summary>Eine Folie, wie sie der Monitor zeigt.</summary>
public sealed record Folie(Folienart Art, int DauerSekunden, int? HinweisIndex = null);

/// <summary>Planung der Monitorfolien. Reine Funktionen.</summary>
public static class Folienplan
{
    /// <summary>Vorgabe, solange niemand einen Plan festlegt: Tabellen (Gruppenphase), Jetzt/Als Nächstes, Endrunde, Hinweise, Sponsoren, Service.</summary>
    public static IReadOnlyList<(Folienart Art, int Dauer, Folienbedingung Bedingung)> Vorgabe { get; } =
    [
        (Folienart.Tabellen, 12, Folienbedingung.NurGruppenphase),
        (Folienart.AlsNaechstes, 10, Folienbedingung.Immer),
        (Folienart.Endrunde, 12, Folienbedingung.NurEndrunde),
        (Folienart.Hinweise, 8, Folienbedingung.Immer),
        (Folienart.Sponsoren, 8, Folienbedingung.Immer),
        (Folienart.Service, 12, Folienbedingung.Immer),
    ];

    /// <summary>So viele Sekunden gehört der Feldmonitor zwischen zwei Einschüben ganz dem Spielstand (FA-915).</summary>
    public const int PauseSekunden = 6;

    /// <summary>Listen und Tabellen sind schmal und hoch, Logos, QR-Codes und kurze Sätze breit.</summary>
    public static Formfaktor Format(Folienart art) => art is Folienart.Tabellen or Folienart.Endrunde or Folienart.Fundsachen ? Formfaktor.Hoch : Formfaktor.Quer;

    /// <summary>
    /// Folienfolge für den aktuellen Stand: Bedingungen prüfen, Hinweise in je eine Folie auflösen. Bleibt nichts übrig, zeigt der
    /// Monitor „Jetzt und als Nächstes“.
    /// </summary>
    public static IReadOnlyList<Folie> Folgen(IReadOnlyList<(Folienart Art, int Dauer, Folienbedingung Bedingung)> plan, Turnierphase phase,
        int hinweise, bool fundsachen = false, bool sponsoren = false, bool service = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var folgen = new List<Folie>();
        foreach (var (art, dauer, bedingung) in plan)
        {
            var passt = bedingung switch
            {
                Folienbedingung.NurGruppenphase => phase == Turnierphase.Gruppenphase,
                Folienbedingung.NurEndrunde => phase is Turnierphase.Endrunde or Turnierphase.Beendet,
                _ => true,
            };
            if (!passt || (art == Folienart.Fundsachen && !fundsachen) || (art == Folienart.Sponsoren && !sponsoren) || (art == Folienart.Service && !service))
            {
                continue;
            }

            var d = Math.Clamp(dauer, 3, 300);
            if (art == Folienart.Hinweise)
            {
                folgen.AddRange(Enumerable.Range(0, hinweise).Select(i => new Folie(art, d, i)));
            }
            else
            {
                folgen.Add(new Folie(art, d));
            }
        }

        return folgen.Count > 0 ? folgen : [new Folie(Folienart.AlsNaechstes, 10)];
    }
}
