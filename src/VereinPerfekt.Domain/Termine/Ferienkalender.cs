using System.Globalization;
using System.Text;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

/// <summary>Ein Zeitraum aus einer Kalenderdatei; <paramref name="Bis"/> ist der letzte Tag, einschließlich.</summary>
public sealed record Ferienzeit(string Bezeichnung, DateOnly Von, DateOnly Bis);

/// <param name="Zeiten">Lesbare Zeiträume, nach Beginn geordnet, ohne Dubletten.</param>
/// <param name="Uebersprungen">Einträge, die nicht übernommen werden können, mit Grund.</param>
public sealed record Ferienkalenderinhalt(IReadOnlyList<Ferienzeit> Zeiten, IReadOnlyList<string> Uebersprungen);

/// <summary>
/// Liest Zeiträume aus einer hochgeladenen Kalenderdatei (iCalendar, RFC 5545), z. B. den Schulferien eines Bundeslands (FA-702). Es wird nur
/// gelesen, was in der Datei steht; verwiesene Adressen ruft niemand ab.
/// </summary>
public static class Ferienkalender
{
    public const int HoechstensBytes = 512 * 1024;

    public const int HoechstensEintraege = 500;

    public const int HoechstlaengeBezeichnung = 100;

    public static Ferienkalenderinhalt Lesen(byte[] datei)
    {
        ArgumentNullException.ThrowIfNull(datei);
        return datei.Length > HoechstensBytes
            ? throw new FachlicherFehler("DATEI_ZU_GROSS", $"Die Datei ist größer als {HoechstensBytes / 1024} KB. Bitte nur die Ferientermine hochladen.")
            : Lesen(Text(datei));
    }

