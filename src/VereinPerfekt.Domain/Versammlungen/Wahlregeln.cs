using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Versammlungen;

/// <summary>Wer ein Amt hat und seit welcher Wahl. <paramref name="Endet"/> nur, wenn das Ende schon eingetragen ist.</summary>
public sealed record Amtsdauer(Rolle Rolle, Guid PersonId, DateOnly GewaehltAm, DateOnly? Endet = null);

/// <param name="Rolle">Amt, das zu wählen wäre.</param>
/// <param name="Plaetze">So viele Amtszeiten laufen aus oder so viele Plätze sind frei.</param>
/// <param name="Vorausgewaehlt">Sicher fällig; sonst nur ein Hinweis zum Ankreuzen.</param>
/// <param name="Grund">Warum das vorgeschlagen wird, ohne Namen.</param>
/// <param name="RegelFehlt">Die Amtszeit steht nicht in den Regeln aus der Satzung.</param>
public sealed record Wahlvorschlag(Rolle Rolle, int Plaetze, bool Vorausgewaehlt, string Grund, bool RegelFehlt = false);

/// <summary>
/// Welche Wahlen auf die Tagesordnung gehören (FA-1208). Grundlage sind Ämter und Amtszeiten im Programm; die Satzung geht vor (⚑ prüfen), deshalb sind
/// es immer Vorschläge.
/// </summary>
public static class Wahlregeln
{
    /// <summary>Endet eine Amtszeit kurz nach der Versammlung, wäre das Amt bis zur nächsten lange unbesetzt.</summary>
    private const int MonateVorgriff = 6;

    /// <summary>Ämter, die eine Versammlung besetzen kann: eine Abteilung nur ihre eigenen, damit niemand sich weitere Rechte wählt.</summary>
    public static IReadOnlyList<Rolle> Waehlbar(Einheitsart art) => art is Einheitsart.Verein or Einheitsart.Gremium
        ? [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Kassenwart, Rolle.Kassenpruefung, Rolle.Jugendleitung, Rolle.Inklusionsbeauftragte, Rolle.Kinderschutzbeauftragte, Rolle.Geraetewart]
        : [Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung, Rolle.Geraetewart];

    public static Satzungsregelart Amtszeit(Rolle rolle) => rolle switch
    {
        Rolle.Vorstand or Rolle.Kassenwart => Satzungsregelart.AmtszeitVorstand,
        Rolle.Kassenpruefung => Satzungsregelart.AmtszeitKassenpruefung,
        _ => Satzungsregelart.AmtszeitWeitereAemter,
    };

    /// <summary>Vorschläge in der Reihenfolge von <see cref="Waehlbar"/>. Übungsleitungen werden beauftragt, nicht gewählt.</summary>
    /// <param name="art">Verein oder Abteilung.</param>
    /// <param name="versammlung">Tag der Versammlung.</param>
    /// <param name="inhaber">Alle, die am Tag der Versammlung ein Amt haben; mehrere Zeilen je Person zählen einmal.</param>
    /// <param name="regeln">Regeln aus der Satzung.</param>
    public static IReadOnlyList<Wahlvorschlag> Vorschlaege(Einheitsart art, DateOnly versammlung, IReadOnlyCollection<Amtsdauer> inhaber, Satzungsregeln regeln)
    {
        ArgumentNullException.ThrowIfNull(regeln);
        return art == Einheitsart.Gremium ? [] : Waehlbar(art).Where(r => r != Rolle.Uebungsleitung).Select(r => Vorschlag(r, versammlung, inhaber.Where(i => i.Rolle == r).ToList(), regeln[Amtszeit(r)])).OfType<Wahlvorschlag>().ToList();
    }

    private static Wahlvorschlag? Vorschlag(Rolle rolle, DateOnly versammlung, List<Amtsdauer> inhaber, Regelwert amtszeit)
    {
        // Ohne diese Ämter ist der Verein (bzw. die Abteilung) nicht vollständig besetzt; die übrigen gibt es nicht überall.
        var noetig = rolle is Rolle.Vorstand or Rolle.Kassenwart or Rolle.Kassenpruefung or Rolle.Abteilungsleitung;
        if (inhaber.Count == 0)
        {
            return noetig ? new(rolle, rolle == Rolle.Kassenpruefung ? 2 : 1, true, "Das Amt ist nicht besetzt.") : null;
        }

        var enden = inhaber.GroupBy(i => i.PersonId).Select(g => (Ende: g.Select(i => i.Endet ?? (amtszeit.Wert > 0 ? i.GewaehltAm.AddYears(amtszeit.Wert) : (DateOnly?)null)).Max(), Gewaehlt: g.Max(i => i.GewaehltAm))).ToList();
        if (enden.All(e => e.Ende is null))
        {
            return new(rolle, enden.Count, false, $"Zuletzt gewählt {Tag(enden.Min(e => e.Gewaehlt))}. Wie lange die Amtszeit dauert, ist nicht eingetragen.", true);
        }

        var faellig = enden.Where(e => e.Ende <= versammlung.AddMonths(MonateVorgriff)).ToList();
        if (faellig.Count > 0)
        {
            var frueh = faellig.MinBy(e => e.Ende);
            return new(rolle, faellig.Count, true, $"Zuletzt gewählt {Tag(frueh.Gewaehlt)}, Amtszeit bis {frueh.Ende:dd.MM.yyyy}.");
        }

        var spaeter = enden.Where(e => e.Ende <= versammlung.AddMonths(12)).ToList();
        return spaeter.Count == 0 ? null : new(rolle, spaeter.Count, false, $"Amtszeit bis {spaeter.Min(e => e.Ende):dd.MM.yyyy}, vielleicht erst nach der nächsten Versammlung.");
    }

    private static string Tag(DateOnly tag) => $"am {tag:dd.MM.yyyy}";
}
