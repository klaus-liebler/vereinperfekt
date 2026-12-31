using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Laeufe;

public sealed record Laufangaben(string Bezeichnung, DateTimeOffset? MeldungAb, DateTimeOffset Meldeschluss, string Text, string? Barrierefreiheit, int LiveTaktSekunden = Laufregeln.TaktVorgabe,
    string? Spendenzweck = null, string? Urkundenunterschrift = null, int Tagversatz = 0, string? Ort = null);

/// <param name="Kontingent">Nur solange weniger Startplätze belegt sind; leer = ohne Grenze.</param>
public sealed record Preisangabe(DateOnly? Bis, int? BisAlter, int BetragCent, int? Kontingent = null);

/// <param name="Prozent">Genau eins von Prozent und Betrag.</param>
public sealed record Rabattangaben(string Code, string? Zweck, int? Prozent, int? BetragCent, int? Hoechstens, DateOnly? Bis);

public sealed record Rabattzeile(Guid Id, Rabattangaben Angaben, int Genutzt);

/// <param name="RanglisteOeffentlich">Leer = Vorgabe: bei Wettbewerben nur für Kinder nein, sonst ja.</param>
public sealed record Wettbewerbsangaben(string Name, TimeOnly Beginn, int? Hoechstzahl, int NummerVon, int NummerBis, int? JahrgangAb, int? JahrgangBis, bool Zeitwertung, bool? RanglisteOeffentlich,
    string? Strecke, IReadOnlyList<Preisangabe> Preise);

public sealed record Wettbewerbszeile(Guid Id, Wettbewerbsangaben Angaben, int Angemeldet, int Warteliste, int OhneNummer, int Ergebnisse, bool Freigegeben);

public sealed record Laufansicht(Guid Id, Guid VeranstaltungId, string Veranstaltung, DateOnly Datum, string Ort, Laufangaben Angaben, string Code, IReadOnlyList<Wettbewerbszeile> Wettbewerbe,
    IReadOnlyList<Rabattzeile> Rabatte, bool AusgabeLink)
{
    public required Tagesrahmen Rahmen { get; init; }
}

/// <param name="Nummer">Mit Zusatz „B“ bei Begleitung.</param>
/// <param name="Doppelt">Derselbe Name und Jahrgang ist im selben Wettbewerb noch einmal gemeldet.</param>
public sealed record Teilnehmerzeile(Guid Id, string Nummer, string Name, int Geburtsjahr, string Klasse, string Wettbewerb, string? Verein, bool Begleitung, bool Warteliste, bool Abgemeldet,
    Startgeldstand Startgeld, bool Ausgegeben, bool Rueckruf, string? Kontakt, Einwilligende? NameOeffentlich, bool Doppelt);

