using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Veranstaltung, für die geplant, gebucht oder ausgelegt wird (FA-321).</summary>
/// <param name="EinheitId">Verantwortliche Abteilung oder Gruppe als Vorschlag für die Kostenstelle; leer = ganzer Verein.</param>
public sealed record Veranstaltungswahl(Guid Id, string Name, DateOnly Datum, Guid? EinheitId)
{
    /// <summary>Mit Tag, denn viele Veranstaltungen heißen jedes Jahr gleich.</summary>
    public string Text => $"{Name} ({Datum:dd.MM.yyyy})";
}

internal static class Veranstaltungsbezug
{
    /// <summary>
    /// Was sich im Zeitraum wählen lässt, nach Datum: auch Auswärtsturniere, aber nichts Abgesagtes, keine Sitzungen von Gremien und keine Versammlung, zu der noch
    /// nicht eingeladen ist. So nennt die Auswahl nichts, was nur wenige sehen dürfen.
    /// </summary>
    public static async Task<List<Veranstaltungswahl>> WaehlbareAsync(Datenbank db, DateOnly von, DateOnly bis, CancellationToken abbruch) =>
        await LadenAsync(db, db.Q<Veranstaltung>().Where(v => v.BeendetDurchId == null && v.LetzterTag >= von && v.ErsterTag <= bis
            && !db.Q<Einheitsangaben>().Any(e => e.EinheitId == v.EinheitId && e.ErsetztDurchId == null && e.Art == Einheitsart.Gremium)
            && !db.Q<Versammlung>().Any(s => s.VeranstaltungId == v.Id && !db.Q<Versammlungseinladung>().Any(e => e.VersammlungId == s.Id))), abbruch);

    public static async Task<List<Veranstaltungswahl>> LadenAsync(Datenbank db, IQueryable<Veranstaltung> auswahl, CancellationToken abbruch) =>
        await auswahl.OrderBy(v => v.ErsterTag).ThenBy(v => v.Name).Select(v => new Veranstaltungswahl(v.Id, v.Name, v.ErsterTag,
            db.Q<Einheitsangaben>().Any(e => e.EinheitId == v.EinheitId && e.ErsetztDurchId == null && e.Art == Einheitsart.Verein) ? null : v.EinheitId)).ToListAsync(abbruch);
}
