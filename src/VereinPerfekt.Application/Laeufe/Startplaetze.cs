using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Application.Laeufe;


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
    public static async Task<long> FordernAsync(Datenbank db, Vorgang vorgang, Guid bestellungId, DateOnly heute, DateOnly lauftag, IReadOnlyCollection<(Laufstart Start, string Wettbewerb, int Cent)> posten,
        CancellationToken abbruch)
    {
        // Kein Name im Beleg: Er bliebe sonst nach der Löschfrist stehen.
        return (await BestellDienst.FordernAsync(db, vorgang, bestellungId, Startgeldregel.Faellig(heute, lauftag),
            posten.Select(p => new Forderungsposition { LaufstartId = p.Start.Id, Art = Positionsart.Startgeld, BetragCent = p.Cent, Text = $"Startplatz {p.Wettbewerb}" }), abbruch)).Cent;
    }

    /// <summary>Frei ist ein Platz nur, wenn nie etwas gefordert wurde: Ein Storno macht ihn nicht kostenlos.</summary>
    public static async Task<Dictionary<Guid, Startgeldstand>> StaendeAsync(Datenbank db, IReadOnlyCollection<Guid> starts, CancellationToken abbruch)
    {
        var staende = await Startgeldregel.StaendeAsync(db, db.Q<Forderungsposition>().Where(p => p.LaufstartId != null && starts.Contains(p.LaufstartId.Value)), p => p.LaufstartId!.Value, starts, abbruch);
        return staende.ToDictionary(s => s.Key, s => s.Value == Startgeldstand.Erlassen ? Startgeldstand.Offen : s.Value);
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

        return await Startgeldregel.ZuruecknehmenAsync(db, vorgang, db.Q<Forderungsposition>().Where(p => p.LaufstartId == start.Id),
            db.Q<Forderungsposition>().Where(p => p.LaufstartId != start.Id && db.Q<Laufstart>().Any(s => s.Id == p.LaufstartId && s.BeendetDurchId == null)), Startgeldregel.Faellig(heute, lauftag), abbruch);
    }

    public static IQueryable<Laufstart> DesLaufs(Datenbank db, Guid laufId) => db.Q<Laufstart>().Where(s => db.Q<Laufwettbewerb>().Any(w => w.Id == s.LaufwettbewerbId && w.LaufId == laufId));

    /// <summary>Geltende Namensfreigaben (jüngster Eintrag; leer = widerrufen). Wer fehlt, hat nie eingewilligt.</summary>
    public static async Task<Dictionary<Guid, Einwilligende?>> NamensfreigabenAsync(Datenbank db, IQueryable<Laufstart> starts, CancellationToken abbruch) =>
        (await (from f in db.Q<Namensfreigabe>()
                join s in starts on f.LaufstartId equals s.Id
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
