using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Shop;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Karten;

/// <summary>Öffentliche Seite eines Kartenverkaufs.</summary>
/// <param name="Plan">Leer bei freier Platzwahl.</param>
/// <param name="Belegt">Plätze, die gerade nicht zu haben sind; warum, steht nicht dabei.</param>
/// <param name="Frei">Freie Karten.</param>
/// <param name="Preise">Ohne Freikarten.</param>
/// <param name="Zahlwege">Was gerade geht, Online-Zahlung nur mit eingeschalteter Zahlart.</param>
public sealed record Kartenangebot(Guid Id, string Name, string Verein, DateOnly Datum, TimeOnly Beginn, TimeOnly? Einlass, string Ort, string? Text, string? Barrierefreiheit, Freigabe Offen,
    Saalplanansicht? Plan, IReadOnlySet<Guid> Belegt, int Frei, IReadOnlyList<Kartenpreis> Preise, IReadOnlyList<Zahlweg> Zahlwege, int AbholungMinuten, int LoeschfristTage);

public sealed record Kaufentwurf(string Name, string? Mail, Zahlweg Zahlweg, IReadOnlyList<Kartenwunsch> Karten, string? Gutschein = null);

/// <summary>Kartenverkauf, der gerade offen ist, für die Auswahl im Shop (FA-1507).</summary>
public sealed record Kartenhinweis(string Code, string Name, DateOnly Datum, TimeOnly Beginn, string Ort);

/// <summary>Karten, die für eine Bestellung gehalten sind; das Geld ist noch nicht gefordert.</summary>
/// <param name="Bis">Bis dahin muss bezahlt oder abgeholt sein.</param>
internal sealed record Kartenhalt(Kartenverkauf Verkauf, Veranstaltung Veranstaltung, List<Forderungsposition> Positionen, List<Karte> Karten, DateOnly Faellig, DateTime Bis)
{
    public long Cent => Positionen.Sum(p => (long)p.BetragCent);
}

/// <summary>Persönliche Seite einer Kartenbestellung.</summary>
/// <param name="FreiAb">Bis dahin müssen die Karten bezahlt oder abgeholt sein; leer, wenn alle gelten.</param>
/// <param name="Offen">Offene Forderungen mit Überweisungsdaten.</param>
/// <param name="Zahlarten">Eingeschaltete Online-Zahlarten, solange etwas offen ist.</param>
public sealed record Meinekarten(string Name, string Verein, DateOnly Datum, TimeOnly Beginn, TimeOnly? Einlass, string Ort, string? Barrierefreiheit, bool Abgesagt, Zahlweg Zahlweg, IReadOnlyList<Kartenzeile> Karten,
    DateTimeOffset? FreiAb, IReadOnlyList<(OffeneForderung Forderung, Ueberweisungsangaben? Ueberweisung)> Offen, IReadOnlyList<Onlinezahlart> Zahlarten, bool ZahlungLaeuft, Freigabe Abbestellen, long GutscheinCent, bool MitWare);

/// <summary>
/// Kartenkauf ohne Konto (UC-1502, UC-1503, UC-1507). Alles Schreibende läuft je Verkauf nacheinander unter einer Datenbanksperre, und die Datenbank
/// selbst gibt jeden Platz nur einmal her (FA-1502).
/// </summary>
public sealed class KartenkaufDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BestellDienst bestellungen, ZahlungsDienst zahlungen, OnlinezahlungsDienst online, IPdfErzeuger pdf)
{
    public const string Anlass = "Eintrittskarten";

    private const string AnlassErstatten = "Eintrittskarten: zu spät gezahlt";

    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Angebot ----

    internal async Task<Guid?> IdAsync(string? code, CancellationToken abbruch) =>
        (await db.Q<Kartenverkauf>().Where(k => k.BeendetDurchId == null).Select(k => k.Id).ToListAsync(abbruch)).Where(id => LiveVerteiler.Code(id) == code).Select(id => (Guid?)id).FirstOrDefault();

