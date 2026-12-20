using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>
/// Festgeschriebenes Jahr (FA-2204): In diesem und allen früheren Jahren wird nichts mehr gebucht, Stornos und Nachträge zählen zum laufenden Jahr.
/// Lässt sich nicht zurücknehmen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Jahresabschluss : Ereignissatz
{
    public int Jahr { get; set; }
}

/// <summary>Kassenprüfung eines Jahres. Solange sie läuft, dürfen die gewählten Prüferinnen und Prüfer dieses Jahr lesen (FA-2201); beendet mit dem Bericht.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Kassenpruefung : BeendbarerArbeitsdatensatz
{
    public int Jahr { get; set; }
}

/// <summary>Punkt der Prüfliste des Vereins (FA-2202). Der Text ändert sich nie, sonst änderten sich alte Prüfungen mit: beenden und neu anlegen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Pruefpunkt : BeendbarerArbeitsdatensatz
{
    public string Text { get; set; } = string.Empty;

    public int Reihenfolge { get; set; }
}

public enum Pruefurteil
{
    [Description("in Ordnung")]
    InOrdnung,
    [Description("beanstandet")]
    Beanstandet,
    [Description("trifft nicht zu")]
    NichtZutreffend,
}

/// <summary>Urteil zu einem Punkt der Prüfliste; fehlt die Zeile, ist er noch offen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Pruefergebnis : Arbeitsdatensatz
{
    public Guid KassenpruefungId { get; set; }

    public Guid PruefpunktId { get; set; }

    public Pruefurteil Urteil { get; set; }
}

/// <summary>Zufällig gezogene Buchungen (UC-2203). Mit dem Startwert lässt sich die Ziehung nachrechnen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Stichprobe : Ereignissatz
{
    public Guid KassenpruefungId { get; set; }

    public int Startwert { get; set; }
}