/// <summary>Lauf einrichten und Teilnehmende verwalten (UC-2301, UC-2306). Rechte wie bei der Veranstaltung.</summary>
public sealed class LaufDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen, Turnierereignisse ereignisse)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    internal async Task<(Lauf Lauf, Veranstaltung Veranstaltung)> ZumLeitenAsync(Guid laufId, CancellationToken abbruch)
    {
        var l = await db.Q<Lauf>().FirstOrDefaultAsync(x => x.Id == laufId && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var v = await veranstaltungen.LadenAsync(l.VeranstaltungId, abbruch);
        (await veranstaltungen.LeitenAsync(v, abbruch)).Sicherstellen();
        return (l, v);
    }

    public async Task<(Guid Id, NaechsteSchritte Schritte)> AnlegenAsync(Guid veranstaltungId, Laufangaben e, CancellationToken abbruch = default)
    {
        var v = await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var l = new Lauf { VeranstaltungId = v.Id };
        Uebernehmen(l, e, v);
        var vorgang = db.NeuerVorgang("Lauf angelegt", ausfuehrung, zeit);
        VeranstaltungsDienst.BarrierefreiheitSetzen(v, e.Barrierefreiheit ?? v.Barrierefreiheit, vorgang);
        l.AngelegtVon(vorgang);
        db.Add(l);
        await db.SaveChangesAsync(abbruch);
        return (l.Id, NaechsteSchritte.Mit($"„{l.Bezeichnung}“ ist angelegt. Jetzt kommen die Wettbewerbe.", new Folgeschritt("Wettbewerbe eintragen", $"/veranstaltungen/laeufe/{l.Id}", true)));
    }

    /// <summary>Platzhalter, bis die Leitung die Ausschreibung schreibt; damit lässt sich die Anmeldung nicht öffnen.</summary>
    public const string AusschreibungFolgt = "Ausschreibung und Haftungshinweis folgen.";

    /// <summary>Lauf als Teil einer neuen Veranstaltung, noch ohne Ausschreibung (FA-1420). Meldeschluss ist vorerst der Vorabend.</summary>
    internal async Task<Guid> EntwurfAnlegenAsync(Guid veranstaltungId, string titel, int tagversatz, string? ort, CancellationToken abbruch)
    {
        var v = await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var schluss = Vereinszeit.Zeitpunkt(v.ErsterTag.AddDays(tagversatz - 1).ToDateTime(new(20, 0)));
        return (await AnlegenAsync(veranstaltungId, new(titel, null, schluss, AusschreibungFolgt, null, Tagversatz: tagversatz, Ort: ort), abbruch)).Id;
    }

    public async Task<NaechsteSchritte> AendernAsync(Guid laufId, Laufangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (l, v) = await ZumLeitenAsync(laufId, abbruch);
        if (e.MeldungAb is not null)
        {
            await OeffnenPruefenAsync(laufId, abbruch);
            if (e.Text.Trim() == AusschreibungFolgt)
            {
                throw new FachlicherFehler("AUSSCHREIBUNG_FEHLT", "Vor dem Öffnen der Anmeldung bitte Ausschreibung und Haftungshinweis schreiben; Teilnehmende stimmen genau diesem Text zu.");
            }
        }

        var offen = l.MeldungAb is not null;
        Uebernehmen(l, e, v);
        var vorgang = db.NeuerVorgang("Lauf geändert", ausfuehrung, zeit);
        VeranstaltungsDienst.BarrierefreiheitSetzen(v, e.Barrierefreiheit, vorgang);
        l.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(laufId);
        return Schritte(laufId, l.MeldungAb is { } ab && !offen ? $"Die Anmeldung ist offen{(ab > zeit.GetUtcNow() ? $" ab {Vereinszeit.Lokal(ab):dd.MM.yyyy HH:mm} Uhr" : "")}." : "Gespeichert.");
    }

    /// <summary>Ohne Wettbewerb kann sich niemand anmelden, ohne Vereinskonto niemand bezahlen.</summary>
    private async Task OeffnenPruefenAsync(Guid laufId, CancellationToken abbruch)
    {
        var wettbewerbe = await db.Q<Laufwettbewerb>().Where(w => w.LaufId == laufId && w.BeendetDurchId == null).Select(w => w.Id).ToListAsync(abbruch);
        if (wettbewerbe.Count == 0)
        {
            throw new FachlicherFehler("KEIN_WETTBEWERB", "Vor dem Öffnen der Anmeldung braucht der Lauf mindestens einen Wettbewerb.");
        }

        if (await db.Q<Startpreis>().AnyAsync(p => wettbewerbe.Contains(p.LaufwettbewerbId) && p.BeendetDurchId == null && p.BetragCent > 0, abbruch) && await ZahlungsDienst.KontoAsync(db, Heute, abbruch) is null)
        {
            throw new FachlicherFehler("KEIN_KONTO", "Für das Startgeld fehlt das Vereinskonto.", "Kassenwart/in", new("Vereinskonto eintragen", "finanzen/konto"));
        }
    }

    private void Uebernehmen(Lauf l, Laufangaben e, Veranstaltung v)
    {
        ArgumentNullException.ThrowIfNull(e);
        (l.Tagversatz, l.Ort) = VeranstaltungsDienst.TagUndOrt(v, e.Tagversatz, e.Ort);
        if (Vereinszeit.Lokal(e.Meldeschluss).Date > v.Tag(l).ToDateTime(TimeOnly.MinValue) || e.MeldungAb >= e.Meldeschluss)
        {
            throw new FachlicherFehler("MELDESCHLUSS", "Der Meldeschluss liegt nach dem Anmeldestart und spätestens am Tag des Laufs.");
        }

        if (string.IsNullOrWhiteSpace(e.Text) || e.Text.Length > 10_000)
        {
            throw new FachlicherFehler("AUSSCHREIBUNG_FEHLT", "Bitte Ausschreibung und Haftungshinweis angeben (höchstens 10.000 Zeichen). Teilnehmende stimmen genau diesem Text zu.");
        }

        if (e.LiveTaktSekunden is < Liveregeln.TaktMindestens or > Liveregeln.TaktHoechstens)
        {
            throw new FachlicherFehler("TAKT", $"Der Takt liegt zwischen {Liveregeln.TaktMindestens} und {Liveregeln.TaktHoechstens} Sekunden.");
        }

        (l.Bezeichnung, l.MeldungAb, l.Meldeschluss, l.Text, l.LiveTaktSekunden) =
            (VersammlungsDienst.Kurz(e.Bezeichnung, "Bitte einen Namen angeben, z. B. „Volkslauf“"), e.MeldungAb, e.Meldeschluss, e.Text.Trim(), e.LiveTaktSekunden);
        l.Spendenzweck = VersammlungsDienst.Leer(e.Spendenzweck) is null ? null : VersammlungsDienst.Kurz(e.Spendenzweck!, "Bitte den Spendenzweck kürzer angeben");
        l.Urkundenunterschrift = VersammlungsDienst.Leer(e.Urkundenunterschrift) is null ? null : VersammlungsDienst.Kurz(e.Urkundenunterschrift!, "Bitte die Unterschrift kürzer angeben");
    }

    private static string? Hinweis(string? text) => VersammlungsDienst.Leer(text) is not { } t ? null
        : t.Length <= 400 ? t : throw new FachlicherFehler("ZU_LANG", "Hinweise dürfen höchstens 400 Zeichen haben.");

    // ---- Wettbewerbe ----

    public async Task<NaechsteSchritte> WettbewerbSpeichernAsync(Guid laufId, Guid? wettbewerbId, Wettbewerbsangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (l, v) = await ZumLeitenAsync(laufId, abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(laufId), abbruch);
        var w = wettbewerbId is { } id ? await WettbewerbAsync(laufId, id, abbruch) : new Laufwettbewerb { LaufId = laufId };
        await PruefenAsync(w, e, abbruch);
        var vorgang = db.NeuerVorgang(wettbewerbId is null ? "Wettbewerb angelegt" : "Wettbewerb geändert", ausfuehrung, zeit);
        (w.Name, w.Beginn, w.Hoechstzahl, w.NummerVon, w.NummerBis) = (VersammlungsDienst.Kurz(e.Name, "Bitte einen Namen angeben, z. B. „10 km“"), e.Beginn, e.Hoechstzahl, e.NummerVon, e.NummerBis);
        (w.JahrgangAb, w.JahrgangBis, w.Zeitwertung, w.Strecke) = (e.JahrgangAb, e.JahrgangBis, e.Zeitwertung, Hinweis(e.Strecke));
        w.RanglisteOeffentlich = e.Zeitwertung && (e.RanglisteOeffentlich ?? Liveregeln.RanglisteVorgabe(e.JahrgangAb, v.Tag(l).Year));
        if (wettbewerbId is null)
        {
            w.AngelegtVon(vorgang);
            db.Add(w);
        }
        else
        {
            w.GeaendertVon(vorgang);
        }

        var alt = await db.Q<Startpreis>().Where(p => p.LaufwettbewerbId == w.Id && p.BeendetDurchId == null).ToListAsync(abbruch);
        foreach (var p in alt.Where(p => !e.Preise.Contains(new(p.Bis, p.BisAlter, p.BetragCent, p.Kontingent))))
        {
            p.BeendetVon(vorgang);
        }

        foreach (var p in e.Preise.Distinct().Where(p => !alt.Any(a => new Preisangabe(a.Bis, a.BisAlter, a.BetragCent, a.Kontingent) == p)))
        {
            var neu = new Startpreis { LaufwettbewerbId = w.Id, Bis = p.Bis, BisAlter = p.BisAlter, Kontingent = p.Kontingent, BetragCent = p.BetragCent };
            neu.AngelegtVon(vorgang);
            db.Add(neu);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(laufId);
        return Schritte(laufId, $"„{w.Name}“ ist gespeichert.");
    }

    private async Task PruefenAsync(Laufwettbewerb w, Wettbewerbsangaben e, CancellationToken abbruch)
    {
        if (e.NummerVon < 1 || e.NummerBis < e.NummerVon || e.NummerBis > 99_999 || e.NummerBis - e.NummerVon + 1 < e.Hoechstzahl || e.Hoechstzahl < 1)
        {
            throw new FachlicherFehler("NUMMERNKREIS", "Die Startnummern brauchen einen Bereich von – bis (höchstens 99999), der für alle Startplätze reicht.");
        }

        if (e.JahrgangAb > e.JahrgangBis)
        {
            throw new FachlicherFehler("JAHRGANG", "Der älteste Jahrgang (ab) muss vor dem jüngsten (bis) liegen, z. B. 2016 bis 2020.");
        }

        if (e.Preise.Any(p => p.BetragCent is < 0 or > 100_000 || p.BisAlter is < 0 or > 120 || p.Kontingent is < 1 or > 99_999) || (e.Preise.Count > 0 && !e.Preise.Any(p => p is { Bis: null, BisAlter: null, Kontingent: null })))
        {
            throw new FachlicherFehler("PREISE", "Es fehlt ein Preis, der immer gilt (ohne Tag, Alter und Kontingent). Frühbucher- und Jugendpreise kommen dazu; es zählt immer der günstigste passende.");
        }

        if (await db.Q<Laufwettbewerb>().Where(x => x.LaufId == w.LaufId && x.Id != w.Id && x.BeendetDurchId == null && x.NummerVon <= e.NummerBis && e.NummerVon <= x.NummerBis)
                .Select(x => x.Name).FirstOrDefaultAsync(abbruch) is { } anderer)
        {
            throw new FachlicherFehler("NUMMERN_UEBERSCHNEIDEN", $"Diese Startnummern überschneiden sich mit „{anderer}“. Jede Nummer darf es nur einmal geben.");
        }

        if (await db.Q<Laufstart>().AnyAsync(s => s.LaufwettbewerbId == w.Id && s.Startnummer != null && (s.Startnummer < e.NummerVon || s.Startnummer > e.NummerBis), abbruch))
        {
            throw new FachlicherFehler("NUMMERN_VERGEBEN", "Außerhalb dieses Bereichs sind schon Startnummern vergeben.");
        }

        if (w.ErgebnisseFreigegebenDurchId is not null && w.Zeitwertung != e.Zeitwertung)
        {
            throw new FachlicherFehler("SCHON_FREIGEGEBEN", "Die Ergebnisse sind schon freigegeben. Bitte die Freigabe erst zurücknehmen.");
        }
    }

    public async Task<NaechsteSchritte> WettbewerbStreichenAsync(Guid laufId, Guid wettbewerbId, CancellationToken abbruch = default)
    {
        await ZumLeitenAsync(laufId, abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(laufId), abbruch);
        var w = await WettbewerbAsync(laufId, wettbewerbId, abbruch);
        if (await db.Q<Laufstart>().AnyAsync(s => s.LaufwettbewerbId == wettbewerbId && s.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("HAT_MELDUNGEN", "In diesem Wettbewerb sind noch Personen gemeldet. Bitte zuerst abmelden.");
        }

        w.BeendetVon(db.NeuerVorgang("Wettbewerb gestrichen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(laufId);
        return Schritte(laufId, $"„{w.Name}“ ist gestrichen.");
    }

    internal async Task<Laufwettbewerb> WettbewerbAsync(Guid laufId, Guid id, CancellationToken abbruch) =>
        await db.Q<Laufwettbewerb>().FirstOrDefaultAsync(w => w.Id == id && w.LaufId == laufId && w.BeendetDurchId == null, abbruch)
        ?? throw new FachlicherFehler("WETTBEWERB_UNBEKANNT", "Diesen Wettbewerb gibt es nicht (mehr).");

    public async Task<Laufansicht> AnsichtAsync(Guid laufId, CancellationToken abbruch = default)
    {
        var (l, v) = await ZumLeitenAsync(laufId, abbruch);
        var wettbewerbe = await db.Q<Laufwettbewerb>().AsNoTracking().Where(w => w.LaufId == laufId && w.BeendetDurchId == null).OrderBy(w => w.Beginn).ThenBy(w => w.NummerVon).ToListAsync(abbruch);
        var ids = wettbewerbe.Select(w => w.Id).ToList();
        var preise = (await db.Q<Startpreis>().AsNoTracking().Where(p => ids.Contains(p.LaufwettbewerbId) && p.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(p => p.LaufwettbewerbId);
        var zahlen = await db.Q<Laufstart>().Where(s => ids.Contains(s.LaufwettbewerbId) && s.BeendetDurchId == null && s.BegleiteterStartId == null).GroupBy(s => s.LaufwettbewerbId)
            .Select(g => new
            {
                g.Key, Angemeldet = g.Count(s => !s.Warteliste), Warteliste = g.Count(s => s.Warteliste), OhneNummer = g.Count(s => !s.Warteliste && s.Startnummer == null),
                Ergebnisse = g.Count(s => db.Q<Laufergebnis>().Any(e => e.LaufstartId == s.Id)),
            }).ToDictionaryAsync(g => g.Key, abbruch);
        return new(l.Id, v.Id, v.Name, v.Tag(l), v.OrtVon(l), new(l.Bezeichnung, l.MeldungAb, l.Meldeschluss, l.Text, v.Barrierefreiheit, l.LiveTaktSekunden, l.Spendenzweck, l.Urkundenunterschrift, l.Tagversatz, l.Ort), LiveVerteiler.Code(l.Id),
            wettbewerbe.Select(w =>
            {
                var z = zahlen.GetValueOrDefault(w.Id);
                return new Wettbewerbszeile(w.Id, new(w.Name, w.Beginn, w.Hoechstzahl, w.NummerVon, w.NummerBis, w.JahrgangAb, w.JahrgangBis, w.Zeitwertung, w.RanglisteOeffentlich, w.Strecke,
                        Preise(preise[w.Id])), z?.Angemeldet ?? 0, z?.Warteliste ?? 0, z?.OhneNummer ?? 0, z?.Ergebnisse ?? 0, w.ErgebnisseFreigegebenDurchId is not null);
            }).ToList(),
            await db.Q<Laufrabatt>().Where(r => r.LaufId == laufId && r.BeendetDurchId == null).OrderBy(r => r.Code)
                .Select(r => new Rabattzeile(r.Id, new(r.Code, r.Zweck, r.Prozent, r.BetragCent, r.Hoechstens, r.Bis), db.Q<Laufstart>().Count(s => s.LaufrabattId == r.Id && s.BeendetDurchId == null))).ToListAsync(abbruch),
            await db.Q<Zugangslink>().AnyAsync(z => z.LaufId == laufId && z.BeendetDurchId == null, abbruch)) { Rahmen = Tagesrahmen.Aus(v) };
    }

    internal static List<Preisangabe> Preise(IEnumerable<Startpreis> preise) =>
        preise.OrderBy(p => p.Bis ?? DateOnly.MaxValue).ThenBy(p => p.BisAlter ?? int.MaxValue).ThenBy(p => p.Kontingent ?? int.MaxValue)
            .Select(p => new Preisangabe(p.Bis, p.BisAlter, p.BetragCent, p.Kontingent)).ToList();

    // ---- Rabattcodes ----

    /// <summary>Neuer Rabattcode (FA-2302). Geändert wird keiner: Was jemand damit angemeldet hat, soll nachvollziehbar bleiben.</summary>
    public async Task<NaechsteSchritte> RabattAnlegenAsync(Guid laufId, Rabattangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        await ZumLeitenAsync(laufId, abbruch);
        var code = Rabattcode(e.Code);
        if (code.Length is < 6 or > 20 || !code.All(char.IsAsciiLetterOrDigit))
        {
            throw new FachlicherFehler("RABATTCODE", "Der Code braucht 6 bis 20 Buchstaben und Ziffern ohne Umlaute, damit ihn niemand errät.");
        }

        if (e.Prozent is null == e.BetragCent is null || e.Prozent is < 1 or > 100 || e.BetragCent is < 1 or > 100_000 || e.Hoechstens < 1)
        {
            throw new FachlicherFehler("RABATT", "Bitte entweder Prozent (1 bis 100) oder einen Betrag angeben.");
        }

        if (await db.Q<Laufrabatt>().AnyAsync(r => r.LaufId == laufId && r.Code == code && r.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("RABATTCODE", "Diesen Code gibt es schon.");
        }

        var neu = new Laufrabatt
        {
            LaufId = laufId, Code = code, Zweck = VersammlungsDienst.Leer(e.Zweck) is null ? null : VersammlungsDienst.Kurz(e.Zweck!, "Bitte den Zweck kürzer angeben"), Prozent = e.Prozent, BetragCent = e.BetragCent,
            Hoechstens = e.Hoechstens, Bis = e.Bis,
        };
        neu.AngelegtVon(db.NeuerVorgang("Rabattcode angelegt", ausfuehrung, zeit));
        db.Add(neu);
        await db.SaveChangesAsync(abbruch);
        return Schritte(laufId, $"Der Rabattcode {code} gilt ab sofort.");
    }

    public async Task<NaechsteSchritte> RabattBeendenAsync(Guid laufId, Guid rabattId, CancellationToken abbruch = default)
    {
        await ZumLeitenAsync(laufId, abbruch);
        var r = await db.Q<Laufrabatt>().FirstOrDefaultAsync(x => x.Id == rabattId && x.LaufId == laufId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("RABATTCODE", "Diesen Code gibt es nicht (mehr).");
        r.BeendetVon(db.NeuerVorgang("Rabattcode beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(laufId, $"Der Rabattcode {r.Code} gilt nicht mehr. Wer damit angemeldet ist, behält seinen Preis.");
    }

    internal static string Rabattcode(string? text) => (text ?? "").Trim().ToUpperInvariant();

    // ---- Link für die Startunterlagen ----

    /// <summary>Link für die Ausgabe der Startunterlagen ohne Konto (UC-2306); der vorige gilt dann nicht mehr. Der Code wird nur jetzt gezeigt.</summary>
    public async Task<string> AusgabeLinkAsync(Guid laufId, CancellationToken abbruch = default)
    {
        await ZumLeitenAsync(laufId, abbruch);
        var vorgang = db.NeuerVorgang("Link für die Startunterlagen erstellt", ausfuehrung, zeit);
        await LinksBeendenAsync(laufId, vorgang, abbruch);
        var code = Zugangslink.LangerCode();
        var link = new Zugangslink { Art = Zugangslinkart.Startunterlagen, LaufId = laufId, CodeHash = Zugangslink.Hash(code) };
        link.AngelegtVon(vorgang);
        db.Add(link);
        await db.SaveChangesAsync(abbruch);
        return code;
    }

    public async Task<NaechsteSchritte> AusgabeLinkSperrenAsync(Guid laufId, CancellationToken abbruch = default)
    {
        await ZumLeitenAsync(laufId, abbruch);
        await LinksBeendenAsync(laufId, db.NeuerVorgang("Link für die Startunterlagen gesperrt", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        return Schritte(laufId, "Der Link für die Startunterlagen gilt nicht mehr.");
    }

    private async Task LinksBeendenAsync(Guid laufId, Vorgang vorgang, CancellationToken abbruch) =>
        (await db.Q<Zugangslink>().Where(z => z.LaufId == laufId && z.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(z => z.BeendetVon(vorgang));

    // ---- Teilnehmende ----

    public async Task<IReadOnlyList<Teilnehmerzeile>> TeilnehmendeAsync(Guid laufId, CancellationToken abbruch = default)
    {
        var (l, v) = await ZumLeitenAsync(laufId, abbruch);
        var zeilen = await (from s in db.Q<Laufstart>()
                            join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                            join m in db.Q<Bestellung>() on s.BestellungId equals m.Id
                            where w.LaufId == laufId
                            orderby w.Beginn, w.NummerVon, s.Id
                            select new { Start = s, Wettbewerb = w.Name, m.Name, m.Mail, m.Telefon }).AsNoTracking().ToListAsync(abbruch);
        var geld = await Startplaetze.StaendeAsync(db, zeilen.Select(z => z.Start.Id).ToList(), abbruch);
        var freigaben = await Startplaetze.NamensfreigabenAsync(db, Startplaetze.DesLaufs(db, laufId), abbruch);
        var nummern = zeilen.ToDictionary(z => z.Start.Id, z => z.Start.Startnummer);
        static string Schluessel(Laufstart s) => $"{s.LaufwettbewerbId}|{Suchtext.Normalisieren($"{s.Vorname} {s.Nachname}")}|{s.Geburtsjahr}";
        var doppelt = zeilen.Where(z => !z.Start.Beendet && z.Start.Nachname is not null).GroupBy(z => Schluessel(z.Start)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return zeilen.Select(z =>
        {
            var s = z.Start;
            return new Teilnehmerzeile(s.Id, Nummer(s, nummern), s.Nachname is null ? "(gelöscht)" : $"{s.Nachname}, {s.Vorname}", s.Geburtsjahr,
                s.BegleiteterStartId is null ? Laufregeln.Klasse(s.Wertung, s.Startart, s.Geburtsjahr, v.Tag(l).Year) : "", z.Wettbewerb, s.Verein, s.BegleiteterStartId is not null, s.Warteliste,
                s.Beendet, geld[s.Id], s.AusgegebenDurchId is not null, s.Rueckruf, z.Name is null ? null : $"{z.Name}, {z.Mail}{(z.Telefon is { } t ? $", {t}" : "")}",
                freigaben.GetValueOrDefault(s.Id), !s.Beendet && doppelt.Contains(Schluessel(s)));
        }).ToList();
    }

    private static string Nummer(Laufstart s, Dictionary<Guid, int?> nummern) =>
        s.BegleiteterStartId is { } b ? nummern.GetValueOrDefault(b) is { } nb ? $"{nb} B" : "" : s.Startnummer?.ToString(CultureInfo.InvariantCulture) ?? "";

    public async Task<NaechsteSchritte> AbmeldenAsync(Guid startId, string? grund, CancellationToken abbruch = default)
    {
        var (s, l, v) = await StartAsync(startId, abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Startplaetze.Sperre(l.Id), abbruch);
        var gezahlt = await Startplaetze.AbmeldenAsync(db, db.NeuerVorgang("Startplatz abgemeldet", ausfuehrung, zeit, grund), s, Heute, v.Tag(l), abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(l.Id);
        return Schritte(l.Id, gezahlt ? "Abgemeldet. Das Startgeld ist schon gezahlt; ob es zurückgeht, entscheidet die Kasse nach der Ausschreibung." : "Abgemeldet. Der Platz ist wieder frei.");
    }

    public async Task<NaechsteSchritte> AusgabeAsync(Guid startId, bool ausgegeben, CancellationToken abbruch = default)
    {
        var (s, l, _) = await StartAsync(startId, abbruch);
        Startplaetze.Ausgeben(s, ausgegeben, db.NeuerVorgang(ausgegeben ? "Startunterlagen ausgegeben" : "Ausgabe zurückgenommen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(l.Id, ausgegeben ? $"Ausgegeben: {s.Startnummer?.ToString(CultureInfo.InvariantCulture) ?? "Begleitung"}." : "Die Ausgabe ist zurückgenommen.");
    }

    public async Task<NaechsteSchritte> NamensfreigabeAsync(Guid startId, Einwilligende? einwilligung, CancellationToken abbruch = default)
    {
        var (s, l, v) = await StartAsync(startId, abbruch);
        Startplaetze.Namensfreigeben(db, s, v.Tag(l).Year, einwilligung, db.NeuerVorgang(einwilligung is null ? "Namensfreigabe widerrufen" : "Namensfreigabe erteilt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(l.Id);
        return Schritte(l.Id, einwilligung is null ? "Öffentlich steht jetzt nur die Startnummer." : "Der Name ist öffentlich zu sehen.");
    }

    private async Task<(Laufstart Start, Lauf Lauf, Veranstaltung Veranstaltung)> StartAsync(Guid startId, CancellationToken abbruch)
    {
        var s = await db.Q<Laufstart>().FirstOrDefaultAsync(x => x.Id == startId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("START_UNBEKANNT", "Diesen Startplatz gibt es nicht (mehr).");
        var lauf = await db.Q<Laufwettbewerb>().Where(w => w.Id == s.LaufwettbewerbId).Select(w => w.LaufId).SingleAsync(abbruch);
        var (l, v) = await ZumLeitenAsync(lauf, abbruch);
        return (s, l, v);
    }

    /// <summary>Teilnehmerliste für die Zeitnahme (FA-2305): nur vergebene Nummern, ohne Kontaktdaten. UTF-8 mit BOM, damit Excel Umlaute erkennt.</summary>
    public async Task<byte[]> ZeitnahmelisteAsync(Guid laufId, CancellationToken abbruch = default)
    {
        var (l, v) = await ZumLeitenAsync(laufId, abbruch);
        var zeilen = await (from s in db.Q<Laufstart>()
                            join w in db.Q<Laufwettbewerb>() on s.LaufwettbewerbId equals w.Id
                            where w.LaufId == laufId && s.BeendetDurchId == null && s.Startnummer != null
                            orderby s.Startnummer
                            select new { Start = s, w.Name }).AsNoTracking().ToListAsync(abbruch);
        var text = new StringBuilder("Startnummer;Nachname;Vorname;Jahrgang;Wertung;Verein;Wettbewerb;Altersklasse\r\n");
        foreach (var z in zeilen)
        {
            var s = z.Start;
            text.AppendJoin(';', s.Startnummer, Csv.Feld(s.Nachname), Csv.Feld(s.Vorname), s.Geburtsjahr, s.Wertung switch { Laufwertung.Frauen => "W", Laufwertung.Maenner => "M", _ => "X" }, Csv.Feld(s.Verein), Csv.Feld(z.Name),
                Laufregeln.Klasse(s.Wertung, s.Startart, s.Geburtsjahr, v.Tag(l).Year)).Append("\r\n");
        }

        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    internal static NaechsteSchritte Schritte(Guid laufId, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Zum Lauf", $"/veranstaltungen/laeufe/{laufId}", true));

    internal static FachlicherFehler Unbekannt() => new("LAUF_UNBEKANNT", "Diesen Lauf gibt es nicht (mehr).", abhilfe: new("Veranstaltungen", "veranstaltungen"));
}
