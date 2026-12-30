using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Shop;

namespace VereinPerfekt.Application.Shop;

/// <param name="Mitglied">Zahlt wie den Beitrag und bekommt die Ware auch unbezahlt.</param>
/// <param name="ZuErstattenCent">Gezahlt, aber ohne gültigen Posten.</param>
/// <param name="Versand">Anschrift, wenn verschickt wird.</param>
public sealed record Ausgabezeile(Guid Id, string Name, string? Mail, bool Mitglied, Zahlweg Zahlweg, DateTimeOffset Bestellt, IReadOnlyList<Postenzeile> Posten, long OffenCent, long ZuErstattenCent, bool Erinnert, Anschrift? Versand)
{
    public bool Abholbereit => Posten.Any(p => p is { Abholbereit: true, Ausgegeben: false, Ungueltig: false });
}

/// <param name="BarkasseName">Leer = nur Kartenzahlung.</param>
/// <param name="BarCent">Heute im Shop bar eingenommen, abzüglich Rückgaben.</param>
public sealed record Ausgabeansicht(string? BarkasseName, IReadOnlyList<Ausgabezeile> Bestellungen, IReadOnlyList<Artikelzeile> Artikel, long BarCent, long KarteCent);

public sealed record Standverkauf(IReadOnlyList<Warenwunsch> Waren, Zahlungsart Zahlart, bool Mitgliederpreis = false, int? GegebenCent = null, string? Gutschein = null);

/// <summary>Ausgabe, Umtausch und Verkauf am Stand (UC-2506 bis UC-2508).</summary>
public sealed class ShopausgabeDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, ShopDienst shop, ShopkaufDienst kauf, Postausgang postausgang, OeffentlicheAdresse adresse)
{
    public const string Seite = "/shop/ausgabe";

    private const string AnlassAbholen = "Vereinsshop: abholbereit";

