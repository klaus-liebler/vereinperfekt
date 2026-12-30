using System.ComponentModel;
using System.Globalization;
using System.Text;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Auswaerts;

/// <summary>
/// Teilnahme der eigenen Mannschaft an einem Turnier eines anderen Vereins (Modul 10, UC-1001): Programmpunkt einer fremden
/// <see cref="Veranstaltungen.Veranstaltung"/> (Name, Ort, Tag, einladender Verein und eingeladene Mannschaft stehen dort). Die Übungsleitung
/// stellt die Einladung ein und fragt die Mannschaft (<see cref="Termine.Einladung"/>); ob der Verein schon zugesagt hat, sagt der <see cref="Termine.Terminstand"/>.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Auswaertsteilnahme : Arbeitsdatensatz
{
    public Guid VeranstaltungId { get; set; }

    /// <summary>Treffpunkt und Zeit zur Abfahrt, z. B. „Vereinsheim 8:15 Uhr“.</summary>
    public string? Treffpunkt { get; set; }

    /// <summary>Text der Einladung bzw. Hinweise der Übungsleitung (Kosten, Ausrüstung …).</summary>
    public string? Hinweis { get; set; }

    /// <summary>Wie der einladende Verein die Meldung erwartet (Link zum Meldeportal, Mailadresse, Formular).</summary>
    public string? Meldeweg { get; set; }

    /// <summary>Die Mannschaft übernachtet auswärts; dafür brauchen Minderjährige eine Einwilligung (UC-1004).</summary>
    public bool Uebernachtung { get; set; }

    /// <summary>Am Vortag erinnert; nach dem Verlegen gilt es für den neuen Tag nicht mehr.</summary>
    public Guid? ErinnertDurchId { get; set; }

    public Vorgang? ErinnertDurch { get; set; }
}

/// <summary>Datei des einladenden Vereins, z. B. Ausschreibung oder Hallenplan (FA-1001). Unveränderlich; Löschen entfernt sie wirklich.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Ausschreibung : Ereignissatz
{
    public const int Hoechstzahl = 3;

    public Guid AuswaertsteilnahmeId { get; set; }

    public string Dateiname { get; set; } = string.Empty;

    public Dateiformat Format { get; set; }

    public byte[] Inhalt { get; set; } = [];
}

/// <summary>
/// Einwilligung der Eltern (UC-1004 ⚑ Wortlaut prüfen): ohne Veranstaltung in Mitfahrten im Privat-Pkw anderer, bis auf Widerruf; mit Veranstaltung in die Übernachtung dort.
/// Wer eingewilligt oder widerrufen hat, steht im Vorgang.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Fahrteinwilligung : BeendbarerArbeitsdatensatz
{
    /// <summary>Fassung der Texte, denen zugestimmt wird; bei jeder Änderung des Wortlauts anpassen.</summary>
    public const string AktuelleFassung = "2026-12";

    public const string Mitfahrttext = "Mein Kind darf zu Spielen und Turnieren im Privat-Pkw anderer Eltern oder der Übungsleitung mitfahren. Das gilt, bis ich es zurücknehme.";

    public const string Uebernachtungstext = "Mein Kind darf bei dieser Fahrt mit der Mannschaft übernachten; die Übungsleitung hat die Aufsicht.";

    public Guid KindId { get; set; }

    public Guid? VeranstaltungId { get; set; }

    public string Fassung { get; set; } = AktuelleFassung;
}

public enum Fahrtrichtung
{
    [Description("hin und zurück")]
    HinUndZurueck,
    [Description("nur hin")]
    Hin,
    [Description("nur zurück")]
    Zurueck,
}

/// <summary>
/// Mitfahrgelegenheit (UC-1003) zu einer Veranstaltung: freie Plätze, Kindersitze, Rollstuhlplatz (UC-609). Zurückziehen beendet das Angebot
/// und seine Mitfahrten.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Fahrangebot : BeendbarerArbeitsdatensatz
{
    public Guid VeranstaltungId { get; set; }

    public Guid FahrendePersonId { get; set; }

    public Fahrtrichtung Richtung { get; set; }

    /// <summary>Freie Plätze ohne Fahrerin bzw. Fahrer.</summary>
    public int Plaetze { get; set; }

    public int Kindersitze { get; set; }

    public bool Rollstuhlplatz { get; set; }

    public string? Abfahrt { get; set; }
}

