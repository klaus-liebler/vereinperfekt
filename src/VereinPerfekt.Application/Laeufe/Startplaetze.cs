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

    /// <summary>Preis eines Startplatzes nach Tag, Alter, Kontingent und Rabattcode (FA-2302).</summary>
    /// <param name="preise">Preise des Wettbewerbs.</param>
    /// <param name="tag">Tag der Anmeldung.</param>
    /// <param name="geburtsjahr">Wer startet.</param>
    /// <param name="laufjahr">Jahr des Laufs.</param>
    /// <param name="belegt">So viele Startplätze des Wettbewerbs sind vorher belegt.</param>
    /// <param name="rabatt">Rabattcode der Anmeldung.</param>
    public static int Preis(IEnumerable<Startpreis> preise, DateOnly tag, int geburtsjahr, int laufjahr, int belegt, Laufrabatt? rabatt) =>
        Laufregeln.Rabattiert(Laufregeln.Preis(preise.ToList(), tag, geburtsjahr, laufjahr, belegt) ?? throw new FachlicherFehler("KEIN_PREIS", "Für diesen Wettbewerb fehlt ein gültiger Preis. Bitte beim Verein melden."), rabatt);

    /// <summary>So viele Startplätze nutzen den Code; Abgemeldete geben ihn wieder frei.</summary>
    public static Task<int> GenutztAsync(Datenbank db, Guid rabattId, CancellationToken abbruch) => db.Q<Laufstart>().CountAsync(s => s.LaufrabattId == rabattId && s.BeendetDurchId == null, abbruch);

    private static Forderungsposition Position(Guid start, string wettbewerb, long cent) => new() { LaufstartId = start, Art = Positionsart.Startgeld, BetragCent = cent, Text = $"Startplatz {wettbewerb}" };

    /// <summary>Fordert das Startgeld für neue Startplätze einer Meldung in einer Forderung; was nichts kostet, fehlt darin.</summary>
    /// <returns>Geforderter Betrag.</returns>
    public static async Task<long> FordernAsync(Datenbank db, Vorgang vorgang, Guid bestellungId, DateOnly heute, DateOnly lauftag, IReadOnlyCollection<(Laufstart Start, string Wettbewerb, int Cent)> posten,
        CancellationToken abbruch, int spende = 0)
    {
        // Kein Name im Beleg: Er bliebe sonst nach der Löschfrist stehen.
        var positionen = posten.Select(p => Position(p.Start.Id, p.Wettbewerb, p.Cent)).ToList();
        if (spende > 0 && posten.Count > 0)
        {
            positionen.Add(new() { LaufstartId = posten.First().Start.Id, Art = Positionsart.Spendenaufschlag, BetragCent = spende, Text = "Spende" });
        }

        return (await BestellDienst.FordernAsync(db, vorgang, bestellungId, Startgeldregel.Faellig(heute, lauftag), positionen, abbruch)).Cent;
    }

    /// <summary>
    /// Passt das Startgeld eines Platzes an, z. B. nach dem Ummelden. Offenes wird storniert und zusammen mit den übrigen Plätzen neu gefordert, zu Gezahltem kommt nur der
    /// Unterschied. Was zu viel gezahlt ist, erstattet die Kasse nach der Ausschreibung (⚑); von selbst geschieht nichts. Speichert.
    /// </summary>
    /// <param name="db">Datenbank.</param>
    /// <param name="vorgang">Vorgang des rufenden Dienstes.</param>
    /// <param name="start">Startplatz.</param>
    /// <param name="wettbewerb">Name des Wettbewerbs für den Beleg.</param>
    /// <param name="soll">Neuer Preis, berechnet aus dem bisher geforderten Betrag.</param>
    /// <param name="heute">Heute.</param>
    /// <param name="lauftag">Tag des Laufs.</param>
    /// <param name="abbruch">Abbruch.</param>
    /// <returns>Was für diesen Platz noch dazukommt und was zu viel gezahlt ist.</returns>
    public static async Task<(long Dazu, long Zuviel)> NeuBerechnenAsync(Datenbank db, Vorgang vorgang, Laufstart start, string wettbewerb, Func<long, long> soll, DateOnly heute, DateOnly lauftag,
        CancellationToken abbruch)
    {
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var gueltig = db.Q<Forderungsposition>().Where(p => p.LaufstartId == start.Id && p.Art == Positionsart.Startgeld && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == p.ForderungId));
        var bisher = await gueltig.SumAsync(p => p.BetragCent, abbruch);
        var ziel = soll(bisher);
        if (ziel == bisher)
        {
            return (0, 0);
        }

        var (_, storniert) = await Startgeldregel.StornierenAsync(db, vorgang, gueltig,
            db.Q<Forderungsposition>().Where(p => (p.LaufstartId != start.Id || p.Art == Positionsart.Spendenaufschlag) && db.Q<Laufstart>().Any(s => s.Id == p.LaufstartId && s.BeendetDurchId == null)), abbruch);
        var rest = ziel - await gueltig.SumAsync(p => p.BetragCent, abbruch);
        var positionen = storniert.SelectMany(s => s.Uebrig).ToList();
        if (rest > 0 || (ziel == 0 && storniert.Count > 0))
        {
            positionen.Insert(0, Position(start.Id, wettbewerb, Math.Max(0, rest)));
        }

        await BestellDienst.FordernAsync(db, vorgang, start.BestellungId, Startgeldregel.Faellig(heute, lauftag), positionen, abbruch, auchKostenloses: true);
        await db.SaveChangesAsync(abbruch);
        return (Math.Max(0, rest), Math.Max(0, -rest));
    }

    /// <summary>Frei ist ein Platz nur, wenn nie etwas gefordert wurde: Ein Storno macht ihn nicht kostenlos.</summary>
    public static async Task<Dictionary<Guid, Startgeldstand>> StaendeAsync(Datenbank db, IReadOnlyCollection<Guid> starts, CancellationToken abbruch)
    {
        var staende = await Startgeldregel.StaendeAsync(db, db.Q<Forderungsposition>().Where(p => p.LaufstartId != null && p.Art == Positionsart.Startgeld && starts.Contains(p.LaufstartId.Value)), p => p.LaufstartId!.Value, starts, abbruch);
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

    /// <summary>Vermerkt die Ausgabe der Startunterlagen oder nimmt sie zurück (UC-2306).</summary>
    public static void Ausgeben(Laufstart s, bool ausgegeben, Vorgang vorgang)
    {
        if (ausgegeben && s is { Startnummer: null, BegleiteterStartId: null })
        {
            throw new FachlicherFehler("KEINE_NUMMER", "Es gibt noch keine Startnummer: Das Startgeld ist offen oder der Start steht auf der Warteliste.");
        }

        s.GeaendertVon(vorgang);
        (s.AusgegebenDurch, s.AusgegebenDurchId) = (ausgegeben ? vorgang : null, ausgegeben ? vorgang.Id : null);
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
