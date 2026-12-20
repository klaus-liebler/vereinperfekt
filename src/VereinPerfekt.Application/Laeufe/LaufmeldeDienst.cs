using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Laeufe;

/// <param name="Frei">Leer = ohne Grenze.</param>
public sealed record Wettbewerbsinfo(Guid Id, Wettbewerbsangaben Angaben, int? Frei);

/// <summary>Öffentliche Seite eines Laufs.</summary>
public sealed record Laufinfo(Guid Id, string Name, string Verein, DateOnly Datum, string Ort, string Text, string? Barrierefreiheit, DateTimeOffset Meldeschluss, Freigabe Offen, int LoeschfristTage,
    IReadOnlyList<Wettbewerbsinfo> Wettbewerbe);

public sealed record Begleitwunsch(string Vorname, string Nachname, int Geburtsjahr);

/// <param name="NameOeffentlich">Häkchen aus der Anmeldung; ohne Häkchen steht öffentlich nur die Startnummer (Klaus, 20.12.2026).</param>
/// <param name="Rueckruf">„Bitte melden Sie sich bei mir wegen Unterstützung am Start.“</param>
/// <param name="Begleitung">Guide oder Begleitperson auf der Strecke, kostenlos.</param>
public sealed record Startwunsch(Guid WettbewerbId, string Vorname, string Nachname, int Geburtsjahr, Laufwertung Wertung, Startart Startart = Startart.ZuFuss, string? Verein = null,
    bool NameOeffentlich = false, bool Rueckruf = false, Begleitwunsch? Begleitung = null);

/// <param name="Name">Wer anmeldet und das Startgeld zahlt.</param>
/// <param name="Zustimmung">Ausschreibung und Haftungshinweis gelesen und angenommen, auch im Namen der mitgemeldeten Erwachsenen.</param>
/// <param name="Erziehungsberechtigt">Für alle gemeldeten Minderjährigen erziehungsberechtigt und einverstanden.</param>
public sealed record Meldeentwurf(string Name, string? Mail, string? Telefon, IReadOnlyList<Startwunsch> Starts, bool Zustimmung, bool Erziehungsberechtigt);

/// <param name="Nummer">Mit Zusatz „B“ bei Begleitung, leer solange keine vergeben ist.</param>
/// <param name="ErgebnisId">Für die Urkunde, sobald die Ergebnisse freigegeben sind; leer bei Begleitung und ohne Zielankunft.</param>
public sealed record Meinstart(Guid Id, string Name, string Wettbewerb, TimeOnly Beginn, string? Nummer, bool Begleitung, bool Warteliste, Startgeldstand Startgeld, bool Minderjaehrig,
    Einwilligende? NameOeffentlich, string? Ergebnis, Guid? ErgebnisId);

/// <summary>Persönliche Seite zur Anmeldung.</summary>
public sealed record Meineanmeldung(Guid LaufId, string Lauf, DateOnly Datum, string Ort, string Text, string? Barrierefreiheit, Freigabe Abmelden, IReadOnlyList<Meinstart> Starts,
    IReadOnlyList<(OffeneForderung Forderung, Ueberweisungsangaben? Ueberweisung)> Startgeld);

