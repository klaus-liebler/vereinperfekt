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
/// <param name="Belegt">Belegte Startplätze, für Preise mit Kontingent.</param>
public sealed record Wettbewerbsinfo(Guid Id, Wettbewerbsangaben Angaben, int? Frei, int Belegt = 0);

/// <summary>Öffentliche Seite eines Laufs.</summary>
public sealed record Laufinfo(Guid Id, string Name, string Verein, DateOnly Datum, string Ort, string Text, string? Barrierefreiheit, DateTimeOffset Meldeschluss, Freigabe Offen, int LoeschfristTage,
    IReadOnlyList<Wettbewerbsinfo> Wettbewerbe, string? Spendenzweck = null, bool MitRabattcodes = false);

public sealed record Begleitwunsch(string Vorname, string Nachname, int Geburtsjahr);

/// <param name="NameOeffentlich">Häkchen aus der Anmeldung; ohne Häkchen steht öffentlich nur die Startnummer (Klaus, 20.12.2026).</param>
/// <param name="Rueckruf">„Bitte melden Sie sich bei mir wegen Unterstützung am Start.“</param>
/// <param name="Begleitung">Guide oder Begleitperson auf der Strecke, kostenlos.</param>
public sealed record Startwunsch(Guid WettbewerbId, string Vorname, string Nachname, int Geburtsjahr, Laufwertung Wertung, Startart Startart = Startart.ZuFuss, string? Verein = null,
    bool NameOeffentlich = false, bool Rueckruf = false, Begleitwunsch? Begleitung = null);

/// <param name="Name">Wer anmeldet und das Startgeld zahlt.</param>
/// <param name="Zustimmung">Ausschreibung und Haftungshinweis gelesen und angenommen, auch im Namen der mitgemeldeten Erwachsenen.</param>
/// <param name="Erziehungsberechtigt">Für alle gemeldeten Minderjährigen erziehungsberechtigt und einverstanden.</param>
public sealed record Meldeentwurf(string Name, string? Mail, string? Telefon, IReadOnlyList<Startwunsch> Starts, bool Zustimmung, bool Erziehungsberechtigt,
    string? Rabattcode = null, int SpendeCent = 0, Rechnungsanschrift? Anschrift = null);

/// <summary>Freiwillig, für die Rechnung an Schule oder Firma.</summary>
public sealed record Rechnungsanschrift(string Strasse, string Postleitzahl, string Ort);

/// <param name="Nummer">Mit Zusatz „B“ bei Begleitung, leer solange keine vergeben ist.</param>
/// <param name="ErgebnisId">Für die Urkunde, sobald die Ergebnisse freigegeben sind; leer bei Begleitung und ohne Zielankunft.</param>
public sealed record Meinstart(Guid Id, string Name, string Wettbewerb, TimeOnly Beginn, string? Nummer, bool Begleitung, bool Warteliste, Startgeldstand Startgeld, bool Minderjaehrig,
    Einwilligende? NameOeffentlich, string? Ergebnis, Guid? ErgebnisId, bool Abgeholt, Guid WettbewerbId, int Geburtsjahr);

/// <summary>Persönliche Seite zur Anmeldung.</summary>
public sealed record Meineanmeldung(Guid LaufId, string Lauf, DateOnly Datum, string Ort, string Text, string? Barrierefreiheit, Freigabe Abmelden, IReadOnlyList<Meinstart> Starts,
    IReadOnlyList<(OffeneForderung Forderung, Ueberweisungsangaben? Ueberweisung)> Startgeld, Freigabe Ummelden, IReadOnlyList<Wettbewerbsinfo> Wettbewerbe, string Abholcode, string? Name,
    Rechnungsanschrift? Anschrift);