    private const string AnlassVerschickt = "Vereinsshop: verschickt";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <param name="alle">Auch Erledigtes.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<Ausgabeansicht> AnsichtAsync(bool alle = false, CancellationToken abbruch = default)
    {
        (await shop.DarfAsync(abbruch)).Sicherstellen();
        var posten = (await Shopbestand.ZeilenAsync(db, db.Q<Artikelposten>(), Heute, abbruch)).ToLookup(p => p.BestellungId);
        var ids = posten.Select(g => g.Key).ToList();
        var bestellungen = await db.Q<Bestellung>().AsNoTracking().Include(b => b.AngelegtDurch).Where(b => ids.Contains(b.Id)).ToListAsync(abbruch);
        var paare = await Shopbestand.PaareAsync(db, ids, abbruch);
        var geld = await Bestellgeld.StandAsync(db, paare, abbruch);
        var werte = await Bestellgeld.WertAsync(db, paare, abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, [.. bestellungen.Select(b => b.PersonId ?? b.Id)], abbruch);
        var erinnert = (await db.Q<Postausgangseintrag>().Where(p => p.Anlass == AnlassAbholen && p.BestellungId != null).Select(p => p.BestellungId!.Value).ToListAsync(abbruch)).ToHashSet();
        var zeilen = bestellungen.OrderByDescending(b => b.Id).Select(b =>
        {
            var g = geld.GetValueOrDefault(b.Id) ?? new(0, 0, false);
            var wert = werte.GetValueOrDefault(b.Id);   // mit Versand und den Karten, die in derselben Forderung stehen
            return new Ausgabezeile(b.Id, namen[b.PersonId ?? b.Id], b.Mail, b.PersonId is not null, b.Zahlweg, b.AngelegtDurch.Zeitpunkt, [.. posten[b.Id]], Math.Max(0, wert - g.IstCent), Math.Max(0, g.IstCent - wert), erinnert.Contains(b.Id), Anschrift.Aus(b));
        }).Where(z => alle || z.ZuErstattenCent > 0 || z.Posten.Any(p => p is { Ungueltig: false, Ausgegeben: false })).ToList();
        var kasse = (await Shopbestand.AngabenAsync(db, Heute, abbruch))?.BarkasseId;
        var heute = await db.Q<Zahlung>().Where(z => z.Buchungstag == Heute && (z.Art == Zahlungsart.Bar || z.Art == Zahlungsart.Karte) && db.Q<Forderungsposition>().Any(p => p.ForderungId == z.ForderungId && p.Art == Positionsart.Ware))
            .GroupBy(z => z.Art).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) }).ToDictionaryAsync(g => g.Key, g => g.Cent, abbruch);
        return new(await db.Q<Barkasse>().Where(k => k.Id == kasse && k.BeendetDurchId == null).Select(k => k.Name).FirstOrDefaultAsync(abbruch), zeilen, await ShopDienst.ArtikelAsync(db, nurOeffentlich: false, abbruch),
            heute.GetValueOrDefault(Zahlungsart.Bar), heute.GetValueOrDefault(Zahlungsart.Karte));
    }

    private async Task<(Shopangaben Shop, Bestellung Bestellung, List<Artikelposten> Posten)> LadenAsync(Guid bestellungId, CancellationToken abbruch)
    {
        (await shop.DarfAsync(abbruch)).Sicherstellen();
        var posten = await db.Q<Artikelposten>().Where(p => p.BestellungId == bestellungId && p.BeendetDurchId == null).OrderBy(p => p.Id).ToListAsync(abbruch);
        return posten.Count == 0 ? throw new FachlicherFehler("BESTELLUNG_UNBEKANNT", "Zu dieser Bestellung gibt es nichts (mehr) auszugeben.")
            : (await AngabenAsync(abbruch), await db.Q<Bestellung>().SingleAsync(b => b.Id == bestellungId, abbruch), posten);
    }

    private async Task<Shopangaben> AngabenAsync(CancellationToken abbruch) =>
        await Shopbestand.AngabenAsync(db, Heute, abbruch) ?? throw new FachlicherFehler("NICHT_EINGERICHTET", "Der Shop ist noch nicht eingerichtet.", abhilfe: new("Shop einrichten", "shop/verwaltung"));

    /// <summary>Gibt aus, was da ist. Gäste müssen vorher bezahlt haben oder zahlen jetzt; Mitglieder zahlen wie den Beitrag.</summary>
    /// <param name="bestellungId">Bestellung.</param>
    /// <param name="zahlart">Bar oder Karte, wenn jetzt bezahlt wird.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> AusgebenAsync(Guid bestellungId, Zahlungsart? zahlart = null, string? gutschein = null, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await Bestellgeld.SperrenAsync(db, bestellungId, abbruch);
        var (s, b, posten) = await LadenAsync(bestellungId, abbruch);
        var bereit = (await Shopbestand.ZeilenAsync(db, db.Q<Artikelposten>().Where(p => p.BestellungId == bestellungId && p.BeendetDurchId == null), Heute, abbruch)).Where(p => p is { Abholbereit: true, Ausgegeben: false }).ToList();
        if (bereit.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_DA", "Davon ist gerade nichts auszugeben: schon abgeholt oder noch nicht geliefert.");
        }

        var vorgang = db.NeuerVorgang("Ware ausgegeben", ausfuehrung, zeit);
        long kassiert = 0, mitGutschein = 0;
        if (zahlart is { } art)
        {
            (kassiert, mitGutschein) = await Bestellgeld.KassierenAsync(db, [.. (await Shopbestand.ForderungenAsync(db, bestellungId, abbruch)).Select(f => f.Id)], new(art, s.BarkasseId, gutschein), Heute, vorgang, abbruch);
        }
        else if (b.PersonId is null && (await Shopbestand.GeldAsync(db, [bestellungId], abbruch)).GetValueOrDefault(bestellungId)?.OffenCent is > 0 and var offen)
        {
            throw new FachlicherFehler("NICHT_BEZAHLT", $"Es sind noch {Geld.Text(offen)} offen. Bitte kassieren oder die Überweisung abwarten.");
        }

        var ids = bereit.Select(p => p.Id).ToHashSet();
        var gutscheine = await Gutscheinbestand.AusstellenAsync(db, vorgang, [.. posten.Where(p => ids.Contains(p.Id))], Heute, abbruch);
        Shopbestand.Ausgeben(vorgang, posten.Where(p => ids.Contains(p.Id)));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Ausgegeben: {string.Join("; ", bereit.Select(p => p.Text))}.{Kassiert(kassiert, mitGutschein)}",
            [.. Drucken(gutscheine, bestellungId), new Folgeschritt("Nächste Ausgabe", Seite, gutscheine == 0)]);
    }

    private static string Kassiert(long cent, long gutschein) => cent == 0 ? "" : gutschein == 0 ? $" Kassiert: {Geld.Text(cent)}." : $" Zu kassieren: {Geld.Text(cent - gutschein)}, dazu {Geld.Text(gutschein)} mit Gutschein.";

    private static Folgeschritt[] Drucken(int gutscheine, Guid bestellung) =>
        gutscheine == 0 ? [] : [new Folgeschritt(gutscheine == 1 ? "Gutschein drucken" : "Gutscheine drucken", $"{GutscheinDienst.Seite}/pdf/{bestellung}", true)];

    /// <summary>Verschickt bezahlte Ware an die Anschrift der Bestellung und schreibt der Person (FA-2506).</summary>
    /// <param name="bestellungId">Bestellung mit Versand.</param>
    /// <param name="sendung">Name des Dienstes und Sendungsnummer, freiwillig.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> VerschickenAsync(Guid bestellungId, string? sendung, CancellationToken abbruch = default)
    {
        sendung = VersammlungsDienst.Leer(sendung) is null ? null : VersammlungsDienst.Kurz(sendung, "Bitte die Sendungsnummer kürzer angeben");
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await Bestellgeld.SperrenAsync(db, bestellungId, abbruch);
        var (_, b, posten) = await LadenAsync(bestellungId, abbruch);
        if (b.Strasse is null)
        {
            throw new FachlicherFehler("KEIN_VERSAND", "Diese Bestellung wird abgeholt, nicht verschickt.");
        }

        var bereit = (await Shopbestand.ZeilenAsync(db, db.Q<Artikelposten>().Where(p => p.BestellungId == bestellungId && p.BeendetDurchId == null), Heute, abbruch)).Where(p => p is { Abholbereit: true, Ausgegeben: false }).ToList();
        if (bereit.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_DA", "Davon ist gerade nichts zu verschicken: schon unterwegs oder noch nicht geliefert.");
        }

        if (b.PersonId is null && (await Shopbestand.GeldAsync(db, [bestellungId], abbruch)).GetValueOrDefault(bestellungId)?.OffenCent is > 0 and var offen)
        {
            throw new FachlicherFehler("NICHT_BEZAHLT", $"Es sind noch {Geld.Text(offen)} offen. Bitte die Zahlung abwarten.");
        }

        var vorgang = db.NeuerVorgang("Ware verschickt", ausfuehrung, zeit, sendung);
        var ids = bereit.Select(p => p.Id).ToHashSet();
        Shopbestand.Ausgeben(vorgang, posten.Where(p => ids.Contains(p.Id)));
        var text = $"Ihre Bestellung ist unterwegs: {string.Join("; ", bereit.Select(p => p.Text))}.{(sendung is null ? "" : $"\n\nSendung: {sendung}")}";
        var gemailt = false;
        if (b.PersonId is null)
        {
            gemailt = await kauf.MailAsync(vorgang, b, "Ihre Bestellung ist unterwegs", text, kauf.Link(b, vorgang), AnlassVerschickt, abbruch);
        }
        else if ((await postausgang.MailadressenAsync([b.PersonId.Value], abbruch)).TryGetValue(b.PersonId.Value, out var mail))
        {
            postausgang.Einstellen(vorgang, b, "Vereinsshop: Ihre Bestellung ist unterwegs", $"Guten Tag,\n\n{text}\n\nIhre Bestellungen:\n{adresse.Server}/shop/bestellungen\n", AnlassVerschickt).Adresse = mail;
            gemailt = true;
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Als verschickt eingetragen.{(gemailt ? " Eine Mail ist unterwegs." : "")}", new Folgeschritt("Nächste Ausgabe", Seite, true));
    }

    /// <summary>Verkauf am Stand (UC-2507): bezahlt und mitgenommen.</summary>
    public async Task<NaechsteSchritte> VerkaufenAsync(Standverkauf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await shop.DarfAsync(abbruch)).Sicherstellen();
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var s = await AngabenAsync(abbruch);
        var ids = e.Waren.Select(w => w.VarianteId).ToList();
        if (await db.Q<Artikel>().AnyAsync(a => a.BestellungBis != null && a.EingetroffenDurchId == null && db.Q<Artikelvariante>().Any(v => ids.Contains(v.Id) && v.ArtikelId == a.Id), abbruch))
        {
            throw new FachlicherFehler("SAMMELBESTELLUNG", "Ware einer laufenden Sammelbestellung lässt sich nicht sofort mitnehmen.");
        }

        var vorgang = db.NeuerVorgang("Ware am Stand verkauft", ausfuehrung, zeit);
        var b = new Bestellung { Zahlweg = Zahlweg.VorOrt };
        b.AngelegtVon(vorgang);
        db.Add(b);
        var (positionen, posten) = await Shopbestand.ZuruecklegenAsync(db, vorgang, b, e.Waren, e.Mitgliederpreis, Heute, abbruch);
        await db.SaveChangesAsync(abbruch);
        var gutscheine = await Gutscheinbestand.AusstellenAsync(db, vorgang, posten, Heute, abbruch);
        Shopbestand.Ausgeben(vorgang, posten);
        var (cent, forderung) = await BestellDienst.FordernAsync(db, vorgang, b.Id, Heute, positionen, abbruch);
        await db.SaveChangesAsync(abbruch);
        var mitGutschein = forderung is { } f ? (await Bestellgeld.KassierenAsync(db, [f], new(e.Zahlart, s.BarkasseId, e.Gutschein), Heute, vorgang, abbruch)).GutscheinCent : 0;
        var bar = cent - mitGutschein;
        if (e is { Zahlart: Zahlungsart.Bar, GegebenCent: { } g } && g < bar)
        {
            throw new FachlicherFehler("ZU_WENIG", $"Es fehlen noch {Geld.Text(bar - g)}.");
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var rueckgeld = e is { Zahlart: Zahlungsart.Bar, GegebenCent: { } gegeben } ? gegeben - bar : 0;
        return NaechsteSchritte.Mit($"Verkauft: {Geld.Text(cent)}.{(mitGutschein > 0 ? Kassiert(cent, mitGutschein) : "")}{(rueckgeld > 0 ? $" Rückgeld {Geld.Text(rueckgeld)}." : "")}",
            [.. Drucken(gutscheine, b.Id), new Folgeschritt("Nächster Verkauf", Seite, gutscheine == 0)]);
    }

    /// <summary>Tauscht gegen eine andere Ausführung desselben Artikels zum selben Preis (UC-2508), z. B. eine andere Größe.</summary>
    public async Task<NaechsteSchritte> UmtauschenAsync(Guid bestellungId, Guid postenId, Guid neueVarianteId, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var (_, _, posten) = await LadenAsync(bestellungId, abbruch);
        var alt = posten.FirstOrDefault(p => p.Id == postenId) ?? throw new FachlicherFehler("POSTEN_UNBEKANNT", "Diesen Posten gibt es nicht (mehr).");
        if (await db.Q<Gutschein>().AnyAsync(g => g.ArtikelpostenId == postenId, abbruch))
        {
            throw new FachlicherFehler("GUTSCHEIN", "Gutscheine lassen sich nicht umtauschen, nur zurücknehmen.");
        }

        if (alt.Aufdruck is not null || alt.Rueckennummer is not null)
        {
            throw new FachlicherFehler("BEDRUCKT", "Bedruckte Ware lässt sich nicht umtauschen.");
        }

        var artikel = await db.Q<Artikelvariante>().Where(v => v.Id == alt.ArtikelvarianteId).Select(v => v.ArtikelId).SingleAsync(abbruch);
        var bisher = await db.Q<Artikelpreis>().AsNoTracking().SingleAsync(p => p.Id == alt.ArtikelpreisId, abbruch);
        if (neueVarianteId == alt.ArtikelvarianteId || !await db.Q<Artikelvariante>().AnyAsync(v => v.Id == neueVarianteId && v.ArtikelId == artikel && v.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("VARIANTE_UNBEKANNT", "Bitte eine andere Ausführung desselben Artikels wählen.");
        }

        var preise = await db.Q<Artikelpreis>().AsNoTracking().Where(p => p.ArtikelvarianteId == neueVarianteId && p.BeendetDurchId == null).ToListAsync(abbruch);
        var preis = preise.Where(p => p.BetragCent == bisher.BetragCent).OrderByDescending(p => p.Gruppe == bisher.Gruppe && p.AbMenge == bisher.AbMenge).FirstOrDefault() ?? throw new FachlicherFehler("ANDERER_PREIS", "Die andere Ausführung kostet nicht gleich viel. Bitte zurücknehmen und neu verkaufen.");
        if ((await Shopbestand.BestandAsync(db, [neueVarianteId], abbruch))[neueVarianteId] < alt.Menge && !await db.Q<Artikel>().AnyAsync(a => a.Id == artikel && a.BestellungBis != null && a.EingetroffenDurchId == null, abbruch))
        {
            throw new FachlicherFehler("AUSVERKAUFT", "Davon sind nicht genug da.");
        }

        var vorgang = db.NeuerVorgang("Ware umgetauscht", ausfuehrung, zeit);
        alt.BeendetVon(vorgang);
        var neu = new Artikelposten { BestellungId = bestellungId, ArtikelvarianteId = neueVarianteId, ArtikelpreisId = preis.Id, Menge = alt.Menge, FuerPersonId = alt.FuerPersonId, ZuschussCent = alt.ZuschussCent, TeambestellungId = alt.TeambestellungId };
        neu.AngelegtVon(vorgang);
        if (alt.AusgegebenDurchId is not null)
        {
            Shopbestand.Ausgeben(vorgang, [neu]);
        }

        db.Add(neu);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Umgetauscht. Der Bestand ist angepasst.", new Folgeschritt("Nächste Ausgabe", Seite, true));
    }

    /// <summary>Storniert oder nimmt zurück; die Ware ist wieder im Bestand. Ist sie beschädigt, danach als Schwund buchen.</summary>
    /// <param name="bestellungId">Bestellung.</param>
    /// <param name="postenIds">Welche Posten.</param>
    /// <param name="grund">Grund, für den Vorgang.</param>
    /// <param name="bar">Das Geld gleich bar zurückgeben.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> ZuruecknehmenAsync(Guid bestellungId, IReadOnlyCollection<Guid> postenIds, string grund, bool bar, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(postenIds);
        grund = VersammlungsDienst.Kurz(grund, "Bitte den Grund angeben");
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await Bestellgeld.SperrenAsync(db, bestellungId, abbruch);
        var (s, b, alle) = await LadenAsync(bestellungId, abbruch);
        var posten = alle.Where(p => postenIds.Contains(p.Id)).ToList();
        if (posten.Count == 0)
        {
            throw new FachlicherFehler("POSTEN_UNBEKANNT", "Bitte auswählen, was zurückkommt.");
        }

        var geld = (await Shopbestand.GeldAsync(db, [bestellungId], abbruch)).GetValueOrDefault(bestellungId) ?? new(0, 0, false);
        var vorgang = db.NeuerVorgang("Ware zurückgenommen", ausfuehrung, zeit, grund);
        await Gutscheinbestand.ZuruecknehmenAsync(db, vorgang, [.. posten.Select(p => p.Id)], abbruch);
        string meldung;
        if (bar && geld.EchtCent > 0)
        {
            if (geld.Laeuft || geld.OffenCent > 0)
            {
                throw new FachlicherFehler("ZAHLUNG_LAEUFT", "Die Bestellung ist nicht vollständig bezahlt oder eine Zahlung läuft noch. Bitte erst das klären.");
            }

            posten.ForEach(p => p.BeendetVon(vorgang));
            var alte = await Shopbestand.ForderungenAsync(db, bestellungId, abbruch);
            var zurueck = await Bestellgeld.BarZurueckAsync(db, [.. alte.Select(f => f.Id)], async () =>
            {
                await Bestellgeld.NeuFordernAsync(db, vorgang, b, alte, abbruch);
                return (await Shopbestand.ForderungenAsync(db, bestellungId, abbruch)).Select(f => f.Id).ToList();
            }, s.BarkasseId, Heute, vorgang, abbruch);
            meldung = $"{Geld.Text(zurueck)} bar zurückgeben.";
        }
        else
        {
            meldung = await Shopbestand.BeendenAsync(db, vorgang, b, posten, abbruch) ? "Das Geld erstattet die Kasse unter „Offene Forderungen“." : geld.IstCent > 0 ? "Der Betrag ist wieder auf dem Gutschein." : "Zu zahlen ist dafür nichts mehr.";
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Zurückgenommen. {meldung}", new Folgeschritt("Zur Ausgabe", Seite, true), new Folgeschritt("Offene Forderungen", "/finanzen/offen"));
    }

    /// <summary>Schreibt allen einmal, deren Ware jetzt abholbereit und bezahlt ist: Gästen per Mail, Mitgliedern per Mail und aufs Handy.</summary>
    public async Task<NaechsteSchritte> BenachrichtigenAsync(CancellationToken abbruch = default)
    {
        var ansicht = await AnsichtAsync(abbruch: abbruch);
        var s = await AngabenAsync(abbruch);
        db.NeuBeginnen();
        var ids = ansicht.Bestellungen.Where(b => b is { Abholbereit: true, Erinnert: false, Versand: null } && (b.Mitglied || (b.OffenCent == 0 && b.Mail is not null))).Select(b => b.Id).ToList();
        var bestellungen = await db.Q<Bestellung>().Where(b => ids.Contains(b.Id)).ToListAsync(abbruch);
        if (bestellungen.Count == 0)
        {
            return NaechsteSchritte.Mit("Alle mit abholbereiter Ware wissen schon Bescheid.", new Folgeschritt("Zur Ausgabe", Seite, true));
        }

        var vorgang = db.NeuerVorgang("Abholung angekündigt", ausfuehrung, zeit);
        var personen = bestellungen.Select(b => b.PersonId).OfType<Guid>().Distinct().ToList();
        var mails = await postausgang.MailadressenAsync(personen, abbruch);
        await postausgang.PushEinstellenAsync(vorgang, personen, "Vereinsshop", "Ihre Bestellung liegt zum Abholen bereit.", "/shop/bestellungen", AnlassAbholen, abbruch);
        var erreicht = 0;
        foreach (var b in bestellungen)
        {
            if (b.PersonId is { } p)
            {
                // An der Bestellung vermerkt, damit niemand zweimal Post zur selben bekommt.
                if (!mails.TryGetValue(p, out var mail))
                {
                    continue;
                }

                var e = postausgang.Einstellen(vorgang, b, "Vereinsshop: zum Abholen bereit", $"Guten Tag,\n\nIhre Bestellung im Vereinsshop liegt bereit.\n\nAbholung: {s.Abholung}\n\nIhre Bestellungen:\n{adresse.Server}/shop/bestellungen\n", AnlassAbholen);
                e.Adresse = mail;
                erreicht++;
            }
            else
            {
                erreicht += await kauf.MailAsync(vorgang, b, "zum Abholen bereit", $"Ihre Bestellung liegt bereit.\n\nAbholung: {s.Abholung}", kauf.Link(b, vorgang), AnlassAbholen, abbruch) ? 1 : 0;
            }
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{erreicht} {(erreicht == 1 ? "Mail ist" : "Mails sind")} unterwegs.{(erreicht < bestellungen.Count ? $" {bestellungen.Count - erreicht} ohne Mailadresse bitte selbst ansprechen." : "")}", new Folgeschritt("Zur Ausgabe", Seite, true));
    }
}