/// <summary>Gesuch einer Mitfahrgelegenheit, ggf. mit Begleitperson, Kindersitz oder Rollstuhl. Zurückziehen beendet Gesuch und Mitfahrt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Mitfahrgesuch : BeendbarerArbeitsdatensatz
{
    public Guid VeranstaltungId { get; set; }

    public Guid MitfahrendePersonId { get; set; }

    public Fahrtrichtung Richtung { get; set; }

    /// <summary>Benötigte Plätze (Person plus Begleitperson).</summary>
    public int Plaetze { get; set; } = 1;

    public bool Kindersitz { get; set; }

    public bool Rollstuhl { get; set; }
}

/// <summary>Bestätigte Zuordnung Gesuch → Angebot (höchstens eine laufende je Gesuch; FA-1002: nie überbucht). Aufheben beendet sie.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Mitfahrt : BeendbarerArbeitsdatensatz
{
    public Guid FahrangebotId { get; set; }

    public Guid MitfahrgesuchId { get; set; }
}

/// <summary>Regeln der Mitfahrbörse: passt ein Gesuch noch in ein Angebot? Vorschlag deterministisch, Menschen bestätigen.</summary>
public static class Mitfahrboerse
{
    public static bool RichtungPasst(Fahrtrichtung angebot, Fahrtrichtung gesuch) =>
        angebot == Fahrtrichtung.HinUndZurueck || angebot == gesuch;

    /// <summary>Restkapazität eines Angebots nach den schon bestätigten Gesuchen.</summary>
    public static (int Plaetze, int Kindersitze, bool Rollstuhl) Frei(Fahrangebot a, IEnumerable<Mitfahrgesuch> zugeordnet)
    {
        ArgumentNullException.ThrowIfNull(a);
        var liste = zugeordnet.ToList();
        return (a.Plaetze - liste.Sum(g => g.Plaetze), a.Kindersitze - liste.Count(g => g.Kindersitz), a.Rollstuhlplatz && !liste.Any(g => g.Rollstuhl));
    }

    public static Freigabe Passt(Fahrangebot a, Mitfahrgesuch g, IEnumerable<Mitfahrgesuch> zugeordnet)
    {
        ArgumentNullException.ThrowIfNull(g);
        var frei = Frei(a, zugeordnet);
        if (!RichtungPasst(a.Richtung, g.Richtung))
        {
            return Freigabe.Nein("RICHTUNG", "Die Fahrtrichtung passt nicht.");
        }

        if (frei.Plaetze < g.Plaetze)
        {
            return Freigabe.Nein("VOLL", $"Nur noch {Math.Max(0, frei.Plaetze)} Platz/Plätze frei, gebraucht werden {g.Plaetze}.");
        }

        if (g.Kindersitz && frei.Kindersitze < 1)
        {
            return Freigabe.Nein("KINDERSITZ", "Kein Kindersitz mehr frei.");
        }

        return g.Rollstuhl && !frei.Rollstuhl ? Freigabe.Nein("ROLLSTUHL", "Kein Rollstuhlplatz frei.") : Freigabe.Ja;
    }

    /// <summary>
    /// Vorschlag für alle offenen Gesuche: schwierige zuerst (Rollstuhl, Kindersitz, mehr Plätze), jeweils in das passende Angebot mit den
    /// wenigsten freien Plätzen (füllt Autos auf). Bestätigt wird einzeln.
    /// </summary>
    public static IReadOnlyList<(Guid GesuchId, Guid AngebotId)> Vorschlag(IReadOnlyList<Fahrangebot> angebote, IReadOnlyList<Mitfahrgesuch> offen,
        IReadOnlyDictionary<Guid, List<Mitfahrgesuch>> zugeordnet)
    {
        ArgumentNullException.ThrowIfNull(angebote);
        ArgumentNullException.ThrowIfNull(offen);
        ArgumentNullException.ThrowIfNull(zugeordnet);
        var belegung = angebote.ToDictionary(a => a.Id, a => zugeordnet.TryGetValue(a.Id, out var l) ? new List<Mitfahrgesuch>(l) : []);
        var ergebnis = new List<(Guid, Guid)>();
        foreach (var g in offen.OrderByDescending(g => g.Rollstuhl).ThenByDescending(g => g.Kindersitz).ThenByDescending(g => g.Plaetze).ThenBy(g => g.AngelegtDurch.Zeitpunkt)
                     .ThenBy(g => g.Id))
        {
            var ziel = angebote.Where(a => Passt(a, g, belegung[a.Id]).Erlaubt)
                .OrderBy(a => Frei(a, belegung[a.Id]).Plaetze).ThenBy(a => a.AngelegtDurch.Zeitpunkt).ThenBy(a => a.Id).FirstOrDefault();
            if (ziel is not null)
            {
                belegung[ziel.Id].Add(g);
                ergebnis.Add((g.Id, ziel.Id));
            }
        }

        return ergebnis;
    }
}

