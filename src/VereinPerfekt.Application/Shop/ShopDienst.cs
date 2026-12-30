using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Shop;

/// <param name="Id">Leer = neue Variante.</param>
/// <param name="MitgliedCent">Leer = kein eigener Preis für Mitglieder.</param>
/// <param name="KindCent">Leer = kein Kinderpreis.</param>
/// <param name="StaffelAb">Ab so vielen Stück des Artikels gilt <paramref name="StaffelCent"/>.</param>
public sealed record Variantenangabe(Guid? Id, string Name, int PreisCent, int? MitgliedCent = null, int? Warnschwelle = null, int? KindCent = null, int? StaffelAb = null, int? StaffelCent = null);

public sealed record Artikelangaben(string Name, string? Text, bool Aufdruck, DateOnly? BestellungBis, int? Mindestmenge, IReadOnlyList<Variantenangabe> Varianten, bool Gutschein = false);

/// <param name="Bestand">Verfügbar; bei einer Sammelbestellung vor der Lieferung negativ.</param>
/// <param name="Verkauft">Bestellt oder verkauft, ohne Zurückgegebenes.</param>
public sealed record Variantenzeile(Guid Id, string Name, int PreisCent, int? MitgliedCent, int? Warnschwelle, int Bestand, int Verkauft, int? KindCent = null, int? StaffelAb = null, int? StaffelCent = null)
{
    public bool Knapp => Warnschwelle is { } w && Bestand <= w;
}

/// <param name="BildId">Leer ohne Bild.</param>
public sealed record Artikelzeile(Guid Id, string Name, string? Text, bool Veroeffentlicht, bool Aufdruck, DateOnly? BestellungBis, int? Mindestmenge, bool Eingetroffen, Guid? BildId, string? Alternativtext,
    IReadOnlyList<Variantenzeile> Varianten, bool Gutschein = false)
{
    public bool Sammelbestellung => BestellungBis is not null;

    public int Verkauft => Varianten.Sum(v => v.Verkauft);
}

public sealed record Shopeinstellung(bool Offen, string Abholung, string Bedingungen, Guid BuchungskategorieId, Guid? BarkasseId, int? VersandCent = null);

/// <param name="Einstellung">Leer, solange der Shop nicht eingerichtet ist.</param>
public sealed record Shopverwaltung(Shopeinstellung? Einstellung, IReadOnlyList<Buchungskategorie> Kategorien, IReadOnlyList<Barkasse> Kassen, IReadOnlyList<Artikelzeile> Artikel);

/// <param name="Wer">Handelnde Person.</param>
public sealed record Bewegungszeile(DateTimeOffset Wann, string Variante, Bewegungsart Art, int Menge, string? Grund, string? Wer);

/// <param name="Umsatz">Gültige Posten mal Preis im Zeitraum der Bestellung, mit dem, was der Verein zugezahlt hat.</param>
/// <param name="ZuschussCent">Davon Zuschuss des Vereins.</param>
/// <param name="EinkaufCent">Durchschnittlicher Einkaufspreis je Stück; leer, wenn er bei keinem Wareneingang angegeben ist.</param>
public sealed record Absatzzeile(string Artikel, string Variante, int Menge, long Umsatz, long ZuschussCent = 0, decimal? EinkaufCent = null)
{
    /// <summary>Umsatz ohne Einkauf; Zuschüsse sind Kosten des Vereins und stehen getrennt.</summary>
    public long? MargeCent => EinkaufCent is { } e ? Umsatz - (long)Math.Round(e * Menge, MidpointRounding.AwayFromZero) : null;
}