    /// <summary>UTF-8 ist Vorschrift; ältere Dateien in Latin-1 kommen trotzdem vor.</summary>
    private static string Text(byte[] datei)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(datei);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(datei);
        }
    }

    public static Ferienkalenderinhalt Lesen(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var zeilen = text.TrimStart('\uFEFF').ReplaceLineEndings("\n")
            .Replace("\n ", "", StringComparison.Ordinal).Replace("\n\t", "", StringComparison.Ordinal).Split('\n');   // gefaltete Zeilen
        if (!zeilen.Any(z => z.Trim().Equals("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)))
        {
            throw new FachlicherFehler("KEINE_KALENDERDATEI", "Das ist keine Kalenderdatei (.ics).");
        }

        var (zeiten, uebersprungen) = (new List<Ferienzeit>(), new List<string>());
        Dictionary<string, (string Parameter, string Wert)>? eintrag = null;
        var tiefe = 0;   // in einem VEVENT dürfen weitere Blöcke stehen (VALARM), deren Angaben nicht zum Termin gehören
        var anzahl = 0;
        foreach (var zeile in zeilen)
        {
            var (name, parameter, wert) = Zerlegen(zeile);
            switch (name)
            {
                case "BEGIN" when eintrag is not null:
                    tiefe++;
                    break;
                case "BEGIN" when wert.Trim().Equals("VEVENT", StringComparison.OrdinalIgnoreCase):
                    (eintrag, tiefe) = (new(StringComparer.Ordinal), 0);
                    break;
                case "END" when eintrag is not null && tiefe > 0:
                    tiefe--;
                    break;
                case "END" when eintrag is not null:
                    if (++anzahl > HoechstensEintraege)
                    {
                        throw new FachlicherFehler("ZU_VIELE_EINTRAEGE", $"Die Datei enthält mehr als {HoechstensEintraege} Termine. Bitte nur die Ferientermine hochladen.");
                    }

                    Uebernehmen(eintrag, zeiten, uebersprungen);
                    eintrag = null;
                    break;
                default:
                    if (eintrag is not null && tiefe == 0 && name.Length > 0)
                    {
                        eintrag.TryAdd(name, (parameter, wert));
                    }

                    break;
            }
        }

        return new(zeiten.Distinct().OrderBy(z => z.Von).ThenBy(z => z.Bis).ThenBy(z => z.Bezeichnung, StringComparer.Ordinal).ToList(), uebersprungen);
    }

    private static void Uebernehmen(Dictionary<string, (string Parameter, string Wert)> e, List<Ferienzeit> zeiten, List<string> uebersprungen)
    {
        var titel = e.TryGetValue("SUMMARY", out var s) ? Klartext(s.Wert) : "";
        if (titel.Length == 0)
        {
            titel = "Ferien";
        }

        titel = titel.Length > HoechstlaengeBezeichnung ? titel[..HoechstlaengeBezeichnung].TrimEnd() : titel;
        if (e.TryGetValue("STATUS", out var status) && status.Wert.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (e.ContainsKey("RRULE") || e.ContainsKey("RDATE"))
        {
            uebersprungen.Add($"{titel}: wiederholter Termin");
        }
        else if (!e.TryGetValue("DTSTART", out var start) || Zeitpunkt(start) is not { } von)
        {
            uebersprungen.Add($"{titel}: Beginn nicht lesbar");
        }
        else if (Letzter(e, von) is not { } bis || bis < von.Tag || bis > von.Tag.AddDays(365))
        {
            uebersprungen.Add($"{titel}: Ende nicht lesbar");
        }
        else
        {
            zeiten.Add(new(titel, von.Tag, bis));
        }
    }

    /// <summary>Letzter Tag: Das Ende einer Kalenderdatei zählt selbst nicht mehr mit (ganztägig oder Mitternacht).</summary>
    private static DateOnly? Letzter(Dictionary<string, (string Parameter, string Wert)> e, (DateOnly Tag, TimeOnly? Uhr) von)
    {
        if (e.TryGetValue("DTEND", out var ende))
        {
            return Zeitpunkt(ende) is not { } bis ? null
                : bis.Tag > von.Tag && (bis.Uhr is null || bis.Uhr == TimeOnly.MinValue) ? bis.Tag.AddDays(-1) : bis.Tag;
        }

        if (!e.TryGetValue("DURATION", out var dauer))
        {
            return von.Tag;
        }

        // Ferien dauern ganze Tage oder Wochen; anderes gilt als nicht lesbar
        var d = dauer.Wert.Trim().TrimStart('+');
        return d.Length is > 2 and < 6 && d[0] is 'P' && int.TryParse(d[1..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 && d[^1] is 'D' or 'W'
            ? von.Tag.AddDays((d[^1] == 'W' ? 7 * n : n) - 1) : null;
    }

    private static (DateOnly Tag, TimeOnly? Uhr)? Zeitpunkt((string Parameter, string Wert) feld)
    {
        var w = feld.Wert.Trim();
        if (DateOnly.TryParseExact(w, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var tag))
        {
            return Plausibel(tag) ? (tag, null) : null;
        }

        var utc = w.EndsWith('Z');
        if (!DateTime.TryParseExact(utc ? w[..^1] : w, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var z) || !Plausibel(DateOnly.FromDateTime(z)))
        {
            return null;
        }

        var lokal = utc ? Vereinszeit.Lokal(new DateTimeOffset(z, TimeSpan.Zero)) : z;
        return (DateOnly.FromDateTime(lokal), TimeOnly.FromDateTime(lokal));
    }

    private static bool Plausibel(DateOnly d) => d.Year is > 1900 and < 2200;

    /// <summary>„NAME;PARAMETER=…:Wert“; ein Doppelpunkt in Anführungszeichen trennt nicht.</summary>
    private static (string Name, string Parameter, string Wert) Zerlegen(string zeile)
    {
        var inAnfuehrung = false;
        for (var i = 0; i < zeile.Length; i++)
        {
            if (zeile[i] == '"')
            {
                inAnfuehrung = !inAnfuehrung;
            }
            else if (zeile[i] == ':' && !inAnfuehrung)
            {
                var kopf = zeile[..i];
                var p = kopf.IndexOf(';', StringComparison.Ordinal);
                return ((p < 0 ? kopf : kopf[..p]).Trim().ToUpperInvariant(), p < 0 ? "" : kopf[(p + 1)..], zeile[(i + 1)..]);
            }
        }

        return ("", "", "");
    }

    /// <summary>Löst Maskierungen auf und macht aus Umbrüchen und Steuerzeichen Leerzeichen.</summary>
    private static string Klartext(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                c = s[++i] is 'n' or 'N' ? ' ' : s[i];
            }

            sb.Append(char.IsControl(c) ? ' ' : c);
        }

        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
