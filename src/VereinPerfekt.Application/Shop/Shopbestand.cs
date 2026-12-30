using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Shop;

/// <summary>Was jemand kaufen möchte.</summary>
/// <param name="Aufdruck">Name auf dem Rücken; nur bei Artikeln mit Aufdruck und Menge 1.</param>
/// <param name="FuerPersonId">Bei Mitgliedern: sie selbst oder ein Kind.</param>
/// <param name="Kind">Ohne Person: angekreuzt „für ein Kind“; mit Person entscheidet ihr Alter.</param>
public sealed record Warenwunsch(Guid VarianteId, int Menge, string? Aufdruck = null, int? Rueckennummer = null, Guid? FuerPersonId = null, bool Kind = false);

/// <summary>Ein bestellter Posten, wie er auf Seiten und Listen steht.</summary>
/// <param name="Fuer">Name der Person, für die ein Mitglied bestellt hat.</param>
/// <param name="Abholbereit">Liegt da und kann ausgegeben werden; eine Sammelbestellung erst nach der Lieferung.</param>
public sealed record Postenzeile(Guid Id, Guid BestellungId, Guid ArtikelId, Guid VarianteId, string Artikel, string Variante, int Menge, int EinzelCent, string? Aufdruck, int? Rueckennummer, string? Fuer, bool Abholbereit,
    bool Ausgegeben, bool Ungueltig, int ZuschussCent = 0)
{
    public long SummeCent => Math.Max(0, ((long)Menge * EinzelCent) - ZuschussCent);

    public string Text => $"{Menge} × {Artikel}{(Variante == Shopbestand.Standard ? "" : $", {Variante}")}{Druck}";

    private string Druck => (Aufdruck, Rueckennummer) switch
    {
        (null, null) => "",
        ({ } a, null) => $", Aufdruck „{a}“",
        (null, { } n) => $", Nummer {n}",
        ({ } a, { } n) => $", Aufdruck „{a}“, Nummer {n}",
    };
}

/// <summary>
/// Ware und ihr Geld, gemeinsam für Gäste, Mitglieder, Ausgabe und Automatik. Ohne Rechteprüfung und ohne zu speichern; gerufen in deren Transaktion
/// unter <see cref="Sperre"/>.
/// </summary>
internal static class Shopbestand
{
    public const string Sperre = "Shop";

    /// <summary>Name der einzigen Variante eines Artikels ohne Größen.</summary>
    public const string Standard = "Standard";

    public static Task<Shopangaben?> AngabenAsync(Datenbank db, DateOnly heute, CancellationToken abbruch) =>
        db.Gueltig<Shopangaben>(heute).AsNoTracking().FirstOrDefaultAsync(abbruch);

    /// <summary>
    /// Verfügbare Stücke je Variante: Bewegungen ohne alles Bestellte und Verkaufte. Bei einer Sammelbestellung wird die Zahl bis zur Lieferung negativ,
    /// das ist die Menge für den Lieferanten.
    /// </summary>
    public static async Task<Dictionary<Guid, int>> BestandAsync(Datenbank db, IReadOnlyCollection<Guid> varianten, CancellationToken abbruch)
    {
        var dazu = await db.Q<Bestandsbewegung>().Where(b => varianten.Contains(b.ArtikelvarianteId)).GroupBy(b => b.ArtikelvarianteId).Select(g => new { g.Key, Menge = g.Sum(b => b.Menge) }).ToDictionaryAsync(g => g.Key, g => g.Menge, abbruch);
        var weg = await db.Q<Artikelposten>().Where(p => varianten.Contains(p.ArtikelvarianteId) && p.BeendetDurchId == null).GroupBy(p => p.ArtikelvarianteId).Select(g => new { g.Key, Menge = g.Sum(p => p.Menge) })
            .ToDictionaryAsync(g => g.Key, g => g.Menge, abbruch);
        return varianten.Distinct().ToDictionary(v => v, v => dazu.GetValueOrDefault(v) - weg.GetValueOrDefault(v));
    }