/// <summary>
/// Anmeldung zu Läufen ohne Konto (UC-2302, UC-2304, UC-2305). Alles Schreibende läuft je Lauf nacheinander unter einer Datenbanksperre, deshalb
/// kann bei einem Ansturm nichts überbucht und keine Nummer doppelt vergeben werden (FA-2303, FA-2307).
/// </summary>
public sealed partial class LaufmeldeDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BestellDienst bestellungen, ZahlungsDienst zahlungen, LaufDienst laeufe, Turnierereignisse ereignisse)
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
        return new(id, l.Bezeichnung, await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), v.Tag(l), v.OrtVon(l), l.Text, v.Barrierefreiheit, l.Meldeschluss, Offen(l, v), await FristAsync(abbruch), await WettbewerbeAsync(id, abbruch),
            l.Spendenzweck, await db.Q<Laufrabatt>().AnyAsync(r => r.LaufId == id && r.BeendetDurchId == null, abbruch));
    }

    private async Task<List<Wettbewerbsinfo>> WettbewerbeAsync(Guid laufId, CancellationToken abbruch)
    {
        var wettbewerbe = await db.Q<Laufwettbewerb>().AsNoTracking().Where(w => w.LaufId == laufId && w.BeendetDurchId == null).OrderBy(w => w.Beginn).ThenBy(w => w.NummerVon).ToListAsync(abbruch);
        var ids = wettbewerbe.Select(w => w.Id).ToList();
        var preise = (await db.Q<Startpreis>().AsNoTracking().Where(p => ids.Contains(p.LaufwettbewerbId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.LaufwettbewerbId);
        var belegt = await Startplaetze.BelegtAsync(db, laufId, abbruch);
        return wettbewerbe.Select(w => new Wettbewerbsinfo(w.Id, new(w.Name, w.Beginn, w.Hoechstzahl, w.NummerVon, w.NummerBis, w.JahrgangAb, w.JahrgangBis, w.Zeitwertung, w.RanglisteOeffentlich, w.Strecke,
            LaufDienst.Preise(preise[w.Id])), w.Hoechstzahl is { } h ? Math.Max(0, h - belegt.GetValueOrDefault(w.Id)) : null, belegt.GetValueOrDefault(w.Id))).ToList();
    }

    private Freigabe Offen(Lauf l, Veranstaltung v)
    {
        var jetzt = zeit.GetUtcNow();
        return v.Beendet ? Freigabe.Nein("ABGESAGT", "Die Veranstaltung fällt aus.")
            : l.MeldungAb is not { } ab ? Freigabe.Nein("NOCH_NICHT_OFFEN", "Die Anmeldung ist noch nicht geöffnet.")
            : jetzt < ab ? Freigabe.Nein("NOCH_NICHT_OFFEN", $"Die Anmeldung öffnet am {Vereinszeit.Lokal(ab):dd.MM.yyyy} um {Vereinszeit.Lokal(ab):HH:mm} Uhr.")
            : jetzt > l.Meldeschluss || Heute > v.Tag(l) ? Freigabe.Nein("MELDESCHLUSS", "Der Meldeschluss ist vorbei. Ob eine Nachmeldung vor Ort geht, steht in der Ausschreibung.")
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
        if (v.Tag(l) < Heute)
        {
            throw new FachlicherFehler("VORBEI", "Der Lauf ist vorbei.");
        }

        var schritte = (await MeldenAsync(l, v, e, Vorgang.Neu("Zum Lauf nachgemeldet", zeit.GetUtcNow(), ausfuehrung.Kanal, ausfuehrung.PersonId), true, abbruch)).Folgeschritte;
        return LaufDienst.Schritte(laufId, schritte.Meldung);
    }

    private async Task<Ergebnis<string>> MeldenAsync(Lauf l, Veranstaltung v, Meldeentwurf e, Vorgang vorgang, bool leitung, CancellationToken abbruch, int hoechstens = StartsHoechstens)
    {
        ArgumentNullException.ThrowIfNull(e);
        Pruefen(e, v.Tag(l).Year, leitung, hoechstens);
        SpendePruefen(l, e.SpendeCent);
        db.NeuBeginnen();   // Reste eines abgelehnten Versuchs derselben Seite
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(l.Id), abbruch);
        var wettbewerbe = await db.Q<Laufwettbewerb>().Where(w => w.LaufId == l.Id && w.BeendetDurchId == null).ToDictionaryAsync(w => w.Id, abbruch);
        var ids = wettbewerbe.Keys.ToList();
        var preise = (await db.Q<Startpreis>().Where(p => ids.Contains(p.LaufwettbewerbId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.LaufwettbewerbId);
        var belegt = await Startplaetze.BelegtAsync(db, l.Id, abbruch);
        // Wer schon wartet, kommt vor neuen Anmeldungen dran, auch wenn gerade ein Platz frei geworden ist.
        var wartend = (await db.Q<Laufstart>().Where(s => ids.Contains(s.LaufwettbewerbId) && s.Warteliste && s.BeendetDurchId == null).Select(s => s.LaufwettbewerbId).Distinct().ToListAsync(abbruch)).ToHashSet();

        db.Add(vorgang);
        var meldung = new Bestellung
        {
            Name = VersammlungsDienst.Kurz(e.Name, "Bitte den Namen der Person angeben, die anmeldet"), Mail = VersammlungsDienst.Leer(e.Mail)?.ToLowerInvariant(),
            Telefon = VersammlungsDienst.Leer(e.Telefon),
        };
        if (e.Anschrift is { } an)
        {
            (meldung.Strasse, meldung.Postleitzahl, meldung.Ort) = (VersammlungsDienst.Kurz(an.Strasse, "Bitte die Straße angeben"), VersammlungsDienst.Kurz(an.Postleitzahl, "Bitte die Postleitzahl angeben"),
                VersammlungsDienst.Kurz(an.Ort, "Bitte den Ort angeben"));
        }

        var rabatt = await RabattAsync(l.Id, e.Rabattcode, e.Starts.Count, abbruch);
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
            var start = Start(meldung, w, v.Tag(l).Year, vorgang, platz++);
            (start.Warteliste, start.LaufrabattId) = (voll, rabatt?.Id);
            db.Add(start);
            if (w.Begleitung is { } b)
            {
                var begleitung = Start(meldung, w with { Vorname = b.Vorname, Nachname = b.Nachname, Geburtsjahr = b.Geburtsjahr, Wertung = Laufwertung.Offen, Startart = Startart.ZuFuss, Verein = null, Rueckruf = false },
                    v.Tag(l).Year, vorgang, platz++);
                begleitung.BegleiteterStartId = start.Id;
                db.Add(begleitung);
            }

            if (w.NameOeffentlich)
            {
                Startplaetze.Namensfreigeben(db, start, v.Tag(l).Year, start.Zustimmung, vorgang);
            }

            if (voll)
            {
                warten++;
                continue;
            }

            var vorher = belegt.GetValueOrDefault(wettbewerb.Id);
            belegt[wettbewerb.Id] = vorher + 1;
            posten.Add((start, wettbewerb.Name, Startplaetze.Preis(preise[wettbewerb.Id], Heute, w.Geburtsjahr, v.Tag(l).Year, vorher, rabatt)));
        }

        var betrag = await Startplaetze.FordernAsync(db, vorgang, meldung.Id, Heute, v.Tag(l), posten, abbruch, e.SpendeCent);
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
        var weiter = (betrag > 0 ? $" Das Startgeld beträgt {Geld.Text(betrag)}{(e.SpendeCent > 0 ? $", davon {Geld.Text(e.SpendeCent)} Spende" : "")}; nach dem Zahlungseingang kommt die Startnummer." : nummern > 0 ? " Die Startnummer steht auf Ihrer persönlichen Seite." : "")
                     + (warten > 0 ? " Wird ein Platz frei, rücken wartende Starts automatisch nach, und wir schreiben Ihnen." : "");
        var gemailt = await MailAsync(vorgang, meldung, l, v, "Ihre Anmeldung", stand + weiter, code, ausschreibung: true, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(l.Id);
        return new(code, NaechsteSchritte.Mit($"{stand}{weiter}{(gemailt ? " Eine Bestätigung ist per E-Mail unterwegs." : "")}", new Folgeschritt("Zu meiner Anmeldung", $"/lauf/start/{code}", true)));
    }

    private static Laufstart Start(Bestellung meldung, Startwunsch w, int jahr, Vorgang vorgang, int platz)
    {
        var s = new Laufstart
        {
            Id = Ids.Neu(vorgang.Zeitpunkt.AddMilliseconds(platz)),   // hält die Reihenfolge der Anmeldung: Nummern und Nachrücken folgen ihr
            BestellungId = meldung.Id, LaufwettbewerbId = w.WettbewerbId, Vorname = VersammlungsDienst.Kurz(w.Vorname, "Bitte den Vornamen angeben"),
            Nachname = VersammlungsDienst.Kurz(w.Nachname, "Bitte den Nachnamen angeben"), Geburtsjahr = w.Geburtsjahr, Wertung = w.Wertung, Startart = w.Startart,
            Verein = VersammlungsDienst.Leer(w.Verein) is null ? null : VersammlungsDienst.Kurz(w.Verein, "Bitte den Verein kürzer angeben"), Rueckruf = w.Rueckruf,
            Zustimmung = Laufregeln.KannMinderjaehrigSein(w.Geburtsjahr, jahr) ? Einwilligende.Vertretung : Einwilligende.Selbst,
        };
        s.AngelegtVon(vorgang);
        return s;
    }

    private void Pruefen(Meldeentwurf e, int jahr, bool leitung, int hoechstens)
    {
        if (VersammlungsDienst.Leer(e.Mail) is { } mail ? !BestellDienst.MailGueltig(mail) : !leitung)
        {
            throw new FachlicherFehler("MAIL", "Bitte eine gültige E-Mail-Adresse angeben; dorthin kommt die Bestätigung mit Ihrem persönlichen Link.");
        }

        if (e.Telefon?.Length > 50)
        {
            throw new FachlicherFehler("TELEFON", "Bitte die Telefonnummer prüfen.");
        }

        if (e.Starts.Count is 0 || e.Starts.Count > hoechstens)
        {
            throw new FachlicherFehler("STARTS", $"Bitte eine bis {hoechstens} Personen anmelden.");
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

    private static void SpendePruefen(Lauf l, int cent)
    {
        if (cent is < 0 or > 100_000 || (cent > 0 && l.Spendenzweck is null))
        {
            throw new FachlicherFehler("SPENDE", l.Spendenzweck is null ? "Bei diesem Lauf wird kein Aufschlag für einen guten Zweck gesammelt." : "Bitte den Betrag der Spende prüfen (höchstens 1.000 €).");
        }
    }

    /// <summary>Der Code gilt für alle Starts der Anmeldung oder für keinen; sonst bliebe unklar, wer weniger zahlt.</summary>
    private async Task<Laufrabatt?> RabattAsync(Guid laufId, string? code, int starts, CancellationToken abbruch)
    {
        var gesucht = LaufDienst.Rabattcode(code);
        if (gesucht.Length == 0)
        {
            return null;
        }

        var r = await db.Q<Laufrabatt>().AsNoTracking().FirstOrDefaultAsync(x => x.LaufId == laufId && x.Code == gesucht && x.BeendetDurchId == null, abbruch);
        if (r is null || r.Bis < Heute)
        {
            throw new FachlicherFehler("RABATTCODE", "Dieser Rabattcode gilt nicht (mehr). Bitte prüfen oder das Feld leer lassen.");
        }

        return r.Hoechstens is { } h && await Startplaetze.GenutztAsync(db, r.Id, abbruch) + starts > h
            ? throw new FachlicherFehler("RABATTCODE", "Dieser Rabattcode reicht nicht mehr für so viele Startplätze. Bitte beim Verein nachfragen oder das Feld leer lassen.") : r;
    }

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
                            where s.BestellungId == meldung.Id && s.BeendetDurchId == null
                            orderby s.Id
                            select new { Start = s, Wettbewerb = w }).AsNoTracking().ToListAsync(abbruch);
        var ids = starts.Select(s => s.Start.Id).ToList();
        var geld = await Startplaetze.StaendeAsync(db, ids, abbruch);
        var freigaben = await Startplaetze.NamensfreigabenAsync(db, db.Q<Laufstart>().Where(s => s.BestellungId == meldung.Id), abbruch);
        var ergebnisse = await LaufergebnisDienst.GeltendeAsync(db, ids, abbruch);
        return new(l.Id, l.Bezeichnung, v.Tag(l), v.OrtVon(l), l.Text, v.Barrierefreiheit, AbmeldenDarf(l, v), starts.Select(x =>
        {
            var s = x.Start;
            var haupt = s.BegleiteterStartId is { } b ? starts.Find(y => y.Start.Id == b)?.Start : s;
            var e = x.Wettbewerb.ErgebnisseFreigegebenDurchId is null ? null : ergebnisse.GetValueOrDefault(s.Id);
            return new Meinstart(s.Id, $"{s.Vorname} {s.Nachname}", x.Wettbewerb.Name, x.Wettbewerb.Beginn, haupt?.Startnummer is { } n ? s == haupt ? $"{n}" : $"{n} B" : null,
                s.BegleiteterStartId is not null, haupt?.Warteliste == true, geld[s.Id], s.Zustimmung == Einwilligende.Vertretung, freigaben.GetValueOrDefault(s.Id),
                e is null ? null : LaufergebnisDienst.Text(e.Stand, e.ZeitMs), e is { Stand: Zielstand.ImZiel } ? e.Id : null, s.AusgegebenDurchId is not null, s.LaufwettbewerbId, s.Geburtsjahr);
        }).ToList(), await zahlungen.BestellungAsync(meldung.Id, abbruch), UmmeldenDarf(l, v), await WettbewerbeAsync(l.Id, abbruch), LaufausgabeDienst.Abholcode(meldung.Id), meldung.Name,
            meldung.Strasse is null ? null : new(meldung.Strasse, meldung.Postleitzahl!, meldung.Ort!));
    }

    private Freigabe AbmeldenDarf(Lauf l, Veranstaltung v) =>
        Heute < v.Tag(l) ? Freigabe.Ja : Freigabe.Nein("ZU_SPAET", "Am Lauftag geht das nicht mehr online. Sie müssen nichts tun, wenn Sie nicht starten.");

    public async Task<NaechsteSchritte> AbmeldenAsync(string code, Guid startId, CancellationToken abbruch = default)
    {
        var (link, _, l, v, s) = await EigenerStartAsync(code, startId, abbruch);
        AbmeldenDarf(l, v).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(l.Id), abbruch);
        var gezahlt = await Startplaetze.AbmeldenAsync(db, db.NeuerVorgang("Vom Lauf abgemeldet", ausfuehrung, zeit, zugangslink: link), s, Heute, v.Tag(l), abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(l.Id);
        return NaechsteSchritte.Mit(gezahlt ? "Abgemeldet. Das Startgeld ist schon gezahlt; ob es zurückgeht, steht in der Ausschreibung. Der Verein meldet sich bei Ihnen." : "Abgemeldet. Es ist nichts zu zahlen.");
    }

    public async Task<NaechsteSchritte> NamensfreigabeAsync(string code, Guid startId, Einwilligende? einwilligung, CancellationToken abbruch = default)
    {
        var (link, _, l, v, s) = await EigenerStartAsync(code, startId, abbruch);
        Startplaetze.Namensfreigeben(db, s, v.Tag(l).Year, einwilligung, db.NeuerVorgang(einwilligung is null ? "Namensfreigabe widerrufen" : "Namensfreigabe erteilt", ausfuehrung, zeit, zugangslink: link));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(l.Id);
        return NaechsteSchritte.Mit(einwilligung is null ? "Gespeichert: Öffentlich steht nur noch die Startnummer." : "Gespeichert: Der Name erscheint in den Ergebnissen.");
    }

    internal async Task<(Guid Link, Bestellung Meldung, Lauf Lauf, Veranstaltung Veranstaltung)?> ZugangAsync(string? code, CancellationToken abbruch)
    {
        if (await bestellungen.ZugangAsync(code, abbruch) is not { } z)
        {
            return null;
        }

        // Eine Anmeldung gehört zu genau einem Lauf; ohne Startplatz ist es keine.
        var laufId = await (from s in db.Q<Laufstart>()
                            join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                            where s.BestellungId == z.Bestellung.Id
                            select (Guid?)w.LaufId).FirstOrDefaultAsync(abbruch);
        if (laufId is not { } id)
        {
            return null;
        }

        var (l, v) = await LadenAsync(id, abbruch);
        return (z.Link, z.Bestellung, l, v);
    }

    private async Task<(Guid Link, Bestellung Meldung, Lauf Lauf, Veranstaltung Veranstaltung, Laufstart Start)> EigenerStartAsync(string code, Guid startId, CancellationToken abbruch)
    {
        var (link, meldung, l, v) = await ZugangAsync(code, abbruch) ?? throw BestellDienst.LinkUngueltig();
        var s = await db.Q<Laufstart>().FirstOrDefaultAsync(x => x.Id == startId && x.BestellungId == meldung.Id && x.BeendetDurchId == null, abbruch)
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
                           where l.BeendetDurchId == null && v.BeendetDurchId == null && v.ErsterTag.AddDays(l.Tagversatz) >= Heute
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
        void Sagen(Laufstart s, string text) => (mails.TryGetValue(s.BestellungId, out var liste) ? liste : mails[s.BestellungId] = []).Add(text);

        // Am Lauftag rückt niemand mehr von selbst nach; dann entscheidet der Meldetisch.
        if (Heute < v.Tag(l))
        {
            var belegt = await Startplaetze.BelegtAsync(db, laufId, abbruch);
            var preise = (await db.Q<Startpreis>().Where(p => ids.Contains(p.LaufwettbewerbId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.LaufwettbewerbId);
            foreach (var w in wettbewerbe)
            {
                var frei = w.Hoechstzahl is { } h ? h - belegt.GetValueOrDefault(w.Id) : int.MaxValue;
                var rabatte = await db.Q<Laufrabatt>().AsNoTracking().Where(r => r.LaufId == laufId).ToDictionaryAsync(r => r.Id, abbruch);
                foreach (var s in offen.Where(s => s.Warteliste && s.LaufwettbewerbId == w.Id).Take(Math.Max(0, frei)))
                {
                    s.Warteliste = false;
                    s.GeaendertVon(Automatik());
                    var meldung = await db.Q<Bestellung>().SingleAsync(m => m.Id == s.BestellungId, abbruch);
                    // Es gilt der Preis vom Tag der Anmeldung: Warten soll nicht teurer werden. Preise mit Kontingent sind dann vergeben.
                    var cent = await Startplaetze.FordernAsync(db, Automatik(), meldung.Id, Heute, v.Tag(l), [(s, w.Name, Startplaetze.Preis(preise[w.Id], DateOnly.FromDateTime(Vereinszeit.Lokal(s.AngelegtDurch.Zeitpunkt)), s.Geburtsjahr, v.Tag(l).Year, belegt.GetValueOrDefault(w.Id), s.LaufrabattId is { } r ? rabatte[r] : null))], abbruch);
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
            var meldung = await db.Q<Bestellung>().SingleAsync(m => m.Id == id, abbruch);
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

    private string Link(Bestellung meldung, Vorgang vorgang) => bestellungen.Link(meldung, vorgang);

    private Task<bool> MailAsync(Vorgang vorgang, Bestellung meldung, Lauf l, Veranstaltung v, string betreff, string inhalt, string code, bool ausschreibung, CancellationToken abbruch) =>
        bestellungen.MailAsync(vorgang, meldung, l.Bezeichnung, v, l, betreff, inhalt, ("Startnummer, Bezahlen, Abmelden und später der Urkunde", $"/lauf/start/{code}"),
            ausschreibung ? $"\nDiesen Bedingungen wurde bei der Anmeldung zugestimmt:\n\n{l.Text}\n\nSie haben niemanden angemeldet? Dann hat jemand Ihre Adresse angegeben; geben Sie uns bitte kurz Bescheid.\n" : "",
            Anlass, abbruch);

    private async Task<int> FristAsync(CancellationToken abbruch) => (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Bestellungen;

    private async Task<(Lauf Lauf, Veranstaltung Veranstaltung)> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var l = await db.Q<Lauf>().SingleAsync(x => x.Id == id, abbruch);
        return (l, await db.Q<Veranstaltung>().SingleAsync(x => x.Id == l.VeranstaltungId, abbruch));
    }
}
