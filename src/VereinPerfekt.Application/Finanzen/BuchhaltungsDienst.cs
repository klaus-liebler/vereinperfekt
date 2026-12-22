using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

public sealed record Kategoriezeile(Guid Id, string Name, Sphaere Sphaere, bool Beendet, bool FuerSpenden);

public sealed record Kostenstelle(Guid EinheitId, string Name);

public sealed record Kassenzeile(Guid Id, string Name, long BestandCent);

/// <param name="Id">Id.</param>
/// <param name="Nummer">Fortlaufend über den ganzen Verein.</param>
/// <param name="Tag">Tag, zu dem sie zählt.</param>
/// <param name="BetragCent">Positiv = Einnahme.</param>
/// <param name="Wofuer">Kategorie oder „Konto an Kasse …“.</param>
/// <param name="Sphaere">Leer beim Umbuchen.</param>
/// <param name="Kostenstelle">Leer = ganzer Verein.</param>
/// <param name="Text">Text der Buchung oder Angaben des Kontoumsatzes.</param>
/// <param name="Ort">Konto oder Name der Barkasse.</param>
/// <param name="StornoZu">Nummer der aufgehobenen Buchung.</param>
/// <param name="Storniert">Wurde aufgehoben.</param>
/// <param name="Grund">Grund des Stornos.</param>
/// <param name="Belege">Belege dazu.</param>
public sealed record Buchungszeile(Guid Id, int Nummer, DateOnly Tag, long BetragCent, string Wofuer, Sphaere? Sphaere, string? Kostenstelle, string Text, string Ort,
    int? StornoZu, bool Storniert, string? Grund, IReadOnlyList<Belegzeile> Belege);

public sealed record Belegzeile(Guid Id, string Dateiname);

public sealed record Kassenbuchzeile(int Nummer, DateOnly Tag, string Text, long BetragCent, long BestandCent);

public sealed record Sturzzeile(DateOnly Tag, long SollCent, long GezaehltCent, string? Wer)
{
    public long DifferenzCent => GezaehltCent - SollCent;
}

public sealed record Kassenansicht(Kassenzeile Kasse, IReadOnlyList<Kassenbuchzeile> Buch, IReadOnlyList<Sturzzeile> Stuerze);

public sealed record Jahreszeile(Sphaere Sphaere, string Kategorie, long EinnahmenCent, long AusgabenCent);

/// <summary>Einnahmen-Überschuss-Rechnung eines Kalenderjahres mit dem, was vor dem Abschluss noch zu klären ist.</summary>
public sealed record Jahresuebersicht(int Jahr, IReadOnlyList<Jahreszeile> Zeilen, int OffeneUmsaetze, int ZahlungenOhneUmsatz, int AusgabenOhneBeleg)
{
    public long Ergebnis(Sphaere? sphaere = null) => Zeilen.Where(z => sphaere is null || z.Sphaere == sphaere).Sum(z => z.EinnahmenCent + z.AusgabenCent);
}

/// <summary>Wohin eine Buchung gehört.</summary>
public sealed record Kontierung(Guid KategorieId, Guid? EinheitId = null);

