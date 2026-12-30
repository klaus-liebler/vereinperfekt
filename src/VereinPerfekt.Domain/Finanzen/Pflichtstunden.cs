using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>
/// Regel zu Pflichtstunden (FA-1403), versioniert; gilt je Kalenderjahr, es zählt der Stand am 1. Januar. Ohne Regel gibt es keine Pflichtstunden.
/// Braucht eine Grundlage in Satzung oder Ordnung (⚑ prüfen).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Pflichtstundenregel : BitemporaleVersion
{
    /// <summary>Der Verein oder eine Abteilung bzw. Gruppe mit eigener Regel; für deren Mitglieder gilt dann diese statt der des Vereins.</summary>
    public Guid EinheitId { get; set; }

    /// <summary>Ersatzbetrag je fehlender Stunde; 0 = es wird nur gezählt.</summary>
    public long ErsatzCentJeStunde { get; set; }

    /// <summary>Was jemand im Haushalt zu viel geleistet hat, gleicht Fehlendes der anderen aus (FA-206).</summary>
    public bool FamilieGemeinsam { get; set; }
}

/// <summary>Stunden im Jahr ab einem Alter für einen Mitgliedsstatus, versioniert. Eine Stufe endet wie beim <see cref="Beitragssatz"/>, wo die nächste beginnt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(Status), nameof(AbAlter))]
public class Pflichtstundensatz : BitemporaleVersion
{
    public Guid EinheitId { get; set; }

    public Mitgliedsstatus Status { get; set; }

    public int AbAlter { get; set; }

    /// <summary>Im ganzen Jahr; 0 = ab diesem Alter keine mehr.</summary>
    public int Minuten { get; set; }
}

/// <summary>Bewusst nur zwei Gründe: Krankheit, Behinderung oder Notlage soll niemand eintragen müssen (Q-26).</summary>
public enum Befreiungsgrund
{
    [Description("Ehrenamt im Verein")]
    Ehrenamt,
    [Description("persönliche Gründe")]
    Persoenlich,
}

public enum Befreiungsart
{
    /// <summary>Jeder Monat, den die Befreiung berührt, zählt nicht zum Soll.</summary>
    [Description("Pflichtstunden")]
    Pflichtstunden,

    /// <summary>Termine an Tagen, an denen die Befreiung gilt, kosten nichts (FA-311).</summary>
    [Description("Beitrag je Termin")]
    Terminbeitrag,
}

/// <summary>Befreiung einer Person, je Art getrennt. Nur die Kasse sieht sie mit Grund.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(PersonId), nameof(Art))]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Befreiung : BitemporaleVersion
{
    public Guid PersonId { get; set; }

    public Befreiungsart Art { get; set; }

    public Befreiungsgrund Grundart { get; set; }
}

/// <summary>Geleistete Zeit ohne Helferschicht, z. B. Platzpflege. Beendet = gestrichen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Stundengutschrift : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    public DateOnly Datum { get; set; }

    public int Minuten { get; set; }

    public string Taetigkeit { get; set; } = string.Empty;
}

/// <param name="PersonId">Mitglied, oder jemand ohne Mitgliedschaft, der für die Familie hilft.</param>
/// <param name="Soll">Minuten im Jahr.</param>
/// <param name="Geleistet">Bestätigte Minuten.</param>
/// <param name="HaushaltId">Hauptwohnung, soweit die Regel in der Familie ausgleicht; ohne sie zählt jeder für sich.</param>
public sealed record Stundenstand(Guid PersonId, int Soll, int Geleistet, Guid? HaushaltId);

/// <summary>Was in einem Monat gilt: Stunden im ganzen Jahr und wessen Regel es ist.</summary>
public readonly record struct Monatssoll(int Jahresminuten, Guid EinheitId);

