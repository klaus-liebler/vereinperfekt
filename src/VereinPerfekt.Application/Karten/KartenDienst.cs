using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Karten;

/// <param name="SaalplanId">Leer = freie Platzwahl, dann gilt <paramref name="Kontingent"/>.</param>
/// <param name="VerkaufAb">Leer = Online-Verkauf noch zu.</param>
/// <param name="KategorieId">Buchungskategorie des Eintritts; sie bestimmt den steuerlichen Bereich.</param>
public sealed record Verkaufsangaben(string Bezeichnung, TimeOnly Beginn, TimeOnly? Einlass, Guid? SaalplanId, int? Kontingent, DateTimeOffset? VerkaufAb, DateTimeOffset VerkaufBis, bool Reservierung, int AbholungMinuten,
    Guid KategorieId, Guid? BarkasseId, string? Text, string? Barrierefreiheit, int Tagversatz = 0, string? Ort = null);

/// <param name="PlatzgruppeId">Leer = für alle Bereiche.</param>
public sealed record Kartenpreisangabe(Guid? PlatzgruppeId, Kartenart Art, string Name, int BetragCent);

/// <param name="Gehalten">Reserviert oder noch nicht bezahlt.</param>
public sealed record Verkaufsstand(int Plaetze, int Ausgestellt, int Gehalten, int Eingelassen, long EingenommenCent)
{
    public int Frei => Math.Max(0, Plaetze - Ausgestellt - Gehalten);
}

public sealed record Verkaufsansicht(Guid Id, Guid VeranstaltungId, string Veranstaltung, DateOnly Datum, string Ort, Verkaufsangaben Angaben, string? Saalplan, IReadOnlyList<Platzgruppe> Gruppen,
    IReadOnlyList<Kartenpreisangabe> Preise, string Code, Verkaufsstand Stand, bool EinlassLink)
{
    public required Tagesrahmen Rahmen { get; init; }
}

/// <param name="FreiAb">Wann die Plätze ohne Zahlung frei werden; leer, wenn bezahlt.</param>
/// <param name="ZuErstattenCent">Gezahlt, aber ohne gültige Karte.</param>
/// <param name="NichtAbgerechnet">Von einer Vorverkaufsstelle verkauft, das Geld liegt noch dort.</param>
public sealed record Bestellzeile(Guid Id, string? Name, string? Mail, Zahlweg Zahlweg, DateTimeOffset Bestellt, IReadOnlyList<Kartenzeile> Karten, long OffenCent, DateTimeOffset? FreiAb, long ZuErstattenCent, bool NichtAbgerechnet = false);

/// <summary>Womit sich ein Verkauf einrichten lässt.</summary>
public sealed record Verkaufsauswahl(IReadOnlyList<Saalplanzeile> Saalplaene, IReadOnlyList<Buchungskategorie> Kategorien, IReadOnlyList<Barkasse> Kassen);

