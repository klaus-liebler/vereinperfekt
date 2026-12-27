using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CorePerfect.Tabellen;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Repertoire;

namespace VereinPerfekt.Application.Repertoire;

public enum Notenfeld
{
    [Description("nicht übernehmen")]
    Ignorieren,
    Titel,
    Untertitel,
    Komponist,
    Bearbeiter,
    [Description("Text von")]
    Textdichter,
    [Description("Übersetzung von")]
    Uebersetzer,
    Verlag,
    [Description("Bestellnummer beim Verlag")]
    Verlagsnummer,
    [Description("ISMN oder ISBN")]
    Standardnummer,
    [Description("Erscheinungsjahr")]
    Jahr,
    Dauer,
    [Description("Schwierigkeit (1 bis 6)")]
    Schwierigkeit,
    [Description("ISWC")]
    Iswc,
    [Description("GEMA-Werknummer")]
    Gema,
    [Description("Archivnummer oder Platz")]
    Lagerplatz,
}

/// <summary>Deutet eine Zeile der Notenliste. Nur ein fehlender Titel ist ein Fehler; Unlesbares bleibt mit Hinweis weg.</summary>
internal static partial class Notenliste
{
    /// <summary>Übliche Überschriften, je Feld die eindeutigste zuerst. ⚑ mit echten Notenlisten ergänzen.</summary>
    public static readonly IReadOnlyDictionary<Notenfeld, string[]> Bezeichnungen = new Dictionary<Notenfeld, string[]>
    {
        [Notenfeld.Titel] = ["Titel", "Stück", "Musikstück", "Werk", "Werktitel", "Name", "Bezeichnung", "Title"],
        [Notenfeld.Untertitel] = ["Untertitel", "Fassung", "Zusatz", "Gattung"],
        [Notenfeld.Komponist] = ["Komponist", "Komponist/in", "Komponistin", "Komponisten", "Komposition", "Musik", "Composer"],
        [Notenfeld.Bearbeiter] = ["Bearbeiter", "Bearbeiter/in", "Bearbeitung", "Arrangeur", "Arrangement", "Arr.", "Bearb.", "Arranger"],
        [Notenfeld.Textdichter] = ["Textdichter", "Text", "Text von", "Autor", "Autor/in", "Autorin", "Verfasser", "Librettist"],
        [Notenfeld.Uebersetzer] = ["Übersetzer", "Übersetzer/in", "Übersetzung"],
        [Notenfeld.Verlag] = ["Verlag", "Musikverlag", "Theaterverlag", "Publisher"],
        [Notenfeld.Verlagsnummer] = ["Verlagsnummer", "Verlagsnr", "Bestellnummer", "Bestellnr", "Artikelnummer"],
        [Notenfeld.Standardnummer] = ["ISMN", "ISBN", "ISMN/ISBN"],
        [Notenfeld.Jahr] = ["Erscheinungsjahr", "Jahr", "erschienen"],
        [Notenfeld.Dauer] = ["Dauer", "Spieldauer", "Länge", "Spielzeit", "Zeit", "Minuten"],
        [Notenfeld.Schwierigkeit] = ["Schwierigkeit", "Schwierigkeitsgrad", "Grad", "Stufe", "Grade"],
        [Notenfeld.Iswc] = ["ISWC"],
        [Notenfeld.Gema] = ["GEMA-Werknummer", "GEMA-Nummer", "GEMA-Nr", "GEMA"],
        [Notenfeld.Lagerplatz] = ["Archivnummer", "Archivnr", "Archiv-Nr", "Lagerplatz", "Standort", "Schrank", "Mappe", "Mappennummer", "Nr", "Nummer"],
    };

