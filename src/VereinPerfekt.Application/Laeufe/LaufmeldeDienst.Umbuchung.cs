using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Laeufe;

/// <summary>Wer den Startplatz übernimmt.</summary>
/// <param name="Zustimmung">Die neue Person, bei Minderjährigen die Erziehungsberechtigten, hat der Ausschreibung zugestimmt.</param>
/// <param name="NameOeffentlich">Einwilligung der neuen Person; die der bisherigen gilt nicht weiter.</param>
public sealed record Uebertragung(string Vorname, string Nachname, int Geburtsjahr, Laufwertung Wertung, Startart Startart, string? Verein, bool Zustimmung, bool NameOeffentlich = false);

/// <summary>
/// Ummelden in einen anderen Wettbewerb und Übertragen auf eine andere Person (UC-2305), durch die Angemeldeten bis zum Meldeschluss und durch die Leitung bis zum
/// Lauftag. Der Startplatz bleibt derselbe, damit Gezahltes weiter zählt.
/// </summary>
public sealed partial class LaufmeldeDienst
{
    private Freigabe UmmeldenDarf(Lauf l, Veranstaltung v) =>
        v.Beendet ? Freigabe.Nein("ABGESAGT", "Die Veranstaltung fällt aus.")
        : zeit.GetUtcNow() > l.Meldeschluss || Heute > v.Tag(l) ? Freigabe.Nein("MELDESCHLUSS", "Nach dem Meldeschluss ändert nur noch der Verein. Bitte dort melden.") : Freigabe.Ja;

    public async Task<NaechsteSchritte> UmmeldenAsync(string code, Guid startId, Guid wettbewerbId, CancellationToken abbruch = default)
    {
        var (link, _, l, v, s) = await EigenerStartAsync(code, startId, abbruch);
        UmmeldenDarf(l, v).Sicherstellen();
        return await UmmeldenAsync(l, v, s, wettbewerbId, db.NeuerVorgang("Startplatz umgemeldet", ausfuehrung, zeit, zugangslink: link), abbruch);
    }

    /// <summary>Dasselbe durch die Leitung.</summary>
    public async Task<NaechsteSchritte> UmmeldenAsync(Guid laufId, Guid startId, Guid wettbewerbId, CancellationToken abbruch = default)
    {
        var (l, v, s) = await StartZumLeitenAsync(laufId, startId, abbruch);
        return LaufDienst.Schritte(laufId, (await UmmeldenAsync(l, v, s, wettbewerbId, db.NeuerVorgang("Startplatz umgemeldet", ausfuehrung, zeit), abbruch)).Meldung);
    }

    public async Task<NaechsteSchritte> UebertragenAsync(string code, Guid startId, Uebertragung e, CancellationToken abbruch = default)
    {
        var (link, _, l, v, s) = await EigenerStartAsync(code, startId, abbruch);
        UmmeldenDarf(l, v).Sicherstellen();
        return await UebertragenAsync(l, v, s, e, db.NeuerVorgang("Startplatz übertragen", ausfuehrung, zeit, zugangslink: link), abbruch);
    }

    /// <summary>Dasselbe durch die Leitung.</summary>
    public async Task<NaechsteSchritte> UebertragenAsync(Guid laufId, Guid startId, Uebertragung e, CancellationToken abbruch = default)
    {
        var (l, v, s) = await StartZumLeitenAsync(laufId, startId, abbruch);
        return LaufDienst.Schritte(laufId, (await UebertragenAsync(l, v, s, e, db.NeuerVorgang("Startplatz übertragen", ausfuehrung, zeit), abbruch)).Meldung);
    }

    private async Task<(Lauf, Veranstaltung, Laufstart)> StartZumLeitenAsync(Guid laufId, Guid startId, CancellationToken abbruch)
    {
        var (l, v) = await laeufe.ZumLeitenAsync(laufId, abbruch);
        if (v.Tag(l) < Heute)
        {
            throw new FachlicherFehler("VORBEI", "Der Lauf ist vorbei.");
        }

        return (l, v, await Startplaetze.DesLaufs(db, laufId).FirstOrDefaultAsync(x => x.Id == startId && x.BeendetDurchId == null, abbruch)
                      ?? throw new FachlicherFehler("START_UNBEKANNT", "Diesen Startplatz gibt es nicht (mehr)."));
    }

    private async Task UnbenutztAsync(Laufstart s, CancellationToken abbruch)
    {
        if (s.AusgegebenDurchId is not null || await db.Q<Laufergebnis>().AnyAsync(e => e.LaufstartId == s.Id, abbruch))
        {
            throw new FachlicherFehler("SCHON_AUSGEGEBEN", "Die Startunterlagen sind schon abgeholt. Bitte zuerst am Meldetisch zurückgeben; dann nimmt die Leitung die Ausgabe zurück.");
        }
    }

