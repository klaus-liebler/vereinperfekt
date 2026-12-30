using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Bezahlt, aber noch nicht auf dem Vereinskonto. Erstattungen und Rückbuchungen stehen mit Minus dabei.</summary>
/// <param name="ZahlungId">Zahlung.</param>
/// <param name="Tag">Tag der Zahlung.</param>
/// <param name="BetragCent">Positiv = Eingang.</param>
/// <param name="Quelle">Wer das Geld gerade hat: Kartengerät, PayPal oder der Zahlungsanbieter.</param>
/// <param name="Forderung">Nummer der Forderung.</param>
public sealed record Transitposten(Guid ZahlungId, DateOnly Tag, long BetragCent, string Quelle, int Forderung);

/// <param name="Text">Für Menschen.</param>
/// <param name="Zahlungen">Zahlungen, aus denen die Auszahlung vermutlich besteht.</param>
public sealed record Transitvorschlag(string Text, IReadOnlyList<Guid> Zahlungen);

/// <param name="Unterwegs">Alles, was noch nicht auf dem Konto angekommen ist, die ältesten zuerst.</param>
/// <param name="Vorschlaege">Je offenem Umsatz, der nach einer Auszahlung aussieht.</param>
/// <param name="Gebuehr">So wurde die letzte Gebühr gebucht.</param>
public sealed record Transitansicht(IReadOnlyList<Transitposten> Unterwegs, IReadOnlyDictionary<Guid, Transitvorschlag> Vorschlaege, Kontierung? Gebuehr);

/// <summary>Sucht die Zahlungen zu einer Auszahlung: ohne Datenbank, die ältesten zuerst, ganze Tage vor einzelnen Zahlungen.</summary>
public static class Transitregeln
{
    /// <summary>Mehr behält kein üblicher Anbieter ein; nur für Vorschläge und die Rückfrage, keine Sperre.</summary>
    public static bool Ueblich(long summeCent, long gebuehrCent, int zahlungen) => gebuehrCent >= 0 && gebuehrCent <= (Math.Abs(summeCent) / 25) + (50 * zahlungen);

    /// <param name="umsatzCent">Offener Betrag des Kontoumsatzes.</param>
    /// <param name="tag">Buchungstag; spätere Zahlungen können nicht enthalten sein.</param>
    /// <param name="unterwegs">Zahlungen aller Quellen.</param>
    public static Transitvorschlag? Vorschlagen(long umsatzCent, DateOnly tag, IEnumerable<Transitposten> unterwegs)
    {
        ArgumentNullException.ThrowIfNull(unterwegs);
        var moeglich = new List<(int Rang, long Gebuehr, List<Transitposten> Posten)>();
        foreach (var quelle in unterwegs.Where(p => p.Tag <= tag).GroupBy(p => p.Quelle))
        {
            var posten = quelle.OrderBy(p => p.Tag).ThenBy(p => p.ZahlungId).ToList();
            var tage = posten.GroupBy(p => p.Tag).Select(g => g.ToList()).ToList();
            Merken(0, Enumerable.Range(1, tage.Count).Select(n => tage.Take(n).SelectMany(t => t).ToList()));
            Merken(1, tage);
            Merken(2, Enumerable.Range(1, posten.Count).Select(n => posten.Take(n).ToList()));
        }

        // Was genau aufgeht, geht vor; danach ganze Tage vor einzelnen Zahlungen und die kleinere Gebühr.
        var (_, gebuehr, beste) = moeglich.OrderBy(m => m.Gebuehr != 0).ThenBy(m => m.Rang).ThenBy(m => m.Gebuehr).FirstOrDefault();
        return beste is null ? null
            : new($"Auszahlung {beste[0].Quelle}, {beste.Count} {(beste.Count == 1 ? "Zahlung" : "Zahlungen")}" + (gebuehr > 0 ? $", {Geld.Text(gebuehr)} Gebühr" : ""), [.. beste.Select(p => p.ZahlungId)]);

        void Merken(int rang, IEnumerable<List<Transitposten>> gruppen) =>
            moeglich.AddRange(gruppen.Select(g => (Rang: rang, Summe: g.Sum(p => p.BetragCent), Posten: g)).Where(g => Math.Sign(g.Summe) == Math.Sign(umsatzCent) && Ueblich(g.Summe, g.Summe - umsatzCent, g.Posten.Count))
                .Select(g => (g.Rang, g.Summe - umsatzCent, g.Posten)));
    }
}

/// <summary>
/// Geld, das über einen Zahlungsanbieter oder das Kartengerät läuft (FA-322). Es zählt am Tag der Zahlung als Einnahme; kommt die Auszahlung auf dem Konto an,
/// wird sie diesen Zahlungen zugeordnet und nicht noch einmal gebucht. Was der Anbieter einbehalten hat, ist eine eigene Ausgabe. Unterwegs ist, was keinem
/// Kontoumsatz zugeordnet ist; ein eigenes Konto dafür gibt es nicht.
/// </summary>
public sealed class GeldtransitDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BuchhaltungsDienst buchhaltung)
{
    private static readonly string[] Kartenwoerter = ["KARTENZAHL", "KARTENUMS", "GIROCARD", "TERMINAL"];

