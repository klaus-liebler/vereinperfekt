using System.ComponentModel;
using System.Globalization;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Fremdergebnisse;

public enum Wertungsart
{
    [Description("DWZ (Schach)")]
    Dwz,
    [Description("Elo (Schach)")]
    Elo,
    [Description("TTR (Tischtennis)")]
    Ttr,
    [Description("Leistungsklasse (Tennis)")]
    Leistungsklasse,
}

/// <summary>
/// Wertungszahl eines Mitglieds zu einem Stand (UC-1103), von Hand eingetragen; eine Quelle der Verbände ist nicht angebunden (Nutzungsbedingungen). Jeder Stand ist eine Zeile, so entsteht der Verlauf.
/// Beendet = falsch eingetragen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Wertungszahl : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    public Wertungsart Art { get; set; }

    public decimal Wert { get; set; }

    /// <summary>Tag, zu dem der Verband die Zahl ausweist.</summary>
    public DateOnly Stand { get; set; }
}

public static class Wertungsregeln
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static (decimal Von, decimal Bis, int Stellen) Bereich(Wertungsart art) => art switch
    {
        Wertungsart.Leistungsklasse => (1, 25, 1),
        Wertungsart.Elo => (1000, 3000, 0),
        _ => (100, 3000, 0),
    };

    public static string Text(Wertungsart art, decimal wert) => wert.ToString(art == Wertungsart.Leistungsklasse ? "0.0" : "0", De);

    public static Freigabe Pruefen(Wertungsart art, decimal wert, DateOnly stand, DateOnly heute)
    {
        var (von, bis, stellen) = Bereich(art);
        return wert < von || wert > bis || decimal.Round(wert, stellen) != wert
            ? Freigabe.Nein("WERTUNGSZAHL", $"Bitte eine Zahl von {Text(art, von)} bis {Text(art, bis)} angeben.")
            : stand > heute || stand < heute.AddYears(-20) ? Freigabe.Nein("STAND", "Bitte den Tag angeben, von dem die Zahl stammt.") : Freigabe.Ja;
    }
}