/// <summary>Rechnet Soll und Fehlendes, ohne Datenbank.</summary>
public static class Pflichtstundenrechner
{
    /// <summary>
    /// Welche Regel in einem Monat gilt: Wer zu einer Abteilung mit eigener Regel gehört, für den zählt sie statt der des Vereins, auch wenn sie weniger verlangt; bei mehreren die mit den
    /// meisten Stunden. Stunden zählen nie doppelt.
    /// </summary>
    /// <param name="regeln">Einheiten mit Regel und ihre Stufen; eine Regel ohne passende Stufe verlangt nichts.</param>
    /// <param name="verein">Die Einheit der Art „Verein“.</param>
    /// <param name="dabei">Mitgliedschaften des Monats.</param>
    /// <param name="alter">Alter am Stichtag.</param>
    public static Monatssoll? Monat(IReadOnlyDictionary<Guid, IReadOnlyList<Pflichtstundensatz>> regeln, Guid verein, IReadOnlyCollection<(Guid EinheitId, Mitgliedsstatus Status)> dabei, int alter)
    {
        ArgumentNullException.ThrowIfNull(dabei);
        if (dabei.All(d => d.EinheitId != verein))
        {
            return null;   // nur Mitglieder des Vereins haben Pflichten
        }

        var mitRegel = dabei.Where(d => regeln.ContainsKey(d.EinheitId)).ToList();
        var eigene = mitRegel.Where(d => d.EinheitId != verein).ToList();
        return (eigene.Count > 0 ? eigene : mitRegel).Select(d => (Monatssoll?)new Monatssoll(regeln[d.EinheitId].Where(s => s.Status == d.Status && s.AbAlter <= alter).MaxBy(s => s.AbAlter)?.Minuten ?? 0, d.EinheitId))
            .OrderByDescending(m => m!.Value.Jahresminuten).ThenBy(m => m!.Value.EinheitId).FirstOrDefault();
    }

    /// <summary>Soll in Minuten: je Monat ein Zwölftel; <c>null</c> = kein Mitglied, befreit oder ohne Regel. Abgerundet.</summary>
    public static int Soll(IEnumerable<Monatssoll?> monate) => monate.Sum(m => m?.Jahresminuten ?? 0) / 12;

    /// <summary>Ersatzbetrag je Stunde; galten im Jahr verschiedene Regeln, nach ihrem Anteil am Soll.</summary>
    public static decimal Satz(IEnumerable<Monatssoll?> monate, Func<Guid, long> centJeStunde)
    {
        var teile = monate.OfType<Monatssoll>().Where(m => m.Jahresminuten > 0).ToList();
        return teile.Count == 0 ? 0 : teile.Sum(m => (decimal)m.Jahresminuten * centJeStunde(m.EinheitId)) / teile.Sum(m => m.Jahresminuten);
    }

    /// <summary>Fehlende Minuten je Person, nach dem Ausgleich in der Familie. Reihenfolge der Ids, damit jede Rechnung gleich ausgeht.</summary>
    public static IReadOnlyDictionary<Guid, int> Fehlend(IEnumerable<Stundenstand> staende)
    {
        ArgumentNullException.ThrowIfNull(staende);
        var ergebnis = new Dictionary<Guid, int>();
        foreach (var gruppe in staende.GroupBy(s => s.HaushaltId ?? s.PersonId))
        {
            var uebrig = gruppe.Sum(s => Math.Max(0, s.Geleistet - s.Soll));
            foreach (var s in gruppe.OrderBy(s => s.PersonId))
            {
                var fehlt = Math.Max(0, s.Soll - s.Geleistet);
                var ausgleich = Math.Min(fehlt, uebrig);
                uebrig -= ausgleich;
                ergebnis[s.PersonId] = fehlt - ausgleich;
            }
        }

        return ergebnis;
    }

    public static long Ersatz(int minuten, decimal centJeStunde) => (long)Math.Round(minuten * centJeStunde / 60m, MidpointRounding.AwayFromZero);
}
