using System.ComponentModel;
using System.Globalization;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Formulare;

public enum Feldart
{
    [Description("Kurzer Text")]
    Text,
    [Description("Langer Text")]
    Langtext,
    [Description("Zahl")]
    Zahl,
    [Description("Datum")]
    Datum,
    [Description("Ja oder Nein")]
    JaNein,
    [Description("Eine Antwort aus einer Liste")]
    Auswahl,
    [Description("Mehrere Antworten aus einer Liste")]
    Mehrfach,
}

/// <summary>Wer ein Formular ausfüllen kann.</summary>
public enum Formularkreis
{
    [Description("Mitglieder der Gruppe")]
    Mitglieder,
    [Description("Mitglieder der Gruppe und alle mit dem Link")]
    MitgliederUndLink,
    [Description("Nur über den Link, ohne Anfrage an die Mitglieder")]
    NurLink,
}

/// <summary>
/// Freies Formular aus Bausteinen (FA-408), z. B. Trikotgröße oder Anmeldung zum Sommerfest. Gefragt ist eine Einheit wie bei der <see cref="Umfragen.Umfrage"/>;
/// mit <see cref="Code"/> kann zusätzlich jeder über einen Link antworten. Beendet = entfernt, geschlossen = niemand kann mehr antworten.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Formular : BeendbarerArbeitsdatensatz
{
    public Guid EinheitId { get; set; }

    public string Titel { get; set; } = string.Empty;

    public string? Bemerkung { get; set; }

    /// <summary>Letzter Tag zum Antworten.</summary>
    public DateOnly Frist { get; set; }

    public Formularkreis Kreis { get; set; }

    /// <summary>Adresse der öffentlichen Seite; leer = nur für die Einheit.</summary>
    public string? Code { get; set; }

    public Guid? GeschlossenDurchId { get; set; }

    public Vorgang? GeschlossenDurch { get; set; }

    /// <summary>Automatik hat am Vortag der Frist erinnert.</summary>
    public Guid? ErinnertDurchId { get; set; }

    public Vorgang? ErinnertDurch { get; set; }

    public bool Laeuft(DateOnly heute) => BeendetDurchId is null && GeschlossenDurchId is null && Frist >= heute;
}

/// <summary>Frage in einem Formular. Ändern geht nur, solange niemand geantwortet hat.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Formularfeld : Arbeitsdatensatz
{
    public Guid FormularId { get; set; }

    public int Reihenfolge { get; set; }

    public string Bezeichnung { get; set; } = string.Empty;

    public Feldart Art { get; set; }

    public bool Pflicht { get; set; }

    /// <summary>Wählbare Antworten, eine je Zeile; nur bei <see cref="Feldart.Auswahl"/> und <see cref="Feldart.Mehrfach"/>.</summary>
    public string? Auswahl { get; set; }
}

/// <summary>Ausgefülltes Formular eines Mitglieds, änderbar bis zur Frist; ohne Person kam es über die öffentliche Seite.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Formularantwort : Arbeitsdatensatz
{
    public Guid FormularId { get; set; }

    public Guid? PersonId { get; set; }
}

/// <summary>Angabe zu einer Frage; leer Gelassenes hat keine Zeile. Datum als JJJJ-MM-TT, Zahl mit Punkt, mehrere Antworten eine je Zeile.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Formularwert : Arbeitsdatensatz
{
    public Guid FormularantwortId { get; set; }

    public Guid FormularfeldId { get; set; }

    public string Wert { get; set; } = string.Empty;
}

/// <summary>Frage beim Anlegen und Ausfüllen; <paramref name="Id"/> ist beim Anlegen leer.</summary>
public sealed record Formularfrage(Guid Id, string Bezeichnung, Feldart Art, bool Pflicht, IReadOnlyList<string> Auswahl);

public static class Formularregeln
{
    public const int HoechstensFragen = 30, HoechstensAntworten = 30, HoechstlaengeFrage = 200, HoechstlaengeText = 200, HoechstlaengeLangtext = 2000, HoechstlaengeBemerkung = 2000;

    /// <summary>Mehr nimmt die öffentliche Seite je Formular nicht an.</summary>
    public const int HoechstensOeffentlich = 2000;

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static bool MitListe(Feldart art) => art is Feldart.Auswahl or Feldart.Mehrfach;

