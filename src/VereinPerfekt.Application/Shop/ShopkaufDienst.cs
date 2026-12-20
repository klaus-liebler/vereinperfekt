using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Shop;

namespace VereinPerfekt.Application.Shop;

/// <param name="Grund">Warum gerade nichts bestellt werden kann; leer = bestellbar.</param>
/// <param name="Hoechstens">Verfügbar, höchstens <see cref="Shopregeln.HoechstensJeBestellung"/>.</param>
public sealed record Angebotsvariante(Guid Id, string Name, int PreisCent, int? MitgliedCent, int Hoechstens, string? Grund);

public sealed record Angebotsartikel(Guid Id, string Name, string? Text, bool Aufdruck, DateOnly? BestellungBis, int? Mindestmenge, int Bestellt, Guid? BildId, string? Alternativtext, IReadOnlyList<Angebotsvariante> Varianten);

/// <param name="Fuer">Für wen die angemeldete Person wie ein Mitglied bestellen kann; leer = Kauf als Gast.</param>
/// <param name="Zahlwege">Für Gäste.</param>
public sealed record Shopangebot(string Verein, Freigabe Offen, string Abholung, string Bedingungen, IReadOnlyList<Angebotsartikel> Artikel, IReadOnlyList<(Guid Id, string Name)> Fuer, IReadOnlyList<Zahlweg> Zahlwege, int LoeschfristTage);

/// <param name="Name">Bei Mitgliedern leer, ebenso die Mail.</param>
public sealed record Shopbestellung(string? Name, string? Mail, Zahlweg Zahlweg, IReadOnlyList<Warenwunsch> Waren);

/// <summary>Persönliche Seite einer Bestellung oder eine Bestellung unter „Meine Bestellungen“.</summary>
/// <param name="FreiAb">Bis dahin muss bezahlt oder abgeholt sein; leer, wenn nichts verfällt.</param>
public sealed record Meinebestellung(Guid Id, DateTimeOffset Bestellt, Zahlweg Zahlweg, IReadOnlyList<Postenzeile> Posten, DateTimeOffset? FreiAb, IReadOnlyList<(OffeneForderung Forderung, Ueberweisungsangaben? Ueberweisung)> Offen,
    IReadOnlyList<Onlinezahlart> Zahlarten, bool ZahlungLaeuft, Freigabe Abbestellen, string Abholung);

/// <summary>
/// Einkauf im Vereinsshop (UC-2502, UC-2503): Gäste ohne Konto über einen persönlichen Link, Mitglieder angemeldet und „wie den Beitrag“. Alles
/// Schreibende läuft nacheinander unter einer Datenbanksperre, damit niemand das letzte Stück doppelt verkauft.
/// </summary>
public sealed class ShopkaufDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BestellDienst bestellungen, ZahlungsDienst zahlungen, OnlinezahlungsDienst online)
{
    public const string Anlass = "Vereinsshop";

    /// <summary>Höchstens einmal je Bestellung; ist sie verschickt, hat die Automatik mit dem Geld nichts mehr zu tun.</summary>
    private const string AnlassBezahlt = "Vereinsshop: bezahlt";

    private const string AnlassErstatten = "Vereinsshop: zu spät gezahlt";

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Angebot ----

    public async Task<bool> GibtEsAsync(CancellationToken abbruch = default) => (await Shopbestand.AngabenAsync(db, Heute, abbruch))?.Offen == true;

    public async Task<Shopangebot?> AngebotAsync(CancellationToken abbruch = default)
    {
        if (await Shopbestand.AngabenAsync(db, Heute, abbruch) is not { } s)
        {
            return null;
        }

        var artikel = (await ShopDienst.ArtikelAsync(db, nurOeffentlich: true, abbruch)).Select(a => new Angebotsartikel(a.Id, a.Name, a.Text, a.Aufdruck, a.BestellungBis, a.Mindestmenge, a.Sammelbestellung ? a.Verkauft : 0, a.BildId, a.Alternativtext,
            a.Varianten.Select(v => new Angebotsvariante(v.Id, v.Name, v.PreisCent, v.MitgliedCent, a.Sammelbestellung ? Shopregeln.HoechstensJeBestellung : Math.Clamp(v.Bestand, 0, Shopregeln.HoechstensJeBestellung),
                a.BestellungBis < Heute ? "Bestellung geschlossen" : !a.Sammelbestellung && v.Bestand <= 0 ? "ausverkauft" : null)).ToList())).ToList();
        return new(await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), s.Offen ? Freigabe.Ja : Freigabe.Nein("SHOP_ZU", "Der Shop ist gerade geschlossen."), s.Abholung, s.Text, artikel, await FuerAsync(abbruch),
            await ZahlwegeAsync(nurVorkasse: false, abbruch), (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Bestellungen);
    }