    /// <summary>Offene Verkäufe kommender Veranstaltungen; ausverkaufte stehen dabei, ihre Seite sagt es.</summary>
    public async Task<IReadOnlyList<Kartenhinweis>> OffeneAsync(CancellationToken abbruch = default) =>
        (await (from k in db.Q<Kartenverkauf>()
                join v in db.Q<Veranstaltung>() on k.VeranstaltungId equals v.Id
                where k.BeendetDurchId == null && v.BeendetDurchId == null && v.ErsterTag.AddDays(k.Tagversatz) >= Heute
                orderby v.ErsterTag.AddDays(k.Tagversatz), k.Beginn
                select new { k, v }).AsNoTracking().ToListAsync(abbruch)).Where(x => Offen(x.k, x.v).Erlaubt).Select(x => new Kartenhinweis(LiveVerteiler.Code(x.k.Id), x.k.Bezeichnung, x.v.Tag(x.k), x.k.Beginn, x.v.OrtVon(x.k))).ToList();

    public async Task<Kartenangebot?> AngebotAsync(string code, CancellationToken abbruch = default)
    {
        if (await IdAsync(code, abbruch) is not { } id)
        {
            return null;
        }

        var (k, v) = await Kartenbestand.LadenAsync(db, id, abbruch);
        var plan = k.SaalplanId is { } p ? await SaalplanDienst.LadenAsync(db, p, abbruch) : null;
        return new(id, k.Bezeichnung, await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), v.Tag(k), k.Beginn, k.Einlass, v.OrtVon(k), k.Text, v.Barrierefreiheit, Offen(k, v), plan, await BelegtAsync(db, id, abbruch),
            (await KartenDienst.StandAsync(db, k, abbruch)).Frei, (await Kartenbestand.PreiseAsync(db, id, abbruch)).Where(x => x.Art != Kartenart.Freikarte).ToList(), await ZahlwegeAsync(k, v, abbruch), k.AbholungMinuten,
            (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Bestellungen);
    }

    internal static async Task<IReadOnlySet<Guid>> BelegtAsync(Datenbank db, Guid verkaufId, CancellationToken abbruch) =>
        (await db.Q<Karte>().Where(x => x.KartenverkaufId == verkaufId && x.PlatzId != null && x.BeendetDurchId == null).Select(x => x.PlatzId!.Value).ToListAsync(abbruch)).ToHashSet();

    internal Freigabe Offen(Kartenverkauf k, Veranstaltung v)
    {
        var jetzt = zeit.GetUtcNow();
        return v.Beendet ? Freigabe.Nein("ABGESAGT", "Die Veranstaltung fällt aus.")
            : k.VerkaufAb is not { } ab ? Freigabe.Nein("NOCH_NICHT_OFFEN", "Der Verkauf hat noch nicht begonnen.")
            : jetzt < ab ? Freigabe.Nein("NOCH_NICHT_OFFEN", $"Der Verkauf beginnt am {Vereinszeit.Lokal(ab):dd.MM.yyyy} um {Vereinszeit.Lokal(ab):HH:mm} Uhr.")
            : jetzt >= k.VerkaufBis || jetzt >= Kartenbestand.Beginn(k, v) ? Freigabe.Nein("VERKAUF_VORBEI", "Der Online-Verkauf ist vorbei. Restkarten gibt es an der Abendkasse.")
            : Freigabe.Ja;
    }

    /// <summary>Es gibt immer einen Weg ohne Kundenkonto bei einem Anbieter, sonst ist der Verkauf nicht für alle da (Q-21).</summary>
    private async Task<IReadOnlyList<Zahlweg>> ZahlwegeAsync(Kartenverkauf k, Veranstaltung v, CancellationToken abbruch)
    {
        var wege = new List<Zahlweg>();
        if ((await online.ZahlartenAsync(Zahlungszweck.Ticket, abbruch)).Count > 0)
        {
            wege.Add(Zahlweg.Online);
        }

        if (v.Tag(k) >= Heute.AddDays(Kartenregeln.UeberweisungVorherTage) && await ZahlungsDienst.KontoAsync(db, Heute, abbruch) is not null)
        {
            wege.Add(Zahlweg.Ueberweisung);
        }

        if (k.Reservierung && zeit.GetUtcNow() < Kartenbestand.Beginn(k, v).AddMinutes(-k.AbholungMinuten))
        {
            wege.Add(Zahlweg.VorOrt);
        }

        return wege;
    }