    /// <summary>Bereinigt die Fragen; wirft, wenn etwas fehlt.</summary>
    public static IReadOnlyList<Formularfrage> Pruefen(IReadOnlyList<Formularfrage> fragen)
    {
        ArgumentNullException.ThrowIfNull(fragen);
        var gut = fragen.Select(f => f with
        {
            Bezeichnung = f.Bezeichnung?.Trim() ?? string.Empty,
            Auswahl = MitListe(f.Art) ? f.Auswahl.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList() : [],
        }).Where(f => f.Bezeichnung.Length > 0).ToList();
        if (gut.Count is 0 or > HoechstensFragen || gut.Any(f => f.Bezeichnung.Length > HoechstlaengeFrage || !Enum.IsDefined(f.Art)))
        {
            throw new FachlicherFehler("FRAGEN_FEHLEN", $"Bitte 1 bis {HoechstensFragen} Fragen angeben.");
        }

        return gut.FirstOrDefault(f => MitListe(f.Art) && (f.Auswahl.Count is < 2 or > HoechstensAntworten || f.Auswahl.Any(a => a.Length > HoechstlaengeText))) is { } ohne
            ? throw new FachlicherFehler("LISTE_FEHLT", $"„{ohne.Bezeichnung}“: Bitte 2 bis {HoechstensAntworten} Antworten zur Auswahl angeben, eine je Zeile.")
            : gut;
    }

    /// <summary>Prüft eine Eingabe und bringt sie in die gespeicherte Form; <c>null</c> = nichts angegeben.</summary>
    public static string? Wert(Formularfrage frage, string? eingabe)
    {
        ArgumentNullException.ThrowIfNull(frage);
        var w = eingabe?.ReplaceLineEndings("\n").Trim() ?? string.Empty;
        if (w.Length == 0)
        {
            return frage.Pflicht ? throw Falsch(frage, "Bitte etwas angeben.") : null;
        }

        switch (frage.Art)
        {
            case Feldart.Datum:
                return DateOnly.TryParseExact(w, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var tag) && tag.Year is >= 1900 and <= 2200 ? w : throw Falsch(frage, "Bitte ein Datum angeben.");
            case Feldart.Zahl:
                return decimal.TryParse(w.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var zahl) && Math.Abs(zahl) < 1_000_000_000
                    ? zahl.ToString(CultureInfo.InvariantCulture) : throw Falsch(frage, "Bitte eine Zahl angeben.");
            case Feldart.JaNein:
                return w is "ja" or "nein" ? w : throw Falsch(frage, "Bitte Ja oder Nein wählen.");
            case Feldart.Auswahl or Feldart.Mehrfach:
                var gewaehlt = w.Split('\n').Distinct().ToList();
                return gewaehlt.All(frage.Auswahl.Contains) && (frage.Art == Feldart.Mehrfach || gewaehlt.Count == 1)
                    ? string.Join('\n', frage.Auswahl.Where(gewaehlt.Contains)) : throw Falsch(frage, "Bitte aus der Liste wählen.");
            default:
                var hoechstens = frage.Art == Feldart.Langtext ? HoechstlaengeLangtext : HoechstlaengeText;
                w = frage.Art == Feldart.Text ? w.Replace('\n', ' ') : w;
                return w.Length <= hoechstens ? w : throw Falsch(frage, $"Höchstens {hoechstens} Zeichen.");
        }
    }

    /// <summary>So steht eine gespeicherte Angabe in Tabelle und Ausgabe.</summary>
    public static string Anzeige(Feldart art, string? wert) => wert is null ? string.Empty : art switch
    {
        Feldart.Datum => DateOnly.ParseExact(wert, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dd.MM.yyyy", De),
        Feldart.Zahl => decimal.Parse(wert, CultureInfo.InvariantCulture).ToString("0.##########", De),
        Feldart.JaNein => wert == "ja" ? "Ja" : "Nein",
        Feldart.Mehrfach => wert.Replace("\n", ", ", StringComparison.Ordinal),
        _ => wert,
    };

    /// <summary>Kurzfassung aller Angaben zu einer Frage: Zahl je Antwort oder Summe; bei Text und Datum leer.</summary>
    public static string? Zusammenfassung(Formularfrage frage, IReadOnlyCollection<string> werte)
    {
        ArgumentNullException.ThrowIfNull(frage);
        ArgumentNullException.ThrowIfNull(werte);
        return werte.Count == 0 ? null : frage.Art switch
        {
            Feldart.Zahl => $"zusammen {werte.Sum(w => decimal.Parse(w, CultureInfo.InvariantCulture)).ToString("#,0.##", De)}",
            Feldart.JaNein => $"Ja {werte.Count(w => w == "ja")}, Nein {werte.Count(w => w == "nein")}",
            Feldart.Auswahl or Feldart.Mehrfach => string.Join(", ", frage.Auswahl.Select(a => $"{a} {werte.Count(w => w.Split('\n').Contains(a))}")),
            _ => null,
        };
    }

    private static FachlicherFehler Falsch(Formularfrage frage, string was) => new("ANGABE_FEHLT", $"„{frage.Bezeichnung}“: {was}");
}