/// <summary>
/// Buchhaltung als Einnahmen-Überschuss-Rechnung nach Sphären (FA-303) und Barkassen (FA-308). Was schon als Beitragszahlung bekannt ist, wird hier
/// nicht noch einmal gebucht, sondern mitgerechnet. Nichts wird geändert oder gelöscht.
/// </summary>
public sealed class BuchhaltungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    /// <summary>Erster Vorrat für einen neuen Verein, frei änderbar ⚑ mit der Steuerberatung prüfen.</summary>
    private static readonly (string Name, Sphaere Sphaere)[] Uebliche =
    [
        ("Spenden", Sphaere.Ideell), ("Zuschüsse", Sphaere.Ideell), ("Verbandsbeiträge und Versicherungen", Sphaere.Ideell), ("Verwaltung und Porto", Sphaere.Ideell),
        ("Bankgebühren", Sphaere.Ideell), ("Durchlaufende Posten", Sphaere.Ideell), ("Kassendifferenz", Sphaere.Ideell), ("Übungsleitung und Dirigat", Sphaere.Ideell),
        ("Geräte, Instrumente und Material", Sphaere.Ideell), ("Zinsen", Sphaere.Vermoegensverwaltung), ("Vermietung und Verpachtung", Sphaere.Vermoegensverwaltung),
        ("Eintritte", Sphaere.Zweckbetrieb), ("Startgelder", Sphaere.Zweckbetrieb), ("Hallen- und Raummiete", Sphaere.Zweckbetrieb), ("Veranstaltungskosten", Sphaere.Zweckbetrieb),
        ("Speisen und Getränke", Sphaere.Wirtschaftlich), ("Wareneinkauf", Sphaere.Wirtschaftlich), ("Fanartikel und Vereinskleidung", Sphaere.Wirtschaftlich), ("Werbung und Sponsoring", Sphaere.Wirtschaftlich),
    ];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfFuehrenAsync(CancellationToken abbruch = default) => Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch);

    private async Task LesenAsync(CancellationToken abbruch) => (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();

    private Task JahrLesenAsync(int jahr, Guid? beleg, CancellationToken abbruch) => Kassenrechte.JahrLesenAsync(db, ausfuehrung, zeit, jahr, beleg, abbruch);

    // ---- Kategorien und Kostenstellen ----

    public async Task<IReadOnlyList<Kategoriezeile>> KategorienAsync(bool auchBeendete = false, CancellationToken abbruch = default)
    {
        await LesenAsync(abbruch);
        return (await db.Q<Buchungskategorie>().Where(k => auchBeendete || k.BeendetDurchId == null)
                .Select(k => new Kategoriezeile(k.Id, k.Name, k.Sphaere, k.BeendetDurchId != null, k.FuerSpenden)).ToListAsync(abbruch))
            .OrderBy(k => k.Sphaere).ThenBy(k => k.Name, StringComparer.Create(new("de-DE"), true)).ToList();
    }

    public async Task<NaechsteSchritte> UeblicheKategorienAsync(CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (await db.Q<Buchungskategorie>().AnyAsync(abbruch))
        {
            throw new FachlicherFehler("SCHON_KATEGORIEN", "Es gibt schon Kategorien.");
        }

        Vorrat(db, db.NeuerVorgang("Übliche Buchungskategorien angelegt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Uebliche.Length} Kategorien sind angelegt.", new Folgeschritt("Kontoauszug buchen", "/finanzen/auszug", true));
    }

    /// <summary>Auch für die Demodaten.</summary>
    public static void Vorrat(Datenbank db, Vorgang vorgang)
    {
        ArgumentNullException.ThrowIfNull(db);
        foreach (var (name, sphaere) in Uebliche)
        {
            var k = new Buchungskategorie { Name = name, Sphaere = sphaere, FuerSpenden = name == "Spenden" };
            k.AngelegtVon(vorgang);
            db.Add(k);
        }
    }

    public async Task<NaechsteSchritte> KategorieAnlegenAsync(string name, Sphaere sphaere, bool fuerSpenden = false, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var n = Pflicht(name, "Bitte einen Namen angeben.");
        if (fuerSpenden && sphaere != Sphaere.Ideell)
        {
            throw new FachlicherFehler("SPENDE_NUR_IDEELL", "Spenden gehören in den ideellen Bereich. Gibt es eine Gegenleistung, ist es keine Spende.");
        }

        if (await db.Q<Buchungskategorie>().AnyAsync(k => k.Name == n && k.Sphaere == sphaere && k.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("KATEGORIE_VORHANDEN", $"„{n}“ gibt es in diesem Bereich schon.");
        }

        var neu = new Buchungskategorie { Name = n, Sphaere = sphaere, FuerSpenden = fuerSpenden };
        neu.AngelegtVon(db.NeuerVorgang("Buchungskategorie angelegt", ausfuehrung, zeit));
        db.Add(neu);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{n}“ ist angelegt.", new Folgeschritt("Kontoauszug buchen", "/finanzen/auszug", true));
    }

    /// <summary>Neuer Name, auch für alte Buchungen: Die Kategorie bleibt dieselbe, nur ihr Name war ungeschickt. Die Sphäre ändert sich nie.</summary>
    public async Task<NaechsteSchritte> KategorieUmbenennenAsync(Guid id, string name, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var n = Pflicht(name, "Bitte einen Namen angeben.");
        var k = await db.Q<Buchungskategorie>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw KategorieFehlt();
        if (await db.Q<Buchungskategorie>().AnyAsync(x => x.Id != id && x.Name == n && x.Sphaere == k.Sphaere && x.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("KATEGORIE_VORHANDEN", $"„{n}“ gibt es in diesem Bereich schon.");
        }

        var bisher = k.Name;
        k.Name = n;
        k.GeaendertVon(db.NeuerVorgang("Buchungskategorie umbenannt", ausfuehrung, zeit, $"vorher: {bisher}"));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{bisher}“ heißt jetzt „{n}“, auch in alten Buchungen.");
    }

    public async Task<NaechsteSchritte> KasseUmbenennenAsync(Guid id, string name, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var n = Pflicht(name, "Bitte einen Namen angeben.");
        var kasse = await db.Q<Barkasse>().FirstOrDefaultAsync(k => k.Id == id && k.BeendetDurchId == null, abbruch) ?? throw KasseFehlt();
        if (await db.Q<Barkasse>().AnyAsync(k => k.Id != id && k.Name == n && k.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("KASSE_VORHANDEN", $"Die Kasse „{n}“ gibt es schon.");
        }

        var bisher = kasse.Name;
        kasse.Name = n;
        kasse.GeaendertVon(db.NeuerVorgang("Barkasse umbenannt", ausfuehrung, zeit, $"vorher: {bisher}"));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Kasse „{bisher}“ heißt jetzt „{n}“.");
    }

    /// <summary>Die Kategorie wird nicht mehr angeboten; alte Buchungen behalten sie.</summary>
    public async Task<NaechsteSchritte> KategorieBeendenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var k = await db.Q<Buchungskategorie>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw KategorieFehlt();
        k.BeendetVon(db.NeuerVorgang("Buchungskategorie beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{k.Name}“ wird nicht mehr angeboten.", new Folgeschritt("Kategorien", "/finanzen/kategorien", true));
    }

    /// <summary>Abteilungen und Gruppen; der ganze Verein braucht keine Angabe.</summary>
    public async Task<IReadOnlyList<Kostenstelle>> KostenstellenAsync(CancellationToken abbruch = default)
    {
        await LesenAsync(abbruch);
        return await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art != Einheitsart.Verein).OrderBy(e => e.Name).Select(e => new Kostenstelle(e.EinheitId, e.Name)).ToListAsync(abbruch);
    }

    // ---- Konto ----

    /// <summary>Bucht den Rest eines Kontoumsatzes oder einen Teil davon.</summary>
    /// <param name="umsatzId">Kontoumsatz.</param>
    /// <param name="wohin">Kategorie und Kostenstelle.</param>
    /// <param name="betragCent">Mit dem Vorzeichen des Umsatzes; leer = alles Offene.</param>
    /// <param name="text">Freiwillige Anmerkung.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> UmsatzBuchenAsync(Guid umsatzId, Kontierung wohin, long? betragCent = null, string? text = null, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(wohin);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var (umsatz, rest) = await UmsatzAsync(umsatzId, abbruch);
        var cent = betragCent ?? rest;
        if (cent == 0 || Math.Sign(cent) != Math.Sign(rest) || Math.Abs(cent) > Math.Abs(rest))
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", $"Von diesem Umsatz sind {Geld.Text(rest)} offen.");
        }

        var tag = await Jahresschluss.NachtragAsync(db, umsatz.Buchungstag, Heute, abbruch);
        var b = await BuchenAsync(tag, cent, text, wohin, umsatz.Id, null, null, db.NeuerVorgang("Kontoumsatz gebucht", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Gebucht(b);
    }

    /// <summary>Bucht einen ganzen Kontoumsatz auf mehrere Kostenstellen; die Teile müssen genau aufgehen.</summary>
    public async Task<NaechsteSchritte> UmsatzAufteilenAsync(Guid umsatzId, IReadOnlyList<(Kontierung Wohin, long BetragCent, string? Text)> teile, CancellationToken abbruch = default) =>
        (await AufteilenAsync(umsatzId, teile, abbruch)).Schritte;

    /// <summary>Wie <see cref="UmsatzAufteilenAsync"/>, dazu die Buchungen in der Reihenfolge der Teile.</summary>
    internal async Task<(IReadOnlyList<Guid> Buchungen, NaechsteSchritte Schritte)> AufteilenAsync(Guid umsatzId, IReadOnlyList<(Kontierung Wohin, long BetragCent, string? Text)> teile, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(teile);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var (umsatz, rest) = await UmsatzAsync(umsatzId, abbruch);
        if (teile.Sum(t => t.BetragCent) != rest || teile.Any(t => Math.Sign(t.BetragCent) != Math.Sign(rest)))
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", $"Die Teile ergeben nicht den offenen Betrag von {Geld.Text(rest)}.");
        }

        var tag = await Jahresschluss.NachtragAsync(db, umsatz.Buchungstag, Heute, abbruch);
        var vorgang = db.NeuerVorgang("Kontoumsatz aufgeteilt gebucht", ausfuehrung, zeit);
        var buchungen = new List<Guid>();
        foreach (var (wohin, cent, text) in teile)
        {
            buchungen.Add((await BuchenAsync(tag, cent, text, wohin, umsatz.Id, null, null, vorgang, abbruch)).Id);
            await db.SaveChangesAsync(abbruch);   // die nächste Nummer zählt weiter
        }

        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return (buchungen, NaechsteSchritte.Mit($"{Geld.Text(rest)} sind auf {teile.Count} Kostenstellen gebucht.", new Folgeschritt("Buchungen", "/finanzen/buchungen", true)));
    }

    /// <summary>Bargeld vom Konto abgehoben oder eingezahlt: der ganze Umsatz wechselt zwischen Konto und Kasse.</summary>
    public async Task<NaechsteSchritte> UmsatzAlsBargeldAsync(Guid umsatzId, Guid kasseId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var (umsatz, rest) = await UmsatzAsync(umsatzId, abbruch);
        // Die Bank bucht oft Tage später, das Kassenbuch läuft aber nur vorwärts.
        var bewegungen = await Kassenbuch.BewegungenAsync(db, kasseId, abbruch);
        var tag = bewegungen.Count > 0 && bewegungen[^1].Tag > umsatz.Buchungstag ? bewegungen[^1].Tag : umsatz.Buchungstag;
        tag = await Jahresschluss.NachtragAsync(db, tag, Heute, abbruch);
        await Kassenbuch.PruefenAsync(db, kasseId, tag, -rest, Heute, abbruch);
        var b = await BuchenAsync(tag, rest, null, null, umsatz.Id, kasseId, null, db.NeuerVorgang("Bargeld umgebucht", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Gebucht(b);
    }

    private async Task<(Kontoumsatz Umsatz, long Uebrig)> UmsatzAsync(Guid id, CancellationToken abbruch)
    {
        var (umsatz, uebrig) = (await KontoauszugDienst.OffeneAsync(db, id, abbruch)).FirstOrDefault();
        return umsatz is null ? throw new FachlicherFehler("UMSATZ_ERLEDIGT", "Dieser Umsatz ist schon ganz zugeordnet.") : (umsatz, uebrig);
    }

    // ---- Barkassen ----

    public async Task<IReadOnlyList<Kassenzeile>> KassenAsync(CancellationToken abbruch = default)
    {
        await LesenAsync(abbruch);
        return await KassenzeilenAsync(null, abbruch);
    }

    private async Task<List<Kassenzeile>> KassenzeilenAsync(Guid? id, CancellationToken abbruch)
    {
        var kassen = await db.Q<Barkasse>().AsNoTracking().Where(k => id == null ? k.BeendetDurchId == null : k.Id == id).OrderBy(k => k.Name).ToListAsync(abbruch);
        var zeilen = new List<Kassenzeile>();
        foreach (var k in kassen)
        {
            zeilen.Add(new(k.Id, k.Name, (await Kassenbuch.BewegungenAsync(db, k.Id, abbruch)).Sum(b => b.BetragCent)));
        }

        return zeilen;
    }

    public async Task<NaechsteSchritte> KasseAnlegenAsync(string name, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var n = Pflicht(name, "Bitte einen Namen angeben.");
        if (await db.Q<Barkasse>().AnyAsync(k => k.Name == n && k.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("KASSE_VORHANDEN", $"Die Kasse „{n}“ gibt es schon.");
        }

        var kasse = new Barkasse { Name = n };
        kasse.AngelegtVon(db.NeuerVorgang("Barkasse angelegt", ausfuehrung, zeit));
        db.Add(kasse);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Kasse „{n}“ ist angelegt. Das erste Geld kommt durch eine Einnahme oder eine Abhebung vom Konto hinein.", new Folgeschritt("Barkassen", "/finanzen/kasse", true));
    }

    public async Task<NaechsteSchritte> KasseAufloesenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var kasse = await db.Q<Barkasse>().FirstOrDefaultAsync(k => k.Id == id && k.BeendetDurchId == null, abbruch) ?? throw KasseFehlt();
        if ((await Kassenbuch.BewegungenAsync(db, id, abbruch)).Sum(b => b.BetragCent) is not 0 and var rest)
        {
            throw new FachlicherFehler("KASSE_NICHT_LEER", $"In der Kasse sind noch {Geld.Text(rest)}. Bitte zuerst auf das Konto einzahlen.");
        }

        kasse.BeendetVon(db.NeuerVorgang("Barkasse aufgelöst", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Kasse „{kasse.Name}“ ist aufgelöst.", new Folgeschritt("Barkassen", "/finanzen/kasse", true));
    }

    /// <param name="kasseId">Barkasse.</param>
    /// <param name="tag">Nicht vor der letzten Buchung des Kassenbuchs.</param>
    /// <param name="betragCent">Positiv = Einnahme.</param>
    /// <param name="wohin">Kategorie und Kostenstelle.</param>
    /// <param name="text">Wofür, Pflicht.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<(Guid BuchungId, NaechsteSchritte Schritte)> BarBuchenAsync(Guid kasseId, DateOnly tag, long betragCent, Kontierung wohin, string text, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(wohin);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var t = Pflicht(text, "Bitte kurz angeben, wofür.");
        if (betragCent == 0 || tag > Heute)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", betragCent == 0 ? "Bitte einen Betrag angeben." : "Der Tag liegt in der Zukunft.");
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        await Jahresschluss.SicherstellenAsync(db, tag, abbruch);
        await Kassenbuch.PruefenAsync(db, kasseId, tag, betragCent, Heute, abbruch);
        var b = await BuchenAsync(tag, betragCent, t, wohin, null, kasseId, null, db.NeuerVorgang("Bar gebucht", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return (b.Id, Gebucht(b));
    }

    public async Task<Kassenansicht> KasseAsync(Guid id, CancellationToken abbruch = default)
    {
        await LesenAsync(abbruch);
        var kasse = (await KassenzeilenAsync(id, abbruch)).FirstOrDefault() ?? throw KasseFehlt();
        var bewegungen = await Kassenbuch.BewegungenAsync(db, id, abbruch);
        var buchungen = (await ZeilenAsync(db.Q<Buchung>().Where(b => b.BarkasseId == id), abbruch)).ToDictionary(b => b.Id);
        var zahlungen = await (from z in db.Q<Zahlung>()
                               join f in db.Q<Forderung>() on z.ForderungId equals f.Id
                               where z.BarkasseId == id
                               select new { z.Id, f.Nummer, Gast = f.BestellungId != null, Sponsor = f.OrganisationId != null }).ToDictionaryAsync(z => z.Id, z => ZahlungsDienst.Verwendungszweck(z.Nummer, z.Gast, z.Sponsor), abbruch);
        long bestand = 0;
        var buch = bewegungen.Select((b, i) =>
        {
            bestand += b.BetragCent;
            var text = buchungen.TryGetValue(b.Id, out var z)
                ? $"B{z.Nummer} {z.Wofuer}" + (z.Sphaere is null || z.Text.Length == 0 ? "" : $": {z.Text}") + (z.StornoZu is { } s ? $" (Storno zu B{s})" : "")
                : zahlungen[b.Id];
            return new Kassenbuchzeile(i + 1, b.Tag, text, b.BetragCent, bestand);
        }).ToList();
        var stuerze = await db.Q<Kassensturz>().Where(s => s.BarkasseId == id).OrderByDescending(s => s.Id)
            .Select(s => new { s.Tag, s.SollCent, Wer = s.Vorgang.HandelndePersonId, Ist = db.Q<Kassenzaehlung>().Where(z => z.KassensturzId == s.Id).Sum(z => (long)z.StueckCent * z.Anzahl) })
            .ToListAsync(abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, stuerze.Select(s => s.Wer).OfType<Guid>().ToList(), abbruch);
        return new(kasse, buch, stuerze.Select(s => new Sturzzeile(s.Tag, s.SollCent, s.Ist, s.Wer is { } w ? namen[w] : null)).ToList());
    }

    /// <summary>Hält fest, was gezählt wurde. Eine Differenz wird nicht von selbst gebucht, sondern genannt.</summary>
    /// <param name="kasseId">Barkasse.</param>
    /// <param name="stuecke">Anzahl je Schein oder Münze (Wert in Cent).</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<(long DifferenzCent, NaechsteSchritte Schritte)> KassensturzAsync(Guid kasseId, IReadOnlyDictionary<int, int> stuecke, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var (soll, ist) = await ZaehlenAsync(kasseId, stuecke, abbruch);
        return (ist - soll, NaechsteSchritte.Mit(ist == soll ? $"Die Kasse stimmt: {Geld.Text(ist)}."
                : $"Gezählt {Geld.Text(ist)}, erwartet {Geld.Text(soll)}. Es {(ist > soll ? "sind" : "fehlen")} {Geld.Text(Math.Abs(ist - soll))}{(ist > soll ? " zu viel" : "")}. Bitte klären; bleibt es dabei, unter „Kassendifferenz“ buchen.",
            new Folgeschritt("Barkassen", "/finanzen/kasse", true)));
    }

    /// <summary>Kassensturz; die Rechte prüft der rufende Dienst (Kasse des Vereins oder Abendkasse).</summary>
    internal async Task<(long Soll, long Ist)> ZaehlenAsync(Guid kasseId, IReadOnlyDictionary<int, int> stuecke, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(stuecke);
        if (stuecke.Any(s => !Kassenzaehlung.Stuecke.Contains(s.Key) || s.Value is < 0 or > 100_000))
        {
            throw new FachlicherFehler("ZAEHLUNG_UNGUELTIG", "Eine Anzahl ist nicht möglich.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (!await db.Q<Barkasse>().AnyAsync(k => k.Id == kasseId && k.BeendetDurchId == null, abbruch))
        {
            throw KasseFehlt();
        }

        var soll = (await Kassenbuch.BewegungenAsync(db, kasseId, abbruch)).Sum(b => b.BetragCent);
        var sturz = new Kassensturz { BarkasseId = kasseId, Tag = Heute, SollCent = soll };
        sturz.Durch(db.NeuerVorgang("Kassensturz", ausfuehrung, zeit));
        db.Add(sturz);
        db.AddRange(stuecke.Where(s => s.Value > 0).Select(s => new Kassenzaehlung { KassensturzId = sturz.Id, StueckCent = s.Key, Anzahl = s.Value }));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return (soll, stuecke.Sum(s => (long)s.Key * s.Value));
    }

    // ---- Buchungen ----

    private async Task<Buchung> BuchenAsync(DateOnly tag, long cent, string? text, Kontierung? wohin, Guid? umsatz, Guid? kasse, Guid? storniert, Vorgang vorgang, CancellationToken abbruch)
    {
        if (wohin is not null && storniert is null)
        {
            if (!await db.Q<Buchungskategorie>().AnyAsync(k => k.Id == wohin.KategorieId && k.BeendetDurchId == null, abbruch))
            {
                throw KategorieFehlt();
            }

            if (wohin.EinheitId is { } e && !await db.Gueltig<Einheitsangaben>(tag).AnyAsync(x => x.EinheitId == e && x.Art != Einheitsart.Verein, abbruch))
            {
                throw new FachlicherFehler("KOSTENSTELLE_UNBEKANNT", "Diese Abteilung gab es an dem Tag nicht.");
            }
        }

        var b = new Buchung
        {
            Nummer = await db.Q<Buchung>().MaxAsync(x => (int?)x.Nummer, abbruch) + 1 ?? 1, Tag = tag, BetragCent = cent, Text = string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
            BuchungskategorieId = wohin?.KategorieId, EinheitId = wohin?.EinheitId, KontoumsatzId = umsatz, BarkasseId = kasse, StornierteBuchungId = storniert,
        };
        b.Durch(vorgang);
        db.Add(b);
        return b;
    }

    /// <summary>Hebt eine Buchung durch eine Gegenbuchung auf; ein Kontoumsatz ist danach wieder offen.</summary>
    public async Task<NaechsteSchritte> StornierenAsync(Guid buchungId, string grund, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var g = Pflicht(grund, "Ein Storno braucht einen Grund.");
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var b = await db.Q<Buchung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == buchungId, abbruch) ?? throw BuchungFehlt();
        if (b.StornierteBuchungId is not null || await db.Q<Buchung>().AnyAsync(x => x.StornierteBuchungId == buchungId, abbruch))
        {
            throw new FachlicherFehler("SCHON_STORNIERT", "Diese Buchung ist schon storniert oder selbst ein Storno.");
        }

        var tag = await Jahresschluss.NachtragAsync(db, b.Tag, Heute, abbruch);
        if (b.BarkasseId is { } kasse)
        {
            var bewegungen = await Kassenbuch.BewegungenAsync(db, kasse, abbruch);
            tag = await Jahresschluss.NachtragAsync(db, bewegungen[^1].Tag, Heute, abbruch);
            await Kassenbuch.PruefenAsync(db, kasse, tag, b.KontoumsatzId is null ? -b.BetragCent : b.BetragCent, Heute, abbruch);
        }

        var vorgang = db.NeuerVorgang("Buchung storniert", ausfuehrung, zeit, g);
        if (await db.Q<Spende>().FirstOrDefaultAsync(s => s.BuchungId == b.Id && s.BeendetDurchId == null, abbruch) is { } spende)
        {
            await SpendenDienst.BeendenAsync(db, spende, vorgang, abbruch);
        }

        var neu = await BuchenAsync(tag, -b.BetragCent, b.Text, b.BuchungskategorieId is { } k ? new(k, b.EinheitId) : null, b.KontoumsatzId, b.BarkasseId, b.Id,
            vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Buchung B{b.Nummer} ist durch B{neu.Nummer} aufgehoben.", b.KontoumsatzId is null ? new Folgeschritt("Barkassen", "/finanzen/kasse", true)
            : new Folgeschritt("Umsatz neu buchen", "/finanzen/auszug", true));
    }

    /// <summary>Buchungen eines Kalenderjahres, die neuesten zuerst.</summary>
    public async Task<IReadOnlyList<Buchungszeile>> BuchungenAsync(int jahr, CancellationToken abbruch = default)
    {
        await JahrLesenAsync(jahr, null, abbruch);
        return (await ZeilenDesJahresAsync(jahr, abbruch)).OrderByDescending(b => b.Nummer).ToList();
    }

    /// <summary>Ohne eigene Prüfung des Rechts, für die Kassenprüfung.</summary>
    internal Task<List<Buchungszeile>> ZeilenDesJahresAsync(int jahr, CancellationToken abbruch)
    {
        var (von, bis) = Jahr(jahr);
        return ZeilenAsync(db.Q<Buchung>().Where(b => b.Tag >= von && b.Tag < bis), abbruch);
    }

    private async Task<List<Buchungszeile>> ZeilenAsync(IQueryable<Buchung> auswahl, CancellationToken abbruch)
    {
        var liste = await (from b in auswahl
                           join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id into ks
                           from k in ks.DefaultIfEmpty()
                           join u in db.Q<Kontoumsatz>() on b.KontoumsatzId equals u.Id into us
                           from u in us.DefaultIfEmpty()
                           join kasse in db.Q<Barkasse>() on b.BarkasseId equals kasse.Id into kassen
                           from kasse in kassen.DefaultIfEmpty()
                           select new
                           {
                               Buchung = b, Kategorie = k.Name, Sphaere = (Sphaere?)k.Sphaere, Kasse = kasse.Name, u.Gegenname, u.Verwendungszweck, b.Vorgang.Grund,
                               StornoZu = db.Q<Buchung>().Where(x => x.Id == b.StornierteBuchungId).Select(x => (int?)x.Nummer).FirstOrDefault(),
                               Storniert = db.Q<Buchung>().Any(x => x.StornierteBuchungId == b.Id),
                           }).AsNoTracking().ToListAsync(abbruch);
        var ids = auswahl.Select(b => b.Id);
        var belege = (await Belege(db).Where(x => ids.Contains(x.BuchungId)).OrderBy(x => x.Id).ToListAsync(abbruch))
            .ToLookup(x => x.BuchungId, x => new Belegzeile(x.Id, x.Dateiname));
        // Kostenstellen heißen im Beleg, wie sie am Tag der Buchung hießen.
        var einheiten = liste.Select(x => x.Buchung.EinheitId).OfType<Guid>().Distinct().ToList();
        var namen = (await db.Q<Einheitsangaben>().AsNoTracking().Where(e => einheiten.Contains(e.EinheitId) && e.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(e => e.EinheitId);
        return liste.Select(x =>
        {
            var b = x.Buchung;
            return new Buchungszeile(b.Id, b.Nummer, b.Tag, b.BetragCent, x.Kategorie ?? (b.BetragCent < 0 ? $"Bargeld vom Konto in „{x.Kasse}“" : $"Bargeld aus „{x.Kasse}“ aufs Konto"), x.Sphaere,
                b.EinheitId is { } e ? (namen[e].FirstOrDefault(n => n.GiltAm(b.Tag)) ?? namen[e].First()).Name : null,
                b.Text ?? string.Join(": ", new[] { x.Gegenname, x.Verwendungszweck }.Where(t => !string.IsNullOrWhiteSpace(t))),
                b.KontoumsatzId is null ? x.Kasse : "Konto", x.StornoZu, x.Storniert, x.StornoZu is null ? null : x.Grund, belege[b.Id].ToList());
        }).ToList();
    }

    // ---- Belege ----

    internal sealed class Belegbezug
    {
        public Guid Id { get; init; }

        public Guid BuchungId { get; init; }

        public string Dateiname { get; init; } = "";
    }

    /// <summary>Belege mit ihrer Buchung, auch die der Auslagen, die mit ihr erstattet wurden.</summary>
    internal static IQueryable<Belegbezug> Belege(Datenbank db) =>
        from x in db.Q<Buchungsbeleg>()
        join a in db.Q<Auslage>() on x.AuslageId equals (Guid?)a.Id into auslagen
        from a in auslagen.DefaultIfEmpty()
        where x.BuchungId != null || a.BuchungId != null
        select new Belegbezug { Id = x.Id, BuchungId = (x.BuchungId ?? a.BuchungId)!.Value, Dateiname = x.Dateiname };

    public async Task<NaechsteSchritte> BelegHinzufuegenAsync(Guid buchungId, string dateiname, byte[] inhalt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(inhalt);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (inhalt.Length > Buchungsbeleg.HoechstensBytes)
        {
            throw new FachlicherFehler("DATEI_ZU_GROSS", $"Ein Beleg darf höchstens {Buchungsbeleg.HoechstensBytes / 1024 / 1024} MB groß sein.");
        }

        var format = Dateiformate.Erkennen(inhalt) ?? throw new FachlicherFehler("FORMAT_UNBEKANNT", "Ein Beleg muss ein PDF oder ein Bild (JPEG, PNG) sein.");
        var nummer = await db.Q<Buchung>().Where(b => b.Id == buchungId).Select(b => (int?)b.Nummer).FirstOrDefaultAsync(abbruch) ?? throw BuchungFehlt();
        var name = new string(Path.GetFileName(dateiname ?? "").Where(c => !char.IsControl(c) && c is not ('"' or '\\' or '/')).ToArray()).Trim();
        var beleg = new Buchungsbeleg { BuchungId = buchungId, Dateiname = name.Length == 0 ? $"beleg-{nummer}" : name[..Math.Min(name.Length, 200)], Format = format, Inhalt = inhalt };
        beleg.Durch(db.NeuerVorgang("Beleg abgelegt", ausfuehrung, zeit));
        db.Add(beleg);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Beleg liegt bei Buchung B{nummer}.", new Folgeschritt("Buchungen", "/finanzen/buchungen", true));
    }

    public async Task<Buchungsbeleg> BelegAsync(Guid belegId, CancellationToken abbruch = default)
    {
        var jahr = await (from x in Belege(db)
                          join b in db.Q<Buchung>() on x.BuchungId equals b.Id
                          where x.Id == belegId
                          select (int?)b.Tag.Year).FirstOrDefaultAsync(abbruch) ?? throw new FachlicherFehler("BELEG_UNBEKANNT", "Diesen Beleg gibt es nicht.");
        await JahrLesenAsync(jahr, belegId, abbruch);
        return await db.Q<Buchungsbeleg>().AsNoTracking().SingleAsync(b => b.Id == belegId, abbruch);
    }

    // ---- Jahr ----

    /// <summary>Kalenderjahr, gerechnet nach dem Tag des Geldflusses. Gezahlte Beiträge zählen zum ideellen Bereich, Startgelder zum Zweckbetrieb (⚑ prüfen).</summary>
    public async Task<Jahresuebersicht> JahrAsync(int jahr, CancellationToken abbruch = default)
    {
        var (von, bis) = Jahr(jahr);
        await JahrLesenAsync(jahr, null, abbruch);
        var buchungen = await (from b in db.Q<Buchung>()
                               join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id
                               where b.Tag >= von && b.Tag < bis
                               // Ein Storno mindert die Seite, auf der die Buchung stand.
                               group b.BetragCent by new { k.Sphaere, k.Name, Einnahme = (b.BetragCent > 0) == (b.StornierteBuchungId == null) } into g
                               select new { g.Key, Summe = g.Sum() }).ToListAsync(abbruch);
        var zeilen = buchungen.GroupBy(b => (b.Key.Sphaere, b.Key.Name))
            .Select(g => new Jahreszeile(g.Key.Sphaere, g.Key.Name, g.Where(b => b.Key.Einnahme).Sum(b => b.Summe), g.Where(b => !b.Key.Einnahme).Sum(b => b.Summe))).ToList();
        var zahlungen = db.Q<Zahlung>().Where(z => z.Buchungstag >= von && z.Buchungstag < bis);
        var ersatz = await zahlungen.Where(z => db.Q<Forderung>().Any(f => f.Id == z.ForderungId && db.Q<Beitragslauf>().Any(l => l.Id == f.BeitragslaufId && l.Art == Laufart.Pflichtstunden)))
            .SumAsync(z => z.BetragCent, abbruch);
        var start = await zahlungen.Where(z => db.Q<Forderungsposition>().Any(p => p.ForderungId == z.ForderungId && p.Art == Positionsart.Startgeld)).SumAsync(z => z.BetragCent, abbruch);
        // Eintritt zählt in der Kategorie, die am Kartenverkauf steht; eine Forderung gehört immer zu genau einem Verkauf.
        var eintritt = await (from z in zahlungen
                              let kategorie = (from p in db.Q<Forderungsposition>()
                                               join x in db.Q<Karte>() on p.KarteId equals x.Id
                                               join k in db.Q<Kartenverkauf>() on x.KartenverkaufId equals k.Id
                                               where p.ForderungId == z.ForderungId
                                               select (Guid?)k.BuchungskategorieId).FirstOrDefault()
                              join k in db.Q<Buchungskategorie>() on kategorie equals k.Id
                              select new { k.Sphaere, k.Name, z.BetragCent }).ToListAsync(abbruch);
        // Sponsoring zählt in der Kategorie, die am Tag der Zahlung am Paket stand; mit Umsatzsteuer, denn gerechnet wird der Geldfluss.
        var pakete = (await db.Q<Paketangaben>().AsNoTracking().Where(a => a.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(a => a.SponsoringpaketId);
        var bereiche = await db.Q<Buchungskategorie>().AsNoTracking().ToDictionaryAsync(k => k.Id, abbruch);
        foreach (var z in await (from z in zahlungen
                                 join p in db.Q<Forderungsposition>().Where(p => p.Art == Positionsart.Sponsoring) on z.ForderungId equals p.ForderungId
                                 join v in db.Q<Sponsoringvertrag>() on p.SponsoringvertragId equals v.Id
                                 select new { z.Buchungstag, z.BetragCent, v.SponsoringpaketId }).ToListAsync(abbruch))
        {
            var k = bereiche[(pakete[z.SponsoringpaketId].FirstOrDefault(a => a.GiltAm(z.Buchungstag)) ?? pakete[z.SponsoringpaketId].MaxBy(a => a.GueltigVon)!).BuchungskategorieId];
            eintritt.Add(new { k.Sphaere, k.Name, z.BetragCent });
        }

        // Der Shop zählt in der Kategorie, die am Tag der Zahlung galt.
        var shopangaben = await db.Q<Shopangaben>().AsNoTracking().Where(a => a.ErsetztDurchId == null).ToListAsync(abbruch);
        foreach (var z in await zahlungen.Where(z => db.Q<Forderungsposition>().Any(p => p.ForderungId == z.ForderungId && p.Art == Positionsart.Ware)).Select(z => new { z.Buchungstag, z.BetragCent }).ToListAsync(abbruch))
        {
            var k = bereiche[(shopangaben.FirstOrDefault(a => a.GiltAm(z.Buchungstag)) ?? shopangaben.MaxBy(a => a.GueltigVon)!).BuchungskategorieId];
            eintritt.Add(new { k.Sphaere, k.Name, z.BetragCent });
        }

        foreach (var g in eintritt.GroupBy(e => (e.Sphaere, e.Name)))
        {
            var i = zeilen.FindIndex(z => z.Sphaere == g.Key.Sphaere && z.Kategorie == g.Key.Name);
            var bisher = i < 0 ? new(g.Key.Sphaere, g.Key.Name, 0, 0) : zeilen[i];
            var neu = bisher with { EinnahmenCent = bisher.EinnahmenCent + g.Sum(e => e.BetragCent) };
            if (i < 0)
            {
                zeilen.Add(neu);
            }
            else
            {
                zeilen[i] = neu;
            }
        }

        foreach (var (name, sphaere, cent) in new[]
                 {
                     ("Mitgliedsbeiträge", Sphaere.Ideell, await zahlungen.SumAsync(z => z.BetragCent, abbruch) - ersatz - start - eintritt.Sum(e => e.BetragCent)),
                     ("Ersatzbeträge für Pflichtstunden", Sphaere.Ideell, ersatz), ("Startgelder aus Anmeldungen", Sphaere.Zweckbetrieb, start),
                 })   // Sphäre ⚑ prüfen
        {
            if (cent != 0)
            {
                zeilen.Add(new(sphaere, name, cent, 0));
            }
        }

        var offen = (await KontoauszugDienst.OffeneAsync(db, null, abbruch)).Count(o => o.Umsatz.Buchungstag >= von && o.Umsatz.Buchungstag < bis);
        // Gelöste Zuordnungen hinterlassen ein Paar aus Zahlung und Gegenzahlung; das fehlt nicht auf dem Konto.
        var ohneUmsatz = await zahlungen.Where(z => (z.Art == Zahlungsart.Ueberweisung || z.Art == Zahlungsart.Lastschrift)
                                                    && !db.Q<Umsatzzuordnung>().Any(x => x.ZahlungId == z.Id && x.BeendetDurchId == null))
            .GroupBy(z => z.ForderungId).CountAsync(g => g.Sum(z => z.BetragCent) != 0, abbruch);
        var ohneBeleg = await db.Q<Buchung>().CountAsync(b => b.Tag >= von && b.Tag < bis && b.BuchungskategorieId != null && b.BetragCent < 0 && b.StornierteBuchungId == null
                                                              && !db.Q<Buchung>().Any(x => x.StornierteBuchungId == b.Id) && !Belege(db).Any(x => x.BuchungId == b.Id), abbruch);
        return new(jahr, zeilen.OrderBy(z => z.Sphaere).ThenByDescending(z => z.EinnahmenCent).ThenBy(z => z.AusgabenCent).ToList(), offen, ohneUmsatz, ohneBeleg);
    }

    private static (DateOnly Von, DateOnly Bis) Jahr(int jahr) => jahr is < 2000 or > 2200
        ? throw new FachlicherFehler("JAHR_UNGUELTIG", "Dieses Jahr gibt es hier nicht.") : (new(jahr, 1, 1), new(jahr + 1, 1, 1));

    private static NaechsteSchritte Gebucht(Buchung b) =>
        NaechsteSchritte.Mit($"Gebucht als B{b.Nummer}: {Geld.Text(b.BetragCent)}.", new Folgeschritt("Beleg ablegen", "/finanzen/buchungen", true));

    private static string Pflicht(string? text, string sonst) => string.IsNullOrWhiteSpace(text) ? throw new FachlicherFehler("ANGABE_FEHLT", sonst)
        : text.Trim() is { Length: <= 400 } t ? t : throw new FachlicherFehler("ZU_LANG", "Der Text ist zu lang (höchstens 400 Zeichen).");

    private static FachlicherFehler KategorieFehlt() => new("KATEGORIE_UNBEKANNT", "Diese Kategorie gibt es nicht (mehr).", abhilfe: new("Kategorien", "finanzen/kategorien"));

    private static FachlicherFehler KasseFehlt() => new("KASSE_UNBEKANNT", "Diese Barkasse gibt es nicht (mehr).");

    private static FachlicherFehler BuchungFehlt() => new("BUCHUNG_UNBEKANNT", "Diese Buchung gibt es nicht.");
}