    // ---- Bestellen ----

    /// <summary>Hält die Plätze und legt die Bestellung an. Liefert den Code der persönlichen Seite; dort wird bezahlt.</summary>
    public async Task<Ergebnis<string>> BestellenAsync(string code, Kaufentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var id = await IdAsync(code, abbruch) ?? throw Kartenbestand.Unbekannt();
        var name = VersammlungsDienst.Kurz(e.Name, "Bitte Ihren Namen angeben");
        var mail = VersammlungsDienst.Leer(e.Mail)?.ToLowerInvariant();
        if (mail is null || !BestellDienst.MailGueltig(mail))
        {
            throw new FachlicherFehler("MAIL", "Bitte eine gültige E-Mail-Adresse angeben; dorthin kommen die Karten.");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(id), abbruch);
        var vorgang = Vorgang.Neu("Karten bestellt", zeit.GetUtcNow(), Kanal.Oeffentlich, ausfuehrung.PersonId);
        db.Add(vorgang);
        var b = new Bestellung { Name = name, Mail = mail, Zahlweg = e.Zahlweg };
        b.AngelegtVon(vorgang);
        db.Add(b);
        var halt = await HaltenAsync(vorgang, b, id, e.Karten, abbruch);
        var (k, v, karten) = (halt.Verkauf, halt.Veranstaltung, halt.Karten);
        var (soll, forderung) = await BestellDienst.FordernAsync(db, vorgang, b.Id, halt.Faellig, halt.Positionen, abbruch);
        await db.SaveChangesAsync(abbruch);
        var gutschein = await Gutscheinbestand.EinloesenAsync(db, forderung is { } f ? [f] : [], e.Gutschein, Heute, vorgang, abbruch);
        var seite = bestellungen.Link(b, vorgang);
        if (soll > 0 && soll == gutschein)
        {
            await db.SaveChangesAsync(abbruch);
            await transaktion.CommitAsync(abbruch);
            await AbgleichenAsync(b.Id, CancellationToken.None);   // stellt die Karten aus und schickt sie
            return new(seite, NaechsteSchritte.Mit($"{Anzahl(karten.Count)} {Sind(karten.Count)} mit dem Gutschein bezahlt ({Geld.Text(gutschein)}). Eine Mail mit Ihrem persönlichen Link ist unterwegs.",
                new Folgeschritt("Zu meinen Karten", $"/karten/bestellung/{seite}", true)));
        }

        var cent = soll - gutschein;
        var text = (gutschein > 0 ? $"{Geld.Text(gutschein)} zahlt der Gutschein. " : "") + Haltetext(halt, e.Zahlweg, cent);
        // Online kommt die Mail erst mit den fertigen Karten: Wer nicht zahlt, bekommt auch keine Post.
        var gemailt = (cent == 0 || e.Zahlweg != Zahlweg.Online) && await MailAsync(vorgang, b, k, v, cent == 0 ? "Ihre Karten" : "Ihre Reservierung", text, seite, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new(seite, NaechsteSchritte.Mit(text + (gemailt ? " Eine Mail mit Ihrem persönlichen Link ist unterwegs." : ""), new Folgeschritt(cent > 0 && e.Zahlweg == Zahlweg.Online ? "Jetzt bezahlen" : "Zu meinen Karten", $"/karten/bestellung/{seite}", true)));
    }

    /// <summary>
    /// Prüft und hält die Karten eines Warenkorbs in der Transaktion des Aufrufers, unter der Sperre des Verkaufs. Kostenlose gelten sofort; das Geld
    /// fordert der Aufrufer, vielleicht zusammen mit Ware (FA-1507).
    /// </summary>
    internal async Task<Kartenhalt> HaltenAsync(Vorgang vorgang, Bestellung b, Guid id, IReadOnlyList<Kartenwunsch> wuensche, CancellationToken abbruch)
    {
        if (wuensche.Count is 0 or > Kartenregeln.HoechstensJeBestellung)
        {
            throw new FachlicherFehler("ANZAHL", $"Bitte 1 bis {Kartenregeln.HoechstensJeBestellung} Karten auswählen. Für größere Gruppen schreiben Sie bitte dem Verein.");
        }

        var (k, v) = await Kartenbestand.LadenAsync(db, id, abbruch);
        Offen(k, v).Sicherstellen();
        // Sonst könnte eine Adresse den ganzen Saal blockieren, ohne je zu zahlen.
        if (await db.Q<Karte>().CountAsync(x => x.KartenverkaufId == id && x.BeendetDurchId == null && x.AusgestelltDurchId == null && db.Q<Bestellung>().Any(y => y.Id == x.BestellungId && y.Mail == b.Mail), abbruch)
            + wuensche.Count > Kartenregeln.HoechstensJeBestellung)
        {
            throw new FachlicherFehler("SCHON_RESERVIERT", "Für diese E-Mail-Adresse sind schon Karten reserviert und noch nicht bezahlt. Bitte erst diese Bestellung abschließen.");
        }

        var (positionen, karten) = await Kartenbestand.HaltenAsync(db, vorgang, b.Id, k, wuensche, gast: true, abbruch);
        var halt = new Kartenhalt(k, v, positionen, karten, b.Zahlweg switch { Zahlweg.Online => Heute, Zahlweg.Ueberweisung => Heute.AddDays(Kartenregeln.UeberweisungTage), _ => v.Tag(k) },
            Vereinszeit.Lokal(Kartenregeln.FreiAb(b.Zahlweg, vorgang.Zeitpunkt, Kartenbestand.Beginn(k, v), k.AbholungMinuten, false)));
        if (halt.Cent > 0 && !(await ZahlwegeAsync(k, v, abbruch)).Contains(b.Zahlweg))
        {
            throw new FachlicherFehler("ZAHLWEG", "Bitte einen der angebotenen Zahlwege wählen.");
        }

        if (halt.Cent == 0)
        {
            Kartenbestand.Ausstellen(vorgang, karten);
        }

        return halt;
    }

    internal static string Haltetext(Kartenhalt h, Zahlweg weg, long cent)
    {
        var (n, anzahl) = (h.Karten.Count, Anzahl(h.Karten.Count));
        return h.Cent == 0 ? $"{anzahl} {(n == 1 ? "gilt" : "gelten")} sofort."
            : weg switch
            {
                Zahlweg.Online => $"{anzahl} für {Geld.Text(cent)} {Sind(n)} {Kartenregeln.HaltezeitMinuten} Minuten für Sie reserviert. Bitte jetzt bezahlen.",
                Zahlweg.Ueberweisung => $"{anzahl} für {Geld.Text(cent)} {Sind(n)} reserviert. Bitte überweisen Sie so, dass das Geld bis zum {h.Bis.AddDays(-1):dd.MM.yyyy} da ist. Danach werden die Plätze wieder frei.",
                _ => $"{anzahl} für {Geld.Text(cent)} {Sind(n)} reserviert. Bitte bis {h.Bis:HH:mm} Uhr am {h.Bis:dd.MM.yyyy} an der Abendkasse abholen und bezahlen. Danach werden die Plätze wieder frei.",
            };
    }

    private static string Anzahl(int n) => n == 1 ? "1 Karte" : $"{n} Karten";

    private static string Sind(int n) => n == 1 ? "ist" : "sind";

    private Task<bool> MailAsync(Vorgang vorgang, Bestellung b, Kartenverkauf k, Veranstaltung v, string betreff, string inhalt, string code, CancellationToken abbruch) =>
        bestellungen.MailAsync(vorgang, b, k.Bezeichnung, v, k, betreff, $"{inhalt}\n\nBeginn: {k.Beginn:HH:mm} Uhr{(k.Einlass is { } e ? $", Einlass ab {e:HH:mm} Uhr" : "")}", ("Ihren Karten, QR-Codes und PDF", $"/karten/bestellung/{code}"),
            "\nSie haben nichts bestellt? Dann hat jemand Ihre Adresse angegeben; unbezahlte Reservierungen verfallen von selbst.\n", Anlass, abbruch);

    // ---- Meine Karten ----

    private async Task<(Guid Link, Bestellung Bestellung, Kartenverkauf Verkauf, Veranstaltung Veranstaltung)?> ZugangAsync(string? code, CancellationToken abbruch)
    {
        if (await bestellungen.ZugangAsync(code, abbruch) is not { } z
            || await db.Q<Karte>().Where(x => x.BestellungId == z.Bestellung.Id).Select(x => (Guid?)x.KartenverkaufId).FirstOrDefaultAsync(abbruch) is not { } id)
        {
            return null;
        }

        var k = await db.Q<Kartenverkauf>().SingleAsync(x => x.Id == id, abbruch);
        return (z.Link, z.Bestellung, k, await db.Q<Veranstaltung>().SingleAsync(v => v.Id == k.VeranstaltungId, abbruch));
    }

    public async Task<Meinekarten?> MeineAsync(string code, CancellationToken abbruch = default)
    {
        if (await ZugangAsync(code, abbruch) is not { } z)
        {
            return null;
        }

        await AbgleichenAsync(z.Bestellung.Id, abbruch);   // wer gerade vom Bezahlen kommt, sieht gleich seine Karten
        var (b, k, v) = (z.Bestellung, z.Verkauf, z.Veranstaltung);
        var karten = (await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.BestellungId == b.Id), abbruch)).ToList();
        var gueltig = karten.Where(x => !x.Ungueltig).ToList();
        var geld = (await Kartenbestand.GeldAsync(db, [b.Id], abbruch)).GetValueOrDefault(b.Id);
        var eigene = (await Kartenbestand.PaareAsync(db, [b.Id], abbruch)).Select(p => p.Forderung).ToHashSet();
        var offen = gueltig.Any(x => x.Code is null);
        return new(k.Bezeichnung, await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), v.Tag(k), k.Beginn, k.Einlass, v.OrtVon(k), v.Barrierefreiheit, v.Beendet, b.Zahlweg, karten,
            offen ? Kartenregeln.FreiAb(b.Zahlweg, await BestelltAsync(b, abbruch), Kartenbestand.Beginn(k, v), k.AbholungMinuten, geld?.Laeuft == true) : null,
            offen ? (await zahlungen.BestellungAsync(b.Id, abbruch)).Where(f => f.Forderung.OffenCent > 0 && eigene.Contains(f.Forderung.Id)).ToList() : [], offen ? await online.ZahlartenAsync(Zahlungszweck.Ticket, abbruch) : [], geld?.Laeuft == true,
            AbbestellenDarf(gueltig, geld, k, v), geld?.GutscheinCent ?? 0, await db.Q<Domain.Shop.Artikelposten>().AnyAsync(p => p.BestellungId == b.Id, abbruch));
    }

    private Task<DateTimeOffset> BestelltAsync(Bestellung b, CancellationToken abbruch) => db.Q<Vorgang>().Where(x => x.Id == b.AngelegtDurchId).Select(x => x.Zeitpunkt).SingleAsync(abbruch);

    private Freigabe AbbestellenDarf(List<Kartenzeile> gueltig, Geldstand? geld, Kartenverkauf k, Veranstaltung v) =>
        gueltig.Count == 0 ? Freigabe.Nein("KEINE_KARTEN", "Hier gibt es nichts mehr abzubestellen.")
        : zeit.GetUtcNow() >= Kartenbestand.Beginn(k, v) || gueltig.Any(x => x.Entwertet) ? Freigabe.Nein("SCHON_BEGONNEN", "Die Veranstaltung hat schon begonnen.")
        : geld?.Laeuft == true ? Freigabe.Nein("ZAHLUNG_LAEUFT", "Eine Online-Zahlung läuft noch. Bitte erst abschließen oder abbrechen.")
        : geld?.Gebunden == true ? Freigabe.Nein("BEZAHLT", "Bezahlte Karten nimmt der Verein zurück, wenn er das anbietet. Bitte schreiben Sie ihm.")
        : Freigabe.Ja;

    /// <summary>Gibt Plätze zurück, die noch nicht bezahlt sind.</summary>
    /// <param name="code">Persönlicher Code.</param>
    /// <param name="karteId">Eine Karte; leer = alle.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> AbbestellenAsync(string code, Guid? karteId = null, CancellationToken abbruch = default)
    {
        var z = await ZugangAsync(code, abbruch) ?? throw BestellDienst.LinkUngueltig();
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await Bestellgeld.SperrenAsync(db, z.Bestellung.Id, abbruch);
        var gueltig = await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.BestellungId == z.Bestellung.Id && x.BeendetDurchId == null), abbruch);
        AbbestellenDarf(gueltig, (await Kartenbestand.GeldAsync(db, [z.Bestellung.Id], abbruch)).GetValueOrDefault(z.Bestellung.Id), z.Verkauf, z.Veranstaltung).Sicherstellen();
        var karten = await db.Q<Karte>().Where(x => x.BestellungId == z.Bestellung.Id && x.BeendetDurchId == null && (karteId == null || x.Id == karteId)).ToListAsync(abbruch);
        if (karten.Count == 0)
        {
            throw new FachlicherFehler("KARTE_UNBEKANNT", "Diese Karte gibt es nicht (mehr).");
        }

        await Kartenbestand.BeendenAsync(db, db.NeuerVorgang("Karten abbestellt", ausfuehrung, zeit, zugangslink: z.Link), await db.Q<Bestellung>().SingleAsync(x => x.Id == z.Bestellung.Id, abbruch), karten, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzahl(karten.Count)} {Sind(karten.Count)} abbestellt, der Platz ist wieder frei. Danke, dass Sie Bescheid geben!", new Folgeschritt("Zu meinen Karten", $"/karten/bestellung/{code}", true));
    }

    /// <summary>Beginnt die Online-Zahlung; liefert die Seite des Anbieters.</summary>
    public async Task<Uri> BezahlenAsync(string code, Onlinezahlart zahlart, Func<Guid, Uri> rueckkehr, CancellationToken abbruch = default)
    {
        var z = await ZugangAsync(code, abbruch) ?? throw BestellDienst.LinkUngueltig();
        await AbgleichenAsync(z.Bestellung.Id, abbruch);
        var forderung = await db.Q<Karte>().AnyAsync(x => x.BestellungId == z.Bestellung.Id && x.BeendetDurchId == null && x.AusgestelltDurchId == null, abbruch)
            ? (await Kartenbestand.ForderungenAsync(db, z.Bestellung.Id, abbruch)).FirstOrDefault()?.Id : null;
        return await online.BeginnenAsync(z.Bestellung, forderung ?? throw new FachlicherFehler("NICHTS_OFFEN", "Für diese Bestellung ist nichts mehr zu bezahlen. Sind die Plätze verfallen, bestellen Sie bitte neu."), zahlart, rueckkehr, abbruch);
    }

    public async Task<byte[]> PdfAsync(string code, CancellationToken abbruch = default)
    {
        var z = await ZugangAsync(code, abbruch) ?? throw BestellDienst.LinkUngueltig();
        return await PdfAsync(z.Verkauf, z.Veranstaltung, db.Q<Karte>().Where(x => x.BestellungId == z.Bestellung.Id), abbruch);
    }

    internal async Task<byte[]> PdfAsync(Kartenverkauf k, Veranstaltung v, IQueryable<Karte> karten, CancellationToken abbruch)
    {
        var zeilen = await Kartenbestand.ZeilenAsync(db, karten.Where(x => x.BeendetDurchId == null && x.AusgestelltDurchId != null), abbruch);
        if (zeilen.Count == 0)
        {
            throw new FachlicherFehler("KEINE_KARTEN", "Es gibt noch keine gültigen Karten zum Ausdrucken.");
        }

        var verein = await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        var wann = $"{v.Tag(k).ToString("dddd, d. MMMM yyyy", Deutsch)}, {k.Beginn:HH:mm} Uhr{(k.Einlass is { } e ? $" (Einlass ab {e:HH:mm} Uhr)" : "")}";
        return pdf.Karten([.. zeilen.Select(z => new Eintrittskarte(verein, k.Bezeichnung, wann, v.OrtVon(k), z.Platz, $"{z.Art}, {Geld.Text(z.BetragCent)}", z.Code!))]);
    }

    // ---- Automatik ----

    /// <summary>
    /// Automatik, jede Minute: stellt bezahlte Karten aus und gibt Plätze frei, deren Frist ohne Zahlung vorbei ist (UC-1507, FA-1503). Vorher fragt sie
    /// den Zahlungsanbieter, damit niemand seinen bezahlten Platz verliert.
    /// </summary>
    public async Task<int> AbgleichenAsync(CancellationToken abbruch = default)
    {
        var offene = await Unfertig().Select(x => x.BestellungId).Distinct().ToListAsync(abbruch);
        var geaendert = 0;
        foreach (var id in offene)
        {
            geaendert += await AbgleichenAsync(id, abbruch) ? 1 : 0;
        }

        return geaendert;
    }

    /// <summary>Noch nicht ausgestellt, aber mit geltender Forderung; auch verfallene, für die noch Geld kommen kann.</summary>
    private IQueryable<Karte> Unfertig() =>
        db.Q<Karte>().Where(x => x.AusgestelltDurchId == null && db.Q<Forderungsposition>().Any(p => p.KarteId == x.Id && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == p.ForderungId)));

    internal async Task<bool> AbgleichenAsync(Guid bestellungId, CancellationToken abbruch)
    {
        if (await Unfertig().Where(x => x.BestellungId == bestellungId).Select(x => (Guid?)x.KartenverkaufId).FirstOrDefaultAsync(abbruch) is not { } verkaufId)
        {
            return false;
        }

        var forderungen = (await Kartenbestand.PaareAsync(db, [bestellungId], abbruch)).Select(p => p.Forderung).ToList();
        foreach (var o in await OnlinezahlungsDienst.Laufende(db).Where(o => forderungen.Contains(o.ForderungId)).Select(o => o.Id).ToListAsync(abbruch))
        {
            try
            {
                await online.AbgleichenAsync(o, abbruch);
            }
            catch (Exception e) when (e is HttpRequestException or FachlicherFehler || (e is TaskCanceledException && !abbruch.IsCancellationRequested))
            {
                // Anbieter gerade nicht erreichbar: Die Zahlung gilt weiter als laufend, der Platz bleibt innerhalb seiner Frist gehalten.
            }
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await Bestellgeld.SperrenAsync(db, bestellungId, abbruch);
        var karten = await db.Q<Karte>().Include(x => x.BeendetDurch).Where(x => x.BestellungId == bestellungId).OrderBy(x => x.Id).ToListAsync(abbruch);
        var geld = (await Kartenbestand.GeldAsync(db, [bestellungId], abbruch)).GetValueOrDefault(bestellungId);
        if (geld is null || karten.All(x => x.AusgestelltDurchId is not null))
        {
            return false;   // inzwischen von anderer Stelle erledigt
        }

        var k = await db.Q<Kartenverkauf>().SingleAsync(x => x.Id == verkaufId, abbruch);
        var v = await db.Q<Veranstaltung>().SingleAsync(x => x.Id == k.VeranstaltungId, abbruch);
        var b = await db.Q<Bestellung>().SingleAsync(x => x.Id == bestellungId, abbruch);
        var gehalten = karten.Where(x => !x.Beendet && x.AusgestelltDurchId is null).ToList();
        var erledigt = geld.OffenCent <= 0 ? await BezahltAsync(b, k, v, gehalten, karten, abbruch) : geld.EchtCent <= 0 && await UnbezahltAsync(b, k, v, gehalten, geld.Laeuft, abbruch);
        if (erledigt)
        {
            await db.SaveChangesAsync(abbruch);
            await transaktion.CommitAsync(abbruch);
        }

        return erledigt;
    }

    private async Task<bool> BezahltAsync(Bestellung b, Kartenverkauf k, Veranstaltung v, List<Karte> gehalten, List<Karte> alle, CancellationToken abbruch)
    {
        // Verfallene Plätze leben wieder auf, wenn das Geld doch noch kam und sie noch frei sind. Was jemand selbst storniert hat, bleibt storniert.
        var verfallen = alle.Where(x => x.Beendet && x.AusgestelltDurchId is null && x.BeendetDurch!.Kanal == Kanal.Automatik).ToList();
        var plaetze = verfallen.Select(x => x.PlatzId).OfType<Guid>().ToList();
        var frei = verfallen.Count > 0 && !v.Beendet && !k.Beendet && !await Kartenbestand.BelegtAsync(db, k.Id, plaetze, abbruch) && !(await Kartenbestand.FreiAsync(db, k, abbruch) < verfallen.Count);
        if (verfallen.Count > 0 && !frei && gehalten.Count == 0)
        {
            if (await db.Q<Postausgangseintrag>().AnyAsync(p => p.BestellungId == b.Id && p.Anlass == AnlassErstatten, abbruch))
            {
                return false;
            }

            var spaet = db.AutomatikVorgang("Zahlung nach Ablauf der Frist", "Plätze inzwischen vergeben", zeit);
            await bestellungen.MailAsync(spaet, b, k.Bezeichnung, v, k, "Ihre Zahlung kam zu spät", "Ihre Zahlung ist eingegangen, aber erst nach Ablauf der Frist. Ihre Plätze sind inzwischen vergeben. Sie bekommen Ihr Geld zurück; der Verein meldet sich.",
                ("dem Stand Ihrer Bestellung", $"/karten/bestellung/{bestellungen.Link(b, spaet)}"), "", AnlassErstatten, abbruch);
            return true;
        }

        var vorgang = db.AutomatikVorgang("Karten ausgestellt", "Zahlung eingegangen", zeit);
        if (frei)
        {
            foreach (var x in verfallen)
            {
                (x.BeendetDurch, x.BeendetDurchId) = (null, null);
            }

            gehalten.AddRange(verfallen);
        }

        if (gehalten.Count == 0)
        {
            return false;
        }

        Kartenbestand.Ausstellen(vorgang, gehalten);
        await MailAsync(vorgang, b, k, v, "Ihre Karten", $"{Anzahl(gehalten.Count)} {Sind(gehalten.Count)} bezahlt. Zeigen Sie am Einlass den QR-Code, auf dem Handy oder ausgedruckt.", bestellungen.Link(b, vorgang), abbruch);
        return true;
    }

    private async Task<bool> UnbezahltAsync(Bestellung b, Kartenverkauf k, Veranstaltung v, List<Karte> gehalten, bool laeuft, CancellationToken abbruch)
    {
        if (gehalten.Count > 0 && (zeit.GetUtcNow() < Kartenregeln.FreiAb(b.Zahlweg, await BestelltAsync(b, abbruch), Kartenbestand.Beginn(k, v), k.AbholungMinuten, laeuft) || (laeuft && b.Zahlweg != Zahlweg.Online)))
        {
            return false;
        }

        if (gehalten.Count == 0 && laeuft)
        {
            return false;   // schon freigegeben; die Forderung bleibt, bis der Anbieter entschieden hat
        }

        var vorgang = db.AutomatikVorgang("Plätze freigegeben", "Frist ohne Zahlung abgelaufen", zeit);
        var forderungen = await Kartenbestand.ForderungenAsync(db, b.Id, abbruch);
        var auchWare = (await Shopbestand.PaareAsync(db, [b.Id], abbruch)).Any(p => forderungen.Any(f => f.Id == p.Forderung));
        await Bestellgeld.VerfallenAsync(db, vorgang, b, forderungen, !laeuft, abbruch);

        if (gehalten.Count > 0 && b.Zahlweg != Zahlweg.Online && !v.Beendet)
        {
            await MailAsync(vorgang, b, k, v, "Ihre Reservierung ist verfallen", $"Bis zum Ende der Frist ist keine Zahlung angekommen. {Anzahl(gehalten.Count)} {Sind(gehalten.Count)} wieder frei{(auchWare ? ", auch die Ware liegt nicht mehr zurück" : "")}. Sie möchten trotzdem kommen? Dann bestellen Sie gern neu.",
                bestellungen.Link(b, vorgang), abbruch);
        }

        return true;
    }
}
