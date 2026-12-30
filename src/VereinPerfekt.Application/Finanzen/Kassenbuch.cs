using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Id">Buchung oder Barzahlung.</param>
/// <param name="Tag">Tag im Kassenbuch.</param>
/// <param name="BetragCent">Aus Sicht der Kasse.</param>
internal sealed record Kassenbewegung(Guid Id, DateOnly Tag, long BetragCent);

/// <summary>
/// Regeln jeder Barkasse (FA-308), gemeinsam für Buchungen und bar gezahlte Beiträge: Das Kassenbuch läuft nur vorwärts, deshalb bleiben Nummern und
/// Bestände fest; der Bestand wird nie negativ.
/// </summary>
internal static class Kassenbuch
{
    /// <summary>In der Reihenfolge des Kassenbuchs; die laufende Nummer ist die Stelle in dieser Liste.</summary>
    public static async Task<List<Kassenbewegung>> BewegungenAsync(Datenbank db, Guid kasse, CancellationToken abbruch)
    {
        var buchungen = await db.Q<Buchung>().Where(b => b.BarkasseId == kasse)
            .Select(b => new { b.Id, b.Tag, Cent = b.KontoumsatzId == null ? b.BetragCent : -b.BetragCent, b.Vorgang.Zeitpunkt }).ToListAsync(abbruch);
        var zahlungen = await db.Q<Zahlung>().Where(z => z.BarkasseId == kasse).Select(z => new { z.Id, Tag = z.Buchungstag, Cent = z.BetragCent, z.Vorgang.Zeitpunkt }).ToListAsync(abbruch);
        return buchungen.Concat(zahlungen).OrderBy(b => b.Tag).ThenBy(b => b.Zeitpunkt).ThenBy(b => b.Id).Select(b => new Kassenbewegung(b.Id, b.Tag, b.Cent)).ToList();
    }

    /// <summary>Unter der Sperre des Zahlungsverkehrs rufen. Mehrere Beträge desselben Vorgangs zählen zusammen.</summary>
    /// <param name="db">Datenbank.</param>
    /// <param name="kasse">Barkasse; leer = die einzige.</param>
    /// <param name="tag">Gewünschter Tag; leer = der letzte des Kassenbuchs oder <paramref name="heute"/>.</param>
    /// <param name="cent">Aus Sicht der Kasse.</param>
    /// <param name="heute">Heute.</param>
    /// <param name="abbruch">Abbruch.</param>
    public static async Task<(Guid Kasse, DateOnly Tag)> PruefenAsync(Datenbank db, Guid? kasse, DateOnly? tag, long cent, DateOnly heute, CancellationToken abbruch)
    {
        var offene = await db.Q<Barkasse>().AsNoTracking().Where(k => k.BeendetDurchId == null && (kasse == null || k.Id == kasse)).Take(2).ToListAsync(abbruch);
        if (offene.Count != 1)
        {
            throw new FachlicherFehler("KASSE_WAEHLEN", offene.Count == 0 ? "Es gibt keine offene Barkasse dafür." : "Bitte die Barkasse wählen.", abhilfe: new("Barkassen", "finanzen/kasse"));
        }

        var id = offene[0].Id;
        if (await db.Q<Kassenuebergabe>().AnyAsync(u => u.BestaetigtDurchId == null && u.BeendetDurchId == null && db.Q<Kassensturz>().Any(s => s.Id == u.KassensturzId && s.BarkasseId == id), abbruch))
        {
            throw new FachlicherFehler("KASSE_UEBERGABE", $"Die Kasse „{offene[0].Name}“ wird gerade übergeben. Gebucht wird wieder, wenn die Übernahme bestätigt oder zurückgenommen ist.", abhilfe: new("Barkassen", "finanzen/kasse"));
        }

        var bisher = await BewegungenAsync(db, id, abbruch);
        var letzter = bisher.Count == 0 ? (DateOnly?)null : bisher[^1].Tag;
        var am = tag ?? (letzter > heute ? letzter.Value : heute);
        if (am < letzter)
        {
            throw new FachlicherFehler("KASSENBUCH_VORWAERTS", $"Im Kassenbuch „{offene[0].Name}“ steht schon eine Buchung vom {letzter:dd.MM.yyyy}. Frühere Tage lassen sich nicht mehr einfügen; " +
                                                               "bitte mit einem späteren Tag buchen und den Belegtag im Text nennen.");
        }

        if (bisher.Sum(b => b.BetragCent) + cent < 0)
        {
            throw new FachlicherFehler("KASSE_LEER", $"In der Kasse „{offene[0].Name}“ sind nur {Geld.Text(bisher.Sum(b => b.BetragCent))}.");
        }

        return (offene[0].Id, am);
    }
}
