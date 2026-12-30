using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Shop;

namespace VereinPerfekt.Application.Shop;

/// <summary>
/// Gutscheine und was noch darauf ist (FA-1506, FA-2512). Ohne Rechteprüfung und ohne zu speichern; Einlösen und Auffüllen laufen unter der Sperre
/// der Zahlungen, damit niemand denselben Betrag zweimal ausgibt.
/// </summary>
internal static class Gutscheinbestand
{
    /// <summary>Restwert je Gutschein: Nennwert ohne die Zahlungen damit.</summary>
    public static async Task<Dictionary<Guid, long>> RestAsync(Datenbank db, IReadOnlyCollection<Gutschein> gutscheine, CancellationToken abbruch)
    {
        var ids = gutscheine.Select(g => g.Id).ToList();
        var benutzt = await db.Q<Zahlung>().Where(z => z.GutscheinId != null && ids.Contains(z.GutscheinId.Value)).GroupBy(z => z.GutscheinId!.Value).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) })
            .ToDictionaryAsync(g => g.Key, g => g.Cent, abbruch);
        return gutscheine.ToDictionary(g => g.Id, g => g.NennwertCent - benutzt.GetValueOrDefault(g.Id));
    }

    public static async Task<Gutschein> NeuAsync(Datenbank db, Vorgang vorgang, int nennwertCent, Guid? postenId, DateOnly heute, CancellationToken abbruch)
    {
        var g = new Gutschein
        {
            Code = Kartenregeln.NeuerCode(), NennwertCent = nennwertCent, ArtikelpostenId = postenId, GueltigBis = Gutschein.Frist(heute, (await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).GutscheinJahre),
        };
        g.AngelegtVon(vorgang);
        db.Add(g);
        return g;
    }

    /// <summary>Stellt bezahlte Gutscheine aus dem Shop aus, je Stück einen, und gibt sie damit auch aus: Mehr als den Code gibt es nicht abzuholen.</summary>
    /// <returns>Wie viele.</returns>
    public static async Task<int> AusstellenAsync(Datenbank db, Vorgang vorgang, IReadOnlyCollection<Artikelposten> posten, DateOnly heute, CancellationToken abbruch)
    {
        var ids = posten.Where(p => p is { Beendet: false, AusgegebenDurchId: null }).Select(p => p.ArtikelvarianteId).ToList();
        var varianten = await db.Q<Artikelvariante>().Where(v => ids.Contains(v.Id) && db.Q<Artikel>().Any(a => a.Id == v.ArtikelId && a.Gutschein)).Select(v => v.Id).ToListAsync(abbruch);
        var gutscheine = posten.Where(p => p is { Beendet: false, AusgegebenDurchId: null } && varianten.Contains(p.ArtikelvarianteId)).ToList();
        var preisIds = gutscheine.Select(p => p.ArtikelpreisId).ToList();
        var werte = await db.Q<Artikelpreis>().Where(p => preisIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.BetragCent, abbruch);
        foreach (var p in gutscheine)
        {
            for (var i = 0; i < p.Menge; i++)
            {
                await NeuAsync(db, vorgang, werte[p.ArtikelpreisId], p.Id, heute, abbruch);
            }
        }

        Shopbestand.Ausgeben(vorgang, gutscheine);
        return gutscheine.Sum(p => p.Menge);
    }

    /// <summary>Beendet die Gutscheine zurückgenommener Posten; ist schon etwas eingelöst, geht das nicht mehr.</summary>
    public static async Task ZuruecknehmenAsync(Datenbank db, Vorgang vorgang, IReadOnlyCollection<Guid> posten, CancellationToken abbruch)
    {
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var gutscheine = await db.Q<Gutschein>().Where(g => g.ArtikelpostenId != null && posten.Contains(g.ArtikelpostenId.Value) && g.BeendetDurchId == null).ToListAsync(abbruch);
        var rest = await RestAsync(db, gutscheine, abbruch);
        if (gutscheine.Any(g => rest[g.Id] < g.NennwertCent))
        {
            throw new FachlicherFehler("GUTSCHEIN_BENUTZT", "Mit einem dieser Gutscheine ist schon bezahlt worden. Zurücknehmen geht nur ungenutzt.");
        }

        gutscheine.ForEach(g => g.BeendetVon(vorgang));
    }

    /// <summary>Bezahlt Forderungen mit einem Gutschein, so weit er reicht.</summary>
    /// <returns>Bezahlter Betrag; 0 ohne Code.</returns>
    public static async Task<long> EinloesenAsync(Datenbank db, IReadOnlyCollection<Guid> forderungen, string? code, DateOnly heute, Vorgang vorgang, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return 0;
        }

        var g = await FindenAsync(db, code, abbruch);
        if (g is null || g.Beendet)
        {
            throw new FachlicherFehler("GUTSCHEIN_UNGUELTIG", "Diesen Gutschein kennen wir nicht. Bitte den Code prüfen: drei Gruppen mit je vier Zeichen.");
        }

        if (g.GueltigBis < heute)
        {
            throw new FachlicherFehler("GUTSCHEIN_ABGELAUFEN", $"Dieser Gutschein galt bis zum {g.GueltigBis:dd.MM.yyyy}. Bitte schreiben Sie dem Verein, er kann ihn verlängern.");
        }

        var rest = (await RestAsync(db, [g], abbruch))[g.Id];
        if (rest <= 0)
        {
            throw new FachlicherFehler("GUTSCHEIN_LEER", "Dieser Gutschein ist schon ganz eingelöst.");
        }

        if (await (from p in db.Q<Forderungsposition>()
                   join x in db.Q<Artikelposten>() on p.ArtikelpostenId equals x.Id
                   join v in db.Q<Artikelvariante>() on x.ArtikelvarianteId equals v.Id
                   join a in db.Q<Artikel>() on v.ArtikelId equals a.Id
                   where forderungen.Contains(p.ForderungId) && a.Gutschein
                   select a.Id).AnyAsync(abbruch))
        {
            throw new FachlicherFehler("GUTSCHEIN_GUTSCHEIN", "Einen Gutschein kann man nicht mit einem Gutschein bezahlen.");
        }

        long summe = 0;
        foreach (var f in forderungen)
        {
            var cent = Math.Min(rest - summe, await Bestellgeld.OffenAsync(db, f, abbruch));
            if (cent > 0)
            {
                Buchen(db, f, g.Id, cent, heute, vorgang);
                summe += cent;
            }
        }

        await db.SaveChangesAsync(abbruch);
        return summe;
    }

    public static async Task<Gutschein?> FindenAsync(Datenbank db, string code, CancellationToken abbruch)
    {
        var roh = Kartenregeln.Normalisieren(code);
        var gesucht = roh.Length == 12 ? $"{roh[..4]}-{roh[4..8]}-{roh[8..]}" : null;
        return gesucht is null ? null : await db.Q<Gutschein>().FirstOrDefaultAsync(g => g.Code == gesucht, abbruch);
    }

    public static void Buchen(Datenbank db, Guid forderung, Guid gutschein, long cent, DateOnly heute, Vorgang vorgang)
    {
        var z = new Zahlung { ForderungId = forderung, Art = Zahlungsart.Gutschein, GutscheinId = gutschein, BetragCent = cent, Buchungstag = heute };
        z.Durch(vorgang);
        db.Add(z);
    }

    /// <summary>Nimmt Zahlungen mit Gutschein zurück, der Betrag steht damit wieder auf dem Gutschein.</summary>
    /// <param name="hoechstens">Höchstens so viel; leer = alles.</param>
    /// <returns>Je Gutschein der Betrag.</returns>
    public static async Task<List<(Guid Gutschein, long Cent)>> ZurueckAsync(Datenbank db, IReadOnlyCollection<Guid> forderungen, DateOnly heute, Vorgang vorgang, CancellationToken abbruch, long? hoechstens = null)
    {
        var zahlungen = await db.Q<Zahlung>().Where(z => z.GutscheinId != null && forderungen.Contains(z.ForderungId)).GroupBy(z => new { z.ForderungId, z.GutscheinId }).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) }).ToListAsync(abbruch);
        var ergebnis = new List<(Guid, long)>();
        var rest = hoechstens ?? long.MaxValue;
        foreach (var z in zahlungen.Where(z => z.Cent > 0))
        {
            var cent = Math.Min(rest, z.Cent);
            if (cent > 0)
            {
                Buchen(db, z.Key.ForderungId, z.Key.GutscheinId!.Value, -cent, heute, vorgang);
                ergebnis.Add((z.Key.GutscheinId.Value, cent));
                rest -= cent;
            }
        }

        return ergebnis;
    }
}