    private async Task<NaechsteSchritte> UmmeldenAsync(Lauf l, Veranstaltung v, Laufstart s, Guid ziel, Vorgang vorgang, CancellationToken abbruch)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(l.Id), abbruch);
        await db.Entry(s).ReloadAsync(abbruch);   // stand vielleicht noch vor der Sperre im Speicher
        await UnbenutztAsync(s, abbruch);
        var w = await laeufe.WettbewerbAsync(l.Id, ziel, abbruch);
        if (s.Beendet || s.BegleiteterStartId is not null || s.LaufwettbewerbId == ziel)
        {
            throw new FachlicherFehler("UMMELDUNG", s.LaufwettbewerbId == ziel ? "Das ist schon der gewählte Wettbewerb." : "Begleitpersonen wechseln zusammen mit der Person, die sie begleiten.");
        }

        if (s.Geburtsjahr < w.JahrgangAb || s.Geburtsjahr > w.JahrgangBis)
        {
            throw new FachlicherFehler("JAHRGANG", $"„{w.Name}“ ist für die Jahrgänge {Jahrgaenge(w.JahrgangAb, w.JahrgangBis)}.");
        }

        var belegt = (await Startplaetze.BelegtAsync(db, l.Id, abbruch)).GetValueOrDefault(ziel);
        if (belegt >= w.Hoechstzahl || await db.Q<Laufstart>().AnyAsync(x => x.LaufwettbewerbId == ziel && x.Warteliste && x.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("VOLL", $"„{w.Name}“ ist ausgebucht. Der bisherige Startplatz bleibt.");
        }

        // Die alte Nummer kann schon gedruckt sein: Sie bleibt an einem abgemeldeten Platz im alten Wettbewerb und wird nicht neu vergeben.
        Laufstart? alt = null;
        if (s.Startnummer is { } nummer)
        {
            alt = new Laufstart
            {
                BestellungId = s.BestellungId, LaufwettbewerbId = s.LaufwettbewerbId, Vorname = s.Vorname, Nachname = s.Nachname, Geburtsjahr = s.Geburtsjahr, Wertung = s.Wertung, Startart = s.Startart,
                Verein = s.Verein, Startnummer = nummer, Zustimmung = s.Zustimmung,
            };
            alt.AngelegtVon(vorgang);
            alt.BeendetVon(vorgang);
            s.Startnummer = null;
        }

        foreach (var x in await db.Q<Laufstart>().Where(x => (x.Id == s.Id || x.BegleiteterStartId == s.Id) && x.BeendetDurchId == null).ToListAsync(abbruch))
        {
            (x.LaufwettbewerbId, x.Warteliste) = (ziel, false);
            x.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);   // erst die Nummer frei machen, sie ist je Wettbewerb eindeutig
        if (alt is not null)
        {
            db.Add(alt);
            await db.SaveChangesAsync(abbruch);
        }

        // Es gilt der Preis vom Tag der Anmeldung, wie beim Nachrücken.
        var preise = await db.Q<Startpreis>().Where(p => p.LaufwettbewerbId == ziel && p.BeendetDurchId == null).ToListAsync(abbruch);
        var tag = DateOnly.FromDateTime(Vereinszeit.Lokal(await db.Q<Vorgang>().Where(x => x.Id == s.AngelegtDurchId).Select(x => x.Zeitpunkt).SingleAsync(abbruch)));
        var cent = Startplaetze.Preis(preise, tag, s.Geburtsjahr, v.Tag(l).Year, belegt, await RabattDesStartsAsync(s, abbruch));
        return await AbschliessenAsync(l, v, s, w, _ => cent, vorgang, $"Umgemeldet: Der Start ist jetzt bei „{w.Name}“ um {w.Beginn:HH:mm} Uhr.", transaktion, abbruch);
    }

    private async Task<Laufrabatt?> RabattDesStartsAsync(Laufstart s, CancellationToken abbruch) =>
        s.LaufrabattId is { } r ? await db.Q<Laufrabatt>().AsNoTracking().SingleAsync(x => x.Id == r, abbruch) : null;

    private async Task<NaechsteSchritte> UebertragenAsync(Lauf l, Veranstaltung v, Laufstart s, Uebertragung e, Vorgang vorgang, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Geburtsjahr > Heute.Year || e.Geburtsjahr < Heute.Year - 120 || !Enum.IsDefined(e.Wertung) || !Enum.IsDefined(e.Startart))
        {
            throw new FachlicherFehler("ANGABEN", "Bitte Geburtsjahr und Wertung der neuen Person prüfen.");
        }

        if (!e.Zustimmung)
        {
            throw new FachlicherFehler("ZUSTIMMUNG", "Die neue Person muss der Ausschreibung mit dem Haftungshinweis zustimmen, bei Minderjährigen die Erziehungsberechtigten.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(l.Id), abbruch);
        await db.Entry(s).ReloadAsync(abbruch);
        await UnbenutztAsync(s, abbruch);
        if (s.Beendet)
        {
            throw new FachlicherFehler("START_UNBEKANNT", "Dieser Start ist schon abgemeldet.");
        }

        var w = await laeufe.WettbewerbAsync(l.Id, s.LaufwettbewerbId, abbruch);
        if (s.BegleiteterStartId is null && (e.Geburtsjahr < w.JahrgangAb || e.Geburtsjahr > w.JahrgangBis))
        {
            throw new FachlicherFehler("JAHRGANG", $"„{w.Name}“ ist für die Jahrgänge {Jahrgaenge(w.JahrgangAb, w.JahrgangBis)}.");
        }

        // Teurer wird es nur um den Unterschied zwischen beiden Personen (z. B. Jugend und Erwachsene), nicht weil die Frühbucherzeit vorbei ist.
        var preise = await db.Q<Startpreis>().Where(p => p.LaufwettbewerbId == w.Id && p.BeendetDurchId == null).ToListAsync(abbruch);
        var tag = DateOnly.FromDateTime(Vereinszeit.Lokal(await db.Q<Vorgang>().Where(x => x.Id == s.AngelegtDurchId).Select(x => x.Zeitpunkt).SingleAsync(abbruch)));
        var rabatt = await RabattDesStartsAsync(s, abbruch);
        int Fuer(int jahrgang) => Startplaetze.Preis(preise, tag, jahrgang, v.Tag(l).Year, 0, rabatt);
        var mehr = s.BegleiteterStartId is null ? Math.Max(0, Fuer(e.Geburtsjahr) - Fuer(s.Geburtsjahr)) : 0;

        (s.Vorname, s.Nachname) = (VersammlungsDienst.Kurz(e.Vorname, "Bitte den Vornamen angeben"), VersammlungsDienst.Kurz(e.Nachname, "Bitte den Nachnamen angeben"));
        s.Geburtsjahr = e.Geburtsjahr;
        if (s.BegleiteterStartId is null)
        {
            (s.Wertung, s.Startart, s.Verein) = (e.Wertung, e.Startart, VersammlungsDienst.Leer(e.Verein) is null ? null : VersammlungsDienst.Kurz(e.Verein!, "Bitte den Verein kürzer angeben"));
        }

        (s.Rueckruf, s.Zustimmung) = (false, Laufregeln.KannMinderjaehrigSein(e.Geburtsjahr, v.Tag(l).Year) ? Einwilligende.Vertretung : Einwilligende.Selbst);
        s.GeaendertVon(vorgang);
        if (e.NameOeffentlich || (await Startplaetze.NamensfreigabenAsync(db, db.Q<Laufstart>().Where(x => x.Id == s.Id), abbruch)).GetValueOrDefault(s.Id) is not null)
        {
            Startplaetze.Namensfreigeben(db, s, v.Tag(l).Year, e.NameOeffentlich ? s.Zustimmung : null, vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return await AbschliessenAsync(l, v, s, w, bisher => bisher + mehr, vorgang, "Übertragen: Der Startplatz gehört jetzt der neuen Person.", transaktion, abbruch);
    }

    /// <summary>Startgeld anpassen, Nummer vergeben, wenn nichts mehr offen ist, und Bescheid geben.</summary>
    private async Task<NaechsteSchritte> AbschliessenAsync(Lauf l, Veranstaltung v, Laufstart s, Laufwettbewerb w, Func<long, long> soll, Vorgang vorgang, string text,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaktion, CancellationToken abbruch)
    {
        if (!s.Warteliste && s.BegleiteterStartId is null)
        {
            var (dazu, zuviel) = await Startplaetze.NeuBerechnenAsync(db, vorgang, s, w.Name, soll, Heute, v.Tag(l), abbruch);
            text += dazu > 0 ? $" Für diesen Start sind noch {Geld.Text(dazu)} zu zahlen." : zuviel > 0 ? $" Es sind {Geld.Text(zuviel)} zu viel gezahlt; ob sie zurückgehen, steht in der Ausschreibung." : "";
            if (s.Startnummer is null && (await Startplaetze.StaendeAsync(db, [s.Id], abbruch))[s.Id] != Startgeldstand.Offen && (await NummernAsync(l.Id, [s], db.AutomatikVorgang("Startplätze abgeglichen", "Nachrücken und Startnummern", zeit), abbruch)).Count > 0)
            {
                text += $" Die Startnummer ist {s.Startnummer}.";
            }
        }

        var meldung = await db.Q<Bestellung>().SingleAsync(b => b.Id == s.BestellungId, abbruch);
        await MailAsync(vorgang, meldung, l, v, "Ihre Anmeldung ist geändert", text, Link(meldung, vorgang), ausschreibung: true, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(l.Id);
        return NaechsteSchritte.Mit(text);
    }
}
