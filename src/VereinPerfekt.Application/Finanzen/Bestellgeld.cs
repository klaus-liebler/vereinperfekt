using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Karten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Shop;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Shop;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Laeuft">Beim Anbieter ist eine Zahlung begonnen und noch nicht entschieden.</param>
/// <param name="IstCent">Gezahlt, auch mit Gutschein.</param>
/// <param name="GutscheinCent">Davon mit Gutschein.</param>
internal sealed record Geldstand(long SollCent, long IstCent, bool Laeuft, long GutscheinCent = 0)
{
    public long OffenCent => SollCent - IstCent;

    /// <summary>Echtes Geld ist geflossen oder alles ist bezahlt. Ein nur angezahlter Gutschein bindet nichts: Er wird von selbst wieder aufgefüllt.</summary>
    public bool Gebunden => EchtCent != 0 || (IstCent > 0 && OffenCent <= 0);

    /// <summary>Gezahlt ohne Gutscheine.</summary>
    public long EchtCent => IstCent - GutscheinCent;
}

/// <summary>Womit vor Ort bezahlt wird.</summary>
/// <param name="Art">Bar oder Karte, für das, was der Gutschein nicht deckt.</param>
internal sealed record Barzahlung(Zahlungsart Art, Guid? Barkasse, string? Gutschein = null);

/// <summary>Geld zu Bestellungen und Kassieren vor Ort, gemeinsam für Abendkasse und Shop. Ohne Rechteprüfung und ohne zu speichern.</summary>
internal static class Bestellgeld
{
    /// <summary>Nicht stornierte Forderungen an Gäste.</summary>
    public static IQueryable<Forderung> Forderungen(Datenbank db, IReadOnlyCollection<Guid> bestellungen) =>
        Geltend(db).Where(f => f.BestellungId != null && bestellungen.Contains(f.BestellungId.Value));

