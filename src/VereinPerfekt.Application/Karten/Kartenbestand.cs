using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Karten;

/// <param name="PlatzId">Leer bei freier Platzwahl.</param>
/// <param name="PreisId">Gewählte Kartenart.</param>
public sealed record Kartenwunsch(Guid? PlatzId, Guid PreisId);

/// <summary>Eine Karte, wie sie auf Seiten, Listen und im PDF steht.</summary>
/// <param name="Platz">Z. B. „Parkett, Reihe 3, Platz 12“, sonst „Freie Platzwahl“.</param>
/// <param name="Art">Diskret: „ermäßigt“ ohne Grund (Q-26).</param>
/// <param name="Code">Leer, solange nicht bezahlt.</param>
public sealed record Kartenzeile(Guid Id, Guid BestellungId, string Platz, string Art, int BetragCent, string? Code, bool Entwertet, bool Ungueltig);

/// <param name="Laeuft">Beim Anbieter ist eine Zahlung begonnen und noch nicht entschieden.</param>
internal sealed record Geldstand(long SollCent, long IstCent, bool Laeuft)
{
    public long OffenCent => SollCent - IstCent;
}

/// <summary>
/// Karten und ihr Geld, gemeinsam für Gäste, Abendkasse und Automatik. Ohne Rechteprüfung und ohne zu speichern; gerufen in deren Transaktion unter
/// <see cref="Sperre"/>.
/// </summary>
internal static class Kartenbestand
{
    public static string Sperre(Guid verkaufId) => $"Karten:{verkaufId}";

    public static FachlicherFehler Unbekannt() => new("VERKAUF_UNBEKANNT", "Diesen Kartenverkauf gibt es nicht (mehr).");

    public static async Task<(Kartenverkauf Verkauf, Veranstaltung Veranstaltung)> LadenAsync(Datenbank db, Guid id, CancellationToken abbruch)
    {
        var k = await db.Q<Kartenverkauf>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        return (k, await db.Q<Veranstaltung>().SingleAsync(v => v.Id == k.VeranstaltungId, abbruch));
    }

    public static DateTimeOffset Beginn(Kartenverkauf k, Veranstaltung v) => Kartenregeln.Beginn(v.Datum, k.Beginn);

    public static Task<List<Kartenpreis>> PreiseAsync(Datenbank db, Guid verkaufId, CancellationToken abbruch) =>
        db.Q<Kartenpreis>().AsNoTracking().Where(p => p.KartenverkaufId == verkaufId && p.BeendetDurchId == null).OrderBy(p => p.Id).ToListAsync(abbruch);

    /// <summary>
    /// Hält Plätze für eine Bestellung und fordert den Eintritt. Doppelt vergeben kann die Datenbank keinen Platz; die Prüfung hier nennt nur den Grund.
    /// </summary>
    /// <param name="db">Datenbank.</param>
    /// <param name="vorgang">Bestellung oder Verkauf.</param>
    /// <param name="bestellungId">Neue Bestellung.</param>
    /// <param name="k">Verkauf.</param>
    /// <param name="faellig">Bis wann zu zahlen ist.</param>
    /// <param name="wuensche">Je Karte Platz und Preis.</param>
    /// <param name="gast">Regeln für Gäste: keine Freikarten, Begleitplätze nur mit Rollstuhlplatz. Die Kasse darf abweichen, sie sieht, wer kommt.</param>
    /// <param name="abbruch">Abbruch.</param>
    /// <returns>Geforderter Betrag und die neuen Karten.</returns>
    public static async Task<(long Cent, List<Karte> Karten)> HaltenAsync(Datenbank db, Vorgang vorgang, Guid bestellungId, Kartenverkauf k, DateOnly faellig, IReadOnlyList<Kartenwunsch> wuensche, bool gast,
        CancellationToken abbruch)
    {
        var preise = (await PreiseAsync(db, k.Id, abbruch)).ToDictionary(p => p.Id);
        var ids = wuensche.Select(w => w.PlatzId).OfType<Guid>().ToList();
        if (ids.Count != (k.SaalplanId is null ? 0 : wuensche.Count) || ids.Distinct().Count() != ids.Count)
        {
            throw new FachlicherFehler("PLATZ_FEHLT", "Bitte für jede Karte einen eigenen Platz auswählen.");
        }

        var plaetze = await db.Q<Platz>().AsNoTracking().Where(p => ids.Contains(p.Id) && p.SaalplanId == k.SaalplanId && p.BeendetDurchId == null).ToDictionaryAsync(p => p.Id, abbruch);
        if (plaetze.Count != ids.Count || await BelegtAsync(db, k.Id, ids, abbruch))
        {
            throw new FachlicherFehler("PLATZ_VERGEBEN", "Einer dieser Plätze ist gerade vergeben worden. Bitte einen anderen auswählen.");
        }

        if (await FreiAsync(db, k, abbruch) is { } frei && frei < wuensche.Count)
        {
            throw new FachlicherFehler("AUSVERKAUFT", frei <= 0 ? "Es gibt keine freien Karten mehr." : $"Es sind nur noch {frei} Karten frei.");
        }

        foreach (var w in wuensche)
        {
            if (!preise.TryGetValue(w.PreisId, out var p) || (p.PlatzgruppeId is { } g && (w.PlatzId is not { } platz || plaetze[platz].PlatzgruppeId != g)) || (gast && p.Art == Kartenart.Freikarte))
            {
                throw new FachlicherFehler("PREIS_UNBEKANNT", "Bitte für jede Karte einen passenden Preis wählen. Die Preise haben sich vielleicht gerade geändert.");
            }
        }

        if (gast && Kartenregeln.Hindernis([.. plaetze.Values.Select(p => p.Art)], [.. wuensche.Select(w => preise[w.PreisId].Art)]) is { } grund)
        {
            throw new FachlicherFehler("AUSWAHL", grund);
        }

        var karten = wuensche.Select((w, i) => new Karte { Id = Ids.Neu(vorgang.Zeitpunkt.AddMilliseconds(i)), BestellungId = bestellungId, KartenverkaufId = k.Id, KartenpreisId = w.PreisId, PlatzId = w.PlatzId }).ToList();
        karten.ForEach(x => x.AngelegtVon(vorgang));
        db.AddRange(karten);
        return (await FordernAsync(db, vorgang, bestellungId, faellig, karten.Select(x => (x.Id, preise[x.KartenpreisId].BetragCent)), abbruch), karten);
    }

