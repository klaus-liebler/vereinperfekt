using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

/// <summary>
/// Persönliches Kalender-Abo (UC-404, FA-403): Der Link enthält einen zufälligen Code, gespeichert wird nur dessen SHA-256-Hash. Je Person
/// gilt höchstens ein Link; wer ihn verliert, erzeugt einen neuen und macht den alten damit ungültig.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Kalenderabo
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid PersonId { get; set; }

    public string CodeHash { get; set; } = string.Empty;

    public DateTimeOffset AngelegtAm { get; set; }

    public DateTimeOffset? WiderrufenAm { get; set; }

    /// <summary>Neues Abo und sein Code; der Code ist nur hier einmal sichtbar.</summary>
    public static (Kalenderabo Abo, string Code) Erzeugen(Guid personId, DateTimeOffset jetzt)
    {
        var code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        return (new Kalenderabo { PersonId = personId, CodeHash = Hash(code), AngelegtAm = jetzt }, code);
    }

    public static string Hash(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
    }
}

/// <summary>Ein Termin für die Kalenderdatei; ohne <see cref="Beginn"/> ganztägig.</summary>
public sealed record Kalendereintrag(Guid Id, string Titel, DateOnly Datum, TimeOnly? Beginn, string? Ort, string? Beschreibung);

/// <summary>Kalenderdatei (iCalendar, RFC 5545) für das Abo in der Kalender-App.</summary>
public static class Kalenderdatei
{
    /// <summary>Turniere haben kein Ende; im Kalender steht diese Dauer (mit Hinweis in der Beschreibung).</summary>
    public static readonly TimeSpan AngenommeneDauer = TimeSpan.FromHours(3);

    private const int HoechstensOktette = 75;

    public static string Erzeugen(string name, IEnumerable<Kalendereintrag> eintraege, DateTimeOffset jetzt)
    {
        ArgumentNullException.ThrowIfNull(eintraege);
        var sb = new StringBuilder();
        foreach (var z in new[]
                 {
                     "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//VereinPerfekt//Kalender//DE", "CALSCALE:GREGORIAN", "METHOD:PUBLISH", "X-WR-CALNAME:" + Text(name),
                     "X-WR-TIMEZONE:Europe/Berlin", "REFRESH-INTERVAL;VALUE=DURATION:PT1H", "X-PUBLISHED-TTL:PT1H",
                 })
        {
            Zeile(sb, z);
        }

        foreach (var e in eintraege.OrderBy(e => e.Datum).ThenBy(e => e.Beginn).ThenBy(e => e.Id))
        {
            Zeile(sb, "BEGIN:VEVENT");
            Zeile(sb, $"UID:{e.Id:N}@vereinperfekt");
            Zeile(sb, "DTSTAMP:" + Utc(jetzt));
            var beschreibung = e.Beschreibung;
            if (e.Beginn is { } b)
            {
                var lokal = e.Datum.ToDateTime(b);
                var beginn = new DateTimeOffset(lokal, Vereinszeit.Zone.GetUtcOffset(lokal));
                Zeile(sb, "DTSTART:" + Utc(beginn));
                Zeile(sb, "DTEND:" + Utc(beginn + AngenommeneDauer));
                beschreibung = $"{beschreibung}\nEnde nicht angegeben, {AngenommeneDauer.TotalHours:0} Stunden angenommen.".TrimStart('\n');
            }
            else
            {
                Zeile(sb, "DTSTART;VALUE=DATE:" + Tag(e.Datum));
                Zeile(sb, "DTEND;VALUE=DATE:" + Tag(e.Datum.AddDays(1)));
            }

            Zeile(sb, "SUMMARY:" + Text(e.Titel));
            if (!string.IsNullOrWhiteSpace(e.Ort))
            {
                Zeile(sb, "LOCATION:" + Text(e.Ort));
            }

            if (!string.IsNullOrWhiteSpace(beschreibung))
            {
                Zeile(sb, "DESCRIPTION:" + Text(beschreibung));
            }

            Zeile(sb, "END:VEVENT");
        }

        Zeile(sb, "END:VCALENDAR");
        return sb.ToString();
    }

    private static string Utc(DateTimeOffset z) => z.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Tag(DateOnly d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Text(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(";", "\\;", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);

    /// <summary>Faltet lange Zeilen nach höchstens 75 Oktetten (UTF-8), nie mitten in einem Zeichen.</summary>
    private static void Zeile(StringBuilder sb, string zeile)
    {
        var oktette = 0;
        foreach (var r in zeile.EnumerateRunes())
        {
            if (oktette + r.Utf8SequenceLength > HoechstensOktette)
            {
                sb.Append("\r\n ");
                oktette = 1;
            }

            sb.Append(r.ToString());
            oktette += r.Utf8SequenceLength;
        }

        sb.Append("\r\n");
    }
}
