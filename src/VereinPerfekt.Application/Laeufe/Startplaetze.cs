using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Laeufe;

public enum Startgeldstand
{
    [Description("kostenlos")]
    Frei,
    [Description("Startgeld offen")]
    Offen,
    [Description("bezahlt")]
    Bezahlt,
}

/// <summary>Startplätze und ihr Startgeld, gemeinsam für Gäste, Leitung und Automatik. Ohne Rechteprüfung und ohne zu speichern; gerufen in deren Transaktion.</summary>
internal static class Startplaetze
{
    public static string Sperre(Guid laufId) => $"Lauf:{laufId}";

    /// <summary>Belegte Plätze je Wettbewerb; Begleitung und Warteliste zählen nicht.</summary>
    public static Task<Dictionary<Guid, int>> BelegtAsync(Datenbank db, Guid laufId, CancellationToken abbruch) =>
        db.Q<Laufstart>().Where(s => s.BeendetDurchId == null && !s.Warteliste && s.BegleiteterStartId == null
                                     && db.Q<Laufwettbewerb>().Any(w => w.Id == s.LaufwettbewerbId && w.LaufId == laufId))
            .GroupBy(s => s.LaufwettbewerbId).Select(g => new { g.Key, Zahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Zahl, abbruch);

    /// <summary>Fordert das Startgeld für neue Startplätze einer Meldung in einer Forderung; was nichts kostet, fehlt darin.</summary>
    /// <returns>Geforderter Betrag.</returns>
    public static async Task<long> FordernAsync(Datenbank db, Vorgang vorgang, Laufmeldung meldung, DateOnly heute, DateOnly lauftag, IReadOnlyCollection<(Laufstart Start, string Wettbewerb, int Cent)> posten,
        CancellationToken abbruch)
    {
        var bezahlen = posten.Where(p => p.Cent > 0).ToList();
        if (bezahlen.Count == 0)
        {
            return 0;
        }

        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        // Auch der Beitragslauf vergibt Nummern und sperrt dafür seinen eigenen Schlüssel.
        await db.SperrenAsync(BeitragsDienst.Sperre, abbruch);
        var f = new Forderung
        {
            Nummer = (await db.Q<Forderung>().MaxAsync(x => (int?)x.Nummer, abbruch) ?? 0) + 1, LaufmeldungId = meldung.Id,
            Faellig = heute.AddDays(14) < lauftag ? heute.AddDays(14) : lauftag > heute ? lauftag : heute,
        };
        f.Durch(vorgang);
        db.Add(f);
        // Kein Name im Beleg: Er bliebe sonst nach der Löschfrist stehen.
        db.AddRange(bezahlen.Select(p => new Forderungsposition { ForderungId = f.Id, LaufstartId = p.Start.Id, Art = Positionsart.Startgeld, BetragCent = p.Cent, Text = $"Startplatz {p.Wettbewerb}" }));
        return bezahlen.Sum(p => (long)p.Cent);
    }

    /// <summary>Frei ist ein Platz nur, wenn nie etwas gefordert wurde: Ein Storno macht ihn nicht kostenlos.</summary>
    public static async Task<Dictionary<Guid, Startgeldstand>> StaendeAsync(Datenbank db, IReadOnlyCollection<Guid> starts, CancellationToken abbruch)
    {
        var posten = await (from p in db.Q<Forderungsposition>()
                            where p.LaufstartId != null && starts.Contains(p.LaufstartId.Value)
                            select new { Start = p.LaufstartId!.Value, p.ForderungId, Storniert = db.Q<Forderungsstorno>().Any(s => s.ForderungId == p.ForderungId) }).ToListAsync(abbruch);
        var forderungen = posten.Where(p => !p.Storniert).Select(p => p.ForderungId).Distinct().ToList();
        var bezahlt = (await db.Q<Forderung>().Where(f => forderungen.Contains(f.Id)
                && db.Q<Zahlung>().Where(z => z.ForderungId == f.Id).Sum(z => z.BetragCent) >= db.Q<Forderungsposition>().Where(p => p.ForderungId == f.Id).Sum(p => p.BetragCent))
            .Select(f => f.Id).ToListAsync(abbruch)).ToHashSet();
        var je = posten.ToLookup(p => p.Start);
        return starts.Distinct().ToDictionary(s => s, s => !je[s].Any() ? Startgeldstand.Frei
            : je[s].Any(p => !p.Storniert) && je[s].Where(p => !p.Storniert).All(p => bezahlt.Contains(p.ForderungId)) ? Startgeldstand.Bezahlt : Startgeldstand.Offen);
    }

    /// <summary>
    /// Meldet einen Startplatz samt Begleitung ab. Ist noch nichts gezahlt, wird das Startgeld storniert und für die übrigen Plätze derselben
    /// Forderung neu gefordert. Gezahltes erstattet die Kasse nach der Ausschreibung (⚑ Regel prüfen); von selbst geschieht nichts.
    /// </summary>
    /// <returns>Ob schon Geld eingegangen ist.</returns>
    public static async Task<bool> AbmeldenAsync(Datenbank db, Vorgang vorgang, Laufstart start, DateOnly heute, DateOnly lauftag, CancellationToken abbruch)
    {
        foreach (var s in await db.Q<Laufstart>().Where(s => (s.Id == start.Id || s.BegleiteterStartId == start.Id) && s.BeendetDurchId == null).ToListAsync(abbruch))
        {
            s.BeendetVon(vorgang);
        }

        var forderungen = await db.Q<Forderungsposition>().Where(p => p.LaufstartId == start.Id && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == p.ForderungId)).Select(p => p.ForderungId).Distinct().ToListAsync(abbruch);
        var gezahlt = false;
        foreach (var id in forderungen)
        {
            await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
            if (await db.Q<Zahlung>().Where(z => z.ForderungId == id).SumAsync(z => z.BetragCent, abbruch) > 0 || await OnlinezahlungsDienst.Laufende(db).AnyAsync(o => o.ForderungId == id, abbruch))
            {
                gezahlt = true;
                continue;
            }

            var storno = new Forderungsstorno { ForderungId = id };
            storno.Durch(vorgang);
            db.Add(storno);
            var rest = await (from p in db.Q<Forderungsposition>()
                              join s in db.Q<Laufstart>() on p.LaufstartId equals s.Id
                              join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                              where p.ForderungId == id && s.Id != start.Id && s.BeendetDurchId == null
                              select new { Start = s, w.Name, p.BetragCent }).ToListAsync(abbruch);
            if (rest.Count > 0)
            {
                var meldung = await db.Q<Laufmeldung>().SingleAsync(m => m.Id == start.LaufmeldungId, abbruch);
                await FordernAsync(db, vorgang, meldung, heute, lauftag, rest.Select(r => (r.Start, r.Name, (int)r.BetragCent)).ToList(), abbruch);
            }
        }

        return gezahlt;
    }