/// <summary>Sortiment, Bestand und Lieferantenbestellung des Vereinsshops (UC-2501, UC-2504, UC-2510).</summary>
public sealed class ShopDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    public const string Seite = "/shop/verwaltung";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfAsync(CancellationToken abbruch = default) => Kassenrechte.ShopAsync(db, ausfuehrung, Heute, abbruch);

    // ---- Lesen ----

    public async Task<Shopverwaltung> AnsichtAsync(CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        var a = await Shopbestand.AngabenAsync(db, Heute, abbruch);
        return new(a is null ? null : new(a.Offen, a.Abholung, a.Text, a.BuchungskategorieId, a.BarkasseId, a.VersandCent),
            await db.Q<Buchungskategorie>().AsNoTracking().Where(k => k.BeendetDurchId == null && (k.Sphaere == Sphaere.Zweckbetrieb || k.Sphaere == Sphaere.Wirtschaftlich)).OrderByDescending(k => k.Sphaere).ThenBy(k => k.Name).ToListAsync(abbruch),
            await db.Q<Barkasse>().AsNoTracking().Where(k => k.BeendetDurchId == null).OrderBy(k => k.Name).ToListAsync(abbruch), await ArtikelAsync(db, nurOeffentlich: false, abbruch));
    }

    internal static async Task<List<Artikelzeile>> ArtikelAsync(Datenbank db, bool nurOeffentlich, CancellationToken abbruch)
    {
        var artikel = await db.Q<Artikel>().AsNoTracking().Where(a => a.BeendetDurchId == null && (!nurOeffentlich || a.Veroeffentlicht)).OrderBy(a => a.Name).ToListAsync(abbruch);
        var ids = artikel.Select(a => a.Id).ToList();
        var varianten = await db.Q<Artikelvariante>().AsNoTracking().Where(v => ids.Contains(v.ArtikelId) && v.BeendetDurchId == null).OrderBy(v => v.Reihenfolge).ToListAsync(abbruch);
        var vids = varianten.Select(v => v.Id).ToList();
        var preise = (await db.Q<Artikelpreis>().AsNoTracking().Where(p => vids.Contains(p.ArtikelvarianteId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.ArtikelvarianteId);
        var bestand = await Shopbestand.BestandAsync(db, vids, abbruch);
        var verkauft = await db.Q<Artikelposten>().Where(p => vids.Contains(p.ArtikelvarianteId) && p.BeendetDurchId == null).GroupBy(p => p.ArtikelvarianteId).Select(g => new { g.Key, Menge = g.Sum(p => p.Menge) })
            .ToDictionaryAsync(g => g.Key, g => g.Menge, abbruch);
        var bilder = await Bilder.TexteAsync(db, artikel.Select(a => a.BildId), abbruch);
        var zeilen = varianten.Select(v => (v.ArtikelId, Zeile: new Variantenzeile(v.Id, v.Name, preise[v.Id].FirstOrDefault(p => p is { Gruppe: Preisgruppe.Normal, AbMenge: 1 })?.BetragCent ?? 0,
            preise[v.Id].FirstOrDefault(p => p.Gruppe == Preisgruppe.Mitglied)?.BetragCent, v.Warnschwelle, bestand[v.Id], verkauft.GetValueOrDefault(v.Id),
            preise[v.Id].FirstOrDefault(p => p.Gruppe == Preisgruppe.Kind)?.BetragCent, preise[v.Id].FirstOrDefault(p => p.AbMenge > 1)?.AbMenge, preise[v.Id].FirstOrDefault(p => p.AbMenge > 1)?.BetragCent))).ToLookup(v => v.ArtikelId, v => v.Zeile);
        return artikel.Select(a => new Artikelzeile(a.Id, a.Name, a.Text, a.Veroeffentlicht, a.Aufdruck, a.BestellungBis, a.Mindestmenge, a.EingetroffenDurchId is not null, a.BildId,
            a.BildId is { } b ? bilder[b] : null, [.. zeilen[a.Id]], a.Gutschein)).ToList();
    }

    /// <summary>Bild eines veröffentlichten Artikels; unveröffentlichte sieht nur, wer den Shop führt.</summary>
    public async Task<(Dateiformat Format, byte[] Inhalt)?> BildAsync(Guid bildId, CancellationToken abbruch = default)
    {
        var frei = await db.Q<Artikel>().Where(a => a.BildId == bildId).Select(a => (bool?)(a.Veroeffentlicht && a.BeendetDurchId == null)).FirstOrDefaultAsync(abbruch);
        return frei is { } f && (f || (await DarfAsync(abbruch)).Erlaubt) ? await Bilder.LadenAsync(db, bildId, abbruch) : null;
    }

    public async Task<IReadOnlyList<Bewegungszeile>> BewegungenAsync(Guid artikelId, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        var zeilen = await (from b in db.Q<Bestandsbewegung>()
                            join v in db.Q<Artikelvariante>() on b.ArtikelvarianteId equals v.Id
                            where v.ArtikelId == artikelId
                            orderby b.Id descending
                            select new { b.Vorgang.Zeitpunkt, v.Name, b.Art, b.Menge, b.Vorgang.Grund, b.Vorgang.HandelndePersonId }).Take(50).ToListAsync(abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, zeilen.Select(z => z.HandelndePersonId).OfType<Guid>().ToList(), abbruch);
        return zeilen.Select(z => new Bewegungszeile(z.Zeitpunkt, z.Name, z.Art, z.Menge, z.Grund, z.HandelndePersonId is { } p ? namen[p] : null)).ToList();
    }

    /// <summary>Absatz eines Jahres je Variante, auch von Artikeln, die es nicht mehr gibt (FA-2514).</summary>
    public async Task<IReadOnlyList<Absatzzeile>> AbsatzAsync(int jahr, CancellationToken abbruch = default)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        var (von, bis) = (Jahresbeginn(jahr), Jahresbeginn(jahr + 1));
        var einkauf = await db.Q<Bestandsbewegung>().Where(b => b.EinkaufCent != null).GroupBy(b => b.ArtikelvarianteId).Select(g => new { g.Key, Cent = (decimal)g.Sum(b => (long)b.Menge * b.EinkaufCent!.Value) / g.Sum(b => b.Menge) })
            .ToDictionaryAsync(g => g.Key, g => (decimal?)g.Cent, abbruch);
        return (await (from p in db.Q<Artikelposten>()
                       join x in db.Q<Artikelpreis>() on p.ArtikelpreisId equals x.Id
                       join v in db.Q<Artikelvariante>() on p.ArtikelvarianteId equals v.Id
                       join a in db.Q<Artikel>() on v.ArtikelId equals a.Id
                       where p.BeendetDurchId == null && p.AngelegtDurch.Zeitpunkt >= von && p.AngelegtDurch.Zeitpunkt < bis
                       group new { p.Menge, x.BetragCent, p.ZuschussCent } by new { Artikel = a.Name, Variante = v.Name, v.Reihenfolge, v.Id } into g
                       select new { g.Key, Menge = g.Sum(z => z.Menge), Umsatz = g.Sum(z => (long)z.Menge * z.BetragCent), Zuschuss = g.Sum(z => (long)z.ZuschussCent) }).ToListAsync(abbruch))
            .OrderBy(g => g.Key.Artikel, StringComparer.CurrentCulture).ThenBy(g => g.Key.Reihenfolge).Select(g => new Absatzzeile(g.Key.Artikel, g.Key.Variante, g.Menge, g.Umsatz, g.Zuschuss, einkauf.GetValueOrDefault(g.Key.Id))).ToList();
    }

    private static DateTimeOffset Jahresbeginn(int jahr)
    {
        var lokal = new DateTime(jahr, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        return new(lokal, Vereinszeit.Zone.GetUtcOffset(lokal));
    }

    // ---- Einstellungen ----

    public async Task<NaechsteSchritte> EinstellenAsync(Shopeinstellung e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfAsync(abbruch)).Sicherstellen();
        var abholung = VersammlungsDienst.Leer(e.Abholung);
        var text = VersammlungsDienst.Leer(e.Bedingungen);
        if (abholung is null or { Length: > 400 } || text is null or { Length: > 20_000 })
        {
            throw new FachlicherFehler("TEXT_FEHLT", "Bitte angeben, wo und wann abgeholt wird (höchstens 400 Zeichen), und die Regeln zu Widerruf und Rückgabe.");
        }

        if (!await db.Q<Buchungskategorie>().AnyAsync(k => k.Id == e.BuchungskategorieId && k.BeendetDurchId == null && (k.Sphaere == Sphaere.Zweckbetrieb || k.Sphaere == Sphaere.Wirtschaftlich), abbruch))
        {
            throw new FachlicherFehler("KATEGORIE", "Bitte eine Kategorie des Zweckbetriebs oder des wirtschaftlichen Geschäftsbetriebs wählen.", abhilfe: new("Kategorien", "finanzen/kategorien"));
        }

        if (e.BarkasseId is { } kasse && !await db.Q<Barkasse>().AnyAsync(k => k.Id == kasse && k.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("BARKASSE", "Diese Barkasse gibt es nicht (mehr).");
        }

        if (e.VersandCent is < 0 or > 10_000)
        {
            throw new FachlicherFehler("VERSAND", "Versandkosten liegen zwischen 0 und 100 €; leer heißt: nur Abholung.");
        }

        db.NeuBeginnen();
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(x => x.Art == Einheitsart.Verein).Select(x => x.EinheitId).FirstAsync(abbruch);
        var bisher = await db.Q<Shopangaben>().Where(a => a.EinheitId == verein && a.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Shopangaben { EinheitId = verein, Offen = e.Offen, Abholung = abholung, Text = text, BuchungskategorieId = e.BuchungskategorieId, BarkasseId = e.BarkasseId, VersandCent = e.VersandCent }, Heute, null,
            db.NeuerVorgang(e.Offen ? "Vereinsshop eingerichtet" : "Vereinsshop geschlossen", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(e.Offen ? "Gespeichert. Der Shop ist geöffnet." : "Gespeichert. Der Shop ist geschlossen; schon Bestelltes bleibt.", new Folgeschritt("Shop ansehen", "/shop", true), new Folgeschritt("Sortiment", Seite));
    }

    // ---- Artikel ----

    private async Task<Artikel> LadenAsync(Guid id, CancellationToken abbruch)
    {
        (await DarfAsync(abbruch)).Sicherstellen();
        return await db.Q<Artikel>().FirstOrDefaultAsync(a => a.Id == id && a.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("ARTIKEL_UNBEKANNT", "Diesen Artikel gibt es nicht (mehr).");
    }

    /// <summary>Legt einen Artikel an oder ändert ihn. Ein geänderter Preis gilt für neue Bestellungen; fehlende Varianten verschwinden aus dem Angebot.</summary>
    public async Task<(Guid Id, NaechsteSchritte Schritte)> SpeichernAsync(Guid? id, Artikelangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfAsync(abbruch)).Sicherstellen();
        var name = VersammlungsDienst.Kurz(e.Name, "Bitte den Artikel benennen");
        var varianten = e.Varianten.Select(v => v with { Name = VersammlungsDienst.Leer(v.Name) is null && e.Varianten.Count == 1 ? Shopbestand.Standard : VersammlungsDienst.Kurz(v.Name, "Bitte jede Größe oder Ausführung benennen") }).ToList();
        if (varianten.Count is 0 or > 50 || varianten.Select(v => v.Name).Distinct(StringComparer.CurrentCultureIgnoreCase).Count() != varianten.Count)
        {
            throw new FachlicherFehler("VARIANTEN", "Bitte 1 bis 50 Ausführungen mit verschiedenen Namen angeben.");
        }

        if (varianten.Any(v => v.PreisCent is < 1 or > Shopregeln.HoechstensPreisCent || v.MitgliedCent is < 0 || v.MitgliedCent > v.PreisCent || v.KindCent is < 0 || v.KindCent > v.PreisCent
            || v.Warnschwelle is < 0 || v.StaffelAb is null != v.StaffelCent is null || v.StaffelAb is < 2 or > Shopregeln.HoechstensJeBestellung || v.StaffelCent is < 0 || v.StaffelCent > v.PreisCent))
        {
            throw new FachlicherFehler("PREIS", $"Preise liegen zwischen 1 Cent und {Geld.Text(Shopregeln.HoechstensPreisCent)}; andere Preise sind höchstens so hoch wie der normale, und ein Staffelpreis gilt ab 2 bis {Shopregeln.HoechstensJeBestellung} Stück.");
        }

        if (e.Text?.Length > 5000 || (e.Mindestmenge is not null && (e.BestellungBis is null || e.Mindestmenge < 1)))
        {
            throw new FachlicherFehler("ANGABEN", "Die Beschreibung hat höchstens 5000 Zeichen, und eine Mindestmenge gibt es nur bei Sammelbestellungen.");
        }

        if (e.Gutschein && (e.BestellungBis is not null || e.Aufdruck || varianten.Any(v => v.MitgliedCent is not null || v.KindCent is not null || v.StaffelAb is not null || v.Warnschwelle is not null)))
        {
            throw new FachlicherFehler("GUTSCHEIN", "Ein Gutschein ist genau so viel wert, wie er kostet: ohne andere Preise, Aufdruck, Warnschwelle und Sammelbestellung.");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var vorgang = db.NeuerVorgang(id is null ? "Artikel angelegt" : "Artikel geändert", ausfuehrung, zeit);
        Artikel a;
        if (id is { } alt)
        {
            a = await LadenAsync(alt, abbruch);
            if (a.BestellungBis is null != e.BestellungBis is null && await db.Q<Artikelposten>().AnyAsync(p => p.BeendetDurchId == null && db.Q<Artikelvariante>().Any(v => v.Id == p.ArtikelvarianteId && v.ArtikelId == alt), abbruch))
            {
                throw new FachlicherFehler("ART_FEST", "Es gibt schon Bestellungen. Aus einer Sammelbestellung wird kein Lagerartikel und umgekehrt; bitte einen neuen Artikel anlegen.");
            }

            if (a.Gutschein != e.Gutschein && await db.Q<Artikelvariante>().AnyAsync(v => v.ArtikelId == alt && (db.Q<Artikelposten>().Any(p => p.ArtikelvarianteId == v.Id) || db.Q<Bestandsbewegung>().Any(b => b.ArtikelvarianteId == v.Id)), abbruch))
            {
                throw new FachlicherFehler("ART_FEST", "Diesen Artikel gab es schon zu kaufen. Für Gutscheine bitte einen neuen anlegen.");
            }

            if (a.EingetroffenDurchId is not null && a.BestellungBis != e.BestellungBis)
            {
                throw new FachlicherFehler("SCHON_GELIEFERT", "Diese Sammelbestellung ist schon geliefert. Für die nächste bitte einen neuen Artikel anlegen.");
            }

            a.GeaendertVon(vorgang);
        }
        else
        {
            a = new Artikel();
            a.AngelegtVon(vorgang);
            db.Add(a);
        }

        if (await db.Q<Artikel>().AnyAsync(x => x.Name == name && x.Id != a.Id && x.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("NAME_DOPPELT", "Einen Artikel mit diesem Namen gibt es schon.");
        }

        (a.Name, a.Text, a.Aufdruck, a.BestellungBis, a.Mindestmenge, a.Gutschein) = (name, VersammlungsDienst.Leer(e.Text), e.Aufdruck, e.BestellungBis, e.Mindestmenge, e.Gutschein);
        await VariantenAsync(a.Id, varianten, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return (a.Id, NaechsteSchritte.Mit($"„{name}“ ist gespeichert.", a switch
        {
            { Veroeffentlicht: false } => new Folgeschritt("Bild und Bestand eintragen, dann veröffentlichen", $"{Seite}/{a.Id}", true),
            _ => new Folgeschritt("Sortiment", Seite, true),
        }));
    }

    private async Task VariantenAsync(Guid artikelId, List<Variantenangabe> neu, Vorgang vorgang, CancellationToken abbruch)
    {
        var alt = await db.Q<Artikelvariante>().Where(v => v.ArtikelId == artikelId && v.BeendetDurchId == null).ToListAsync(abbruch);
        var ids = alt.Select(v => v.Id).ToList();
        if (neu.Any(v => v.Id is { } x && !ids.Contains(x)))
        {
            throw new FachlicherFehler("VARIANTE_UNBEKANNT", "Der Artikel wurde inzwischen geändert. Bitte die Seite neu laden.");
        }

        var preise = await db.Q<Artikelpreis>().Where(p => ids.Contains(p.ArtikelvarianteId) && p.BeendetDurchId == null).ToListAsync(abbruch);
        foreach (var v in alt.Where(v => !neu.Any(n => n.Id == v.Id)))
        {
            v.BeendetVon(vorgang);
            preise.Where(p => p.ArtikelvarianteId == v.Id).ToList().ForEach(p => p.BeendetVon(vorgang));
        }

        await db.SaveChangesAsync(abbruch);   // gibt Namen frei, bevor eine neue Ausführung sie bekommt
        foreach (var (n, i) in neu.Select((n, i) => (n, i)))
        {
            var v = alt.FirstOrDefault(x => x.Id == n.Id);
            if (v is null)
            {
                v = new Artikelvariante { Id = Ids.Neu(vorgang.Zeitpunkt.AddMilliseconds(i)), ArtikelId = artikelId };
                v.AngelegtVon(vorgang);
                db.Add(v);
            }
            else if ((v.Name, v.Reihenfolge, v.Warnschwelle) != (n.Name, i, n.Warnschwelle))
            {
                v.GeaendertVon(vorgang);
            }

            (v.Name, v.Reihenfolge, v.Warnschwelle) = (n.Name, i, n.Warnschwelle);
            var gestaffelt = preise.FirstOrDefault(p => p.ArtikelvarianteId == v.Id && p.AbMenge > 1);
            foreach (var (gruppe, ab, cent, bisher) in new[]
                     {
                         (Preisgruppe.Normal, 1, (int?)n.PreisCent, preise.FirstOrDefault(p => p.ArtikelvarianteId == v.Id && p is { Gruppe: Preisgruppe.Normal, AbMenge: 1 })),
                         (Preisgruppe.Mitglied, 1, n.MitgliedCent, preise.FirstOrDefault(p => p.ArtikelvarianteId == v.Id && p.Gruppe == Preisgruppe.Mitglied)),
                         (Preisgruppe.Kind, 1, n.KindCent, preise.FirstOrDefault(p => p.ArtikelvarianteId == v.Id && p.Gruppe == Preisgruppe.Kind)),
                         (Preisgruppe.Normal, n.StaffelAb ?? gestaffelt?.AbMenge ?? 0, n.StaffelCent, gestaffelt),
                     })
            {
                if (bisher?.BetragCent == cent && (bisher is null || bisher.AbMenge == ab))
                {
                    continue;
                }

                if (bisher is not null)
                {
                    bisher.BeendetVon(vorgang);
                    await db.SaveChangesAsync(abbruch);   // je Gruppe gilt nur ein Preis
                }

                if (cent is { } betrag)
                {
                    var p = new Artikelpreis { ArtikelvarianteId = v.Id, Gruppe = gruppe, AbMenge = ab, BetragCent = betrag };
                    p.AngelegtVon(vorgang);
                    db.Add(p);
                }
            }
        }
    }

    /// <summary>Setzt das Bild; ohne Inhalt wird es entfernt. Der Alternativtext ist Pflicht (Q-21).</summary>
    public async Task<NaechsteSchritte> BildSetzenAsync(Guid id, byte[]? inhalt, string? alternativtext, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        var vorgang = db.NeuerVorgang("Artikelbild geändert", ausfuehrung, zeit);
        var alt = a.BildId;
        a.BildId = Bilder.Neu(db, vorgang, inhalt, alternativtext);
        a.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await Bilder.LoeschenAsync(db, alt, abbruch);
        return Schritte(a, inhalt is null ? "Das Bild ist entfernt." : "Das Bild ist gespeichert.");
    }

    public async Task<NaechsteSchritte> VeroeffentlichenAsync(Guid id, bool sichtbar, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        a.Veroeffentlicht = sichtbar;
        a.GeaendertVon(db.NeuerVorgang(sichtbar ? "Artikel veröffentlicht" : "Artikel verborgen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(sichtbar ? $"„{a.Name}“ steht jetzt im Shop." : $"„{a.Name}“ ist nicht mehr zu sehen.", new Folgeschritt("Shop ansehen", "/shop", true), new Folgeschritt("Sortiment", Seite));
    }

    public async Task<NaechsteSchritte> StreichenAsync(Guid id, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var a = await LadenAsync(id, abbruch);
        if (await db.Q<Artikelposten>().AnyAsync(p => p.BeendetDurchId == null && p.AusgegebenDurchId == null && db.Q<Artikelvariante>().Any(v => v.Id == p.ArtikelvarianteId && v.ArtikelId == id), abbruch))
        {
            throw new FachlicherFehler("NOCH_OFFEN", "Es gibt noch Bestellungen, die nicht abgeholt sind. Bitte erst ausgeben oder stornieren; bis dahin können Sie den Artikel verbergen.", abhilfe: new("Zur Ausgabe", "shop/ausgabe"));
        }

        var vorgang = db.NeuerVorgang("Artikel aus dem Sortiment genommen", ausfuehrung, zeit);
        a.Veroeffentlicht = false;
        a.BeendetVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"„{a.Name}“ ist aus dem Sortiment genommen.", new Folgeschritt("Sortiment", Seite, true));
    }

    private static NaechsteSchritte Schritte(Artikel a, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Zum Artikel", $"{Seite}/{a.Id}", true), new Folgeschritt("Sortiment", Seite));

    // ---- Bestand ----

    /// <summary>
    /// Bucht Ware ein oder aus (FA-2504). Bei der Inventur ist <paramref name="menge"/> der gezählte Bestand einschließlich dessen, was zurückgelegt und
    /// noch nicht abgeholt ist; gebucht wird der Unterschied.
    /// </summary>
    public async Task<NaechsteSchritte> BuchenAsync(Guid varianteId, Bewegungsart art, int menge, string? grund, int? einkaufCent = null, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var v = await db.Q<Artikelvariante>().FirstOrDefaultAsync(x => x.Id == varianteId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("VARIANTE_UNBEKANNT", "Diese Ausführung gibt es nicht (mehr).");
        var a = await LadenAsync(v.ArtikelId, abbruch);
        if (a is { BestellungBis: not null, EingetroffenDurchId: null })
        {
            throw new FachlicherFehler("SAMMELBESTELLUNG", "Eine Sammelbestellung hat erst nach der Lieferung einen Bestand.");
        }

        if (a.Gutschein)
        {
            throw new FachlicherFehler("GUTSCHEIN", "Gutscheine haben keinen Bestand, sie entstehen beim Verkauf.");
        }

        if (einkaufCent is { } ek && (art != Bewegungsart.Eingang || ek is < 0 or > Shopregeln.HoechstensPreisCent))
        {
            throw new FachlicherFehler("EINKAUF", $"Einen Einkaufspreis bis {Geld.Text(Shopregeln.HoechstensPreisCent)} je Stück gibt es nur beim Wareneingang.");
        }

        if (menge < (art == Bewegungsart.Inventur ? 0 : 1) || menge > 100_000)
        {
            throw new FachlicherFehler("MENGE", "Bitte eine Stückzahl angeben.");
        }

        if (art is Bewegungsart.Abgabe or Bewegungsart.Schwund && VersammlungsDienst.Leer(grund) is null)
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte kurz angeben, wofür oder warum.");
        }

        var frei = (await Shopbestand.BestandAsync(db, [varianteId], abbruch))[varianteId];
        var zurueckgelegt = await db.Q<Artikelposten>().Where(p => p.ArtikelvarianteId == varianteId && p.BeendetDurchId == null && p.AusgegebenDurchId == null).SumAsync(p => p.Menge, abbruch);
        var aenderung = art switch { Bewegungsart.Eingang => menge, Bewegungsart.Inventur => menge - (frei + zurueckgelegt), _ => -menge };
        if (frei + aenderung < 0 && art != Bewegungsart.Inventur)
        {
            throw new FachlicherFehler("ZU_WENIG", $"Verfügbar sind nur {frei}. Stimmt das nicht, bitte zuerst eine Inventur buchen.");
        }

        if (aenderung != 0)
        {
            var b = new Bestandsbewegung { ArtikelvarianteId = varianteId, Art = art, Menge = aenderung, EinkaufCent = einkaufCent };
            b.Durch(db.NeuerVorgang("Bestand gebucht", ausfuehrung, zeit, VersammlungsDienst.Leer(grund)));
            db.Add(b);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var neu = frei + aenderung;
        return Schritte(a, aenderung == 0 ? "Der Bestand stimmt, es ist nichts zu buchen."
            : neu < 0 ? $"Gebucht. Achtung: Es sind {-neu} Stück mehr zurückgelegt als da sind." : $"Gebucht. Verfügbar sind jetzt {neu}{(zurueckgelegt > 0 ? $", dazu {zurueckgelegt} zurückgelegt" : "")}.");
    }

    // ---- Sammelbestellung ----

    /// <summary>Liste für den Lieferanten (UC-2504): je Aufdruck eine Zeile, sonst zusammengefasst. Keine Namen von Bestellenden.</summary>
    public async Task<byte[]> LieferantenlisteAsync(Guid artikelId, CancellationToken abbruch = default)
    {
        await LadenAsync(artikelId, abbruch);
        var zeilen = (await SammelpostenAsync(artikelId, abbruch)).Where(z => !z.Ungueltig).ToList();
        var reihenfolge = await db.Q<Artikelvariante>().Where(v => v.ArtikelId == artikelId).ToDictionaryAsync(v => v.Id, v => v.Reihenfolge, abbruch);
        var sb = new StringBuilder("Artikel;Ausführung;Menge;Name;Nummer\r\n");
        foreach (var g in zeilen.GroupBy(z => (z.Artikel, z.Variante, z.Aufdruck, z.Rueckennummer)).OrderBy(g => reihenfolge[g.First().VarianteId]).ThenBy(g => g.Key.Rueckennummer))
        {
            sb.Append(CultureInfo.InvariantCulture, $"{Csv.Feld(g.Key.Artikel)};{Csv.Feld(g.Key.Variante)};{g.Sum(z => z.Menge)};{Csv.Feld(g.Key.Aufdruck)};{g.Key.Rueckennummer}\r\n");
        }

        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private Task<List<Postenzeile>> SammelpostenAsync(Guid artikelId, CancellationToken abbruch) =>
        Shopbestand.ZeilenAsync(db, db.Q<Artikelposten>().Where(p => p.BeendetDurchId == null && db.Q<Artikelvariante>().Any(v => v.Id == p.ArtikelvarianteId && v.ArtikelId == artikelId)), Heute, abbruch);

    /// <summary>Rückennummern, die mehrfach bestellt sind (FA-2505); verboten ist das nicht, weil der Shop die Teams nicht kennt.</summary>
    public async Task<IReadOnlyList<int>> DoppelteNummernAsync(Guid artikelId, CancellationToken abbruch = default)
    {
        await LadenAsync(artikelId, abbruch);
        return (await SammelpostenAsync(artikelId, abbruch)).Where(z => z.Rueckennummer is not null).GroupBy(z => z.Rueckennummer!.Value).Where(g => g.Count() > 1).Select(g => g.Key).Order().ToList();
    }

    /// <summary>Die Lieferung ist da: bucht genau das Bestellte ein und macht es abholbereit. Überzähliges danach als Wareneingang buchen.</summary>
    public async Task<NaechsteSchritte> EingetroffenAsync(Guid artikelId, int? einkaufCent = null, CancellationToken abbruch = default)
    {
        if (einkaufCent is < 0 or > Shopregeln.HoechstensPreisCent)
        {
            throw new FachlicherFehler("EINKAUF", $"Der Einkaufspreis liegt zwischen 0 und {Geld.Text(Shopregeln.HoechstensPreisCent)} je Stück.");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var a = await LadenAsync(artikelId, abbruch);
        if (a.BestellungBis is null || a.BestellungBis >= Heute || a.EingetroffenDurchId is not null)
        {
            throw new FachlicherFehler("NICHT_OFFEN", a.BestellungBis is null ? "Das ist keine Sammelbestellung." : a.EingetroffenDurchId is not null ? "Die Lieferung ist schon eingetragen."
                : $"Bis zum {a.BestellungBis:dd.MM.yyyy} kann noch bestellt werden. Bitte zuerst das Bestellfenster beenden.");
        }

        var vorgang = db.NeuerVorgang("Sammelbestellung eingetroffen", ausfuehrung, zeit);
        (a.EingetroffenDurch, a.EingetroffenDurchId) = (vorgang, vorgang.Id);
        a.GeaendertVon(vorgang);
        var ids = await db.Q<Artikelvariante>().Where(v => v.ArtikelId == artikelId).Select(v => v.Id).ToListAsync(abbruch);
        foreach (var (variante, menge) in (await Shopbestand.BestandAsync(db, ids, abbruch)).Where(b => b.Value < 0))
        {
            var b = new Bestandsbewegung { ArtikelvarianteId = variante, Art = Bewegungsart.Eingang, Menge = -menge, EinkaufCent = einkaufCent };
            b.Durch(vorgang);
            db.Add(b);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"„{a.Name}“ liegt zum Abholen bereit.", new Folgeschritt("Abholende benachrichtigen", "/shop/ausgabe", true), new Folgeschritt("Zum Artikel", $"{Seite}/{a.Id}"));
    }
}
