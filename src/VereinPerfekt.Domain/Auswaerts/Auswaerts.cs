using System.ComponentModel;
using System.Globalization;
using System.Text;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Auswaerts;

/// <summary>
/// Einladung eines anderen Vereins zu dessen Turnier (Modul 10, UC-1001): Die Übungsleitung stellt sie für ihre Mannschaft ein und leitet sie
/// an die Eltern weiter; die Eltern sagen je Kind zu oder ab.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Auswaertsturnier
{
    public Guid Id { get; set; } = Ids.Neu();

    /// <summary>Eingeladene Mannschaft bzw. Gruppe; ihre Mitglieder werden gefragt.</summary>
    public Guid EinheitId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Einladender Verein.</summary>
    public string Veranstalter { get; set; } = string.Empty;

    public string Ort { get; set; } = string.Empty;

    public DateOnly Datum { get; set; }

    public TimeOnly? Beginn { get; set; }

    /// <summary>Treffpunkt und Zeit zur Abfahrt, z. B. „Vereinsheim 8:15 Uhr“.</summary>
    public string? Treffpunkt { get; set; }

    /// <summary>Bis wann Eltern zu- oder absagen sollen; danach ändert nur noch die Übungsleitung.</summary>
    public DateTimeOffset? RueckmeldungBis { get; set; }

    /// <summary>Text der Einladung bzw. Hinweise der Übungsleitung (Kosten, Ausrüstung …).</summary>
    public string? Hinweis { get; set; }

    /// <summary>Wie der einladende Verein die Meldung erwartet (Link zum Meldeportal, Mailadresse, Formular).</summary>
    public string? Meldeweg { get; set; }

    public DateTimeOffset AngelegtAm { get; set; }

    public Guid? HandelndePersonId { get; set; }

    /// <summary>Wann die Einladung zuletzt an die Eltern ging (leer = noch nicht weitergeleitet).</summary>
    public DateTimeOffset? WeitergeleitetAm { get; set; }
}

public enum Antwort
{
    [Description("kommt mit")]
    Zusage,
    [Description("kommt nicht mit")]
    Absage,
}

/// <summary>Zu- oder Absage für ein Kind (Ereignis; die letzte gilt). Eltern mit Befugnis „An- und Abmeldung“, Volljährige selbst oder die Übungsleitung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Auswaertsrueckmeldung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid AuswaertsturnierId { get; set; }

    /// <summary>Das Kind bzw. die Spielerin oder der Spieler.</summary>
    public Guid KindId { get; set; }

    public Antwort Antwort { get; set; }

    /// <summary>Hinweis für die Übungsleitung (z. B. „erst ab 11 Uhr“, Unterstützungsbedarf).</summary>
    public string? Bemerkung { get; set; }

    public DateTimeOffset Zeitpunkt { get; set; }

    public Guid? HandelndePersonId { get; set; }
}

/// <summary>Anpassung des Kaders durch die Übungsleitung (UC-1002): jemanden trotz Zusage herausnehmen oder ohne Zusage bzw. als Betreuer aufnehmen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Kaderanpassung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid AuswaertsturnierId { get; set; }

    public Guid PersonId { get; set; }

    public bool ImKader { get; set; }

    public Kaderrolle Rolle { get; set; }

    /// <summary>Nur wenn der einladende Verein sie verlangt.</summary>
    public int? Rueckennummer { get; set; }

    public string? Position { get; set; }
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

/// <summary>Mitfahrgelegenheit (UC-1003): freie Plätze, Kindersitze, Rollstuhlplatz (UC-609).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Fahrangebot
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid AuswaertsturnierId { get; set; }

    public Guid FahrendePersonId { get; set; }

    public Fahrtrichtung Richtung { get; set; }

    /// <summary>Freie Plätze ohne Fahrerin bzw. Fahrer.</summary>
    public int Plaetze { get; set; }

    public int Kindersitze { get; set; }

    public bool Rollstuhlplatz { get; set; }

    public string? Abfahrt { get; set; }

    public DateTimeOffset AngebotenAm { get; set; }
}

/// <summary>Gesuch einer Mitfahrgelegenheit für ein Kind, ggf. mit Begleitperson, Kindersitz oder Rollstuhl.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Mitfahrgesuch
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid AuswaertsturnierId { get; set; }

    public Guid KindId { get; set; }

    public Fahrtrichtung Richtung { get; set; }

    /// <summary>Benötigte Plätze (Kind plus Begleitperson).</summary>
    public int Plaetze { get; set; } = 1;

    public bool Kindersitz { get; set; }

    public bool Rollstuhl { get; set; }

    public Guid? HandelndePersonId { get; set; }

    public DateTimeOffset GesuchtAm { get; set; }
}

/// <summary>Bestätigte Zuordnung Gesuch → Angebot (ein Angebot je Gesuch; FA-1002: nie überbucht).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Mitfahrt
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid FahrangebotId { get; set; }

    public Guid MitfahrgesuchId { get; set; }

    public DateTimeOffset BestaetigtAm { get; set; }

    public Guid? HandelndePersonId { get; set; }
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
        foreach (var g in offen.OrderByDescending(g => g.Rollstuhl).ThenByDescending(g => g.Kindersitz).ThenByDescending(g => g.Plaetze).ThenBy(g => g.GesuchtAm)
                     .ThenBy(g => g.Id))
        {
            var ziel = angebote.Where(a => Passt(a, g, belegung[a.Id]).Erlaubt)
                .OrderBy(a => Frei(a, belegung[a.Id]).Plaetze).ThenBy(a => a.AngebotenAm).ThenBy(a => a.Id).FirstOrDefault();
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
    public static (IReadOnlyList<Kadermitglied> Gelesen, IReadOnlyList<string> Fehler) Einlesen(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var gelesen = new List<Kadermitglied>();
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

            gelesen.Add(new Kadermitglied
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