    public static Task<bool> BelegtAsync(Datenbank db, Guid verkaufId, IReadOnlyCollection<Guid> plaetze, CancellationToken abbruch) =>
        db.Q<Karte>().AnyAsync(x => x.KartenverkaufId == verkaufId && x.PlatzId != null && plaetze.Contains(x.PlatzId.Value) && x.BeendetDurchId == null, abbruch);

    /// <summary>Freie Karten bei freier Platzwahl; mit Saalplan leer.</summary>
    public static async Task<int?> FreiAsync(Datenbank db, Kartenverkauf k, CancellationToken abbruch) =>
        k.Kontingent is { } kontingent ? kontingent - await db.Q<Karte>().CountAsync(x => x.KartenverkaufId == k.Id && x.BeendetDurchId == null, abbruch) : null;

    /// <summary>Kein Platz und keine Art im Beleg: Der Grund einer Ermäßigung geht die Buchhaltung nichts an.</summary>
    private static Task<long> FordernAsync(Datenbank db, Vorgang vorgang, Guid bestellungId, DateOnly faellig, IEnumerable<(Guid Karte, int Cent)> karten, CancellationToken abbruch) =>
        BestellDienst.FordernAsync(db, vorgang, bestellungId, faellig,
            karten.Select(x => new Forderungsposition { KarteId = x.Karte, Art = Positionsart.Eintritt, BetragCent = x.Cent, Text = "Eintrittskarte" }), abbruch);

    /// <summary>Stellt gehaltene Karten aus: Erst jetzt gelten sie und haben einen Code.</summary>
    public static void Ausstellen(Vorgang vorgang, IEnumerable<Karte> karten)
    {
        foreach (var k in karten.Where(k => k.Code is null))
        {
            (k.Code, k.AusgestelltDurch, k.AusgestelltDurchId) = (Kartenregeln.NeuerCode(), vorgang, vorgang.Id);
            k.GeaendertVon(vorgang);
        }
    }

    /// <summary>Geld je Bestellung über alle nicht stornierten Forderungen; wer fehlt, schuldet nichts.</summary>
    public static async Task<Dictionary<Guid, Geldstand>> GeldAsync(Datenbank db, IReadOnlyCollection<Guid> bestellungen, CancellationToken abbruch)
    {
        var zeilen = await Forderungen(db, bestellungen)
            .Select(f => new { f.Id, Bestellung = f.BestellungId!.Value, Soll = db.Q<Forderungsposition>().Where(p => p.ForderungId == f.Id).Sum(p => (long)p.BetragCent), Ist = db.Q<Zahlung>().Where(z => z.ForderungId == f.Id).Sum(z => z.BetragCent) })
            .ToListAsync(abbruch);
        var ids = zeilen.Select(z => z.Id).ToList();
        var laufend = (await OnlinezahlungsDienst.Laufende(db).Where(o => ids.Contains(o.ForderungId)).Select(o => o.ForderungId).ToListAsync(abbruch)).ToHashSet();
        return zeilen.GroupBy(z => z.Bestellung).ToDictionary(g => g.Key, g => new Geldstand(g.Sum(z => z.Soll), g.Sum(z => z.Ist), g.Any(z => laufend.Contains(z.Id))));
    }