    public static IQueryable<Forderung> Geltend(Datenbank db) => db.Q<Forderung>().Where(f => !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id));

    /// <summary>Geld je Bestellung über alle nicht stornierten Forderungen; wer fehlt, schuldet nichts.</summary>
    public static async Task<Dictionary<Guid, Geldstand>> StandAsync(Datenbank db, IReadOnlyCollection<Guid> bestellungen, CancellationToken abbruch) =>
        await StandAsync(db, (await Forderungen(db, bestellungen).Select(f => new { f.Id, f.BestellungId }).ToListAsync(abbruch)).Select(f => (f.BestellungId!.Value, f.Id)).ToList(), abbruch);

    /// <param name="db">Datenbank.</param>
    /// <param name="paare">Bestellung und ihre geltende Forderung.</param>
    /// <param name="abbruch">Abbruch.</param>
    public static async Task<Dictionary<Guid, Geldstand>> StandAsync(Datenbank db, IReadOnlyCollection<(Guid Bestellung, Guid Forderung)> paare, CancellationToken abbruch)
    {
        var ids = paare.Select(p => p.Forderung).Distinct().ToList();
        var soll = await db.Q<Forderungsposition>().Where(p => ids.Contains(p.ForderungId)).GroupBy(p => p.ForderungId).Select(g => new { g.Key, Cent = g.Sum(p => p.BetragCent) }).ToDictionaryAsync(g => g.Key, g => g.Cent, abbruch);
        var ist = await db.Q<Zahlung>().Where(z => ids.Contains(z.ForderungId)).GroupBy(z => z.ForderungId)
            .Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent), Gutschein = g.Sum(z => z.Art == Zahlungsart.Gutschein ? z.BetragCent : 0) }).ToDictionaryAsync(g => g.Key, abbruch);
        var laufend = (await OnlinezahlungsDienst.Laufende(db).Where(o => ids.Contains(o.ForderungId)).Select(o => o.ForderungId).ToListAsync(abbruch)).ToHashSet();
        return paare.GroupBy(p => p.Bestellung).ToDictionary(g => g.Key, g => new Geldstand(g.Sum(p => soll.GetValueOrDefault(p.Forderung)), g.Sum(p => ist.GetValueOrDefault(p.Forderung)?.Cent ?? 0), g.Any(p => laufend.Contains(p.Forderung)),
            g.Sum(p => ist.GetValueOrDefault(p.Forderung)?.Gutschein ?? 0)));
    }

    // ---- Karten und Ware in einer Bestellung ----

    /// <summary>
    /// Sperrt alles, was zu einer Bestellung gehört, immer in dieser Reihenfolge: Kartenverkauf, Shop, Zahlungen. Karten und Ware können in derselben
    /// Forderung stehen (FA-1507), wer eins davon ändert, ändert dann auch das andere.
    /// </summary>
    public static async Task SperrenAsync(Datenbank db, Guid bestellung, CancellationToken abbruch)
    {
        foreach (var verkauf in await db.Q<Karte>().Where(k => k.BestellungId == bestellung).Select(k => k.KartenverkaufId).Distinct().OrderBy(k => k).ToListAsync(abbruch))
        {
            await db.SperrenAsync(Kartenbestand.Sperre(verkauf), abbruch);
        }

        if (await db.Q<Artikelposten>().AnyAsync(p => p.BestellungId == bestellung, abbruch))
        {
            await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        }

        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
    }

    /// <summary>Was gültig ist und kostet, von den Arten, die in den Forderungen vorkommen.</summary>
    private static async Task<List<(Guid Bestellung, Forderungsposition Position)>> GueltigesAsync(Datenbank db, IReadOnlyCollection<(Guid Bestellung, Guid Forderung)> paare, CancellationToken abbruch)
    {
        var forderungen = paare.Select(p => p.Forderung).Distinct().ToList();
        var arten = (await db.Q<Forderungsposition>().Where(p => forderungen.Contains(p.ForderungId) && (p.Art == Positionsart.Eintritt || p.Art == Positionsart.Ware || p.Art == Positionsart.Versand))
            .Select(p => new { p.ForderungId, p.Art, Versand = p.Art == Positionsart.Versand ? p.BetragCent : 0 }).Distinct().ToListAsync(abbruch)).ToLookup(p => p.ForderungId);
        List<Guid> Mit(Positionsart art) => paare.Where(p => arten[p.Forderung].Any(a => a.Art == art)).Select(p => p.Bestellung).Distinct().ToList();
        var (eintritt, ware) = (Mit(Positionsart.Eintritt), Mit(Positionsart.Ware));
        List<(Guid Bestellung, Forderungsposition Position)> ergebnis = (await (from k in db.Q<Karte>()
                               join p in db.Q<Kartenpreis>() on k.KartenpreisId equals p.Id
                               where eintritt.Contains(k.BestellungId) && k.BeendetDurchId == null
                               orderby k.Id
                               select new { k.BestellungId, k.Id, p.BetragCent }).ToListAsync(abbruch)).Select(k => (k.BestellungId, Kartenbestand.Position(k.Id, k.BetragCent))).ToList();
        ergebnis.AddRange((await (from p in db.Q<Artikelposten>()
                                  join x in db.Q<Artikelpreis>() on p.ArtikelpreisId equals x.Id
                                  join v in db.Q<Artikelvariante>() on p.ArtikelvarianteId equals v.Id
                                  join a in db.Q<Artikel>() on v.ArtikelId equals a.Id
                                  where ware.Contains(p.BestellungId) && p.BeendetDurchId == null
                                  orderby p.Id
                                  select new { Posten = p, x.BetragCent, a.Name }).AsNoTracking().ToListAsync(abbruch)).Select(r => (r.Posten.BestellungId, Shopbestand.Position(r.Posten, r.BetragCent, r.Name))));
        foreach (var p in paare)
        {
            if (arten[p.Forderung].FirstOrDefault(a => a.Art == Positionsart.Versand) is { } versand && ergebnis.Any(e => e.Bestellung == p.Bestellung && e.Position.Art == Positionsart.Ware))
            {
                ergebnis.Add((p.Bestellung, Shopbestand.Versandposition(versand.Versand)));
            }
        }

        return ergebnis;
    }

    /// <summary>Was die gültigen Karten und Posten kosten, die in diesen Forderungen stehen; mehr Gezahltes ist zu erstatten.</summary>
    public static async Task<Dictionary<Guid, long>> WertAsync(Datenbank db, IReadOnlyCollection<(Guid Bestellung, Guid Forderung)> paare, CancellationToken abbruch) =>
        (await GueltigesAsync(db, paare, abbruch)).GroupBy(p => p.Bestellung).ToDictionary(g => g.Key, g => g.Sum(p => (long)p.Position.BetragCent));

    /// <summary>
    /// Storniert Forderungen einer Bestellung und fordert neu, was davon gültig bleibt: Karten, Ware, Versand. Gutscheine werden aufgefüllt und für den
    /// Rest wieder genommen. Beendetes muss gespeichert sein.
    /// </summary>
    public static async Task NeuFordernAsync(Datenbank db, Vorgang vorgang, Bestellung b, IReadOnlyCollection<Forderung> alte, CancellationToken abbruch)
    {
        await db.SaveChangesAsync(abbruch);
        var ids = alte.Select(f => f.Id).ToList();
        var bleibt = (await GueltigesAsync(db, [.. ids.Select(f => (b.Id, f))], abbruch)).Select(p => p.Position).ToList();
        var heute = DateOnly.FromDateTime(Vereinszeit.Lokal(vorgang.Zeitpunkt));
        var gutscheine = await Gutscheinbestand.ZurueckAsync(db, ids, heute, vorgang, abbruch);
        ids.ForEach(f => BestellDienst.Stornieren(db, f, vorgang));
        var (cent, neu) = await BestellDienst.FordernAsync(db, vorgang, b.Id, alte.Count == 0 ? heute : alte.Max(f => f.Faellig), bleibt, abbruch, b.PersonId);
        foreach (var (gutschein, betrag) in gutscheine)
        {
            if (neu is { } f && Math.Min(cent, betrag) is > 0 and var teil)
            {
                Gutscheinbestand.Buchen(db, f, gutschein, teil, heute, vorgang);
                cent -= teil;
            }
        }

        await db.SaveChangesAsync(abbruch);
    }

    /// <summary>
    /// Nachdem Karten oder Ware beendet sind: Ohne echtes Geld wird neu gefordert. Sonst bleibt die Forderung stehen, nur was mit Gutschein bezahlt und
    /// jetzt zu viel ist, kommt gleich auf den Gutschein zurück; das übrige erstattet jemand bewusst.
    /// </summary>
    /// <returns>Ob noch Geld zu erstatten sein kann.</returns>
    public static async Task<bool> AnpassenAsync(Datenbank db, Vorgang vorgang, Bestellung b, IReadOnlyCollection<Forderung> forderungen, Geldstand geld, CancellationToken abbruch)
    {
        if (geld is { EchtCent: 0, Laeuft: false })
        {
            await NeuFordernAsync(db, vorgang, b, forderungen, abbruch);
            return false;
        }

        await db.SaveChangesAsync(abbruch);
        var zuviel = geld.IstCent - (await WertAsync(db, [.. forderungen.Select(f => (b.Id, f.Id))], abbruch)).GetValueOrDefault(b.Id);
        if (zuviel > 0 && geld.GutscheinCent > 0)
        {
            await Gutscheinbestand.ZurueckAsync(db, [.. forderungen.Select(f => f.Id)], DateOnly.FromDateTime(Vereinszeit.Lokal(vorgang.Zeitpunkt)), vorgang, abbruch, zuviel);
        }

        return true;
    }

    /// <summary>Gibt frei, was in unbezahlten Forderungen steht, Karten wie Ware, storniert sie und füllt Gutscheine wieder auf.</summary>
    /// <param name="stornieren">Falsch, solange beim Anbieter noch eine Zahlung läuft.</param>
    public static async Task VerfallenAsync(Datenbank db, Vorgang vorgang, Bestellung b, IReadOnlyCollection<Forderung> forderungen, bool stornieren, CancellationToken abbruch)
    {
        var ids = forderungen.Select(f => f.Id).ToList();
        var arten = await db.Q<Forderungsposition>().Where(p => ids.Contains(p.ForderungId)).Select(p => p.Art).Distinct().ToListAsync(abbruch);
        if (arten.Contains(Positionsart.Eintritt))
        {
            (await db.Q<Karte>().Where(k => k.BestellungId == b.Id && k.BeendetDurchId == null && k.AusgestelltDurchId == null).ToListAsync(abbruch)).ForEach(k => k.BeendetVon(vorgang));
        }

        if (arten.Contains(Positionsart.Ware))
        {
            (await db.Q<Artikelposten>().Where(p => p.BestellungId == b.Id && p.BeendetDurchId == null && p.AusgegebenDurchId == null).ToListAsync(abbruch)).ForEach(p => p.BeendetVon(vorgang));
        }

        if (stornieren)
        {
            await Gutscheinbestand.ZurueckAsync(db, ids, DateOnly.FromDateTime(Vereinszeit.Lokal(vorgang.Zeitpunkt)), vorgang, abbruch);
            ids.ForEach(f => BestellDienst.Stornieren(db, f, vorgang));
        }
    }

    /// <summary>Bucht, was von diesen Forderungen offen ist, als vor Ort bezahlt.</summary>
    /// <returns>Kassierter Betrag und was ein Gutschein davon deckt.</returns>
    public static async Task<(long Cent, long GutscheinCent)> KassierenAsync(Datenbank db, IReadOnlyCollection<Guid> forderungen, Barzahlung mit, DateOnly heute, Vorgang vorgang, CancellationToken abbruch)
    {
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (await OnlinezahlungsDienst.Laufende(db).AnyAsync(o => forderungen.Contains(o.ForderungId), abbruch))
        {
            throw new FachlicherFehler("ZAHLUNG_LAEUFT", "Für diese Bestellung läuft gerade eine Online-Zahlung. Bitte die Person fragen und kurz warten, sonst wird doppelt bezahlt.");
        }

        if (await ZahlungsDienst.OffeneLastschriften(db).AnyAsync(l => forderungen.Contains(l.ForderungId), abbruch))
        {
            throw new FachlicherFehler("IM_EINZUG", "Dieser Betrag wird gerade vom Konto abgebucht. Bitte nicht noch einmal kassieren.");
        }

        var gutschein = await Gutscheinbestand.EinloesenAsync(db, forderungen, mit.Gutschein, heute, vorgang, abbruch);
        var summe = gutschein;
        foreach (var id in forderungen)
        {
            var offen = await OffenAsync(db, id, abbruch);
            if (offen > 0)
            {
                await ZahlenAsync(db, id, mit.Art, offen, mit.Barkasse, heute, vorgang, abbruch);
                summe += offen;
            }
        }

        return (summe, gutschein);
    }

    internal static async Task<long> OffenAsync(Datenbank db, Guid forderung, CancellationToken abbruch) =>
        await db.Q<Forderungsposition>().Where(p => p.ForderungId == forderung).SumAsync(p => p.BetragCent, abbruch) - await db.Q<Zahlung>().Where(z => z.ForderungId == forderung).SumAsync(z => z.BetragCent, abbruch);

    private static async Task ZahlenAsync(Datenbank db, Guid forderung, Zahlungsart art, long cent, Guid? barkasse, DateOnly heute, Vorgang vorgang, CancellationToken abbruch)
    {
        if (art is not (Zahlungsart.Bar or Zahlungsart.Karte))
        {
            throw new FachlicherFehler("ART_UNGUELTIG", "Vor Ort geht bar oder mit Karte.");
        }

        await Jahresschluss.SicherstellenAsync(db, heute, abbruch);
        var kasse = art != Zahlungsart.Bar ? (Guid?)null
            : (await Kassenbuch.PruefenAsync(db, barkasse ?? throw new FachlicherFehler("KEINE_BARKASSE", "Für diesen Verkauf ist keine Barkasse eingetragen. Bitte Kartenzahlung, oder die Leitung trägt eine Barkasse ein.", "Leitung"), heute, cent, heute, abbruch)).Kasse;
        var z = new Zahlung { ForderungId = forderung, Art = art, BetragCent = cent, Buchungstag = heute, BarkasseId = kasse };
        z.Durch(vorgang);
        db.Add(z);
    }

    /// <summary>
    /// Die alten Forderungen werden voll erstattet und storniert, für den Rest entsteht eine neue, gleich bezahlte. So bleibt jede Forderung für sich
    /// ausgeglichen; in der Kasse fehlt am Ende genau der Wert dessen, was zurückkam. Was mit Gutschein bezahlt war, kommt auf den Gutschein zurück.
    /// </summary>
    /// <param name="db">Datenbank.</param>
    /// <param name="alte">Geltende Forderungen.</param>
    /// <param name="neuFordern">Storniert die alten und fordert den Rest neu; liefert die neuen Forderungen.</param>
    /// <param name="barkasse">Barkasse.</param>
    /// <param name="heute">Buchungstag.</param>
    /// <param name="vorgang">Storno.</param>
    /// <param name="abbruch">Abbruch.</param>
    /// <returns>Was bar zurückzugeben ist.</returns>
    public static async Task<long> BarZurueckAsync(Datenbank db, IReadOnlyCollection<Guid> alte, Func<Task<List<Guid>>> neuFordern, Guid? barkasse, DateOnly heute, Vorgang vorgang, CancellationToken abbruch)
    {
        var gezahlt = await db.Q<Zahlung>().Where(z => alte.Contains(z.ForderungId) && z.Art != Zahlungsart.Gutschein).GroupBy(z => z.ForderungId).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) }).ToListAsync(abbruch);
        var (rest, _) = await KassierenAsync(db, await neuFordern(), new(Zahlungsart.Bar, barkasse), heute, vorgang, abbruch);   // zuerst hinein, dann heraus: der Bestand wird nie negativ
        await db.SaveChangesAsync(abbruch);
        foreach (var g in gezahlt.Where(g => g.Cent > 0))
        {
            await ZahlenAsync(db, g.Key, Zahlungsart.Bar, -g.Cent, barkasse, heute, vorgang, abbruch);
            await db.SaveChangesAsync(abbruch);
        }

        return gezahlt.Sum(g => g.Cent) - rest;
    }
}