    public static async Task<HashSet<Guid>> MitgliederAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await db.Gueltig<Mitgliedschaft>(heute).Where(m => personen.Contains(m.PersonId) && m.Status != Mitgliedsstatus.Ruhend).Select(m => m.PersonId).ToListAsync(abbruch)).ToHashSet();

    public static async Task<HashSet<Guid>> KinderAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var seit = heute.AddYears(-18);
        return (await db.Gueltig<Domain.Personen.Personenkern>(heute).Where(p => personen.Contains(p.PersonId) && p.Geburtsdatum > seit).Select(p => p.PersonId).ToListAsync(abbruch)).ToHashSet();
    }

    /// <summary>Legt Ware für eine Bestellung zurück; das Geld fordert der Aufrufer.</summary>
    /// <param name="db">Datenbank.</param>
    /// <param name="vorgang">Bestellung oder Verkauf.</param>
    /// <param name="b">Neue Bestellung.</param>
    /// <param name="wuensche">Artikel.</param>
    /// <param name="mitgliederpreis">Am Stand: Die Person hat gesagt, dass sie Mitglied ist. Sonst entscheidet <see cref="Warenwunsch.FuerPersonId"/>.</param>
    /// <param name="zuschussCent">Was der Verein auf jeden Posten zuzahlt, höchstens bis zum Preis.</param>
    /// <param name="heute">Tag der Bestellung.</param>
    /// <param name="abbruch">Abbruch.</param>
    /// <param name="teambestellung">Aus welchem Vorschlag an ein Team die Posten stammen.</param>
    /// <returns>Was zu fordern ist und die Posten.</returns>
    public static async Task<(List<Forderungsposition> Positionen, List<Artikelposten> Posten)> ZuruecklegenAsync(Datenbank db, Vorgang vorgang, Bestellung b, IReadOnlyList<Warenwunsch> wuensche, bool mitgliederpreis, DateOnly heute,
        CancellationToken abbruch, int zuschussCent = 0, Guid? teambestellung = null)
    {
        if (wuensche.Count == 0 || wuensche.Any(w => w.Menge is < 1 or > 1000))
        {
            throw new FachlicherFehler("ANZAHL", "Bitte mindestens ein Stück auswählen.");
        }

        var ids = wuensche.Select(w => w.VarianteId).Distinct().ToList();
        var varianten = await (from v in db.Q<Artikelvariante>()
                               join a in db.Q<Artikel>() on v.ArtikelId equals a.Id
                               where ids.Contains(v.Id) && v.BeendetDurchId == null && a.BeendetDurchId == null
                               select new { Variante = v, Artikel = a }).AsNoTracking().ToDictionaryAsync(x => x.Variante.Id, abbruch);
        var preise = (await db.Q<Artikelpreis>().AsNoTracking().Where(p => ids.Contains(p.ArtikelvarianteId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.ArtikelvarianteId);
        if (varianten.Count != ids.Count || ids.Any(v => !preise[v].Any(p => p is { Gruppe: Preisgruppe.Normal, AbMenge: 1 })))
        {
            throw new FachlicherFehler("ARTIKEL_UNBEKANNT", "Ein Artikel ist gerade aus dem Sortiment genommen worden. Bitte neu auswählen.");
        }

        foreach (var x in varianten.Values.Where(x => x.Artikel.BestellungBis < heute))
        {
            throw new FachlicherFehler("BESTELLUNG_VORBEI", $"Die Sammelbestellung „{x.Artikel.Name}“ ist seit dem {x.Artikel.BestellungBis:dd.MM.yyyy} geschlossen.");
        }

        var bestand = await BestandAsync(db, ids, abbruch);
        foreach (var g in wuensche.GroupBy(w => w.VarianteId).Where(g => varianten[g.Key].Artikel is { BestellungBis: null, Gutschein: false } && g.Sum(w => w.Menge) > bestand[g.Key]))
        {
            var x = varianten[g.Key];
            var name = x.Variante.Name == Standard ? x.Artikel.Name : $"{x.Artikel.Name}, {x.Variante.Name}";
            throw new FachlicherFehler("AUSVERKAUFT", bestand[g.Key] <= 0 ? $"„{name}“ ist gerade ausverkauft." : $"Von „{name}“ sind nur noch {bestand[g.Key]} da.");
        }

        var mitglieder = await MitgliederAsync(db, heute, wuensche.Select(w => w.FuerPersonId).OfType<Guid>().ToList(), abbruch);
        var kinder = await KinderAsync(db, heute, wuensche.Select(w => w.FuerPersonId).OfType<Guid>().ToList(), abbruch);
        var posten = new List<(Artikelposten Posten, int Cent, string Name)>();
        foreach (var (w, i) in wuensche.Select((w, i) => (w, i)))
        {
            var a = varianten[w.VarianteId].Artikel;
            var druck = string.IsNullOrWhiteSpace(w.Aufdruck) ? null : w.Aufdruck.Trim();
            if ((druck is not null || w.Rueckennummer is not null) && (!a.Aufdruck || w.Menge != 1 || druck?.Length > 20 || druck?.Any(char.IsControl) == true || w.Rueckennummer is < 0 or > 999))
            {
                throw new FachlicherFehler("AUFDRUCK", "Ein Aufdruck hat höchstens 20 Zeichen, eine Nummer liegt zwischen 0 und 999, und jedes bedruckte Stück ist ein eigener Posten.");
            }

            var preis = Shopregeln.Preis(preise[w.VarianteId], mitgliederpreis || (w.FuerPersonId is { } p && mitglieder.Contains(p)), w.FuerPersonId is { } k ? kinder.Contains(k) : w.Kind,
                wuensche.Where(x => varianten[x.VarianteId].Artikel.Id == a.Id).Sum(x => x.Menge))!;
            var zeile = new Artikelposten
            {
                Id = Ids.Neu(vorgang.Zeitpunkt.AddMilliseconds(i)), BestellungId = b.Id, ArtikelvarianteId = w.VarianteId, ArtikelpreisId = preis.Id, Menge = w.Menge, FuerPersonId = w.FuerPersonId, Aufdruck = druck, Rueckennummer = w.Rueckennummer,
                ZuschussCent = (int)Math.Min(zuschussCent, (long)w.Menge * preis.BetragCent), TeambestellungId = teambestellung,
            };
            zeile.AngelegtVon(vorgang);
            posten.Add((zeile, preis.BetragCent, a.Name));
        }

        db.AddRange(posten.Select(p => p.Posten));
        return (posten.Select(p => Position(p.Posten, p.Cent, p.Name)).ToList(), posten.Select(p => p.Posten).ToList());
    }

    public static long Betrag(Artikelposten p, int einzelCent) => Math.Max(0, ((long)p.Menge * einzelCent) - p.ZuschussCent);

    public static Forderungsposition Position(Artikelposten p, int einzelCent, string artikel) =>
        new() { ArtikelpostenId = p.Id, PersonId = p.FuerPersonId, Art = Positionsart.Ware, BetragCent = Betrag(p, einzelCent), Text = $"{p.Menge} × {artikel}" };

    public static Forderungsposition Versandposition(long cent) => new() { Art = Positionsart.Versand, BetragCent = cent, Text = "Versand" };

    /// <summary>Geltende Forderungen einer Shop-Bestellung, gleich ob ein Gast oder ein Mitglied sie zahlt.</summary>
    public static async Task<List<Forderung>> ForderungenAsync(Datenbank db, Guid bestellung, CancellationToken abbruch)
    {
        var ids = (await PaareAsync(db, [bestellung], abbruch)).Select(p => p.Forderung).ToList();
        return await db.Q<Forderung>().Where(f => ids.Contains(f.Id)).OrderBy(f => f.Nummer).ToListAsync(abbruch);
    }

    public static async Task<List<(Guid Bestellung, Guid Forderung)>> PaareAsync(Datenbank db, IReadOnlyCollection<Guid> bestellungen, CancellationToken abbruch) =>
        (await (from p in db.Q<Artikelposten>()
                join x in db.Q<Forderungsposition>() on p.Id equals x.ArtikelpostenId
                where bestellungen.Contains(p.BestellungId) && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == x.ForderungId)
                select new { p.BestellungId, x.ForderungId }).Distinct().ToListAsync(abbruch)).Select(p => (p.BestellungId, p.ForderungId)).ToList();

    public static async Task<Dictionary<Guid, Geldstand>> GeldAsync(Datenbank db, IReadOnlyCollection<Guid> bestellungen, CancellationToken abbruch) =>
        await Bestellgeld.StandAsync(db, await PaareAsync(db, bestellungen, abbruch), abbruch);

    /// <summary>Ob der Betrag gerade vom Konto abgebucht wird.</summary>
    public static async Task<bool> ImEinzugAsync(Datenbank db, Guid bestellung, CancellationToken abbruch)
    {
        var ids = (await PaareAsync(db, [bestellung], abbruch)).Select(p => p.Forderung).ToList();
        return await ZahlungsDienst.OffeneLastschriften(db).AnyAsync(l => ids.Contains(l.ForderungId), abbruch);
    }

    /// <summary>
    /// Beendet Posten; die Ware ist damit wieder im Bestand. Ist noch nichts gezahlt, wird storniert und für den Rest neu gefordert. Ist schon gezahlt
    /// oder läuft gerade eine Zahlung, bleibt die Forderung stehen; erstattet wird bewusst, nie von selbst.
    /// </summary>
    /// <returns>Ob schon Geld eingegangen oder unterwegs ist.</returns>
    public static async Task<bool> BeendenAsync(Datenbank db, Vorgang vorgang, Bestellung b, IReadOnlyCollection<Artikelposten> posten, CancellationToken abbruch)
    {
        foreach (var p in posten)
        {
            p.BeendetVon(vorgang);
        }

        await Bestellgeld.SperrenAsync(db, b.Id, abbruch);
        return (await GeldAsync(db, [b.Id], abbruch)).GetValueOrDefault(b.Id) is { } geld
            && (await ImEinzugAsync(db, b.Id, abbruch) || await Bestellgeld.AnpassenAsync(db, vorgang, b, await ForderungenAsync(db, b.Id, abbruch), geld, abbruch));
    }

    public static async Task<List<Postenzeile>> ZeilenAsync(Datenbank db, IQueryable<Artikelposten> posten, DateOnly heute, CancellationToken abbruch)
    {
        var zeilen = await (from p in posten
                            join x in db.Q<Artikelpreis>() on p.ArtikelpreisId equals x.Id
                            join v in db.Q<Artikelvariante>() on p.ArtikelvarianteId equals v.Id
                            join a in db.Q<Artikel>() on v.ArtikelId equals a.Id
                            orderby p.Id
                            select new { Posten = p, x.BetragCent, Variante = v.Name, Artikel = a.Name, ArtikelId = a.Id, Da = a.BestellungBis == null || a.EingetroffenDurchId != null }).AsNoTracking().ToListAsync(abbruch);
        var namen = await Zahlerregel.NamenAsync(db, heute, zeilen.Select(z => z.Posten.FuerPersonId).OfType<Guid>().ToList(), abbruch);
        return zeilen.Select(z => new Postenzeile(z.Posten.Id, z.Posten.BestellungId, z.ArtikelId, z.Posten.ArtikelvarianteId, z.Artikel, z.Variante, z.Posten.Menge, z.BetragCent, z.Posten.Aufdruck, z.Posten.Rueckennummer,
            z.Posten.FuerPersonId is { } f ? namen[f] : null, z.Da, z.Posten.AusgegebenDurchId is not null, z.Posten.Beendet, z.Posten.ZuschussCent)).ToList();
    }

    public static void Ausgeben(Vorgang vorgang, IEnumerable<Artikelposten> posten)
    {
        foreach (var p in posten.Where(p => p.AusgegebenDurchId is null))
        {
            (p.AusgegebenDurch, p.AusgegebenDurchId) = (vorgang, vorgang.Id);
            p.GeaendertVon(vorgang);
        }
    }
}