/// <summary>Eine Zeile des Kaders für den Export.</summary>
public sealed record Kaderzeile(string Vorname, string Nachname, DateOnly? Geburtsdatum, Kaderrolle Rolle, int? Rueckennummer = null, string? Position = null);

public enum Kaderformat
{
    [Description("Tabelle (Excel, Online-Formulare; Tab-getrennt)")]
    Tabelle,
    [Description("CSV mit Semikolon")]
    Csv,
    [Description("Text für E-Mail")]
    Text,
    [Description("VereinPerfekt-Meldeportal (Einfügen)")]
    Meldeportal,
}

/// <summary>Kaderexport für die Meldung beim einladenden Verein (UC-1002). Rein deterministisch, ohne Kontaktdaten.</summary>
public static class Kaderexport
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static string Formatieren(IEnumerable<Kaderzeile> zeilen, Kaderformat format, bool geburtsdatumStattJahrgang, string? kopf = null)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        var vergleich = StringComparer.Create(De, false);
        var liste = zeilen.OrderBy(z => z.Rolle).ThenBy(z => z.Rueckennummer ?? int.MaxValue).ThenBy(z => z.Nachname, vergleich).ThenBy(z => z.Vorname, vergleich)
            .ToList();
        var mitNummer = liste.Any(z => z.Rueckennummer is not null);
        var mitPosition = liste.Any(z => !string.IsNullOrWhiteSpace(z.Position));
        string Geburt(Kaderzeile z) => z.Geburtsdatum is not { } d ? string.Empty : geburtsdatumStattJahrgang ? d.ToString("dd.MM.yyyy", De) : d.Year.ToString(De);
        string Rolle(Kaderrolle r) => r switch { Kaderrolle.Spieler => "Spieler/in", Kaderrolle.Betreuer => "Betreuer/in", _ => "Begleitperson" };
        IEnumerable<string> Spalten(Kaderzeile z, Func<string, string> f)
        {
            if (mitNummer)
            {
                yield return z.Rueckennummer?.ToString(De) ?? string.Empty;
            }

            yield return f(z.Nachname);
            yield return f(z.Vorname);
            yield return Geburt(z);
            if (mitPosition)
            {
                yield return f(z.Position ?? string.Empty);
            }

            yield return Rolle(z.Rolle);
        }

        var kopfzeile = (mitNummer ? new[] { "Nr." } : []).Concat(["Nachname", "Vorname", geburtsdatumStattJahrgang ? "Geburtsdatum" : "Jahrgang"])
            .Concat(mitPosition ? ["Position"] : []).Append("Rolle").ToList();
        var sb = new StringBuilder();
        switch (format)
        {
            case Kaderformat.Tabelle:
                sb.AppendLine(string.Join('\t', kopfzeile));
                foreach (var z in liste)
                {
                    sb.AppendLine(string.Join('\t', Spalten(z, Sauber)));
                }

                break;
            case Kaderformat.Csv:
                sb.AppendLine(string.Join(';', kopfzeile));
                foreach (var z in liste)
                {
                    sb.AppendLine(string.Join(';', Spalten(z, Csv)));
                }

                break;
            case Kaderformat.Meldeportal:
                foreach (var z in liste)
                {
                    sb.AppendLine($"{Csv($"{z.Vorname} {z.Nachname}")};{z.Rolle};{z.Geburtsdatum?.Year};{z.Rueckennummer};{Csv(z.Position ?? string.Empty)}");
                }

                break;
            default:
                if (!string.IsNullOrWhiteSpace(kopf))
                {
                    sb.AppendLine(kopf).AppendLine();
                }

                var nr = 0;
                foreach (var gruppe in liste.GroupBy(z => z.Rolle))
                {
                    sb.AppendLine(gruppe.Key == Kaderrolle.Spieler ? "Spielerinnen und Spieler:" : gruppe.Key == Kaderrolle.Betreuer ? "Betreuung:" : "Begleitpersonen:");
                    foreach (var z in gruppe)
                    {
                        var geb = Geburt(z);
                        var zusatz = string.Join(", ", new[] { geb, z.Position }.Where(x => !string.IsNullOrWhiteSpace(x)));
                        sb.AppendLine(gruppe.Key == Kaderrolle.Spieler
                            ? $"{(z.Rueckennummer is { } n ? $"#{n}" : mitNummer ? "–" : $"{++nr}.")} {z.Vorname} {z.Nachname}{(zusatz.Length > 0 ? $" ({zusatz})" : "")}"
                            : $"- {z.Vorname} {z.Nachname}");
                    }

                    sb.AppendLine();
                }

                break;
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    /// <summary>
    /// Liest eingefügte Zeilen im Meldeportal-Format „Name;Rolle;Jahrgang;Rückennummer;Position;Pass-Nr.“ (auch Tab-getrennt, alles nach dem Namen optional).
    /// Unlesbare Zeilen kommen mit Grund zurück.
    /// </summary>
    public static (IReadOnlyList<Kadereintrag> Gelesen, IReadOnlyList<string> Fehler) Einlesen(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var gelesen = new List<Kadereintrag>();
        var fehler = new List<string>();
        var nr = 0;
        foreach (var roh in text.Split('\n'))
        {
            nr++;
            var zeile = roh.Trim().TrimEnd('\r');
            if (zeile.Length == 0 || zeile.StartsWith("Name", StringComparison.OrdinalIgnoreCase) || zeile.StartsWith("Nachname", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var teile = zeile.Split(zeile.Contains('\t', StringComparison.Ordinal) ? '\t' : ';').Select(t => t.Trim().Trim('"')).ToArray();
            var name = teile[0];
            if (name.Length < 2)
            {
                fehler.Add($"Zeile {nr}: Name fehlt.");
                continue;
            }

            var rolle = Kaderrolle.Spieler;
            if (teile.Length > 1 && teile[1].Length > 0 && !Enum.TryParse(teile[1], true, out rolle))
            {
                rolle = teile[1].StartsWith("Betreu", StringComparison.OrdinalIgnoreCase) ? Kaderrolle.Betreuer
                    : teile[1].StartsWith("Begleit", StringComparison.OrdinalIgnoreCase) ? Kaderrolle.Begleitperson
                    : teile[1].StartsWith("Spiel", StringComparison.OrdinalIgnoreCase) ? Kaderrolle.Spieler
                    : (Kaderrolle)(-1);
                if ((int)rolle < 0)
                {
                    fehler.Add($"Zeile {nr}: Rolle „{teile[1]}“ unbekannt (Spieler, Betreuer, Begleitperson).");
                    continue;
                }
            }

            int? jahr = null;
            if (teile.Length > 2 && teile[2].Length > 0)
            {
                var j = teile[2].Length >= 4 ? teile[2][^4..] : teile[2];
                if (!int.TryParse(j, NumberStyles.None, De, out var wert) || wert is < 1900 or > 2100)
                {
                    fehler.Add($"Zeile {nr}: Geburtsjahr „{teile[2]}“ nicht lesbar.");
                    continue;
                }

                jahr = wert;
            }

            int? nummer = null;
            if (teile.Length > 3 && teile[3].Length > 0)
            {
                if (!int.TryParse(teile[3].TrimStart('#'), NumberStyles.None, De, out var n) || n > 999)
                {
                    fehler.Add($"Zeile {nr}: Rückennummer „{teile[3]}“ nicht lesbar.");
                    continue;
                }

                nummer = n;
            }

            gelesen.Add(new Kadereintrag
            {
                Name = name, Rolle = rolle, Geburtsjahr = jahr, Rueckennummer = nummer,
                Position = teile.Length > 4 && teile[4].Length > 0 ? teile[4] : null,
                Passnummer = teile.Length > 5 && teile[5].Length > 0 ? teile[5] : null,
            });
        }

        return (gelesen, fehler);
    }

    private static string Sauber(string s) => s.Replace('\t', ' ');

    private static string Csv(string s) => s.Contains(';', StringComparison.Ordinal) || s.Contains('"', StringComparison.Ordinal) ? $"\"{s.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : s;
}