    /// <summary>Volljährige Mitglieder für sich, Eltern mit Befugnis „Zahlung“ für ihre Kinder im Verein.</summary>
    private async Task<IReadOnlyList<(Guid Id, string Name)>> FuerAsync(CancellationToken abbruch)
    {
        if (ausfuehrung.PersonId is not { } ich || !(await Familienrechte.VolljaehrigeAsync(db, Heute, [ich], abbruch)).Contains(ich))
        {
            return [];
        }

        var personen = (await Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Zahlung)).Select(v => v.KindId).Prepend(ich).Distinct().ToList();
        var mitglieder = await Shopbestand.MitgliederAsync(db, Heute, personen, abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, personen, abbruch);
        return personen.Where(mitglieder.Contains).Select(p => (p, namen[p])).ToList();
    }

    /// <summary>Es gibt immer einen Weg ohne Kundenkonto bei einem Anbieter (Q-21). Was extra bestellt wird, ist vorher zu zahlen.</summary>
    private async Task<List<Zahlweg>> ZahlwegeAsync(bool nurVorkasse, CancellationToken abbruch)
    {
        var wege = new List<Zahlweg>();
        if ((await online.ZahlartenAsync(Zahlungszweck.Shop, abbruch)).Count > 0)
        {
            wege.Add(Zahlweg.Online);
        }

        if (await ZahlungsDienst.KontoAsync(db, Heute, abbruch) is not null)
        {
            wege.Add(Zahlweg.Ueberweisung);
        }

        if (!nurVorkasse)
        {
            wege.Add(Zahlweg.VorOrt);
        }

        return wege;
    }

    // ---- Bestellen ----

    /// <summary>Legt die Ware zurück. Gäste bekommen den Code ihrer persönlichen Seite, Mitglieder finden die Bestellung unter „Meine Bestellungen“.</summary>
    /// <returns>Adresse der Seite mit der Bestellung.</returns>
    public async Task<Ergebnis<string>> BestellenAsync(Shopbestellung e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Waren.Sum(w => w.Menge) > Shopregeln.HoechstensJeBestellung)
        {
            throw new FachlicherFehler("ANZAHL", $"Bitte höchstens {Shopregeln.HoechstensJeBestellung} Stück auf einmal. Für größere Mengen schreiben Sie bitte dem Verein.");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        if (await Shopbestand.AngabenAsync(db, Heute, abbruch) is not { Offen: true } s)
        {
            throw new FachlicherFehler("SHOP_ZU", "Der Shop ist gerade geschlossen.");
        }

        var ids = e.Waren.Select(w => w.VarianteId).ToList();
        var artikel = await db.Q<Artikel>().AsNoTracking().Where(a => db.Q<Artikelvariante>().Any(v => ids.Contains(v.Id) && v.ArtikelId == a.Id)).ToListAsync(abbruch);
        if (artikel.Any(a => !a.Veroeffentlicht))
        {
            throw new FachlicherFehler("ARTIKEL_UNBEKANNT", "Ein Artikel ist gerade aus dem Shop genommen worden. Bitte neu auswählen.");
        }

        var ergebnis = e.Zahlweg == Zahlweg.Beitragskonto ? await MitgliedAsync(e, abbruch) : await GastAsync(e, s, artikel.Any(a => a.BestellungBis is not null), abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return ergebnis;
    }

    private async Task<Ergebnis<string>> MitgliedAsync(Shopbestellung e, CancellationToken abbruch)
    {
        var fuer = (await FuerAsync(abbruch)).Select(p => p.Id).ToHashSet();
        if (fuer.Count == 0 || e.Waren.Any(w => w.FuerPersonId is not { } p || !fuer.Contains(p)))
        {
            throw new FachlicherFehler("NICHT_MITGLIED", "Wie den Beitrag zahlen volljährige Mitglieder für sich und Eltern für ihre Kinder im Verein. Sonst bitte als Gast bestellen.");
        }

        var vorgang = db.NeuerVorgang("Im Vereinsshop bestellt", ausfuehrung, zeit);
        var b = new Bestellung { PersonId = ausfuehrung.PersonId, Zahlweg = Zahlweg.Beitragskonto };
        b.AngelegtVon(vorgang);
        db.Add(b);
        var (cent, _) = await Shopbestand.ZuruecklegenAsync(db, vorgang, b, Heute.AddDays(Shopregeln.BeitragskontoTage), e.Waren, false, Heute, abbruch);
        const string seite = "/shop/bestellungen";
        return new(seite, NaechsteSchritte.Mit($"Bestellt für {Geld.Text(cent)}. Der Betrag steht bei Ihren Beiträgen und wird wie sie bezahlt: mit Lastschriftmandat beim nächsten Einzug, sonst per Überweisung.",
            new Folgeschritt("Meine Bestellungen", seite, true), new Folgeschritt("Meine Beiträge", "/beitraege")));
    }

    private async Task<Ergebnis<string>> GastAsync(Shopbestellung e, Shopangaben s, bool sammelbestellung, CancellationToken abbruch)
    {
        var name = VersammlungsDienst.Kurz(e.Name, "Bitte Ihren Namen angeben");
        var mail = VersammlungsDienst.Leer(e.Mail)?.ToLowerInvariant();
        if (mail is null || !BestellDienst.MailGueltig(mail))
        {
            throw new FachlicherFehler("MAIL", "Bitte eine gültige E-Mail-Adresse angeben; dorthin kommt der Link zu Ihrer Bestellung.");
        }

        if (!(await ZahlwegeAsync(sammelbestellung, abbruch)).Contains(e.Zahlweg))
        {
            throw new FachlicherFehler("ZAHLWEG", sammelbestellung && e.Zahlweg == Zahlweg.VorOrt ? "Was extra für Sie bestellt wird, zahlen Sie bitte vorher." : "Bitte einen der angebotenen Zahlwege wählen.");
        }

        // Sonst könnte eine Adresse den ganzen Bestand blockieren, ohne je zu zahlen.
        var offen = await db.Q<Artikelposten>().Where(p => p.BeendetDurchId == null && p.AusgegebenDurchId == null && db.Q<Bestellung>().Any(b => b.Id == p.BestellungId && b.Mail == mail)
                                                           && db.Q<Forderungsposition>().Any(f => f.ArtikelpostenId == p.Id && !db.Q<Zahlung>().Any(z => z.ForderungId == f.ForderungId))).SumAsync(p => p.Menge, abbruch);
        if (offen + e.Waren.Sum(w => w.Menge) > Shopregeln.HoechstensJeBestellung)
        {
            throw new FachlicherFehler("SCHON_RESERVIERT", "Für diese E-Mail-Adresse liegt schon Ware zurück, die noch nicht bezahlt ist. Bitte erst diese Bestellung abschließen.");
        }

        var vorgang = Vorgang.Neu("Im Vereinsshop bestellt", zeit.GetUtcNow(), Kanal.Oeffentlich, ausfuehrung.PersonId);
        db.Add(vorgang);
        var b = new Bestellung { Name = name, Mail = mail, Zahlweg = e.Zahlweg };
        b.AngelegtVon(vorgang);
        db.Add(b);
        var bis = Vereinszeit.Lokal(Shopregeln.FreiAb(e.Zahlweg, vorgang.Zeitpunkt, false)!.Value);
        var letzter = DateOnly.FromDateTime(bis).AddDays(-1);
        var (cent, _) = await Shopbestand.ZuruecklegenAsync(db, vorgang, b, e.Zahlweg == Zahlweg.Online ? Heute : letzter, [.. e.Waren.Select(w => w with { FuerPersonId = null })], false, Heute, abbruch);
        var code = bestellungen.Link(b, vorgang);
        var text = e.Zahlweg switch
        {
            Zahlweg.Online => $"Ihre Ware für {Geld.Text(cent)} liegt {Shopregeln.HaltezeitMinuten} Minuten für Sie zurück. Bitte jetzt bezahlen.",
            Zahlweg.Ueberweisung => $"Ihre Ware für {Geld.Text(cent)} liegt zurück. Bitte überweisen Sie so, dass das Geld bis zum {letzter:dd.MM.yyyy} da ist. Danach verfällt die Bestellung.",
            _ => $"Ihre Ware für {Geld.Text(cent)} liegt bis zum {letzter:dd.MM.yyyy} zurück. Bezahlt wird bei der Abholung.",
        };
        // Online kommt die Mail erst mit der Zahlung: Wer nicht zahlt, bekommt auch keine Post.
        var gemailt = e.Zahlweg != Zahlweg.Online && await MailAsync(vorgang, b, "Ihre Bestellung", $"{text}\n\nAbholung: {s.Abholung}\n\n{s.Text}", code, Anlass, abbruch);
        var seite = $"/shop/bestellung/{code}";
        return new(seite, NaechsteSchritte.Mit(text + (gemailt ? " Eine Mail mit Ihrem persönlichen Link ist unterwegs." : ""), new Folgeschritt(e.Zahlweg == Zahlweg.Online ? "Jetzt bezahlen" : "Zu meiner Bestellung", seite, true)));
    }

    internal Task<bool> MailAsync(Vorgang vorgang, Bestellung b, string betreff, string inhalt, string code, string anlass, CancellationToken abbruch) =>
        bestellungen.MailAsync(vorgang, b, "Vereinsshop", "", betreff, inhalt, ("Ihrer Bestellung", $"/shop/bestellung/{code}"),
            "\nSie haben nichts bestellt? Dann hat jemand Ihre Adresse angegeben; unbezahlte Bestellungen verfallen von selbst.\n", anlass, abbruch);

    internal string Link(Bestellung b, Vorgang vorgang) => bestellungen.Link(b, vorgang);

    // ---- Meine Bestellung ----

    private async Task<(Guid Link, Bestellung Bestellung)?> ZugangAsync(string? code, CancellationToken abbruch) =>
        await bestellungen.ZugangAsync(code, abbruch) is { } z && await db.Q<Artikelposten>().AnyAsync(p => p.BestellungId == z.Bestellung.Id, abbruch) ? z : null;

    public async Task<Meinebestellung?> MeineAsync(string code, CancellationToken abbruch = default)
    {
        if (await ZugangAsync(code, abbruch) is not { } z)
        {
            return null;
        }

        await AbgleichenAsync(z.Bestellung.Id, abbruch);   // wer gerade vom Bezahlen kommt, sieht gleich das Ergebnis
        return await AnsichtAsync(z.Bestellung, abbruch);
    }

    /// <summary>Bestellungen der angemeldeten Person, jüngste zuerst.</summary>
    public async Task<IReadOnlyList<Meinebestellung>> MeineAsync(CancellationToken abbruch = default)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var liste = new List<Meinebestellung>();
        foreach (var b in await db.Q<Bestellung>().AsNoTracking().Where(b => b.PersonId == ich && db.Q<Artikelposten>().Any(p => p.BestellungId == b.Id)).OrderByDescending(b => b.Id).Take(50).ToListAsync(abbruch))
        {
            liste.Add(await AnsichtAsync(b, abbruch));
        }

        return liste;
    }

    private async Task<Meinebestellung> AnsichtAsync(Bestellung b, CancellationToken abbruch)
    {
        var posten = await Shopbestand.ZeilenAsync(db, db.Q<Artikelposten>().Where(p => p.BestellungId == b.Id), Heute, abbruch);
        var geld = (await Shopbestand.GeldAsync(db, [b.Id], abbruch)).GetValueOrDefault(b.Id);
        var bestellt = await BestelltAsync(b, abbruch);
        var gueltig = posten.Where(p => !p.Ungueltig).ToList();
        var offen = gueltig.Count > 0 && geld?.OffenCent > 0;
        return new(b.Id, bestellt, b.Zahlweg, posten, offen && gueltig.Any(p => !p.Ausgegeben) ? Shopregeln.FreiAb(b.Zahlweg, bestellt, geld!.Laeuft) : null,
            offen && b.PersonId is null ? (await zahlungen.BestellungAsync(b.Id, abbruch)).Where(f => f.Forderung.OffenCent > 0).ToList() : [],
            offen && b.PersonId is null ? await online.ZahlartenAsync(Zahlungszweck.Shop, abbruch) : [], geld?.Laeuft == true, await AbbestellenDarfAsync(b, gueltig, geld, abbruch),
            (await Shopbestand.AngabenAsync(db, Heute, abbruch))?.Abholung ?? "");
    }

    private Task<DateTimeOffset> BestelltAsync(Bestellung b, CancellationToken abbruch) => db.Q<Vorgang>().Where(x => x.Id == b.AngelegtDurchId).Select(x => x.Zeitpunkt).SingleAsync(abbruch);

    private async Task<Freigabe> AbbestellenDarfAsync(Bestellung b, List<Postenzeile> gueltig, Geldstand? geld, CancellationToken abbruch)
    {
        var artikel = gueltig.Select(p => p.ArtikelId).ToList();
        return gueltig.Count == 0 ? Freigabe.Nein("NICHTS_OFFEN", "Hier gibt es nichts mehr abzubestellen.")
            : gueltig.Any(p => p.Ausgegeben) ? Freigabe.Nein("ABGEHOLT", "Ein Teil ist schon abgeholt. Umtausch und Rückgabe macht der Verein bei der Ausgabe.")
            : geld?.Laeuft == true ? Freigabe.Nein("ZAHLUNG_LAEUFT", "Eine Online-Zahlung läuft noch. Bitte erst abschließen oder abbrechen.")
            : await Shopbestand.ImEinzugAsync(db, b.Id, abbruch) ? Freigabe.Nein("IM_EINZUG", "Der Betrag wird gerade abgebucht. Bitte schreiben Sie dem Verein.")
            : geld?.IstCent > 0 ? Freigabe.Nein("BEZAHLT", "Diese Bestellung ist schon bezahlt. Für Widerruf oder Rückgabe schreiben Sie bitte dem Verein.")
            : await db.Q<Artikel>().AnyAsync(a => artikel.Contains(a.Id) && a.BestellungBis < Heute, abbruch) ? Freigabe.Nein("SCHON_BESTELLT", "Die Sammelbestellung ist geschlossen und geht an den Lieferanten. Bitte schreiben Sie dem Verein.")
            : Freigabe.Ja;
    }

    /// <summary>Bestellt ab, was noch nicht bezahlt ist.</summary>
    public async Task<NaechsteSchritte> AbbestellenAsync(string code, CancellationToken abbruch = default)
    {
        var z = await ZugangAsync(code, abbruch) ?? throw BestellDienst.LinkUngueltig();
        return await AbbestellenAsync(z.Bestellung.Id, z.Link, $"/shop/bestellung/{code}", abbruch);
    }

    public async Task<NaechsteSchritte> AbbestellenAsync(Guid bestellungId, CancellationToken abbruch = default) =>
        await db.Q<Bestellung>().AnyAsync(b => b.Id == bestellungId && b.PersonId != null && b.PersonId == ausfuehrung.PersonId, abbruch) ? await AbbestellenAsync(bestellungId, null, "/shop/bestellungen", abbruch)
            : throw new FachlicherFehler("BESTELLUNG_UNBEKANNT", "Diese Bestellung gibt es nicht.");

    private async Task<NaechsteSchritte> AbbestellenAsync(Guid id, Guid? link, string zurueck, CancellationToken abbruch)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        var b = await db.Q<Bestellung>().SingleAsync(x => x.Id == id, abbruch);
        var posten = await db.Q<Artikelposten>().Where(p => p.BestellungId == id && p.BeendetDurchId == null).ToListAsync(abbruch);
        (await AbbestellenDarfAsync(b, await Shopbestand.ZeilenAsync(db, db.Q<Artikelposten>().Where(p => p.BestellungId == id && p.BeendetDurchId == null), Heute, abbruch), (await Shopbestand.GeldAsync(db, [id], abbruch)).GetValueOrDefault(id), abbruch)).Sicherstellen();
        await Shopbestand.BeendenAsync(db, db.NeuerVorgang("Im Vereinsshop abbestellt", ausfuehrung, zeit, zugangslink: link), b, posten, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Die Bestellung ist storniert, zu zahlen ist nichts.", new Folgeschritt("Zum Shop", "/shop", true), new Folgeschritt("Zur Bestellung", zurueck));
    }

    /// <summary>Beginnt die Online-Zahlung; liefert die Seite des Anbieters.</summary>
    public async Task<Uri> BezahlenAsync(string code, Onlinezahlart zahlart, Func<Guid, Uri> rueckkehr, CancellationToken abbruch = default)
    {
        var z = await ZugangAsync(code, abbruch) ?? throw BestellDienst.LinkUngueltig();
        await AbgleichenAsync(z.Bestellung.Id, abbruch);
        var forderung = await db.Q<Artikelposten>().AnyAsync(p => p.BestellungId == z.Bestellung.Id && p.BeendetDurchId == null, abbruch) ? (await Shopbestand.ForderungenAsync(db, z.Bestellung.Id, abbruch)).FirstOrDefault()?.Id : null;
        return await online.BeginnenAsync(z.Bestellung, forderung ?? throw new FachlicherFehler("NICHTS_OFFEN", "Für diese Bestellung ist nichts mehr zu bezahlen. Ist sie verfallen, bestellen Sie bitte neu."), zahlart, rueckkehr, abbruch);
    }

    // ---- Automatik ----

    /// <summary>Bestellungen von Gästen aus dem Netz, deren Geld noch nicht entschieden ist; auch verfallene, für die noch etwas kommen kann.</summary>
    private IQueryable<Bestellung> Unfertig() =>
        db.Q<Bestellung>().Where(b => b.PersonId == null && b.Mail != null && b.Zahlweg != Zahlweg.Beitragskonto
            && db.Q<Artikelposten>().Any(p => p.BestellungId == b.Id && p.AusgegebenDurchId == null && db.Q<Forderungsposition>().Any(f => f.ArtikelpostenId == p.Id && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.ForderungId)))
            && !db.Q<Postausgangseintrag>().Any(p => p.BestellungId == b.Id && (p.Anlass == AnlassBezahlt || p.Anlass == AnlassErstatten)));

    /// <summary>
    /// Automatik, jede Minute: bestätigt eingegangene Zahlungen und gibt Ware frei, deren Frist ohne Zahlung vorbei ist (FA-2503). Vorher fragt sie den
    /// Zahlungsanbieter.
    /// </summary>
    public async Task<int> AbgleichenAsync(CancellationToken abbruch = default)
    {
        var geaendert = 0;
        foreach (var id in await Unfertig().Select(b => b.Id).ToListAsync(abbruch))
        {
            geaendert += await AbgleichenAsync(id, abbruch) ? 1 : 0;
        }

        return geaendert;
    }

    private async Task<bool> AbgleichenAsync(Guid bestellungId, CancellationToken abbruch)
    {
        if (!await Unfertig().AnyAsync(b => b.Id == bestellungId, abbruch))
        {
            return false;
        }

        var forderungen = (await Shopbestand.ForderungenAsync(db, bestellungId, abbruch)).Select(f => f.Id).ToList();
        foreach (var o in await OnlinezahlungsDienst.Laufende(db).Where(o => forderungen.Contains(o.ForderungId)).Select(o => o.Id).ToListAsync(abbruch))
        {
            try
            {
                await online.AbgleichenAsync(o, abbruch);
            }
            catch (Exception e) when (e is HttpRequestException or FachlicherFehler || (e is TaskCanceledException && !abbruch.IsCancellationRequested))
            {
                // Anbieter gerade nicht erreichbar: Die Zahlung gilt weiter als laufend.
            }
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Shopbestand.Sperre, abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (await Unfertig().FirstOrDefaultAsync(x => x.Id == bestellungId, abbruch) is not { } b || (await Shopbestand.GeldAsync(db, [b.Id], abbruch)).GetValueOrDefault(b.Id) is not { } geld)
        {
            return false;   // inzwischen von anderer Stelle erledigt
        }

        var posten = await db.Q<Artikelposten>().Include(p => p.BeendetDurch).Where(p => p.BestellungId == b.Id).OrderBy(p => p.Id).ToListAsync(abbruch);
        var erledigt = geld.OffenCent <= 0 ? await BezahltAsync(b, posten, abbruch) : geld.IstCent <= 0 && await UnbezahltAsync(b, [.. posten.Where(p => !p.Beendet)], geld.Laeuft, abbruch);
        if (erledigt)
        {
            await db.SaveChangesAsync(abbruch);
            await transaktion.CommitAsync(abbruch);
        }

        return erledigt;
    }

    private async Task<bool> BezahltAsync(Bestellung b, List<Artikelposten> alle, CancellationToken abbruch)
    {
        if (alle.All(p => p.Beendet))
        {
            // Verfallene Ware lebt wieder auf, wenn das Geld doch noch kam und alles da ist. Was jemand selbst storniert hat, bleibt storniert.
            var verfallen = alle.Where(p => p.BeendetDurch!.Kanal == Kanal.Automatik).ToList();
            if (verfallen.Count == 0)
            {
                return false;
            }

            if (!await NochDaAsync(verfallen, abbruch))
            {
                var spaet = db.AutomatikVorgang("Zahlung nach Ablauf der Frist", "Ware inzwischen vergriffen", zeit);
                await MailAsync(spaet, b, "Ihre Zahlung kam zu spät", "Ihre Zahlung ist eingegangen, aber erst nach Ablauf der Frist. Die Ware ist inzwischen vergriffen. Sie bekommen Ihr Geld zurück; der Verein meldet sich.", Link(b, spaet),
                    AnlassErstatten, abbruch);
                return true;
            }

            foreach (var p in verfallen)
            {
                (p.BeendetDurch, p.BeendetDurchId) = (null, null);
            }
        }

        var vorgang = db.AutomatikVorgang("Bestellung im Vereinsshop bezahlt", "Zahlung eingegangen", zeit);
        var zeilen = alle.Where(p => !p.Beendet).Select(p => p.ArtikelvarianteId).ToList();
        var wartet = await db.Q<Artikel>().AnyAsync(a => a.BestellungBis != null && a.EingetroffenDurchId == null && db.Q<Artikelvariante>().Any(v => v.ArtikelId == a.Id && zeilen.Contains(v.Id)), abbruch);
        await MailAsync(vorgang, b, "Ihre Zahlung ist da", $"Vielen Dank, Ihre Bestellung ist bezahlt. {(wartet ? "Sobald die Sammelbestellung geliefert ist, bekommen Sie eine Mail." : $"Abholung: {(await Shopbestand.AngabenAsync(db, Heute, abbruch))?.Abholung}")}",
            Link(b, vorgang), AnlassBezahlt, abbruch);
        return true;
    }

    private async Task<bool> NochDaAsync(List<Artikelposten> posten, CancellationToken abbruch)
    {
        var ids = posten.Select(p => p.ArtikelvarianteId).Distinct().ToList();
        var bestand = await Shopbestand.BestandAsync(db, ids, abbruch);
        var artikel = await (from v in db.Q<Artikelvariante>()
                             join a in db.Q<Artikel>() on v.ArtikelId equals a.Id
                             where ids.Contains(v.Id)
                             select new { v.Id, a.BestellungBis, Weg = a.BeendetDurchId != null }).ToDictionaryAsync(x => x.Id, abbruch);
        return posten.GroupBy(p => p.ArtikelvarianteId).All(g => !artikel[g.Key].Weg && (artikel[g.Key].BestellungBis is { } bis && bis >= Heute || g.Sum(p => p.Menge) <= bestand[g.Key]));
    }

    private async Task<bool> UnbezahltAsync(Bestellung b, List<Artikelposten> gehalten, bool laeuft, CancellationToken abbruch)
    {
        // Schon Ausgegebenes verfällt nicht mehr, es ist nur noch zu bezahlen.
        if (gehalten.Any(p => p.AusgegebenDurchId is not null)
            || (gehalten.Count > 0 && (zeit.GetUtcNow() < Shopregeln.FreiAb(b.Zahlweg, await BestelltAsync(b, abbruch), laeuft) || (laeuft && b.Zahlweg != Zahlweg.Online)))
            || (gehalten.Count == 0 && laeuft))
        {
            return false;
        }

        var vorgang = db.AutomatikVorgang("Zurückgelegte Ware freigegeben", "Frist ohne Zahlung abgelaufen", zeit);
        gehalten.ForEach(p => p.BeendetVon(vorgang));
        if (!laeuft)
        {
            (await Shopbestand.ForderungenAsync(db, b.Id, abbruch)).ForEach(f => BestellDienst.Stornieren(db, f.Id, vorgang));
        }

        if (gehalten.Count > 0 && b.Zahlweg != Zahlweg.Online)
        {
            await MailAsync(vorgang, b, "Ihre Bestellung ist verfallen", "Bis zum Ende der Frist wurde die Bestellung nicht bezahlt oder abgeholt. Sie möchten die Ware trotzdem? Dann bestellen Sie gern neu.", Link(b, vorgang), Anlass, abbruch);
        }

        return true;
    }
}