    /// <summary>Geltende Namensfreigaben (jüngster Eintrag; leer = widerrufen). Wer fehlt, hat nie eingewilligt.</summary>
    public static async Task<Dictionary<Guid, Einwilligende?>> NamensfreigabenAsync(Datenbank db, Guid laufId, Guid? meldungId, CancellationToken abbruch) =>
        (await (from f in db.Q<Namensfreigabe>()
                join s in db.Q<Laufstart>() on f.LaufstartId equals s.Id
                where (meldungId == null || s.LaufmeldungId == meldungId) && db.Q<Laufmeldung>().Any(m => m.Id == s.LaufmeldungId && m.LaufId == laufId)
                select new { s.Id, f.Einwilligung, f.Vorgang.Zeitpunkt, Zeile = f.Id }).ToListAsync(abbruch))
        .GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.OrderBy(f => f.Zeitpunkt).ThenBy(f => f.Zeile).Last().Einwilligung);

    /// <summary>Trägt eine Einwilligung oder (leer) ihren Widerruf ein; für Minderjährige willigen nur die Erziehungsberechtigten ein.</summary>
    public static void Namensfreigeben(Datenbank db, Laufstart s, int laufjahr, Einwilligende? einwilligung, Vorgang vorgang)
    {
        if (einwilligung == Einwilligende.Selbst && Laufregeln.KannMinderjaehrigSein(s.Geburtsjahr, laufjahr))
        {
            throw new FachlicherFehler("NUR_ELTERN", "Für Minderjährige willigen die Erziehungsberechtigten ein.");
        }

        var freigabe = new Namensfreigabe { LaufstartId = s.Id, Einwilligung = einwilligung, Fassung = einwilligung is null ? null : Namensregeln.Fassung };
        freigabe.Durch(vorgang);
        db.Add(freigabe);
    }
}
