using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Kalender;

namespace VereinPerfekt.Domain.Termine;

/// <summary>Ein Termin für die Kalenderdatei; ohne <see cref="Beginn"/> oder mit <see cref="Bis"/> (letzter Tag) ganztägig. <see cref="Fest"/>: bestätigt oder nur vorgemerkt (Vorabanfrage).</summary>
public sealed record Kalendereintrag(Guid Id, string Titel, DateOnly Datum, TimeOnly? Beginn, string? Ort, string? Beschreibung,
    TimeOnly? Ende = null, bool? Fest = null, DateOnly? Bis = null);

/// <summary>Kalenderdatei (iCalendar, RFC 5545) für das Abo in der Kalender-App.</summary>
public static class Kalenderdatei
{
    /// <summary>Turniere haben kein Ende; im Kalender steht diese Dauer (mit Hinweis in der Beschreibung).</summary>
    public static readonly TimeSpan AngenommeneDauer = TimeSpan.FromHours(3);

    public static string Erzeugen(string name, IEnumerable<Kalendereintrag> eintraege, DateTimeOffset jetzt)
    {
        ArgumentNullException.ThrowIfNull(eintraege);
        return Kalenderausgabe.Erzeugen(new("-//VereinPerfekt//Kalender//DE", name, "Europe/Berlin", TimeSpan.FromHours(1)),
            eintraege.OrderBy(e => e.Datum).ThenBy(e => e.Beginn).ThenBy(e => e.Id).Select(Termin), jetzt);
    }

    private static Kalendertermin Termin(Kalendereintrag e)
    {
        var kennung = $"{e.Id:N}@vereinperfekt";
        if (e.Beginn is not { } b || e.Bis > e.Datum)
        {
            return Kalendertermin.Ganztaegig(kennung, e.Titel, e.Datum, e.Bis ?? e.Datum) with
            {
                Fest = e.Fest, Ort = e.Ort, Beschreibung = e.Bis > e.Datum && e.Beginn is { } erster ? $"Beginn am ersten Tag: {erster:HH:mm} Uhr\n{e.Beschreibung}".TrimEnd('\n') : e.Beschreibung,
            };
        }

        var beginn = Vereinszeit.Zeitpunkt(e.Datum.ToDateTime(b));
        return e.Ende is { } ende
            ? Kalendertermin.Um(kennung, e.Titel, beginn, Vereinszeit.Zeitpunkt(e.Datum.AddDays(ende < b ? 1 : 0).ToDateTime(ende))) with   // über Mitternacht
            {
                Fest = e.Fest, Ort = e.Ort, Beschreibung = e.Beschreibung,
            }
            : Kalendertermin.Um(kennung, e.Titel, beginn, beginn + AngenommeneDauer) with
            {
                Fest = e.Fest, Ort = e.Ort, Beschreibung = $"{e.Beschreibung}\nEnde nicht angegeben, {AngenommeneDauer.TotalHours:0} Stunden angenommen.".TrimStart('\n'),
            };
    }
}