    public static (Werkangaben Angaben, string? Lagerplatz, List<string> Fehler, List<string> Hinweise) Zeile(IReadOnlyList<Notenfeld> felder, Tabellenzeile zeile, Werkart art, bool excel, int jahrHoechstens)
    {
        var (fehler, hinweise) = (new List<string>(), new List<string>());
        var titel = Wert(Notenfeld.Titel, 200);
        if (titel is null)
        {
            fehler.Add("Der Titel fehlt.");
        }

        var beitraege = new[] { (Notenfeld.Komponist, Beitragsart.Komposition), (Notenfeld.Bearbeiter, Beitragsart.Bearbeitung), (Notenfeld.Textdichter, Beitragsart.Text), (Notenfeld.Uebersetzer, Beitragsart.Uebersetzung) }
            .SelectMany(x => Namen(Roh(x.Item1)).Select(n => new Beitragsangabe(x.Item2, n.Nachname, n.Vorname))).Distinct().ToList();
        if (beitraege.Any(b => b.Nachname!.Length > 100 || b.Vorname?.Length > 100))
        {
            hinweise.Add("Ein Name ist zu lang und bleibt weg.");
            beitraege.RemoveAll(b => b.Nachname!.Length > 100 || b.Vorname?.Length > 100);
        }

        return (new(art, titel, Wert(Notenfeld.Untertitel, 200), Dauer(), Schwierigkeit(), Wert(Notenfeld.Verlag, 200), Wert(Notenfeld.Verlagsnummer, 60), Wert(Notenfeld.Standardnummer, 40), Jahr(),
            Wert(Notenfeld.Iswc, 40), Wert(Notenfeld.Gema, 40), null, beitraege), Wert(Notenfeld.Lagerplatz, 200), fehler, hinweise);

        string Roh(Notenfeld feld)
        {
            var i = felder.ToList().IndexOf(feld);
            return i < 0 ? "" : zeile.Werte[i];
        }

        string? Wert(Notenfeld feld, int hoechstens)
        {
            var roh = Roh(feld);
            if (roh.Length > hoechstens)
            {
                hinweise.Add($"„{roh[..20]}…“ ist zu lang und wird gekürzt.");
                roh = roh[..hoechstens];
            }

            return WerkDienst.Kurz(roh, hoechstens);
        }

        int? Dauer()
        {
            var roh = Roh(Notenfeld.Dauer);
            // Wer in Excel 3:45 eintippt, meint Minuten, bekommt aber Stunden
            if (excel && art is Werkart.Musik or Werkart.Tanz && Stunden().Match(roh) is { Success: true } m && m.Groups[1].Value != "00")
            {
                roh = $"{m.Groups[1].Value}:{m.Groups[2].Value}";
                hinweise.Add($"Dauer als {roh} Minuten gelesen.");
            }

            var dauer = Repertoireregeln.DauerLesen(roh);
            if (dauer is null && roh.Length > 0)
            {
                hinweise.Add($"Die Dauer „{roh}“ ist nicht lesbar und bleibt leer.");
            }

            return dauer;
        }

        int? Schwierigkeit()
        {
            var roh = Roh(Notenfeld.Schwierigkeit);
            var stufe = decimal.TryParse(roh.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s) && s is >= 1 and <= Repertoireregeln.SchwierigkeitHoechstens ? (int?)Math.Round(s, MidpointRounding.AwayFromZero) : null;
            if (stufe is null && roh.Length > 0)
            {
                hinweise.Add($"Die Schwierigkeit „{roh}“ ist keine Stufe von 1 bis {Repertoireregeln.SchwierigkeitHoechstens} und bleibt leer.");
            }

            return stufe;
        }

        int? Jahr()
        {
            var roh = Roh(Notenfeld.Jahr);
            var jahr = int.TryParse(roh, NumberStyles.None, CultureInfo.InvariantCulture, out var j) && j >= 1000 && j <= jahrHoechstens ? (int?)j : null;
            if (jahr is null && roh.Length > 0)
            {
                hinweise.Add($"Das Jahr „{roh}“ ist nicht lesbar und bleibt leer.");
            }

            return jahr;
        }
    }

    /// <summary>„Teike, Carl; arr. Hans Muster (1910–1980) / Volksweise“: mehrere Namen, Vor- oder Nachname zuerst, ohne Lebensdaten.</summary>
    internal static IEnumerable<(string Nachname, string? Vorname)> Namen(string text) => Trenner().Split(Klammern().Replace(text, " "))
        .Select(n => Vorsatz().Replace(n.Trim(), "").Trim()).Where(n => n.Any(char.IsLetter)).Select(Importdeutung.Trennen)
        .Select(n => n.Nachname.Length > 0 ? (n.Nachname, n.Vorname.Length > 0 ? n.Vorname : null) : (n.Vorname, (string?)null)).Distinct();

    [GeneratedRegex(@"\s*[/;&\n]\s*|\s+und\s+|\s+u\.\s+")]
    private static partial Regex Trenner();

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Klammern();

    [GeneratedRegex(@"^(arr|bearb|musik|text|komp)(\.|:)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Vorsatz();

    [GeneratedRegex(@"^(\d{2}):(\d{2}):00$")]
    private static partial Regex Stunden();
}
