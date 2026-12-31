using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Karten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Shop;

namespace VereinPerfekt.Application.Shop;

/// <summary>Warenkorb für Karten und Ware (FA-1507, FA-2502).</summary>
/// <param name="Verkauf">Code des Kartenverkaufs; leer ohne Karten. Je Bestellung eine Veranstaltung.</param>
public sealed record Korb(string? Name, string? Mail, Zahlweg Zahlweg, string? Verkauf, IReadOnlyList<Kartenwunsch> Karten, IReadOnlyList<Warenwunsch> Waren, string? Gutschein = null, Anschrift? Versand = null);

/// <summary>
/// Bestellt Karten und Ware in einem Zug. Online und per Überweisung wird einmal gezahlt; beides hat dabei dieselbe Frist. Vor Ort sind es zwei Beträge,
/// denn die Karten werden an der Abendkasse abgeholt und verfallen kurz vor Beginn, die Ware liegt bei der Shop-Ausgabe länger.
/// </summary>
public sealed class KorbDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BestellDienst bestellungen, KartenkaufDienst karten, ShopkaufDienst shop)
{
    /// <returns>Adresse der persönlichen Seite.</returns>
    public async Task<Ergebnis<string>> BestellenAsync(Korb e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Karten.Count == 0)
        {
            return await shop.BestellenAsync(new(e.Name, e.Mail, e.Zahlweg, e.Waren, e.Gutschein, e.Versand), abbruch);
        }

        if (e.Zahlweg == Zahlweg.Beitragskonto)
        {
            throw new FachlicherFehler("KARTEN_DIREKT", "Eintrittskarten lassen sich nicht wie der Beitrag bezahlen. Bitte einen anderen Zahlweg wählen oder die Ware getrennt bestellen.");
        }

        if (e.Waren.Count == 0)
        {
            var nurKarten = await karten.BestellenAsync(e.Verkauf ?? "", new(e.Name ?? "", e.Mail, e.Zahlweg, e.Karten, e.Gutschein), abbruch);
            return new($"/karten/bestellung/{nurKarten.Wert}", nurKarten.Folgeschritte);
        }

        return await ZusammenAsync(e, abbruch);
    }

    private async Task<Ergebnis<string>> ZusammenAsync(Korb e, CancellationToken abbruch)
    {
        var name = VersammlungsDienst.Kurz(e.Name, "Bitte Ihren Namen angeben");
        var mail = VersammlungsDienst.Leer(e.Mail)?.ToLowerInvariant();
        if (mail is null || !BestellDienst.MailGueltig(mail))
        {
            throw new FachlicherFehler("MAIL", "Bitte eine gültige E-Mail-Adresse angeben; dorthin kommen die Karten und der Link zu Ihrer Bestellung.");
        }

        var verkauf = await karten.IdAsync(e.Verkauf, abbruch) ?? throw Kartenbestand.Unbekannt();
        var heute = Vereinszeit.Heute(zeit);
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(verkauf), abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var vorgang = Vorgang.Neu("Karten und Ware bestellt", zeit.GetUtcNow(), Kanal.Oeffentlich, ausfuehrung.PersonId);
        db.Add(vorgang);
        var b = new Bestellung { Name = name, Mail = mail, Zahlweg = e.Zahlweg };
        b.AngelegtVon(vorgang);
        db.Add(b);
        var halt = await karten.HaltenAsync(vorgang, b, verkauf, e.Karten, abbruch);
        var (waren, nurVorkasse, angaben) = await shop.ZuruecklegenAsync(vorgang, b, await shop.FuerGepruefteAsync(e.Waren, abbruch), mail, e.Versand, abbruch);
        await shop.ZahlwegPruefenAsync(e.Zahlweg, nurVorkasse, abbruch);

        var warenBis = DateOnly.FromDateTime(Vereinszeit.Lokal(Shopregeln.FreiAb(e.Zahlweg, vorgang.Zeitpunkt, false)!.Value)).AddDays(-1);
        var forderungen = new List<(long Cent, Guid? Forderung)>();
        if (e.Zahlweg == Zahlweg.VorOrt)
        {
            forderungen.Add(await BestellDienst.FordernAsync(db, vorgang, b.Id, halt.Faellig, halt.Positionen, abbruch));
            await db.SaveChangesAsync(abbruch);
            forderungen.Add(await BestellDienst.FordernAsync(db, vorgang, b.Id, warenBis, waren, abbruch));
        }
        else
        {
            forderungen.Add(await BestellDienst.FordernAsync(db, vorgang, b.Id, halt.Faellig, [.. halt.Positionen, .. waren], abbruch));
        }

        await db.SaveChangesAsync(abbruch);
        var ids = forderungen.Select(f => f.Forderung).OfType<Guid>().ToList();
        var gutschein = await Gutscheinbestand.EinloesenAsync(db, ids, e.Gutschein, heute, vorgang, abbruch);
        var offen = forderungen.Sum(f => f.Cent) - gutschein;
        var code = bestellungen.Link(b, vorgang);
        var seite = $"/shop/bestellung/{code}";
        var vorab = gutschein > 0 ? $"{Geld.Text(gutschein)} zahlt der Gutschein. " : "";
        var text = vorab + (offen == 0 ? "Alles ist bezahlt." : e.Zahlweg switch
        {
            Zahlweg.Online => $"Karten und Ware für {Geld.Text(offen)} sind {Shopregeln.HaltezeitMinuten} Minuten für Sie reserviert. Bitte jetzt bezahlen.",
            Zahlweg.Ueberweisung => $"Karten und Ware für {Geld.Text(offen)} sind reserviert. Bitte überweisen Sie so, dass das Geld bis zum {warenBis:dd.MM.yyyy} da ist. Danach verfällt beides.",
            _ => $"{KartenkaufDienst.Haltetext(halt, e.Zahlweg, halt.Cent)}\n\nDie Ware für {Geld.Text(waren.Sum(p => p.BetragCent))} liegt bis zum {warenBis:dd.MM.yyyy} zurück und wird bei der Abholung bezahlt.",
        });
        // Online oder ganz mit Gutschein kommen die Mails mit der Zahlung.
        var gemailt = e.Zahlweg != Zahlweg.Online && offen > 0 && await shop.MailAsync(vorgang, b, "Ihre Bestellung",
            $"{text}\n\nKarten: {halt.Verkauf.Bezeichnung}, {halt.Veranstaltung.Tag(halt.Verkauf):dd.MM.yyyy}, {halt.Verkauf.Beginn:HH:mm} Uhr, {halt.Veranstaltung.OrtVon(halt.Verkauf)}\n{ShopkaufDienst.Lieferung(b, angaben)}\n\n{angaben.Text}", code, ShopkaufDienst.Anlass, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        if (gutschein > 0)   // was der Gutschein ganz deckt, gilt gleich
        {
            await karten.AbgleichenAsync(b.Id, CancellationToken.None);
            await shop.AbgleichenAsync(b.Id, CancellationToken.None);
        }

        return new(seite, NaechsteSchritte.Mit(text + (gemailt ? " Eine Mail mit Ihrem persönlichen Link ist unterwegs." : ""),
            new Folgeschritt(offen > 0 && e.Zahlweg == Zahlweg.Online ? "Jetzt bezahlen" : "Zu meiner Bestellung", seite, true), new Folgeschritt("Zu meinen Karten", $"/karten/bestellung/{code}")));
    }
}