[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Stichprobenposition : Arbeitsdatensatz
{
    public Guid StichprobeId { get; set; }

    public Guid BuchungId { get; set; }

    /// <summary>Leer = noch nicht angesehen.</summary>
    public Pruefurteil? Urteil { get; set; }
}

/// <summary>Feststellung oder Rückfrage der Kassenprüfung, auf Wunsch zu einer Buchung (UC-2205); beendet = erledigt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Feststellung : BeendbarerArbeitsdatensatz
{
    public Guid KassenpruefungId { get; set; }

    public Guid? BuchungId { get; set; }

    public string Text { get; set; } = string.Empty;
}

[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Feststellungsantwort : Ereignissatz
{
    public Guid FeststellungId { get; set; }

    public string Text { get; set; } = string.Empty;
}

/// <summary>Prüfbericht für die Versammlung (FA-2206), höchstens einer je Prüfung. Die Datei wird nie neu erzeugt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Pruefbericht : Ereignissatz
{
    public Guid KassenpruefungId { get; set; }

    public bool EntlastungEmpfohlen { get; set; }

    public string? Bemerkung { get; set; }

    public byte[] Inhalt { get; set; } = [];
}

/// <summary>Die Kassenprüfung hat Zahlen des Jahres oder einen Beleg geöffnet (FA-2201); wer und wann steht im Vorgang.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Pruefzugriff : Ereignissatz
{
    public Guid KassenpruefungId { get; set; }

    /// <summary>Leer = Übersicht oder Liste der Buchungen.</summary>
    public Guid? BuchungsbelegId { get; set; }
}

/// <summary>Ab welchen Beträgen die Prüfregeln anschlagen; fehlt die Zeile, gilt <see cref="Pruefregeln.Vorgabe"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Pruefschwelle : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public long BarCent { get; set; }

    public long RundCent { get; set; }
}

public enum Auffaelligkeitsart
{
    [Description("Ausgabe ohne Beleg")]
    OhneBeleg,
    [Description("Storno")]
    Storno,
    [Description("hoher Barbetrag")]
    HoherBarbetrag,
    [Description("glatter Betrag")]
    GlatterBetrag,
    [Description("Lücke in den Buchungsnummern")]
    Nummernluecke,
}

/// <param name="Id">Buchung.</param>
/// <param name="Nummer">Fortlaufend über alle Jahre.</param>
/// <param name="BetragCent">Positiv = Einnahme.</param>
/// <param name="Bar">In einer Barkasse.</param>
/// <param name="Umbuchung">Zwischen Konto und Kasse.</param>
/// <param name="IstStorno">Hebt eine andere auf.</param>
/// <param name="Storniert">Wurde aufgehoben.</param>
/// <param name="HatBeleg">Mindestens ein Beleg.</param>
public sealed record Pruefbuchung(Guid Id, int Nummer, long BetragCent, bool Bar, bool Umbuchung, bool IstStorno, bool Storniert, bool HatBeleg);

/// <param name="Art">Regel, die angeschlagen hat.</param>
/// <param name="BuchungId">Leer bei einer Lücke.</param>
/// <param name="Nummer">Buchungsnummer, bei einer Lücke die erste fehlende.</param>
public sealed record Auffaelligkeit(Auffaelligkeitsart Art, Guid? BuchungId, int Nummer);

/// <summary>Feste Prüfregeln (FA-2203). Sie weisen nur hin; ob etwas falsch ist, entscheiden Menschen.</summary>
public static class Pruefregeln
{
    public static (long BarCent, long RundCent) Vorgabe => (50_000, 100_000);

    /// <param name="buchungen">Buchungen des Jahres.</param>
    /// <param name="fehlende">Nummern, die es in der ganzen Buchhaltung nicht gibt.</param>
    /// <param name="barCent">Barbeträge ab hier.</param>
    /// <param name="rundCent">Ausgaben in vollen Hundertern ab hier.</param>
    public static IReadOnlyList<Auffaelligkeit> Auswerten(IReadOnlyCollection<Pruefbuchung> buchungen, IEnumerable<int> fehlende, long barCent, long rundCent)
    {
        ArgumentNullException.ThrowIfNull(buchungen);
        return buchungen.SelectMany(b => Arten(b, barCent, rundCent).Select(a => new Auffaelligkeit(a, b.Id, b.Nummer)))
            .Concat(fehlende.Select(n => new Auffaelligkeit(Auffaelligkeitsart.Nummernluecke, null, n))).OrderBy(a => a.Art).ThenBy(a => a.Nummer).ToList();
    }

    private static IEnumerable<Auffaelligkeitsart> Arten(Pruefbuchung b, long barCent, long rundCent)
    {
        if (b.IstStorno)
        {
            yield return Auffaelligkeitsart.Storno;
        }

        if (b.Umbuchung || b.IstStorno || b.Storniert)
        {
            yield break;
        }

        if (b.BetragCent < 0 && !b.HatBeleg)
        {
            yield return Auffaelligkeitsart.OhneBeleg;
        }

        if (b.Bar && Math.Abs(b.BetragCent) >= barCent)
        {
            yield return Auffaelligkeitsart.HoherBarbetrag;
        }

        if (b.BetragCent <= -rundCent && b.BetragCent % 10_000 == 0)
        {
            yield return Auffaelligkeitsart.GlatterBetrag;
        }
    }

    /// <summary>Zieht Nummern so, dass dieselben Angaben immer dieselbe Stichprobe ergeben: die kleinsten SHA-256-Werte von „Startwert:Nummer“.</summary>
    public static IReadOnlyList<int> Ziehen(IEnumerable<int> nummern, int startwert, int anzahl)
    {
        ArgumentNullException.ThrowIfNull(nummern);
        return nummern.OrderBy(n => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{startwert}:{n}")))), StringComparer.Ordinal)
            .Take(anzahl).Order().ToList();
    }
}