    /// <summary>Nicht stornierte Forderungen der Bestellungen.</summary>
    public static IQueryable<Forderung> Forderungen(Datenbank db, IReadOnlyCollection<Guid> bestellungen) =>
        db.Q<Forderung>().Where(f => f.BestellungId != null && bestellungen.Contains(f.BestellungId.Value) && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id));

    /// <summary>
    /// Beendet Karten. Ist noch nichts gezahlt, wird der Eintritt storniert und für die übrigen Karten der Bestellung neu gefordert. Ist schon gezahlt
    /// oder läuft gerade eine Zahlung, bleibt die Forderung stehen; erstattet wird bewusst (⚑ Regel der Rückgabe prüfen), nie von selbst.
    /// </summary>
    /// <returns>Ob schon Geld eingegangen oder unterwegs ist.</returns>
    public static async Task<bool> BeendenAsync(Datenbank db, Vorgang vorgang, Guid bestellungId, IReadOnlyCollection<Karte> karten, CancellationToken abbruch)
    {
        foreach (var k in karten)
        {
            k.BeendetVon(vorgang);
        }

        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var geld = (await GeldAsync(db, [bestellungId], abbruch)).GetValueOrDefault(bestellungId);
        if (geld is null)
        {
            return false;
        }

        if (geld.IstCent != 0 || geld.Laeuft)
        {
            return true;
        }

        await NeuFordernAsync(db, vorgang, bestellungId, [.. karten.Select(k => k.Id)], abbruch);
        return false;
    }

    /// <summary>Storniert die Forderungen einer Bestellung und fordert den Eintritt für die Karten neu, die bleiben.</summary>
    public static async Task NeuFordernAsync(Datenbank db, Vorgang vorgang, Guid bestellungId, IReadOnlyCollection<Guid> ohne, CancellationToken abbruch)
    {
        var alte = await Forderungen(db, [bestellungId]).ToListAsync(abbruch);
        alte.ForEach(f => BestellDienst.Stornieren(db, f.Id, vorgang));
        var rest = await (from k in db.Q<Karte>()
                          join p in db.Q<Kartenpreis>() on k.KartenpreisId equals p.Id
                          where k.BestellungId == bestellungId && k.BeendetDurchId == null && !ohne.Contains(k.Id)
                          select new { k.Id, p.BetragCent }).ToListAsync(abbruch);
        await FordernAsync(db, vorgang, bestellungId, alte.Max(f => f.Faellig), rest.Select(r => (r.Id, r.BetragCent)), abbruch);
    }

    public static async Task<List<Kartenzeile>> ZeilenAsync(Datenbank db, IQueryable<Karte> karten, CancellationToken abbruch) =>
        (await (from k in karten
                join p in db.Q<Kartenpreis>() on k.KartenpreisId equals p.Id
                join s in db.Q<Platz>() on k.PlatzId equals s.Id into ps
                from s in ps.DefaultIfEmpty()
                join g in db.Q<Platzgruppe>() on s.PlatzgruppeId equals g.Id into gs
                from g in gs.DefaultIfEmpty()
                orderby g.Name, s.Reihe.Length, s.Reihe, s.Nummer, k.Id
                select new { Karte = k, p.Art, p.BetragCent, Platz = s, Gruppe = g == null ? null : g.Name }).AsNoTracking().ToListAsync(abbruch))
        .Select(z => new Kartenzeile(z.Karte.Id, z.Karte.BestellungId, z.Platz is null ? "Freie Platzwahl" : Platztext(z.Gruppe, z.Platz), Anzeige.Text(z.Art), z.BetragCent, z.Karte.Code,
            z.Karte.EntwertetDurchId is not null, z.Karte.Beendet)).ToList();

    public static string Platztext(string? gruppe, Platz p) => $"{gruppe}, Reihe {p.Reihe}, Platz {p.Nummer}{(p.Art == Platzart.Sitzplatz ? "" : $" ({Anzeige.Text(p.Art)})")}";
}