    /// <summary>Zahlungen, die nicht direkt auf dem Konto oder in der Barkasse landen.</summary>
    internal static IQueryable<Zahlung> Zahlungen(Datenbank db) => db.Q<Zahlung>().Where(z => z.Art == Zahlungsart.Online || z.Art == Zahlungsart.Karte);

    public async Task<Transitansicht> AnsichtAsync(CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, buchhaltung.Heute, abbruch)).Sicherstellen();
        var unterwegs = await UnterwegsAsync(abbruch);
        if (unterwegs.Count == 0)
        {
            return new([], new Dictionary<Guid, Transitvorschlag>(), null);
        }

        var auszahlungen = from u in db.Q<Kontoumsatz>()
                           join x in db.Q<Umsatzzuordnung>() on u.Id equals x.KontoumsatzId
                           join z in Zahlungen(db) on x.ZahlungId equals z.Id
                           where x.BeendetDurchId == null
                           select new { u.GegenIban, x.AngelegtDurchId, Umsatz = u.Id };
        var konten = await auszahlungen.Where(a => a.GegenIban != null).Select(a => a.GegenIban!).Distinct().ToListAsync(abbruch);
        var vorschlaege = new Dictionary<Guid, Transitvorschlag>();
        var frei = unterwegs.ToList();
        foreach (var (umsatz, rest) in await KontoauszugDienst.OffeneAsync(db, null, abbruch))
        {
            var passend = konten.Contains(umsatz.GegenIban ?? "") ? frei : frei.Where(p => Genannt(umsatz, p.Quelle)).ToList();
            if (rest == umsatz.BetragCent && Transitregeln.Vorschlagen(rest, umsatz.Buchungstag, passend) is { } v)
            {
                vorschlaege[umsatz.Id] = v;
                frei.RemoveAll(p => v.Zahlungen.Contains(p.ZahlungId));   // jede Zahlung nur in einem Vorschlag
            }
        }

        var gebuehr = await (from b in db.Q<Buchung>()
                             join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id
                             where k.BeendetDurchId == null && b.StornierteBuchungId == null && b.BetragCent < 0 && auszahlungen.Any(a => a.Umsatz == b.KontoumsatzId && a.AngelegtDurchId == b.VorgangId)
                             orderby b.Nummer descending
                             select new Kontierung(k.Id, b.EinheitId, null)).FirstOrDefaultAsync(abbruch)
                      ?? await db.Q<Buchungskategorie>().Where(k => k.BeendetDurchId == null && k.Name == "Bankgebühren").Select(k => new Kontierung(k.Id, null, null)).FirstOrDefaultAsync(abbruch);
        return new(unterwegs, vorschlaege, gebuehr);
    }

    /// <summary>Ordnet eine Auszahlung den Zahlungen zu, aus denen sie besteht, und bucht als Ausgabe, was der Anbieter einbehalten hat.</summary>
    /// <param name="umsatzId">Kontoumsatz.</param>
    /// <param name="zahlungen">Enthaltene Zahlungen, auch Erstattungen. Ergeben sie weniger als den Umsatz, bleibt der Rest offen, z. B. für Verkäufe außerhalb des Programms.</param>
    /// <param name="gebuehr">Kategorie der Gebühr; nur nötig, wenn etwas fehlt.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> ZuordnenAsync(Guid umsatzId, IReadOnlyCollection<Guid> zahlungen, Kontierung? gebuehr, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(zahlungen);
        (await buchhaltung.DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var (umsatz, rest) = (await KontoauszugDienst.OffeneAsync(db, umsatzId, abbruch)).FirstOrDefault();
        if (umsatz is null)
        {
            throw new FachlicherFehler("UMSATZ_ERLEDIGT", "Dieser Umsatz ist schon ganz zugeordnet.");
        }

        var gewaehlt = (await UnterwegsAsync(abbruch)).Where(p => zahlungen.Contains(p.ZahlungId)).ToList();
        if (gewaehlt.Count == 0 || gewaehlt.Count != zahlungen.Distinct().Count())
        {
            throw new FachlicherFehler("ZAHLUNG_ZUGEORDNET", gewaehlt.Count == 0 ? "Bitte mindestens eine Zahlung wählen." : "Eine der Zahlungen ist inzwischen einem anderen Umsatz zugeordnet. Bitte neu wählen.");
        }

        var summe = gewaehlt.Sum(p => p.BetragCent);
        if (Math.Sign(summe) != Math.Sign(rest))
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", $"Die gewählten Zahlungen ergeben {Geld.Text(summe)}, auf dem Konto sind es {Geld.Text(rest)}.");
        }

        var einbehalten = summe - rest;
        if (einbehalten > 0 && gebuehr is null)
        {
            throw new FachlicherFehler("KATEGORIE_FEHLT", $"Es fehlen {Geld.Text(einbehalten)}, vermutlich die Gebühr. Bitte dafür eine Kategorie wählen.");
        }

        var vorgang = db.NeuerVorgang("Auszahlung zugeordnet", ausfuehrung, zeit);
        foreach (var p in gewaehlt)
        {
            var x = new Umsatzzuordnung { KontoumsatzId = umsatz.Id, ZahlungId = p.ZahlungId };
            x.AngelegtVon(vorgang);
            db.Add(x);
        }

        if (einbehalten > 0)
        {
            await buchhaltung.GebuehrBuchenAsync(umsatz, einbehalten, gebuehr!, vorgang, abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{gewaehlt.Count} {(gewaehlt.Count == 1 ? "Zahlung ist" : "Zahlungen sind")} auf dem Konto angekommen."
                                    + (einbehalten > 0 ? $" {Geld.Text(einbehalten)} Gebühr sind als Ausgabe gebucht." : einbehalten < 0 ? $" {Geld.Text(-einbehalten)} sind noch offen." : ""),
            new Folgeschritt("Kontoauszug", "/finanzen/auszug", true));
    }

    /// <summary>Löst alle Auszahlungszuordnungen eines Umsatzes und hebt die Gebühr dazu auf. Die Zahlungen selbst bleiben, sie sind wieder unterwegs.</summary>
    public async Task<NaechsteSchritte> LoesenAsync(Guid umsatzId, CancellationToken abbruch = default)
    {
        (await buchhaltung.DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var zuordnungen = await db.Q<Umsatzzuordnung>().Where(x => x.KontoumsatzId == umsatzId && x.BeendetDurchId == null && Zahlungen(db).Any(z => z.Id == x.ZahlungId)).ToListAsync(abbruch);
        if (zuordnungen.Count == 0)
        {
            throw new FachlicherFehler("ZUORDNUNG_UNBEKANNT", "Diese Zuordnung gibt es nicht mehr.");
        }

        var vorgang = db.NeuerVorgang("Auszahlung gelöst", ausfuehrung, zeit);
        var damals = zuordnungen.Select(x => x.AngelegtDurchId).Distinct().ToList();
        zuordnungen.ForEach(x => x.BeendetVon(vorgang));
        foreach (var b in await db.Q<Buchung>().AsNoTracking().Where(b => b.KontoumsatzId == umsatzId && damals.Contains(b.VorgangId) && !db.Q<Buchung>().Any(s => s.StornierteBuchungId == b.Id)).ToListAsync(abbruch))
        {
            await buchhaltung.GebuehrAufhebenAsync(b, vorgang, abbruch);
            await db.SaveChangesAsync(abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Auszahlung ist gelöst, {zuordnungen.Count} {(zuordnungen.Count == 1 ? "Zahlung ist" : "Zahlungen sind")} wieder unterwegs.", new Folgeschritt("Kontoauszug", "/finanzen/auszug", true));
    }

    private async Task<List<Transitposten>> UnterwegsAsync(CancellationToken abbruch) =>
        (await (from z in Zahlungen(db)
                join f in db.Q<Forderung>() on z.ForderungId equals f.Id
                join o in db.Q<Onlinezahlung>() on z.OnlinezahlungId equals (Guid?)o.Id into os
                from o in os.DefaultIfEmpty()
                where !db.Q<Umsatzzuordnung>().Any(x => x.ZahlungId == z.Id && x.BeendetDurchId == null)
                orderby z.Buchungstag, z.Id
                select new { z.Id, z.Buchungstag, z.BetragCent, f.Nummer, Zahlart = (Onlinezahlart?)o.Zahlart, o.Anbieter }).ToListAsync(abbruch))
        // PayPal zahlt auf das PayPal-Konto des Vereins aus, nicht über den Anbieter ⚑ prüfen; mischen bleibt deshalb möglich.
        .Select(z => new Transitposten(z.Id, z.Buchungstag, z.BetragCent, z.Zahlart switch { null => "Kartengerät", Onlinezahlart.PayPal => "PayPal", _ => z.Anbieter }, z.Nummer)).ToList();

    private static bool Genannt(Kontoumsatz u, string quelle)
    {
        var text = $"{u.Gegenname} {u.Verwendungszweck}".ToUpperInvariant();
        return quelle == "Kartengerät" ? Kartenwoerter.Any(w => text.Contains(w, StringComparison.Ordinal)) : text.Contains(quelle.Split(' ')[0].ToUpperInvariant(), StringComparison.Ordinal);
    }
}
