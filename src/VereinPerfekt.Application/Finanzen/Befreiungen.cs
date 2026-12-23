using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Befreiungen einer Person, gemeinsam für Pflichtstunden und Beitrag je Termin. Ohne Rechteprüfung, die rufenden Dienste prüfen.</summary>
internal static class Befreiungen
{
    public static Task<List<Befreiung>> LadenAsync(Datenbank db, Guid personId, Befreiungsart art, CancellationToken abbruch) =>
        db.Q<Befreiung>().AsNoTracking().Where(b => b.PersonId == personId && b.Art == art && b.ErsetztDurchId == null).OrderByDescending(b => b.GueltigVon).ToListAsync(abbruch);

    /// <summary>Speichert nicht selbst.</summary>
    /// <param name="grund"><c>null</c> = ab dem Datum nicht mehr befreit.</param>
    /// <param name="bis">Letzter Tag; leer = bis auf Weiteres.</param>
    public static async Task SetzenAsync(Datenbank db, Guid personId, Befreiungsart art, Befreiungsgrund? grund, DateOnly ab, DateOnly? bis, Vorgang vorgang, CancellationToken abbruch)
    {
        if (bis < ab)
        {
            throw new FachlicherFehler("ZEITRAUM_UNGUELTIG", "Das Ende liegt vor dem Beginn.");
        }

        var bisher = await db.Q<Befreiung>().Where(b => b.PersonId == personId && b.Art == art && b.ErsetztDurchId == null).ToListAsync(abbruch);
        // Wie bei der Ermäßigung: erst beenden, dann neu setzen, damit nach dem Ablauf keine alte wieder auflebt.
        db.Anwenden(Zeitachse.Setzen(bisher, null, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        if (grund is { } g)
        {
            db.Add(Zeitachse.Erfassen(new Befreiung { PersonId = personId, Art = art, Grundart = g }, ab, bis?.AddDays(1), vorgang));
        }
    }
}
