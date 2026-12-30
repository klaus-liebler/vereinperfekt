using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Geflossenes Geld mit seiner Zuordnung.</summary>
/// <param name="Tag">Tag des Geldflusses.</param>
/// <param name="BetragCent">Positiv = Geld kam.</param>
/// <param name="Einnahme">Seite, auf der es zählt: Ein Storno mindert die Seite, auf der die Buchung stand.</param>
/// <param name="KategorieId">Genau eins von Kategorie und Quelle ist gesetzt.</param>
/// <param name="Quelle">Zahlung ohne eigene Kategorie.</param>
/// <param name="EinheitId">Kostenstelle, wie gebucht; bei Eintritt und Startgeld die Einheit, die die Veranstaltung verantwortet; leer = ganzer Verein.</param>
/// <param name="VeranstaltungId">Wie gebucht; bei Eintritt und Startgeld aus der Karte oder Anmeldung.</param>
/// <param name="Buchung">Leer bei Zahlungen auf Forderungen.</param>
internal sealed record Geldbewegung(DateOnly Tag, long BetragCent, bool Einnahme, Guid? KategorieId, Zahlungsquelle? Quelle, Guid? EinheitId, Guid? VeranstaltungId, Buchung? Buchung);

/// <summary>Alle Einnahmen und Ausgaben eines Zeitraums aus Buchungen und Zahlungen auf Forderungen; Umbuchungen zwischen Konto und Kasse fehlen.</summary>
internal static class Geldfluss
{
    /// <param name="bis">Ausschließlich.</param>
    public static async Task<List<Geldbewegung>> LadenAsync(Datenbank db, DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        var ergebnis = (await db.Q<Buchung>().AsNoTracking().Where(b => b.Tag >= von && b.Tag < bis && b.BuchungskategorieId != null).ToListAsync(abbruch))
            .Select(b => new Geldbewegung(b.Tag, b.BetragCent, b.BetragCent > 0 == b.StornierteBuchungId is null, b.BuchungskategorieId, null, b.EinheitId, b.VeranstaltungId, b)).ToList();

        // Ohne Gutscheine: Deren Geld kam beim Verkauf des Gutscheins (⚑ prüfen, wann es steuerlich zählt).
        var zahlungen = await db.Q<Zahlung>().Where(z => z.Buchungstag >= von && z.Buchungstag < bis && z.Art != Zahlungsart.Gutschein).Select(z => new { z.ForderungId, z.Buchungstag, z.BetragCent }).ToListAsync(abbruch);
        var betroffen = db.Q<Zahlung>().Where(z => z.Buchungstag >= von && z.Buchungstag < bis).Select(z => z.ForderungId);
        var positionen = (await db.Q<Forderungsposition>().Where(p => betroffen.Contains(p.ForderungId))
            .Select(p => new { p.ForderungId, p.Art, p.EinheitId, p.BetragCent, p.KarteId, p.LaufstartId, p.TurniermannschaftId, p.SponsoringvertragId }).ToListAsync(abbruch)).ToLookup(p => p.ForderungId);
        var ersatz = await db.Q<Forderung>().Where(f => betroffen.Contains(f.Id) && db.Q<Beitragslauf>().Any(l => l.Id == f.BeitragslaufId && l.Art == Laufart.Pflichtstunden)).Select(f => f.Id).ToHashSetAsync(abbruch);
        // Eintritt zählt in der Kategorie, die am Kartenverkauf steht.
        var karten = await (from p in db.Q<Forderungsposition>()
                            join x in db.Q<Karte>() on p.KarteId equals x.Id
                            join k in db.Q<Kartenverkauf>() on x.KartenverkaufId equals k.Id
                            where betroffen.Contains(p.ForderungId)
                            select new { x.Id, k.BuchungskategorieId, k.VeranstaltungId }).Distinct().ToDictionaryAsync(x => x.Id, abbruch);
        var laeufe = await (from p in db.Q<Forderungsposition>()
                            join s in db.Q<Laufstart>() on p.LaufstartId equals s.Id
                            join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                            join l in db.Q<Lauf>() on w.LaufId equals l.Id
                            where betroffen.Contains(p.ForderungId)
                            select new { s.Id, l.VeranstaltungId }).Distinct().ToDictionaryAsync(x => x.Id, x => x.VeranstaltungId, abbruch);
        var turniere = await (from p in db.Q<Forderungsposition>()
                              join m in db.Q<Turniermannschaft>() on p.TurniermannschaftId equals m.Id
                              join t in db.Q<Turnier>() on m.TurnierId equals t.Id
                              where betroffen.Contains(p.ForderungId)
                              select new { m.Id, t.VeranstaltungId }).Distinct().ToDictionaryAsync(x => x.Id, x => x.VeranstaltungId, abbruch);
        var ausgerichtet = karten.Values.Select(k => k.VeranstaltungId).Concat(laeufe.Values).Concat(turniere.Values).Distinct().ToList();
        var verantwortlich = await db.Q<Veranstaltung>().Where(v => ausgerichtet.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.EinheitId, abbruch);
        // Sponsoring zählt in der Kategorie, die am Tag der Zahlung am Paket stand; mit Umsatzsteuer, denn gerechnet wird der Geldfluss. Der Shop ebenso.
        var vertraege = await db.Q<Sponsoringvertrag>().ToDictionaryAsync(v => v.Id, v => v.SponsoringpaketId, abbruch);
        var pakete = (await db.Q<Paketangaben>().AsNoTracking().Where(a => a.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(a => a.SponsoringpaketId);
        var shop = await db.Q<Shopangaben>().AsNoTracking().Where(a => a.ErsetztDurchId == null).ToListAsync(abbruch);

        // Eine Bestellung kann Karten und Ware zusammen enthalten: Jede Position zählt dort, wohin sie gehört, die Zahlung wird im Verhältnis verteilt.
        Topf Wohin(Guid forderung, DateOnly tag, Positionsart art, Guid? einheit, Guid? karte, Guid? start, Guid? mannschaft, Guid? vertrag)
        {
            if (ersatz.Contains(forderung))
            {
                return new(null, Zahlungsquelle.Pflichtstunden, einheit, null);
            }

            if (karte is { } k)
            {
                return new(karten[k].BuchungskategorieId, null, einheit ?? verantwortlich[karten[k].VeranstaltungId], karten[k].VeranstaltungId);
            }

            if (art is Positionsart.Startgeld or Positionsart.Spendenaufschlag)
            {
                var v = start is { } s ? laeufe[s] : turniere[mannschaft!.Value];
                return new(null, art == Positionsart.Startgeld ? Zahlungsquelle.Startgelder : Zahlungsquelle.Spendenaufschlaege, einheit ?? verantwortlich[v], v);
            }

            if (vertrag is { } x)
            {
                var angaben = pakete[vertraege[x]].ToList();
                return new((angaben.FirstOrDefault(a => a.GiltAm(tag)) ?? angaben.MaxBy(a => a.GueltigVon)!).BuchungskategorieId, null, einheit, null);
            }

            return art is Positionsart.Ware or Positionsart.Versand
                ? new((shop.FirstOrDefault(a => a.GiltAm(tag)) ?? shop.MaxBy(a => a.GueltigVon)!).BuchungskategorieId, null, einheit, null) : new(null, Zahlungsquelle.Mitgliedsbeitraege, einheit, null);
        }

        foreach (var z in zahlungen)
        {
            var anteile = positionen[z.ForderungId].GroupBy(p => Wohin(z.ForderungId, z.Buchungstag, p.Art, p.EinheitId, p.KarteId, p.LaufstartId, p.TurniermannschaftId, p.SponsoringvertragId))
                .Select(g => (g.Key, Cent: (long)g.Sum(p => p.BetragCent))).OrderBy(g => g.Key.EinheitId is not null).ThenBy(g => g.Key.EinheitId).ThenBy(g => g.Key.KategorieId).ThenBy(g => g.Key.VeranstaltungId).ToList();
            ergebnis.AddRange(Aufteilen(z.BetragCent, anteile, new Topf(null, Zahlungsquelle.Mitgliedsbeitraege, null, null))
                .Select(t => new Geldbewegung(z.Buchungstag, t.BetragCent, true, t.Wohin.KategorieId, t.Wohin.Quelle, t.Wohin.EinheitId, t.Wohin.VeranstaltungId, null)));
        }

        return ergebnis;
    }

    private sealed record Topf(Guid? KategorieId, Zahlungsquelle? Quelle, Guid? EinheitId, Guid? VeranstaltungId);

    /// <summary>Verteilt eine Zahlung im Verhältnis der Positionen, z. B. auf die Kostenstellen; die Summe geht auf den Cent auf. Ermäßigungen mindern alle im selben Verhältnis.</summary>
    /// <param name="sonst">Wohin es geht, wenn keine Position einen Betrag hat.</param>
    internal static IReadOnlyList<(T Wohin, long BetragCent)> Aufteilen<T>(long betrag, IEnumerable<(T Wohin, long BetragCent)> positionen, T sonst)
    {
        var alle = positionen.ToList();
        var anteile = alle.Where(p => p.BetragCent > 0).ToList();
        if (anteile.Count == 0)
        {
            return [(alle.Count > 0 ? alle[0].Wohin : sonst, betrag)];
        }

        var gesamt = anteile.Sum(a => a.BetragCent);
        var ergebnis = new List<(T, long)>();
        long bisher = 0, verteilt = 0;
        foreach (var (wohin, cent) in anteile)
        {
            bisher += cent;
            var ziel = (long)Math.Round((decimal)betrag * bisher / gesamt, MidpointRounding.AwayFromZero);
            if (ziel != verteilt)
            {
                ergebnis.Add((wohin, ziel - verteilt));
            }

            verteilt = ziel;
        }

        return ergebnis;
    }
}