/// <summary>Kartenverkauf einrichten und Bestellungen sehen (UC-1501, UC-1506). Rechte wie bei der Veranstaltung.</summary>
public sealed class KartenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    internal async Task<(Kartenverkauf Verkauf, Veranstaltung Veranstaltung)> ZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var (k, v) = await Kartenbestand.LadenAsync(db, id, abbruch);
        (await veranstaltungen.LeitenAsync(v, abbruch)).Sicherstellen();
        return (k, v);
    }

    public async Task<Verkaufsauswahl> AuswahlAsync(CancellationToken abbruch = default) =>
        new(await db.Q<Saalplan>().Where(s => s.BeendetDurchId == null).OrderBy(s => s.Name)
                .Select(s => new Saalplanzeile(s.Id, s.Name, db.Q<Platz>().Count(p => p.SaalplanId == s.Id && p.BeendetDurchId == null))).ToListAsync(abbruch),
            await Einnahmen().OrderBy(k => k.Sphaere).ThenBy(k => k.Name).ToListAsync(abbruch),
            await db.Q<Barkasse>().AsNoTracking().Where(k => k.BeendetDurchId == null).OrderBy(k => k.Name).ToListAsync(abbruch));

    /// <summary>Eintritt ist nie Spende, Beitrag oder Vermögensverwaltung.</summary>
    private IQueryable<Buchungskategorie> Einnahmen() =>
        db.Q<Buchungskategorie>().AsNoTracking().Where(k => k.BeendetDurchId == null && (k.Sphaere == Sphaere.Zweckbetrieb || k.Sphaere == Sphaere.Wirtschaftlich));

    public async Task<(Guid Id, NaechsteSchritte Schritte)> AnlegenAsync(Guid veranstaltungId, Verkaufsangaben e, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var v = await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var k = new Kartenverkauf { VeranstaltungId = v.Id };
        await UebernehmenAsync(k, e, v, abbruch);
        k.VerkaufAb = null;   // erst Preise, dann öffnen
        var vorgang = db.NeuerVorgang("Kartenverkauf angelegt", ausfuehrung, zeit);
        VeranstaltungsDienst.BarrierefreiheitSetzen(v, e.Barrierefreiheit ?? v.Barrierefreiheit, vorgang);
        k.AngelegtVon(vorgang);
        db.Add(k);
        await db.SaveChangesAsync(abbruch);
        return (k.Id, NaechsteSchritte.Mit($"„{k.Bezeichnung}“ ist angelegt. Jetzt kommen die Preise.", new Folgeschritt("Preise eintragen", Pfad(k.Id), true)));
    }

    /// <summary>Kostenlose Anmeldung mit begrenzten Plätzen, z. B. für eine Führung; noch zu, bis die Leitung sie öffnet (FA-1420).</summary>
    internal async Task<Guid> AnmeldungAnlegenAsync(Guid veranstaltungId, string titel, int tagversatz, TimeOnly beginn, int plaetze, string? ort, CancellationToken abbruch)
    {
        var v = await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        var kategorie = await Einnahmen().OrderBy(k => k.Sphaere).ThenBy(k => k.Name).Select(k => (Guid?)k.Id).FirstOrDefaultAsync(abbruch)
            ?? throw new FachlicherFehler("KATEGORIE", "Für Anmeldungen fehlt eine Buchungskategorie für Eintritt.", "Kassenwart/in", new("Kategorien", "finanzen/kategorien"));
        var id = (await AnlegenAsync(veranstaltungId, new(titel, beginn, null, null, plaetze, null, Kartenregeln.Beginn(v.ErsterTag.AddDays(tagversatz), beginn), true, 0, kategorie, null, null, null, tagversatz, ort), abbruch)).Id;
        var preis = new Kartenpreis { KartenverkaufId = id, Art = Kartenart.Normal, Name = "Teilnahme", BetragCent = 0 };
        preis.AngelegtVon(db.NeuerVorgang("Kartenpreise geändert", ausfuehrung, zeit));
        db.Add(preis);
        await db.SaveChangesAsync(abbruch);
        return id;
    }

    public async Task<NaechsteSchritte> AendernAsync(Guid id, Verkaufsangaben e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(id), abbruch);
        var (k, v) = await ZumLeitenAsync(id, abbruch);
        var belegt = await db.Q<Karte>().CountAsync(x => x.KartenverkaufId == id && x.BeendetDurchId == null, abbruch);
        var (wechsel, offen) = (k.SaalplanId != e.SaalplanId, k.VerkaufAb is not null);
        if (wechsel && belegt > 0)
        {
            throw new FachlicherFehler("SCHON_VERKAUFT", "Es gibt schon Karten. Der Saalplan lässt sich nicht mehr wechseln.");
        }

        if (e.Kontingent < belegt)
        {
            throw new FachlicherFehler("KONTINGENT", $"Es sind schon {belegt} Karten vergeben.");
        }

        await UebernehmenAsync(k, e, v, abbruch);
        var vorgang = db.NeuerVorgang("Kartenverkauf geändert", ausfuehrung, zeit);
        if (wechsel)   // Preise je Bereich gehören zum alten Saalplan
        {
            (await db.Q<Kartenpreis>().Where(p => p.KartenverkaufId == id && p.PlatzgruppeId != null && p.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(p => p.BeendetVon(vorgang));
        }

        VeranstaltungsDienst.BarrierefreiheitSetzen(v, e.Barrierefreiheit, vorgang);
        k.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        if (k.VerkaufAb is not null)
        {
            await OeffnenPruefenAsync(k, abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return Schritte(id, k.VerkaufAb is { } ab && !offen ? $"Der Verkauf ist offen{(ab > zeit.GetUtcNow() ? $" ab {Vereinszeit.Lokal(ab):dd.MM.yyyy HH:mm} Uhr" : "")}." : "Gespeichert.");
    }

    private async Task UebernehmenAsync(Kartenverkauf k, Verkaufsangaben e, Veranstaltung v, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(e);
        if ((e.SaalplanId is null) == (e.Kontingent is null) || e.Kontingent is < 1 or > 100_000)
        {
            throw new FachlicherFehler("PLAETZE", "Bitte einen Saalplan wählen oder bei freier Platzwahl die Höchstzahl der Karten angeben.");
        }

        (k.Tagversatz, k.Ort) = VeranstaltungsDienst.TagUndOrt(v, e.Tagversatz, e.Ort);
        if (e.VerkaufBis > Kartenregeln.Beginn(v.Tag(k), e.Beginn) || e.VerkaufAb >= e.VerkaufBis)
        {
            throw new FachlicherFehler("VERKAUFSZEIT", "Der Online-Verkauf endet nach seinem Anfang und spätestens zum Beginn der Veranstaltung. Danach verkauft die Abendkasse.");
        }

        if (e.AbholungMinuten is < 0 or > 1440 || e.Einlass > e.Beginn)
        {
            throw new FachlicherFehler("ABHOLUNG", "Reservierungen lassen sich bis höchstens 24 Stunden vor Beginn befristen, und der Einlass liegt vor dem Beginn.");
        }

        if (e.SaalplanId is { } plan && plan != k.SaalplanId && !await db.Q<Saalplan>().AnyAsync(s => s.Id == plan && s.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SAALPLAN_UNBEKANNT", "Diesen Saalplan gibt es nicht (mehr).");
        }

        if (e.KategorieId != k.BuchungskategorieId && !await Einnahmen().AnyAsync(x => x.Id == e.KategorieId, abbruch))
        {
            throw new FachlicherFehler("KATEGORIE", "Bitte wählen, wohin der Eintritt gebucht wird. Im Zweifel hilft die Kasse des Vereins.", "Kassenwart/in");
        }

        if (e.BarkasseId is { } kasse && kasse != k.BarkasseId && !await db.Q<Barkasse>().AnyAsync(x => x.Id == kasse && x.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("KASSE_UNBEKANNT", "Diese Barkasse gibt es nicht (mehr).");
        }

        (k.Bezeichnung, k.Beginn, k.Einlass, k.SaalplanId, k.Kontingent) = (VersammlungsDienst.Kurz(e.Bezeichnung, "Bitte einen Namen angeben, z. B. „Frühjahrskonzert“"), e.Beginn, e.Einlass, e.SaalplanId, e.Kontingent);
        (k.VerkaufAb, k.VerkaufBis, k.Reservierung, k.AbholungMinuten) = (e.VerkaufAb, e.VerkaufBis, e.Reservierung, e.AbholungMinuten);
        (k.BuchungskategorieId, k.BarkasseId, k.Text) = (e.KategorieId, e.BarkasseId, Hinweis(e.Text));
    }

    private static string? Hinweis(string? text) => VersammlungsDienst.Leer(text) is not { } t ? null
        : t.Length <= 400 ? t : throw new FachlicherFehler("ZU_LANG", "Hinweise dürfen höchstens 400 Zeichen haben.");

    /// <summary>Jeder Bereich braucht einen Normalpreis, und wer nur online verkauft, ein Konto.</summary>
    private async Task OeffnenPruefenAsync(Kartenverkauf k, CancellationToken abbruch)
    {
        var preise = await Kartenbestand.PreiseAsync(db, k.Id, abbruch);
        var normal = preise.Where(p => p.Art == Kartenart.Normal).Select(p => p.PlatzgruppeId).ToHashSet();
        var bereiche = k.SaalplanId is { } plan ? await db.Q<Platz>().Where(p => p.SaalplanId == plan && p.BeendetDurchId == null).Select(p => p.PlatzgruppeId).Distinct().ToListAsync(abbruch) : null;
        if (normal.Count == 0 || bereiche is { Count: 0 } || (!normal.Contains(null) && bereiche?.Any(b => !normal.Contains(b)) == true))
        {
            throw new FachlicherFehler("PREIS_FEHLT", "Solange der Verkauf offen ist, braucht jeder Bereich Plätze und einen Normalpreis (auch 0 € ist ein Preis).");
        }

        if (preise.Any(p => p.BetragCent > 0) && !k.Reservierung && await ZahlungsDienst.KontoAsync(db, Heute, abbruch) is null)
        {
            throw new FachlicherFehler("KEIN_KONTO", "Für den Verkauf fehlt das Vereinskonto. Sonst bitte Reservierungen für die Abendkasse erlauben.", "Kassenwart/in", new("Vereinskonto eintragen", "finanzen/konto"));
        }
    }

    /// <summary>Ersetzt die Preisliste. Verkaufte Karten behalten ihren Preis.</summary>
    public async Task<NaechsteSchritte> PreiseSpeichernAsync(Guid id, IReadOnlyList<Kartenpreisangabe> preise, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(preise);
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(id), abbruch);
        var (k, _) = await ZumLeitenAsync(id, abbruch);
        var gruppen = k.SaalplanId is { } plan ? await db.Q<Platzgruppe>().Where(g => g.SaalplanId == plan).Select(g => g.Id).ToListAsync(abbruch) : [];
        var neu = preise.Select(p => p with { Name = VersammlungsDienst.Kurz(p.Name, "Bitte jedem Preis einen Namen geben, z. B. „Erwachsene“") }).ToList();
        if (neu.Any(p => p.BetragCent is < 0 or > 100_000 || (p.Art is Kartenart.Begleitung or Kartenart.Freikarte && p.BetragCent != 0) || (p.PlatzgruppeId is { } g && !gruppen.Contains(g))))
        {
            throw new FachlicherFehler("PREISE", "Preise liegen zwischen 0 und 1.000 €. Begleitpersonen und Freikarten sind immer kostenlos.");
        }

        if (neu.GroupBy(p => (p.PlatzgruppeId, p.Name)).Any(g => g.Count() > 1))
        {
            throw new FachlicherFehler("PREIS_DOPPELT", "Zwei Preise heißen im selben Bereich gleich.");
        }

        var vorgang = db.NeuerVorgang("Kartenpreise geändert", ausfuehrung, zeit);
        var alt = await db.Q<Kartenpreis>().Where(p => p.KartenverkaufId == id && p.BeendetDurchId == null).ToListAsync(abbruch);
        static Kartenpreisangabe Als(Kartenpreis p) => new(p.PlatzgruppeId, p.Art, p.Name, p.BetragCent);
        alt.Where(p => !neu.Contains(Als(p))).ToList().ForEach(p => p.BeendetVon(vorgang));
        await db.SaveChangesAsync(abbruch);   // gibt den Namen frei, bevor der neue Preis ihn bekommt
        foreach (var (p, i) in neu.Select((p, i) => (p, i)).Where(x => !alt.Any(a => Als(a) == x.p)))
        {
            var zeile = new Kartenpreis { Id = Ids.Neu(vorgang.Zeitpunkt.AddMilliseconds(i)), KartenverkaufId = id, PlatzgruppeId = p.PlatzgruppeId, Art = p.Art, Name = p.Name, BetragCent = p.BetragCent };
            zeile.AngelegtVon(vorgang);
            db.Add(zeile);
        }

        await db.SaveChangesAsync(abbruch);
        if (k.VerkaufAb is not null)
        {
            await OeffnenPruefenAsync(k, abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return Schritte(id, "Die Preise sind gespeichert.");
    }

    public async Task<NaechsteSchritte> StreichenAsync(Guid id, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(id), abbruch);
        var (k, v) = await ZumLeitenAsync(id, abbruch);
        if (await db.Q<Karte>().AnyAsync(x => x.KartenverkaufId == id && x.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("HAT_KARTEN", "Es gibt noch gültige Karten oder Reservierungen. Fällt die Veranstaltung aus, sagen Sie sie bitte ab; dann erfahren es alle.");
        }

        k.BeendetVon(db.NeuerVorgang("Kartenverkauf gestrichen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"„{k.Bezeichnung}“ ist gestrichen.", new Folgeschritt("Zur Veranstaltung", $"/veranstaltungen/{v.Id}", true));
    }

    public async Task<Verkaufsansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var (k, v) = await ZumLeitenAsync(id, abbruch);
        var plan = k.SaalplanId is { } p ? await SaalplanDienst.LadenAsync(db, p, abbruch) : null;
        var angaben = new Verkaufsangaben(k.Bezeichnung, k.Beginn, k.Einlass, k.SaalplanId, k.Kontingent, k.VerkaufAb, k.VerkaufBis, k.Reservierung, k.AbholungMinuten, k.BuchungskategorieId, k.BarkasseId, k.Text, v.Barrierefreiheit, k.Tagversatz, k.Ort);
        return new(id, v.Id, v.Name, v.Tag(k), v.OrtVon(k), angaben, plan?.Name, plan?.Gruppen ?? [], (await Kartenbestand.PreiseAsync(db, id, abbruch)).Select(x => new Kartenpreisangabe(x.PlatzgruppeId, x.Art, x.Name, x.BetragCent)).ToList(),
            LiveVerteiler.Code(id), await StandAsync(db, k, abbruch), await db.Q<Zugangslink>().AnyAsync(z => z.KartenverkaufId == id && z.BeendetDurchId == null, abbruch)) { Rahmen = Tagesrahmen.Aus(v) };
    }

    internal static async Task<Verkaufsstand> StandAsync(Datenbank db, Kartenverkauf k, CancellationToken abbruch)
    {
        var karten = db.Q<Karte>().Where(x => x.KartenverkaufId == k.Id && x.BeendetDurchId == null);
        return new(k.Kontingent ?? await db.Q<Platz>().CountAsync(p => p.SaalplanId == k.SaalplanId && p.BeendetDurchId == null, abbruch), await karten.CountAsync(x => x.AusgestelltDurchId != null, abbruch),
            await karten.CountAsync(x => x.AusgestelltDurchId == null, abbruch), await karten.CountAsync(x => x.EntwertetDurchId != null, abbruch), await EingenommenAsync(db, k.Id, abbruch));
    }

    /// <summary>Anteil der Karten an allem, was gezahlt ist; Ware aus derselben Bestellung zählt nicht mit.</summary>
    private static async Task<long> EingenommenAsync(Datenbank db, Guid verkaufId, CancellationToken abbruch)
    {
        var zahlungen = await Zahlungen(db, verkaufId).GroupBy(z => z.ForderungId).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) }).ToListAsync(abbruch);
        var ids = zahlungen.Select(z => z.Key).ToList();
        var positionen = (await db.Q<Forderungsposition>().Where(p => ids.Contains(p.ForderungId)).GroupBy(p => new { p.ForderungId, Karte = p.KarteId != null }).Select(g => new { g.Key.ForderungId, g.Key.Karte, Cent = g.Sum(p => (long)p.BetragCent) })
            .ToListAsync(abbruch)).ToLookup(p => p.ForderungId);
        return zahlungen.Sum(z => Geldfluss.Aufteilen(z.Cent, positionen[z.Key].OrderBy(p => p.Karte).Select(p => (p.Karte, p.Cent)), true).Where(t => t.Wohin).Sum(t => t.BetragCent));
    }

    /// <summary>Zahlungen, in denen Karten dieses Verkaufs stecken, vielleicht zusammen mit Ware.</summary>
    internal static IQueryable<Zahlung> Zahlungen(Datenbank db, Guid verkaufId) =>
        db.Q<Zahlung>().Where(z => db.Q<Forderungsposition>().Any(p => p.ForderungId == z.ForderungId && db.Q<Karte>().Any(x => x.Id == p.KarteId && x.KartenverkaufId == verkaufId)));

    public async Task<IReadOnlyList<Bestellzeile>> BestellungenAsync(Guid id, CancellationToken abbruch = default)
    {
        var (k, v) = await ZumLeitenAsync(id, abbruch);
        return await BestellungenAsync(db, k, v, abbruch);
    }

    /// <summary>Jüngste zuerst; Bestellungen ohne gültige Karte nur, solange Geld zu erstatten ist.</summary>
    internal static async Task<List<Bestellzeile>> BestellungenAsync(Datenbank db, Kartenverkauf k, Veranstaltung v, CancellationToken abbruch)
    {
        var karten = (await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.KartenverkaufId == k.Id), abbruch)).ToLookup(x => x.BestellungId);
        var ids = karten.Select(g => g.Key).ToList();
        var bestellungen = await db.Q<Bestellung>().AsNoTracking().Include(b => b.AngelegtDurch).Where(b => ids.Contains(b.Id)).ToListAsync(abbruch);
        var paare = await Kartenbestand.PaareAsync(db, ids, abbruch);
        var geld = await Bestellgeld.StandAsync(db, paare, abbruch);
        var werte = await Bestellgeld.WertAsync(db, paare, abbruch);
        return bestellungen.OrderByDescending(b => b.Id).Select(b =>
        {
            var g = geld.GetValueOrDefault(b.Id) ?? new(0, 0, false);
            var wert = werte.GetValueOrDefault(b.Id);   // mit der Ware, die in derselben Forderung steht
            var wartet = !g.Gebunden && karten[b.Id].Any(x => !x.Ungueltig && x.Code is null);
            return new Bestellzeile(b.Id, b.Name, b.Mail, b.Zahlweg, b.AngelegtDurch.Zeitpunkt, [.. karten[b.Id]], Math.Max(0, wert - g.IstCent),
                wartet ? Kartenregeln.FreiAb(b.Zahlweg, b.AngelegtDurch.Zeitpunkt, Kartenbestand.Beginn(k, v), k.AbholungMinuten, g.Laeuft) : null, Math.Max(0, g.IstCent - wert),
                b.VorverkaufsstelleId is not null && !geld.ContainsKey(b.Id) && karten[b.Id].Any(x => x is { Ungueltig: false, BetragCent: > 0 }));
        }).Where(z => z.ZuErstattenCent > 0 || z.Karten.Any(x => !x.Ungueltig)).ToList();
    }

    // ---- Einlass ----

    /// <summary>Link für die Geräte am Einlass (UC-1505); ein neuer löst den alten ab.</summary>
    public async Task<string> EinlassLinkAsync(Guid id, CancellationToken abbruch = default)
    {
        await ZumLeitenAsync(id, abbruch);
        var vorgang = db.NeuerVorgang("Einlass-Link erstellt", ausfuehrung, zeit);
        (await db.Q<Zugangslink>().Where(z => z.KartenverkaufId == id && z.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(z => z.BeendetVon(vorgang));
        var code = Zugangslink.LangerCode();
        var link = new Zugangslink { Art = Zugangslinkart.Einlass, KartenverkaufId = id, CodeHash = Zugangslink.Hash(code) };
        link.AngelegtVon(vorgang);
        db.Add(link);
        await db.SaveChangesAsync(abbruch);
        return code;
    }

    internal static string Pfad(Guid id) => $"/veranstaltungen/karten/{id}";

    internal static NaechsteSchritte Schritte(Guid id, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Zum Kartenverkauf", Pfad(id), true));
}