/// <summary>
/// Anmeldung zu Läufen ohne Konto (UC-2302, UC-2304, UC-2305). Alles Schreibende läuft je Lauf nacheinander unter einer Datenbanksperre, deshalb
/// kann bei einem Ansturm nichts überbucht und keine Nummer doppelt vergeben werden (FA-2303, FA-2307).
/// </summary>
public sealed class LaufmeldeDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang, ZahlungsDienst zahlungen, LaufDienst laeufe, Turnierereignisse ereignisse,
    OeffentlicheAdresse adresse)
{
    public const string Anlass = "Laufanmeldung";

    public const int StartsHoechstens = 10;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Öffentlich ----

    /// <summary>Lauf zum öffentlichen Code (Seite <c>/lauf/{code}</c>, derselbe Code wie für die Live-Seite).</summary>
    internal static async Task<Guid?> IdAsync(Datenbank db, string? code, CancellationToken abbruch) =>
        (await db.Q<Lauf>().Where(l => l.BeendetDurchId == null).Select(l => l.Id).ToListAsync(abbruch)).Where(id => LiveVerteiler.Code(id) == code).Select(id => (Guid?)id).FirstOrDefault();

    public async Task<Laufinfo?> InfoAsync(string code, CancellationToken abbruch = default)
    {
        if (await IdAsync(db, code, abbruch) is not { } id)
        {
            return null;
        }

        var (l, v) = await LadenAsync(id, abbruch);
        var wettbewerbe = await db.Q<Laufwettbewerb>().AsNoTracking().Where(w => w.LaufId == id && w.BeendetDurchId == null).OrderBy(w => w.Beginn).ThenBy(w => w.NummerVon).ToListAsync(abbruch);
        var ids = wettbewerbe.Select(w => w.Id).ToList();
        var preise = (await db.Q<Startpreis>().AsNoTracking().Where(p => ids.Contains(p.LaufwettbewerbId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.LaufwettbewerbId);
        var belegt = await Startplaetze.BelegtAsync(db, id, abbruch);
        return new(id, l.Bezeichnung, await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), v.Datum, v.Ort, l.Text, l.Barrierefreiheit, l.Meldeschluss, Offen(l, v), await FristAsync(abbruch),
            wettbewerbe.Select(w => new Wettbewerbsinfo(w.Id, new(w.Name, w.Beginn, w.Hoechstzahl, w.NummerVon, w.NummerBis, w.JahrgangAb, w.JahrgangBis, w.Zeitwertung, w.RanglisteOeffentlich, w.Strecke,
                LaufDienst.Preise(preise[w.Id])), w.Hoechstzahl is { } h ? Math.Max(0, h - belegt.GetValueOrDefault(w.Id)) : null)).ToList());
    }

    private Freigabe Offen(Lauf l, Veranstaltung v)
    {
        var jetzt = zeit.GetUtcNow();
        return v.Beendet ? Freigabe.Nein("ABGESAGT", "Die Veranstaltung fällt aus.")
            : l.MeldungAb is not { } ab ? Freigabe.Nein("NOCH_NICHT_OFFEN", "Die Anmeldung ist noch nicht geöffnet.")
            : jetzt < ab ? Freigabe.Nein("NOCH_NICHT_OFFEN", $"Die Anmeldung öffnet am {Vereinszeit.Lokal(ab):dd.MM.yyyy} um {Vereinszeit.Lokal(ab):HH:mm} Uhr.")
            : jetzt > l.Meldeschluss || Heute > v.Datum ? Freigabe.Nein("MELDESCHLUSS", "Der Meldeschluss ist vorbei. Ob eine Nachmeldung vor Ort geht, steht in der Ausschreibung.")
            : Freigabe.Ja;
    }

    /// <summary>Anmeldung eines Gastes. Liefert den Code seiner persönlichen Seite.</summary>
    public async Task<Ergebnis<string>> AnmeldenAsync(string code, Meldeentwurf e, CancellationToken abbruch = default)
    {
        var id = await IdAsync(db, code, abbruch) ?? throw LaufDienst.Unbekannt();
        var (l, v) = await LadenAsync(id, abbruch);
        Offen(l, v).Sicherstellen();
        return await MeldenAsync(l, v, e, Vorgang.Neu("Zum Lauf angemeldet", zeit.GetUtcNow(), Kanal.Oeffentlich, ausfuehrung.PersonId), false, abbruch);
    }

    /// <summary>Nachmeldung durch die Leitung, auch nach dem Meldeschluss und ohne Mailadresse (UC-2306).</summary>
    public async Task<NaechsteSchritte> NachmeldenAsync(Guid laufId, Meldeentwurf e, CancellationToken abbruch = default)
    {
        var (l, v) = await laeufe.ZumLeitenAsync(laufId, abbruch);
        if (v.Datum < Heute)
        {
            throw new FachlicherFehler("VORBEI", "Der Lauf ist vorbei.");
        }

        var schritte = (await MeldenAsync(l, v, e, Vorgang.Neu("Zum Lauf nachgemeldet", zeit.GetUtcNow(), ausfuehrung.Kanal, ausfuehrung.PersonId), true, abbruch)).Folgeschritte;
        return LaufDienst.Schritte(laufId, schritte.Meldung);
    }

    private async Task<Ergebnis<string>> MeldenAsync(Lauf l, Veranstaltung v, Meldeentwurf e, Vorgang vorgang, bool leitung, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(e);
        Pruefen(e, v.Datum.Year, leitung);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(l.Id), abbruch);
        var wettbewerbe = await db.Q<Laufwettbewerb>().Where(w => w.LaufId == l.Id && w.BeendetDurchId == null).ToDictionaryAsync(w => w.Id, abbruch);
        var ids = wettbewerbe.Keys.ToList();
        var preise = (await db.Q<Startpreis>().Where(p => ids.Contains(p.LaufwettbewerbId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.LaufwettbewerbId);
        var belegt = await Startplaetze.BelegtAsync(db, l.Id, abbruch);
        // Wer schon wartet, kommt vor neuen Anmeldungen dran, auch wenn gerade ein Platz frei geworden ist.
        var wartend = (await db.Q<Laufstart>().Where(s => ids.Contains(s.LaufwettbewerbId) && s.Warteliste && s.BeendetDurchId == null).Select(s => s.LaufwettbewerbId).Distinct().ToListAsync(abbruch)).ToHashSet();

        db.Add(vorgang);
        var meldung = new Laufmeldung
        {
            LaufId = l.Id, Name = VersammlungsDienst.Kurz(e.Name, "Bitte den Namen der Person angeben, die anmeldet"), Mail = VersammlungsDienst.Leer(e.Mail)?.ToLowerInvariant(),
            Telefon = VersammlungsDienst.Leer(e.Telefon),
        };
        meldung.AngelegtVon(vorgang);
        db.Add(meldung);
        var posten = new List<(Laufstart Start, string Wettbewerb, int Cent)>();
        var (warten, platz) = (0, 0);
        foreach (var w in e.Starts)
        {
            if (!wettbewerbe.TryGetValue(w.WettbewerbId, out var wettbewerb))
            {
                throw new FachlicherFehler("WETTBEWERB_UNBEKANNT", "Bitte einen Wettbewerb auswählen.");
            }

            if (w.Geburtsjahr < wettbewerb.JahrgangAb || w.Geburtsjahr > wettbewerb.JahrgangBis)
            {
                throw new FachlicherFehler("JAHRGANG", $"„{wettbewerb.Name}“ ist für die Jahrgänge {Jahrgaenge(wettbewerb.JahrgangAb, wettbewerb.JahrgangBis)}.");
            }

            var voll = wettbewerb.Hoechstzahl is { } h && (wartend.Contains(wettbewerb.Id) || belegt.GetValueOrDefault(wettbewerb.Id) >= h);
            var start = Start(meldung, w, v.Datum.Year, vorgang, platz++);
            start.Warteliste = voll;
            db.Add(start);
            if (w.Begleitung is { } b)
            {
                var begleitung = Start(meldung, w with { Vorname = b.Vorname, Nachname = b.Nachname, Geburtsjahr = b.Geburtsjahr, Wertung = Laufwertung.Offen, Startart = Startart.ZuFuss, Verein = null, Rueckruf = false },
                    v.Datum.Year, vorgang, platz++);
                begleitung.BegleiteterStartId = start.Id;
                db.Add(begleitung);
            }

            if (w.NameOeffentlich)
            {
                Startplaetze.Namensfreigeben(db, start, v.Datum.Year, start.Zustimmung, vorgang);
            }

            if (voll)
            {
                warten++;
                continue;
            }

            belegt[wettbewerb.Id] = belegt.GetValueOrDefault(wettbewerb.Id) + 1;
            posten.Add((start, wettbewerb.Name, Preis(preise[wettbewerb.Id], Heute, w.Geburtsjahr, v.Datum.Year)));
        }

        var betrag = await Startplaetze.FordernAsync(db, vorgang, meldung, Heute, v.Datum, posten, abbruch);
        await db.SaveChangesAsync(abbruch);
        var nummern = (await NummernAsync(l.Id, posten.Where(p => p.Cent == 0).Select(p => p.Start).ToList(), vorgang, abbruch)).Count;
        var code = Link(meldung, vorgang);
        var stand = (posten.Count, warten) switch
        {
            (0, 1) => "Der Wettbewerb ist voll. Der Start steht auf der Warteliste.",
            (0, _) => $"Die Wettbewerbe sind voll. {warten} Starts stehen auf der Warteliste.",
            (1, 0) => "Der Startplatz ist reserviert.",
            (_, 0) => $"{posten.Count} Startplätze sind reserviert.",
            _ => $"Reserviert: {posten.Count}, auf der Warteliste: {warten}.",
        };
        var weiter = (betrag > 0 ? $" Das Startgeld beträgt {Geld.Text(betrag)}; nach dem Zahlungseingang kommt die Startnummer." : nummern > 0 ? " Die Startnummer steht auf Ihrer persönlichen Seite." : "")
                     + (warten > 0 ? " Wird ein Platz frei, rücken wartende Starts automatisch nach, und wir schreiben Ihnen." : "");
        var gemailt = await MailAsync(vorgang, meldung, l, v, "Ihre Anmeldung", stand + weiter, code, ausschreibung: true, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(l.Id);
        return new(code, NaechsteSchritte.Mit($"{stand}{weiter}{(gemailt ? " Eine Bestätigung ist per E-Mail unterwegs." : "")}", new Folgeschritt("Zu meiner Anmeldung", $"/lauf/start/{code}", true)));
    }

    private static Laufstart Start(Laufmeldung meldung, Startwunsch w, int jahr, Vorgang vorgang, int platz)
    {
        var s = new Laufstart
        {
            Id = Ids.Neu(vorgang.Zeitpunkt.AddMilliseconds(platz)),   // hält die Reihenfolge der Anmeldung: Nummern und Nachrücken folgen ihr
            LaufmeldungId = meldung.Id, LaufwettbewerbId = w.WettbewerbId, Vorname = VersammlungsDienst.Kurz(w.Vorname, "Bitte den Vornamen angeben"),
            Nachname = VersammlungsDienst.Kurz(w.Nachname, "Bitte den Nachnamen angeben"), Geburtsjahr = w.Geburtsjahr, Wertung = w.Wertung, Startart = w.Startart,
            Verein = VersammlungsDienst.Leer(w.Verein) is null ? null : VersammlungsDienst.Kurz(w.Verein, "Bitte den Verein kürzer angeben"), Rueckruf = w.Rueckruf,
            Zustimmung = Laufregeln.KannMinderjaehrigSein(w.Geburtsjahr, jahr) ? Einwilligende.Vertretung : Einwilligende.Selbst,
        };
        s.AngelegtVon(vorgang);
        return s;
    }

    private void Pruefen(Meldeentwurf e, int jahr, bool leitung)
    {
        if (VersammlungsDienst.Leer(e.Mail) is { } mail ? mail.Length > 200 || !MailAddress.TryCreate(mail, out var m) || m.Address != mail || !m.Host.Contains('.', StringComparison.Ordinal) : !leitung)
        {
            throw new FachlicherFehler("MAIL", "Bitte eine gültige E-Mail-Adresse angeben; dorthin kommt die Bestätigung mit Ihrem persönlichen Link.");
        }

        if (e.Telefon?.Length > 50)
        {
            throw new FachlicherFehler("TELEFON", "Bitte die Telefonnummer prüfen.");
        }

        if (e.Starts.Count is 0 or > StartsHoechstens)
        {
            throw new FachlicherFehler("STARTS", $"Bitte eine bis {StartsHoechstens} Personen anmelden.");
        }

        var jahrgaenge = e.Starts.Select(s => s.Geburtsjahr).Concat(e.Starts.Select(s => s.Begleitung?.Geburtsjahr).OfType<int>()).ToList();
        if (jahrgaenge.Any(g => g > Heute.Year || g < Heute.Year - 120))
        {
            throw new FachlicherFehler("GEBURTSJAHR", "Bitte das Geburtsjahr prüfen.");
        }

        if (e.Starts.Any(s => !Enum.IsDefined(s.Wertung) || !Enum.IsDefined(s.Startart)))
        {
            throw new FachlicherFehler("WERTUNG", "Bitte die Wertung wählen.");
        }

        if (!e.Zustimmung)
        {
            throw new FachlicherFehler("ZUSTIMMUNG", "Bitte der Ausschreibung mit dem Haftungshinweis zustimmen.");
        }

        if (!e.Erziehungsberechtigt && jahrgaenge.Any(g => Laufregeln.KannMinderjaehrigSein(g, jahr)))
        {
            throw new FachlicherFehler("NUR_ELTERN", "Wer am Lauftag noch minderjährig sein kann, wird von einer erziehungsberechtigten Person angemeldet. Bitte das Häkchen dazu setzen.");
        }
    }

    public static string Jahrgaenge(int? ab, int? bis) => (ab, bis) switch { (null, null) => "alle", ({ } a, null) => $"{a} und jünger", (null, { } b) => $"{b} und älter", _ => $"{ab} bis {bis}" };

    private static int Preis(IEnumerable<Startpreis> preise, DateOnly tag, int geburtsjahr, int laufjahr) =>
        Laufregeln.Preis(preise.ToList(), tag, geburtsjahr, laufjahr) ?? throw new FachlicherFehler("KEIN_PREIS", "Für diesen Wettbewerb fehlt ein gültiger Preis. Bitte beim Verein melden.");

    // ---- Persönliche Seite ----

    public async Task<Meineanmeldung?> MeineAsync(string code, CancellationToken abbruch = default)
    {
        if (await ZugangAsync(code, abbruch) is not { } z)
        {
            return null;
        }

        var (_, meldung, l, v) = z;
        var starts = await (from s in db.Q<Laufstart>()
                            join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                            where s.LaufmeldungId == meldung.Id && s.BeendetDurchId == null
                            orderby s.Id
                            select new { Start = s, Wettbewerb = w }).AsNoTracking().ToListAsync(abbruch);
        var ids = starts.Select(s => s.Start.Id).ToList();
        var geld = await Startplaetze.StaendeAsync(db, ids, abbruch);
        var freigaben = await Startplaetze.NamensfreigabenAsync(db, l.Id, meldung.Id, abbruch);
        var ergebnisse = await LaufergebnisDienst.GeltendeAsync(db, ids, abbruch);
        return new(l.Id, l.Bezeichnung, v.Datum, v.Ort, l.Text, l.Barrierefreiheit, AbmeldenDarf(v), starts.Select(x =>
        {
            var s = x.Start;
            var haupt = s.BegleiteterStartId is { } b ? starts.Find(y => y.Start.Id == b)?.Start : s;
            var e = x.Wettbewerb.ErgebnisseFreigegebenDurchId is null ? null : ergebnisse.GetValueOrDefault(s.Id);
            return new Meinstart(s.Id, $"{s.Vorname} {s.Nachname}", x.Wettbewerb.Name, x.Wettbewerb.Beginn, haupt?.Startnummer is { } n ? s == haupt ? $"{n}" : $"{n} B" : null,
                s.BegleiteterStartId is not null, haupt?.Warteliste == true, geld[s.Id], s.Zustimmung == Einwilligende.Vertretung, freigaben.GetValueOrDefault(s.Id),
                e is null ? null : LaufergebnisDienst.Text(e.Stand, e.ZeitMs), e is { Stand: Zielstand.ImZiel } ? e.Id : null);
        }).ToList(), await zahlungen.StartgeldAsync(meldung.Id, abbruch));
    }

    private Freigabe AbmeldenDarf(Veranstaltung v) =>
        Heute < v.Datum ? Freigabe.Ja : Freigabe.Nein("ZU_SPAET", "Am Lauftag geht das nicht mehr online. Sie müssen nichts tun, wenn Sie nicht starten.");

    public async Task<NaechsteSchritte> AbmeldenAsync(string code, Guid startId, CancellationToken abbruch = default)
    {
        var (link, _, l, v, s) = await EigenerStartAsync(code, startId, abbruch);
        AbmeldenDarf(v).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(l.Id), abbruch);
        var gezahlt = await Startplaetze.AbmeldenAsync(db, db.NeuerVorgang("Vom Lauf abgemeldet", ausfuehrung, zeit, zugangslink: link), s, Heute, v.Datum, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(l.Id);
        return NaechsteSchritte.Mit(gezahlt ? "Abgemeldet. Das Startgeld ist schon gezahlt; ob es zurückgeht, steht in der Ausschreibung. Der Verein meldet sich bei Ihnen." : "Abgemeldet. Es ist nichts zu zahlen.");
    }

    public async Task<NaechsteSchritte> NamensfreigabeAsync(string code, Guid startId, Einwilligende? einwilligung, CancellationToken abbruch = default)
    {
        var (link, _, l, v, s) = await EigenerStartAsync(code, startId, abbruch);
        Startplaetze.Namensfreigeben(db, s, v.Datum.Year, einwilligung, db.NeuerVorgang(einwilligung is null ? "Namensfreigabe widerrufen" : "Namensfreigabe erteilt", ausfuehrung, zeit, zugangslink: link));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(l.Id);
        return NaechsteSchritte.Mit(einwilligung is null ? "Gespeichert: Öffentlich steht nur noch die Startnummer." : "Gespeichert: Der Name erscheint in den Ergebnissen.");
    }

    internal async Task<(Guid Link, Laufmeldung Meldung, Lauf Lauf, Veranstaltung Veranstaltung)?> ZugangAsync(string? code, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return null;
        }

        var hash = Zugangslink.Hash(code);
        var link = await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(z => z.CodeHash == hash && z.Art == Zugangslinkart.Laufmeldung && z.BeendetDurchId == null, abbruch);
        if (link is null)
        {
            return null;
        }

        var meldung = await db.Q<Laufmeldung>().SingleAsync(m => m.Id == link.LaufmeldungId, abbruch);
        var l = await db.Q<Lauf>().SingleAsync(x => x.Id == meldung.LaufId, abbruch);
        return (link.Id, meldung, l, await db.Q<Veranstaltung>().SingleAsync(x => x.Id == l.VeranstaltungId, abbruch));
    }

    private async Task<(Guid Link, Laufmeldung Meldung, Lauf Lauf, Veranstaltung Veranstaltung, Laufstart Start)> EigenerStartAsync(string code, Guid startId, CancellationToken abbruch)
    {
        var (link, meldung, l, v) = await ZugangAsync(code, abbruch) ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Link gilt nicht (mehr).");
        var s = await db.Q<Laufstart>().FirstOrDefaultAsync(x => x.Id == startId && x.LaufmeldungId == meldung.Id && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("START_UNBEKANNT", "Dieser Start ist schon abgemeldet.");
        return (link, meldung, l, v, s);
    }

    // ---- Startnummern und Nachrücken ----

    /// <summary>Vergibt den genannten Plätzen die kleinsten freien Nummern ihres Kreises. Wer keine bekommt (Kreis erschöpft), bleibt für die Leitung sichtbar ohne.</summary>
    private async Task<List<Laufstart>> NummernAsync(Guid laufId, IReadOnlyCollection<Laufstart> starts, Vorgang vorgang, CancellationToken abbruch)
    {
        var vergeben = new List<Laufstart>();
        foreach (var g in starts.GroupBy(s => s.LaufwettbewerbId))
        {
            var w = await db.Q<Laufwettbewerb>().SingleAsync(x => x.Id == g.Key && x.LaufId == laufId, abbruch);
            // Auch abgemeldete Nummern gelten als vergeben: Sie können schon gedruckt sein.
            var belegt = (await db.Q<Laufstart>().Where(s => s.LaufwettbewerbId == w.Id && s.Startnummer != null).Select(s => s.Startnummer!.Value).ToListAsync(abbruch)).ToHashSet();
            var nummer = w.NummerVon;
            foreach (var s in g)
            {
                while (belegt.Contains(nummer))
                {
                    nummer++;
                }

                if (nummer > w.NummerBis)
                {
                    break;
                }

                (s.Startnummer, nummer) = (nummer, nummer + 1);
                s.GeaendertVon(vorgang);
                vergeben.Add(s);
            }
        }

        return vergeben;
    }

    /// <summary>Nummer durch die Leitung, auch ohne Zahlungseingang (Barzahlung am Meldetisch, Ehrengast). Ohne Angabe die nächste freie.</summary>
    public async Task<NaechsteSchritte> NummerVergebenAsync(Guid laufId, Guid startId, int? nummer, CancellationToken abbruch = default)
    {
        await laeufe.ZumLeitenAsync(laufId, abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(laufId), abbruch);
        var s = await db.Q<Laufstart>().FirstOrDefaultAsync(x => x.Id == startId && x.BeendetDurchId == null && x.BegleiteterStartId == null, abbruch)
                ?? throw new FachlicherFehler("START_UNBEKANNT", "Diesen Startplatz gibt es nicht (mehr).");
        var w = await laeufe.WettbewerbAsync(laufId, s.LaufwettbewerbId, abbruch);
        if (s.Startnummer is not null || s.Warteliste)
        {
            throw new FachlicherFehler("NUMMER", s.Warteliste ? "Dieser Start steht noch auf der Warteliste." : "Dieser Start hat schon eine Nummer. Vergebene Nummern ändern sich nicht mehr.");
        }

        var vorgang = db.NeuerVorgang("Startnummer vergeben", ausfuehrung, zeit);
        if (nummer is { } n)
        {
            if (n < w.NummerVon || n > w.NummerBis || await db.Q<Laufstart>().AnyAsync(x => x.LaufwettbewerbId == w.Id && x.Startnummer == n, abbruch))
            {
                throw new FachlicherFehler("NUMMER", $"Frei wählbar ist eine noch nicht vergebene Nummer von {w.NummerVon} bis {w.NummerBis}.");
            }

            s.Startnummer = n;
            s.GeaendertVon(vorgang);
        }
        else if ((await NummernAsync(laufId, [s], vorgang, abbruch)).Count == 0)
        {
            throw new FachlicherFehler("NUMMERN_AUFGEBRAUCHT", "Alle Nummern dieses Wettbewerbs sind vergeben. Bitte den Nummernkreis vergrößern.");
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(laufId);
        return LaufDienst.Schritte(laufId, $"Startnummer {s.Startnummer} ist vergeben.");
    }

    /// <summary>Automatik: lässt Wartende auf freie Plätze nachrücken und vergibt bezahlten Plätzen ihre Nummer (UC-2304). Liefert die Zahl der geänderten Plätze.</summary>
    public async Task<int> AbgleichenAsync(CancellationToken abbruch = default)
    {
        var offen = await (from l in db.Q<Lauf>()
                           join v in db.Q<Veranstaltung>() on l.VeranstaltungId equals v.Id
                           where l.BeendetDurchId == null && v.BeendetDurchId == null && v.Datum >= Heute
                                 && db.Q<Laufstart>().Any(s => s.BeendetDurchId == null && s.Startnummer == null && s.BegleiteterStartId == null
                                                               && db.Q<Laufwettbewerb>().Any(w => w.Id == s.LaufwettbewerbId && w.LaufId == l.Id))
                           select l.Id).ToListAsync(abbruch);
        var zahl = 0;
        foreach (var id in offen)
        {
            zahl += await AbgleichenAsync(id, abbruch);
        }

        return zahl;
    }

    internal async Task<int> AbgleichenAsync(Guid laufId, CancellationToken abbruch)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(laufId), abbruch);
        var (l, v) = await LadenAsync(laufId, abbruch);
        var wettbewerbe = await db.Q<Laufwettbewerb>().Where(w => w.LaufId == laufId && w.BeendetDurchId == null).ToListAsync(abbruch);
        var ids = wettbewerbe.Select(w => w.Id).ToList();
        var offen = await db.Q<Laufstart>().Include(s => s.AngelegtDurch).Where(s => ids.Contains(s.LaufwettbewerbId) && s.BeendetDurchId == null && s.Startnummer == null && s.BegleiteterStartId == null)
            .OrderBy(s => s.AngelegtDurch.Zeitpunkt).ThenBy(s => s.Id).ToListAsync(abbruch);
        Vorgang? vorgang = null;
        Vorgang Automatik() => vorgang ??= db.AutomatikVorgang("Startplätze abgeglichen", "Nachrücken und Startnummern", zeit);
        var mails = new Dictionary<Guid, List<string>>();
        void Sagen(Laufstart s, string text) => (mails.TryGetValue(s.LaufmeldungId, out var liste) ? liste : mails[s.LaufmeldungId] = []).Add(text);

        // Am Lauftag rückt niemand mehr von selbst nach; dann entscheidet der Meldetisch.
        if (Heute < v.Datum)
        {
            var belegt = await Startplaetze.BelegtAsync(db, laufId, abbruch);
            var preise = (await db.Q<Startpreis>().Where(p => ids.Contains(p.LaufwettbewerbId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.LaufwettbewerbId);
            foreach (var w in wettbewerbe)
            {
                var frei = w.Hoechstzahl is { } h ? h - belegt.GetValueOrDefault(w.Id) : int.MaxValue;
                foreach (var s in offen.Where(s => s.Warteliste && s.LaufwettbewerbId == w.Id).Take(Math.Max(0, frei)))
                {
                    s.Warteliste = false;
                    s.GeaendertVon(Automatik());
                    var meldung = await db.Q<Laufmeldung>().SingleAsync(m => m.Id == s.LaufmeldungId, abbruch);
                    // Es gilt der Preis vom Tag der Anmeldung: Warten soll nicht teurer werden.
                    var cent = await Startplaetze.FordernAsync(db, Automatik(), meldung, Heute, v.Datum, [(s, w.Name, Preis(preise[w.Id], DateOnly.FromDateTime(Vereinszeit.Lokal(s.AngelegtDurch.Zeitpunkt)), s.Geburtsjahr, v.Datum.Year))], abbruch);
                    await db.SaveChangesAsync(abbruch);   // die nächste Forderung braucht die nächste Nummer
                    Sagen(s, $"Es ist ein Platz frei geworden: Ihr Start bei „{w.Name}“ ist von der Warteliste nachgerückt.{(cent > 0 ? $" Das Startgeld beträgt {Geld.Text(cent)}." : "")}");
                }
            }
        }

        var bereit = offen.Where(s => !s.Warteliste).ToList();
        var geld = await Startplaetze.StaendeAsync(db, bereit.Select(s => s.Id).ToList(), abbruch);
        bereit = bereit.Where(s => geld[s.Id] != Startgeldstand.Offen).ToList();
        if (bereit.Count > 0)
        {
            foreach (var s in await NummernAsync(laufId, bereit, Automatik(), abbruch))
            {
                Sagen(s, $"Startnummer {s.Startnummer} für „{wettbewerbe.Find(w => w.Id == s.LaufwettbewerbId)!.Name}“ ist vergeben{(geld[s.Id] == Startgeldstand.Bezahlt ? ", das Startgeld ist da" : "")}. Vielen Dank!");
            }
        }

        if (mails.Count == 0)
        {
            return 0;   // der leere Versuch hinterlässt keinen Vorgang
        }

        foreach (var (id, texte) in mails)
        {
            var meldung = await db.Q<Laufmeldung>().SingleAsync(m => m.Id == id, abbruch);
            if (meldung.Mail is not null)
            {
                await MailAsync(Automatik(), meldung, l, v, "Neues zu Ihrer Anmeldung", string.Join('\n', texte), Link(meldung, Automatik()), ausschreibung: false, abbruch);
            }
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(laufId);
        return mails.Values.Sum(t => t.Count);
    }

    // ---- Mail ----

    /// <summary>Neuer persönlicher Link. Frühere bleiben gültig, damit auch die alte Mail noch ans Ziel führt.</summary>
    private string Link(Laufmeldung meldung, Vorgang vorgang)
    {
        var code = Zugangslink.LangerCode();
        var link = new Zugangslink { Art = Zugangslinkart.Laufmeldung, LaufmeldungId = meldung.Id, CodeHash = Zugangslink.Hash(code) };
        link.AngelegtVon(vorgang);
        db.Add(link);
        return code;
    }

    /// <summary>
    /// Die Adresse ist ungeprüft und kann Fremden gehören: Im Text steht deshalb nichts frei Eingegebenes, und je Adresse gibt es höchstens
    /// <see cref="Antragsregeln.BestaetigungenJeTag"/> Mails in 24 Stunden (wie beim Mitgliedsantrag).
    /// </summary>
    /// <returns>Ob eine Mail rausgeht.</returns>
    private async Task<bool> MailAsync(Vorgang vorgang, Laufmeldung meldung, Lauf l, Veranstaltung v, string betreff, string inhalt, string code, bool ausschreibung, CancellationToken abbruch)
    {
        if (meldung.Mail is null)
        {
            return false;
        }

        var seit = vorgang.Zeitpunkt.AddHours(-24);
        var zuviel = await db.Q<Postausgangseintrag>().CountAsync(p => p.Anlass == Anlass && p.Adresse == meldung.Mail && p.Unterdrueckt == null && p.Vorgang.Zeitpunkt > seit, abbruch) >= Antragsregeln.BestaetigungenJeTag;
        var verein = await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        postausgang.Einstellen(vorgang, meldung, $"{l.Bezeichnung}: {betreff}",
            $"Guten Tag,\n\n{inhalt}\n\n{l.Bezeichnung}, {v.Datum:dd.MM.yyyy}, {v.Ort}\n\nIhre persönliche Seite mit Startnummer, Bezahlen, Abmelden und später der Urkunde:\n{adresse.Server}/lauf/start/{code}\n" +
            "Bitte geben Sie diesen Link nicht weiter.\n" +
            (ausschreibung ? $"\nDiesen Bedingungen wurde bei der Anmeldung zugestimmt:\n\n{l.Text}\n\nSie haben niemanden angemeldet? Dann hat jemand Ihre Adresse angegeben; geben Sie uns bitte kurz Bescheid.\n" : "") +
            $"\nViele Grüße\n{verein}", Anlass, zuviel ? Unterdrueckungsgrund.Mailgrenze : null);
        return !zuviel;
    }

    /// <summary>Schreibt allen, die noch angemeldet sind, z. B. wenn die Veranstaltung ausfällt; speichert nicht. Liefert die Zahl der Mails.</summary>
    internal static async Task<int> AlleBenachrichtigenAsync(Datenbank db, Postausgang postausgang, Vorgang vorgang, Guid veranstaltungId, string betreff, string text, CancellationToken abbruch)
    {
        var meldungen = await db.Q<Laufmeldung>().Where(m => m.Mail != null && db.Q<Lauf>().Any(l => l.Id == m.LaufId && l.VeranstaltungId == veranstaltungId && l.BeendetDurchId == null)
                                                            && db.Q<Laufstart>().Any(s => s.LaufmeldungId == m.Id && s.BeendetDurchId == null)).ToListAsync(abbruch);
        meldungen.ForEach(m => postausgang.Einstellen(vorgang, m, betreff, $"Guten Tag,\n\n{text}\n\nDiese Nachricht geht an alle Angemeldeten.", "Laufänderung"));
        return meldungen.Count;
    }

    // ---- Löschen ----

    /// <summary>
    /// Automatik, täglich: löscht nach der Frist Kontakt, Mails und Links, und die Namen aller ohne Einwilligung. Startnummer, Jahrgang und Ergebnis bleiben
    /// für die Ergebnisliste, Forderungen für die Buchhaltung.
    /// </summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = await FristAsync(abbruch);
        var grenze = Heute.AddDays(-frist);
        var alte = await db.Q<Laufmeldung>().Where(m => m.Name != null && db.Q<Lauf>().Any(l => l.Id == m.LaufId && db.Q<Veranstaltung>().Any(v => v.Id == l.VeranstaltungId && v.Datum < grenze))).ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        var vorgang = db.AutomatikVorgang("Laufanmeldungen gelöscht", $"Löschfrist {frist} Tage nach dem Lauf", zeit);
        var ids = alte.Select(m => m.Id).ToList();
        foreach (var lauf in alte.Select(m => m.LaufId).Distinct())
        {
            var freigaben = await Startplaetze.NamensfreigabenAsync(db, lauf, null, abbruch);
            foreach (var s in await db.Q<Laufstart>().Where(s => ids.Contains(s.LaufmeldungId) && db.Q<Laufmeldung>().Any(m => m.Id == s.LaufmeldungId && m.LaufId == lauf)).ToListAsync(abbruch))
            {
                s.Rueckruf = false;
                if (s.Beendet || freigaben.GetValueOrDefault(s.Id) is null)
                {
                    (s.Vorname, s.Nachname, s.Verein) = (null, null, null);
                }

                s.GeaendertVon(vorgang);
            }
        }

        foreach (var m in alte)
        {
            (m.Name, m.Mail, m.Telefon) = (null, null, null);
            m.GeaendertVon(vorgang);
        }

        foreach (var link in await db.Q<Zugangslink>().Where(z => z.LaufmeldungId != null && ids.Contains(z.LaufmeldungId.Value) && z.BeendetDurchId == null).ToListAsync(abbruch))
        {
            link.BeendetVon(vorgang);
        }

        db.RemoveRange(await db.Q<Postausgangseintrag>().Where(p => p.LaufmeldungId != null && ids.Contains(p.LaufmeldungId.Value)).ToListAsync(abbruch));
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return alte.Count;
    }

    private async Task<int> FristAsync(CancellationToken abbruch) => (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Laufmeldungen;

    private async Task<(Lauf Lauf, Veranstaltung Veranstaltung)> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var l = await db.Q<Lauf>().SingleAsync(x => x.Id == id, abbruch);
        return (l, await db.Q<Veranstaltung>().SingleAsync(x => x.Id == l.VeranstaltungId, abbruch));
    }
}
