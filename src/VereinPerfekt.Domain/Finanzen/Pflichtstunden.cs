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
    /// <summary>Die Einheit der Art „Verein“.</summary>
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
/// <param name="HaushaltId">Hauptwohnung; ohne sie zählt jeder für sich.</param>
public sealed record Stundenstand(Guid PersonId, int Soll, int Geleistet, Guid? HaushaltId);

/// <summary>Rechnet Soll und Fehlendes, ohne Datenbank.</summary>
public static class Pflichtstundenrechner
{
    /// <summary>Soll in Minuten: je Monat ein Zwölftel des Satzes, der für den Status gilt; <c>null</c> = kein Mitglied oder befreit. Abgerundet.</summary>
    public static int Soll(IReadOnlyCollection<Pflichtstundensatz> saetze, IReadOnlyCollection<Mitgliedsstatus?> monate, int alter)
    {
        ArgumentNullException.ThrowIfNull(monate);
        return monate.OfType<Mitgliedsstatus>()
            .Sum(status => saetze.Where(s => s.Status == status && s.AbAlter <= alter).MaxBy(s => s.AbAlter)?.Minuten ?? 0) / 12;
    }

    /// <summary>Fehlende Minuten je Person, nach dem Ausgleich in der Familie. Reihenfolge der Ids, damit jede Rechnung gleich ausgeht.</summary>
    public static IReadOnlyDictionary<Guid, int> Fehlend(IEnumerable<Stundenstand> staende, bool familieGemeinsam)
    {
        ArgumentNullException.ThrowIfNull(staende);
        var ergebnis = new Dictionary<Guid, int>();
        foreach (var gruppe in staende.GroupBy(s => familieGemeinsam ? s.HaushaltId ?? s.PersonId : s.PersonId))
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

    public static long Ersatz(int minuten, long centJeStunde) => (long)Math.Round(minuten * centJeStunde / 60m, MidpointRounding.AwayFromZero);
}
