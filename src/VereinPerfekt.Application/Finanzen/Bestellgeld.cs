using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Laeuft">Beim Anbieter ist eine Zahlung begonnen und noch nicht entschieden.</param>
internal sealed record Geldstand(long SollCent, long IstCent, bool Laeuft)
{
    public long OffenCent => SollCent - IstCent;
}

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
        var ist = await db.Q<Zahlung>().Where(z => ids.Contains(z.ForderungId)).GroupBy(z => z.ForderungId).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) }).ToDictionaryAsync(g => g.Key, g => g.Cent, abbruch);
        var laufend = (await OnlinezahlungsDienst.Laufende(db).Where(o => ids.Contains(o.ForderungId)).Select(o => o.ForderungId).ToListAsync(abbruch)).ToHashSet();
        return paare.GroupBy(p => p.Bestellung).ToDictionary(g => g.Key, g => new Geldstand(g.Sum(p => soll.GetValueOrDefault(p.Forderung)), g.Sum(p => ist.GetValueOrDefault(p.Forderung)), g.Any(p => laufend.Contains(p.Forderung))));
    }

    /// <summary>Bucht, was von diesen Forderungen offen ist, als vor Ort bezahlt.</summary>
    /// <returns>Kassierter Betrag.</returns>
    public static async Task<long> KassierenAsync(Datenbank db, IReadOnlyCollection<Guid> forderungen, Zahlungsart art, Guid? barkasse, DateOnly heute, Vorgang vorgang, CancellationToken abbruch)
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

        long summe = 0;
        foreach (var id in forderungen)
        {
            var offen = await db.Q<Forderungsposition>().Where(p => p.ForderungId == id).SumAsync(p => p.BetragCent, abbruch) - await db.Q<Zahlung>().Where(z => z.ForderungId == id).SumAsync(z => z.BetragCent, abbruch);
            if (offen > 0)
            {
                await ZahlenAsync(db, id, art, offen, barkasse, heute, vorgang, abbruch);
                summe += offen;
            }
        }

        return summe;
    }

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
    /// ausgeglichen; in der Kasse fehlt am Ende genau der Wert dessen, was zurückkam.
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
        var gezahlt = await db.Q<Zahlung>().Where(z => alte.Contains(z.ForderungId)).GroupBy(z => z.ForderungId).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) }).ToListAsync(abbruch);
        var rest = await KassierenAsync(db, await neuFordern(), Zahlungsart.Bar, barkasse, heute, vorgang, abbruch);   // zuerst hinein, dann heraus: der Bestand wird nie negativ
        await db.SaveChangesAsync(abbruch);
        foreach (var g in gezahlt.Where(g => g.Cent > 0))
        {
            await ZahlenAsync(db, g.Key, Zahlungsart.Bar, -g.Cent, barkasse, heute, vorgang, abbruch);
            await db.SaveChangesAsync(abbruch);
        }

        return gezahlt.Sum(g => g.Cent) - rest;
    }
}
