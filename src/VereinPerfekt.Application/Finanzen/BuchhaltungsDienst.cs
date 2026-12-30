using CorePerfect.Auslagen;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Shop;
using VereinPerfekt.Domain.Sponsoring;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

public sealed record Kategoriezeile(Guid Id, string Name, Sphaere Sphaere, bool Beendet, bool FuerSpenden);

public sealed record Kostenstelle(Guid EinheitId, string Name);

/// <param name="Einheit">Abteilung oder Gruppe, zu der sie gehört; leer = Verein.</param>
public sealed record Kassenzeile(Guid Id, string Name, long BestandCent, Guid? EinheitId = null, string? Einheit = null);

/// <param name="Id">Id.</param>
/// <param name="Nummer">Fortlaufend über den ganzen Verein.</param>
/// <param name="Tag">Tag, zu dem sie zählt.</param>
/// <param name="BetragCent">Positiv = Einnahme.</param>
/// <param name="Wofuer">Kategorie oder „Konto an Kasse …“.</param>
/// <param name="Sphaere">Leer beim Umbuchen.</param>
/// <param name="Kostenstelle">Leer = ganzer Verein.</param>
/// <param name="Text">Text der Buchung oder Angaben des Kontoumsatzes.</param>
/// <param name="Ort">Konto, Name der Barkasse oder <see cref="OhneGeldfluss"/>.</param>
/// <param name="StornoZu">Nummer der aufgehobenen Buchung.</param>
/// <param name="Storniert">Wurde aufgehoben.</param>
/// <param name="Grund">Grund des Stornos.</param>
/// <param name="Belege">Belege dazu.</param>
/// <param name="Veranstaltung">Name und Tag, wenn das Geld zu einer gehört.</param>
public sealed record Buchungszeile(Guid Id, int Nummer, DateOnly Tag, long BetragCent, string Wofuer, Sphaere? Sphaere, string? Kostenstelle, string Text, string Ort,
    int? StornoZu, bool Storniert, string? Grund, IReadOnlyList<Belegzeile> Belege, string? Veranstaltung = null)
{
    /// <summary>Verzicht auf eine Erstattung: gebucht, ohne dass Geld geflossen ist.</summary>
    public const string OhneGeldfluss = "ohne Geldfluss";
}

public sealed record Belegzeile(Guid Id, string Dateiname);

/// <param name="Buchung">Leer bei bar gezahlten Beiträgen und Eintritten.</param>
public sealed record Kassenbuchzeile(int Nummer, DateOnly Tag, string Text, long BetragCent, long BestandCent, Buchungszeile? Buchung = null);

public sealed record Sturzzeile(DateOnly Tag, long SollCent, long GezaehltCent, string? Wer)
{
    public long DifferenzCent => GezaehltCent - SollCent;
}

/// <param name="Von">Wer gezählt und übergeben hat.</param>
/// <param name="An">Wer übernimmt.</param>
/// <param name="Bestaetigt">Tag der Gegenzeichnung.</param>
/// <param name="Beendet">Abgelehnt oder zurückgenommen.</param>
/// <param name="Grund">Warum.</param>
/// <param name="AnMich">Ich soll bestätigen.</param>
public sealed record Uebergabezeile(Guid Id, DateOnly Tag, string? Von, string An, long GezaehltCent, long SollCent, DateOnly? Bestaetigt, bool Beendet, string? Grund, bool AnMich)
{
    public bool Offen => Bestaetigt is null && !Beendet;

    public string Stand => Beendet ? "nicht übernommen" : Bestaetigt is { } t ? $"übernommen am {t:dd.MM.yyyy}" : "wartet auf Bestätigung";
}

/// <param name="Uebergaben">Die neueste zuerst.</param>
/// <param name="DarfFuehren">Buchen, zählen, übergeben.</param>
/// <param name="Uebernehmende">Wer die Kasse übernehmen kann, ohne die eigene Person.</param>
public sealed record Kassenansicht(Kassenzeile Kasse, IReadOnlyList<Kassenbuchzeile> Buch, IReadOnlyList<Sturzzeile> Stuerze, IReadOnlyList<Uebergabezeile> Uebergaben, bool DarfFuehren,
    IReadOnlyList<Zahlerwahl> Uebernehmende)
{
    public Uebergabezeile? Offene => Uebergaben.FirstOrDefault(u => u.Offen);

    /// <summary>Wer die Kasse zuletzt übernommen hat.</summary>
    public Uebergabezeile? Zuletzt => Uebergaben.FirstOrDefault(u => u.Bestaetigt is not null);
}

public sealed record Jahreszeile(Sphaere Sphaere, string Kategorie, long EinnahmenCent, long AusgabenCent);

/// <summary>Einnahmen-Überschuss-Rechnung eines Kalenderjahres mit dem, was vor dem Abschluss noch zu klären ist.</summary>
/// <param name="UnterwegsCent">Am Jahresende bezahlt, aber vom Zahlungsanbieter oder Kartengerät noch nicht ausgezahlt.</param>
public sealed record Jahresuebersicht(int Jahr, IReadOnlyList<Jahreszeile> Zeilen, int OffeneUmsaetze, int ZahlungenOhneUmsatz, int AusgabenOhneBeleg, long UnterwegsCent)
{
    public long Ergebnis(Sphaere? sphaere = null) => Zeilen.Where(z => sphaere is null || z.Sphaere == sphaere).Sum(z => z.EinnahmenCent + z.AusgabenCent);
}

/// <summary>Wohin eine Buchung gehört.</summary>
public sealed record Kontierung(Guid KategorieId, Guid? EinheitId = null, Guid? VeranstaltungId = null);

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

    /// <summary>Alle Finanzen des Vereins, nicht nur die Barkassen der eigenen Abteilung.</summary>
    public async Task<bool> SiehtAllesAsync(CancellationToken abbruch = default) => (await Kassenrechte.BereichAsync(db, ausfuehrung, Heute, abbruch)).Lesen;

    /// <summary>Wer irgendeine Barkasse sehen darf.</summary>
    private async Task<Kassenbereich> BereichAsync(CancellationToken abbruch)
    {
        var bereich = await Kassenrechte.BereichAsync(db, ausfuehrung, Heute, abbruch);
        if (!bereich.Lesen && bereich.Einheiten.Count == 0)
        {
            await LesenAsync(abbruch);
        }

        return bereich;
    }

    /// <summary>Darf diese Barkasse führen; <c>null</c> = Geld auf dem Konto oder ohne Geldfluss, nur für die Kasse des Vereins.</summary>
    private async Task<Kassenbereich> FuehrenAsync(Guid? kasseId, CancellationToken abbruch)
    {
        var bereich = await Kassenrechte.BereichAsync(db, ausfuehrung, Heute, abbruch);
        if (bereich.Fuehren || (kasseId is { } id && bereich.Fuehrt(await db.Q<Barkasse>().Where(k => k.Id == id).Select(k => k.EinheitId).FirstOrDefaultAsync(abbruch))))
        {
            return bereich;
        }

        throw new FachlicherFehler("NICHT_KASSENWART", bereich.Einheiten.Count == 0 ? "Das macht die Kasse des Vereins." : "Sie führen nur die Barkassen Ihrer Abteilung. Das hier macht die Kasse des Vereins.", "Kassenwart/in");
    }

    /// <summary>Barkasse einer Buchung, die nur dort gebucht ist.</summary>
    private Task<Guid?> KasseZuAsync(Guid buchungId, CancellationToken abbruch) =>
        db.Q<Buchung>().Where(b => b.Id == buchungId && b.KontoumsatzId == null).Select(b => b.BarkasseId).FirstOrDefaultAsync(abbruch);

    private Task JahrLesenAsync(int jahr, Guid? beleg, CancellationToken abbruch) => Kassenrechte.JahrLesenAsync(db, ausfuehrung, zeit, jahr, beleg, abbruch);

    // ---- Kategorien und Kostenstellen ----

    public async Task<IReadOnlyList<Kategoriezeile>> KategorienAsync(bool auchBeendete = false, CancellationToken abbruch = default)
    {
        await BereichAsync(abbruch);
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

    private async Task EinheitPruefenAsync(Guid? einheit, CancellationToken abbruch)
    {
        if (einheit is { } e && !await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(x => x.EinheitId == e && x.Art != Einheitsart.Verein, abbruch))
        {
            throw new FachlicherFehler("KOSTENSTELLE_UNBEKANNT", "Diese Abteilung gibt es nicht (mehr).");
        }
    }

    /// <summary>Name und Abteilung der Barkasse; alte Buchungen bleiben, wie sie sind.</summary>
    public async Task<NaechsteSchritte> KasseAendernAsync(Guid id, string name, Guid? einheit, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var n = Pflicht(name, "Bitte einen Namen angeben.");
        var kasse = await db.Q<Barkasse>().FirstOrDefaultAsync(k => k.Id == id && k.BeendetDurchId == null, abbruch) ?? throw KasseFehlt();
        if (await db.Q<Barkasse>().AnyAsync(k => k.Id != id && k.Name == n && k.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("KASSE_VORHANDEN", $"Die Kasse „{n}“ gibt es schon.");
        }

        await EinheitPruefenAsync(einheit, abbruch);
        var bisher = kasse.Name;
        (kasse.Name, kasse.EinheitId) = (n, einheit);
        kasse.GeaendertVon(db.NeuerVorgang("Barkasse geändert", ausfuehrung, zeit, bisher == n ? null : $"vorher: {bisher}"));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(bisher == n ? $"Die Kasse „{n}“ ist geändert." : $"Die Kasse „{bisher}“ heißt jetzt „{n}“.");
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

    /// <summary>Abteilungen und Gruppen; der ganze Verein braucht keine Angabe. Die Kassenführung einer Abteilung bucht nur auf ihre eigenen.</summary>
    public async Task<IReadOnlyList<Kostenstelle>> KostenstellenAsync(CancellationToken abbruch = default)
    {
        var (alle, eigene) = await BereichAsync(abbruch) is var bereich ? (bereich.Lesen, bereich.Einheiten.ToList()) : default;
        return await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art != Einheitsart.Verein && (alle || eigene.Contains(e.EinheitId))).OrderBy(e => e.Name).Select(e => new Kostenstelle(e.EinheitId, e.Name)).ToListAsync(abbruch);
    }

    /// <summary>Veranstaltungen, zu denen eine Buchung jetzt gehören kann: ein Jahr zurück und ein Jahr voraus, die nächstgelegenen zuerst.</summary>
    public async Task<IReadOnlyList<Veranstaltungswahl>> VeranstaltungenAsync(CancellationToken abbruch = default)
    {
        await BereichAsync(abbruch);
        return [.. (await Veranstaltungsbezug.WaehlbareAsync(db, Heute.AddYears(-1), Heute.AddYears(1), abbruch)).OrderBy(v => Math.Abs(v.Datum.DayNumber - Heute.DayNumber)).ThenBy(v => v.Datum)];
    }

    // ---- Konto ----

    /// <summary>Bucht den Rest eines Kontoumsatzes oder einen Teil davon.</summary>
    /// <param name="umsatzId">Kontoumsatz.</param>
    /// <param name="wohin">Kategorie und Kostenstelle.</param>
    /// <param name="betragCent">Mit dem Vorzeichen des Umsatzes; leer = alles Offene.</param>
    /// <param name="text">Freiwillige Anmerkung.</param>
    /// <param name="abbruch">Abbruch.</param>
    public Task<NaechsteSchritte> UmsatzBuchenAsync(Guid umsatzId, Kontierung wohin, long? betragCent = null, string? text = null, CancellationToken abbruch = default) =>
        UmsatzBuchenAsync(umsatzId, wohin, betragCent, text, [], abbruch);

    /// <summary>Mit den Belegen, die beim Buchen gleich fotografiert wurden.</summary>
    public async Task<NaechsteSchritte> UmsatzBuchenAsync(Guid umsatzId, Kontierung wohin, long? betragCent, string? text, IReadOnlyList<Belegdatei> belege, CancellationToken abbruch)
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
        var vorgang = db.NeuerVorgang("Kontoumsatz gebucht", ausfuehrung, zeit);
        var b = await BuchenAsync(tag, cent, text, wohin, umsatz.Id, null, null, vorgang, abbruch);
        BelegeAnhaengen(b.Id, belege, vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Gebucht(b, belege.Count);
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
        var bereich = await BereichAsync(abbruch);
        return [.. (await KassenzeilenAsync(null, abbruch)).Where(k => bereich.Sieht(k.EinheitId))];
    }

    private async Task<List<Kassenzeile>> KassenzeilenAsync(Guid? id, CancellationToken abbruch)
    {
        var kassen = await db.Q<Barkasse>().AsNoTracking().Where(k => id == null ? k.BeendetDurchId == null : k.Id == id).OrderBy(k => k.Name).ToListAsync(abbruch);
        var ids = kassen.Select(k => k.EinheitId).OfType<Guid>().ToList();
        var namen = await db.Gueltig<Einheitsangaben>(Heute).Where(e => ids.Contains(e.EinheitId)).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var zeilen = new List<Kassenzeile>();
        foreach (var k in kassen)
        {
            zeilen.Add(new(k.Id, k.Name, (await Kassenbuch.BewegungenAsync(db, k.Id, abbruch)).Sum(b => b.BetragCent), k.EinheitId, k.EinheitId is { } e ? namen.GetValueOrDefault(e, "frühere Abteilung") : null));
        }

        return zeilen;
    }

    public Task<NaechsteSchritte> KasseAnlegenAsync(string name, CancellationToken abbruch = default) => KasseAnlegenAsync(name, null, abbruch);

    /// <param name="name">Name.</param>
    /// <param name="einheit">Abteilung oder Gruppe, deren Kassenführung sie führen soll; leer = Kasse des Vereins.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> KasseAnlegenAsync(string name, Guid? einheit, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var n = Pflicht(name, "Bitte einen Namen angeben.");
        await EinheitPruefenAsync(einheit, abbruch);
        if (await db.Q<Barkasse>().AnyAsync(k => k.Name == n && k.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("KASSE_VORHANDEN", $"Die Kasse „{n}“ gibt es schon.");
        }

        var kasse = new Barkasse { Name = n, EinheitId = einheit };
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

        if ((await UebergabenAsync(id, abbruch)).Any(u => u.Offen))
        {
            throw new FachlicherFehler("KASSE_UEBERGABE", "Für diese Kasse wartet noch eine Übergabe auf die Bestätigung.");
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
    public Task<(Guid BuchungId, NaechsteSchritte Schritte)> BarBuchenAsync(Guid kasseId, DateOnly tag, long betragCent, Kontierung wohin, string text, CancellationToken abbruch = default) =>
        BarBuchenAsync(kasseId, tag, betragCent, wohin, text, [], abbruch);

    /// <summary>Mit den Belegen, die beim Buchen gleich fotografiert wurden.</summary>
    public async Task<(Guid BuchungId, NaechsteSchritte Schritte)> BarBuchenAsync(Guid kasseId, DateOnly tag, long betragCent, Kontierung wohin, string text, IReadOnlyList<Belegdatei> belege, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(wohin);
        var bereich = await FuehrenAsync(kasseId, abbruch);
        if (!bereich.Fuehren)
        {
            wohin = wohin with { EinheitId = wohin.EinheitId ?? await db.Q<Barkasse>().Where(k => k.Id == kasseId).Select(k => k.EinheitId).SingleAsync(abbruch) };
            if (!bereich.Fuehrt(wohin.EinheitId))
            {
                throw new FachlicherFehler("KOSTENSTELLE_FREMD", "Bitte auf die eigene Abteilung oder eine ihrer Gruppen buchen.", "Kassenwart/in");
            }
        }

        var t = Pflicht(text, "Bitte kurz angeben, wofür.");
        if (betragCent == 0 || tag > Heute)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", betragCent == 0 ? "Bitte einen Betrag angeben." : "Der Tag liegt in der Zukunft.");
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        await Jahresschluss.SicherstellenAsync(db, tag, abbruch);
        await Kassenbuch.PruefenAsync(db, kasseId, tag, betragCent, Heute, abbruch);
        var vorgang = db.NeuerVorgang("Bar gebucht", ausfuehrung, zeit);
        var b = await BuchenAsync(tag, betragCent, t, wohin, null, kasseId, null, vorgang, abbruch);
        BelegeAnhaengen(b.Id, belege, vorgang);
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return (b.Id, Gebucht(b, belege.Count, kasseId));
    }

    public async Task<Kassenansicht> KasseAsync(Guid id, CancellationToken abbruch = default)
    {
        var bereich = await BereichAsync(abbruch);
        var kasse = (await KassenzeilenAsync(id, abbruch)).FirstOrDefault(k => bereich.Sieht(k.EinheitId)) ?? throw KasseFehlt();
        var buch = await BuchAsync(id, abbruch);
        var stuerze = await db.Q<Kassensturz>().Where(s => s.BarkasseId == id).OrderByDescending(s => s.Id)
            .Select(s => new { s.Tag, s.SollCent, Wer = s.Vorgang.HandelndePersonId, Ist = db.Q<Kassenzaehlung>().Where(z => z.KassensturzId == s.Id).Sum(z => (long)z.StueckCent * z.Anzahl) })
            .ToListAsync(abbruch);
        var ich = ausfuehrung.PersonId;
        var darf = bereich.Fuehrt(kasse.EinheitId);
        var andere = darf ? (await Kassenrechte.FuehrendeAsync(db, kasse.EinheitId, Heute, abbruch)).Where(p => p != ich).ToList() : [];
        var namen = await Zahlerregel.NamenAsync(db, Heute, [.. stuerze.Select(s => s.Wer).OfType<Guid>(), .. andere], abbruch);
        return new(kasse, buch, stuerze.Select(s => new Sturzzeile(s.Tag, s.SollCent, s.Ist, s.Wer is { } w ? namen[w] : null)).ToList(), await UebergabenAsync(id, abbruch), darf,
            [.. andere.Select(p => new Zahlerwahl(p, namen[p])).OrderBy(p => p.Name, StringComparer.CurrentCulture)]);
    }

    // ---- Übergabe ----

    private async Task<IReadOnlyList<Uebergabezeile>> UebergabenAsync(Guid kasse, CancellationToken abbruch)
    {
        var liste = await (from u in db.Q<Kassenuebergabe>()
                           join s in db.Q<Kassensturz>() on u.KassensturzId equals s.Id
                           where s.BarkasseId == kasse
                           orderby u.Id descending
                           select new
                           {
                               u.Id, s.Tag, s.SollCent, u.AnPersonId, Von = s.Vorgang.HandelndePersonId, Bestaetigt = (DateTimeOffset?)u.BestaetigtDurch!.Zeitpunkt, u.BeendetDurchId, Grund = u.BeendetDurch!.Grund,
                               Ist = db.Q<Kassenzaehlung>().Where(z => z.KassensturzId == s.Id).Sum(z => (long)z.StueckCent * z.Anzahl),
                           }).ToListAsync(abbruch);
        var namen = await Personenverbleib.LetzteNamenAsync(db, [.. liste.Select(u => u.AnPersonId), .. liste.Select(u => u.Von).OfType<Guid>()], abbruch);
        return [.. liste.Select(u => new Uebergabezeile(u.Id, u.Tag, u.Von is { } v ? namen[v] : null, namen[u.AnPersonId], u.Ist, u.SollCent,
            u.Bestaetigt is { } b ? DateOnly.FromDateTime(Vereinszeit.Lokal(b)) : null, u.BeendetDurchId is not null, u.Grund, u.AnPersonId == ausfuehrung.PersonId))];
    }

    /// <summary>Zählen und übergeben: Die übernehmende Person bestätigt den gezählten Betrag mit ihrem eigenen Konto, bis dahin ist die Kasse gesperrt.</summary>
    public async Task<NaechsteSchritte> UebergebenAsync(Guid kasseId, IReadOnlyDictionary<int, int> stuecke, Guid anPersonId, CancellationToken abbruch = default)
    {
        await FuehrenAsync(kasseId, abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var vorgang = db.NeuerVorgang("Barkasse übergeben", ausfuehrung, zeit);
        var (sturz, ist) = await SturzAsync(kasseId, stuecke, vorgang, abbruch);
        var einheit = await db.Q<Barkasse>().Where(k => k.Id == kasseId).Select(k => k.EinheitId).SingleAsync(abbruch);
        if (anPersonId == ausfuehrung.PersonId || !(await Kassenrechte.FuehrendeAsync(db, einheit, Heute, abbruch)).Contains(anPersonId))
        {
            throw new FachlicherFehler("KEINE_KASSENFUEHRUNG", "Übernehmen kann nur eine andere Person, die diese Kasse führen darf. Das Amt „Kassenführung“ trägt der Vorstand im Organigramm ein.", "Vorstand",
                new("Organigramm", "mitglieder/gruppen"));
        }

        if ((await UebergabenAsync(kasseId, abbruch)).Any(u => u.Offen))
        {
            throw new FachlicherFehler("KASSE_UEBERGABE", "Für diese Kasse wartet schon eine Übergabe auf die Bestätigung.");
        }

        var uebergabe = new Kassenuebergabe { KassensturzId = sturz.Id, AnPersonId = anPersonId };
        uebergabe.AngelegtVon(vorgang);
        db.Add(uebergabe);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var name = (await Personenverbleib.LetzteNamenAsync(db, [anPersonId], abbruch))[anPersonId];
        return NaechsteSchritte.Mit($"Gezählt: {Geld.Text(ist)}{(ist == sturz.SollCent ? "" : $", erwartet {Geld.Text(sturz.SollCent)}")}. {name} sieht die Übergabe unter „Heute“ und bestätigt sie. Bis dahin ist die Kasse gesperrt.");
    }

    public async Task<NaechsteSchritte> UebernahmeBestaetigenAsync(Guid uebergabeId, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var (u, kasse) = await OffeneUebergabeAsync(uebergabeId, abbruch);
        if (u.AnPersonId != ausfuehrung.PersonId)
        {
            throw new FachlicherFehler("NICHT_UEBERNEHMEND", "Die Übernahme bestätigt nur, wer die Kasse übernimmt.");
        }

        await FuehrenAsync(kasse.Id, abbruch);
        u.BestaetigtDurch = db.NeuerVorgang("Barkasse übernommen", ausfuehrung, zeit);
        u.BestaetigtDurchId = u.BestaetigtDurch.Id;
        u.GeaendertVon(u.BestaetigtDurch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Sie haben die Kasse „{kasse.Name}“ übernommen.", new Folgeschritt("Kasse ansehen", $"/finanzen/kasse?kasse={kasse.Id}", true));
    }

    /// <summary>Ablehnen (übernehmende Person) oder zurücknehmen (wer übergeben hat, oder die Kasse des Vereins).</summary>
    public async Task<NaechsteSchritte> UebergabeBeendenAsync(Guid uebergabeId, string grund, CancellationToken abbruch = default)
    {
        var g = Pflicht(grund, "Bitte kurz angeben, warum.");
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var (u, kasse) = await OffeneUebergabeAsync(uebergabeId, abbruch);
        if (u.AnPersonId != ausfuehrung.PersonId)
        {
            await FuehrenAsync(kasse.Id, abbruch);
        }

        u.BeendetVon(db.NeuerVorgang(u.AnPersonId == ausfuehrung.PersonId ? "Übernahme der Barkasse abgelehnt" : "Übergabe der Barkasse zurückgenommen", ausfuehrung, zeit, g));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Übergabe ist beendet, in „{kasse.Name}“ lässt sich wieder buchen.");
    }

    private async Task<(Kassenuebergabe Uebergabe, Barkasse Kasse)> OffeneUebergabeAsync(Guid id, CancellationToken abbruch)
    {
        var u = await db.Q<Kassenuebergabe>().FirstOrDefaultAsync(x => x.Id == id && x.BestaetigtDurchId == null && x.BeendetDurchId == null, abbruch)
            ?? throw new FachlicherFehler("UEBERGABE_ERLEDIGT", "Diese Übergabe ist schon bestätigt oder beendet.");
        return (u, await db.Q<Barkasse>().AsNoTracking().SingleAsync(k => db.Q<Kassensturz>().Any(s => s.Id == u.KassensturzId && s.BarkasseId == k.Id), abbruch));
    }

    /// <summary>Für „Heute“: Übergaben, die ich bestätigen soll.</summary>
    internal static async Task<IReadOnlyList<ZuTun>> ZuTunAsync(Datenbank db, Guid ich, CancellationToken abbruch) =>
        [.. (await (from u in db.Q<Kassenuebergabe>()
                    join s in db.Q<Kassensturz>() on u.KassensturzId equals s.Id
                    join k in db.Q<Barkasse>() on s.BarkasseId equals k.Id
                    where u.AnPersonId == ich && u.BestaetigtDurchId == null && u.BeendetDurchId == null
                    select new { k.Id, k.Name }).ToListAsync(abbruch)).Select(k => new ZuTun($"Übernahme der Kasse „{k.Name}“ bestätigen", $"finanzen/kasse?kasse={k.Id}"))];

    /// <summary>Kassenbuch einer Barkasse seit ihrem Beginn. Ohne eigene Prüfung des Rechts, auch für die Kassenprüfung.</summary>
    internal async Task<IReadOnlyList<Kassenbuchzeile>> BuchAsync(Guid id, CancellationToken abbruch)
    {
        var bewegungen = await Kassenbuch.BewegungenAsync(db, id, abbruch);
        var buchungen = (await ZeilenAsync(db.Q<Buchung>().Where(b => b.BarkasseId == id), abbruch)).ToDictionary(b => b.Id);
        var zahlungen = await (from z in db.Q<Zahlung>()
                               join f in db.Q<Forderung>() on z.ForderungId equals f.Id
                               where z.BarkasseId == id
                               select new { z.Id, f.Nummer, Gast = f.BestellungId != null, Sponsor = f.OrganisationId != null }).ToDictionaryAsync(z => z.Id, z => ZahlungsDienst.Verwendungszweck(z.Nummer, z.Gast, z.Sponsor), abbruch);
        long bestand = 0;
        return bewegungen.Select((b, i) =>
        {
            bestand += b.BetragCent;
            var text = buchungen.TryGetValue(b.Id, out var z)
                ? $"B{z.Nummer} {z.Wofuer}" + (z.Sphaere is null || z.Text.Length == 0 ? "" : $": {z.Text}") + (z.StornoZu is { } s ? $" (Storno zu B{s})" : "")
                : zahlungen[b.Id];
            return new Kassenbuchzeile(i + 1, b.Tag, text, b.BetragCent, bestand, z);
        }).ToList();
    }

    /// <summary>Hält fest, was gezählt wurde. Eine Differenz wird nicht von selbst gebucht, sondern genannt.</summary>
    /// <param name="kasseId">Barkasse.</param>
    /// <param name="stuecke">Anzahl je Schein oder Münze (Wert in Cent).</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<(long DifferenzCent, NaechsteSchritte Schritte)> KassensturzAsync(Guid kasseId, IReadOnlyDictionary<int, int> stuecke, CancellationToken abbruch = default)
    {
        await FuehrenAsync(kasseId, abbruch);
        var (soll, ist) = await ZaehlenAsync(kasseId, stuecke, abbruch);
        return (ist - soll, NaechsteSchritte.Mit(ist == soll ? $"Die Kasse stimmt: {Geld.Text(ist)}."
                : $"Gezählt {Geld.Text(ist)}, erwartet {Geld.Text(soll)}. Es {(ist > soll ? "sind" : "fehlen")} {Geld.Text(Math.Abs(ist - soll))}{(ist > soll ? " zu viel" : "")}. Bitte klären; bleibt es dabei, unter „Kassendifferenz“ buchen.",
            new Folgeschritt("Barkassen", "/finanzen/kasse", true)));
    }

    /// <summary>Kassensturz; die Rechte prüft der rufende Dienst (Kasse des Vereins oder Abendkasse).</summary>
    internal async Task<(long Soll, long Ist)> ZaehlenAsync(Guid kasseId, IReadOnlyDictionary<int, int> stuecke, CancellationToken abbruch)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var (sturz, ist) = await SturzAsync(kasseId, stuecke, db.NeuerVorgang("Kassensturz", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return (sturz.SollCent, ist);
    }

    /// <summary>Unter der Sperre rufen; speichert nicht.</summary>
    private async Task<(Kassensturz Sturz, long Ist)> SturzAsync(Guid kasseId, IReadOnlyDictionary<int, int> stuecke, Vorgang vorgang, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(stuecke);
        if (stuecke.Any(s => !Kassenzaehlung.Stuecke.Contains(s.Key) || s.Value is < 0 or > 100_000))
        {
            throw new FachlicherFehler("ZAEHLUNG_UNGUELTIG", "Eine Anzahl ist nicht möglich.");
        }

        if (!await db.Q<Barkasse>().AnyAsync(k => k.Id == kasseId && k.BeendetDurchId == null, abbruch))
        {
            throw KasseFehlt();
        }

        var soll = (await Kassenbuch.BewegungenAsync(db, kasseId, abbruch)).Sum(b => b.BetragCent);
        var sturz = new Kassensturz { BarkasseId = kasseId, Tag = Heute, SollCent = soll };
        sturz.Durch(vorgang);
        db.Add(sturz);
        db.AddRange(stuecke.Where(s => s.Value > 0).Select(s => new Kassenzaehlung { KassensturzId = sturz.Id, StueckCent = s.Key, Anzahl = s.Value }));
        return (sturz, stuecke.Sum(s => (long)s.Key * s.Value));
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

            if (wohin.VeranstaltungId is { } v && !await db.Q<Veranstaltung>().AnyAsync(x => x.Id == v, abbruch))
            {
                throw new FachlicherFehler("VERANSTALTUNG_UNBEKANNT", "Diese Veranstaltung gibt es nicht.");
            }
        }

        var b = new Buchung
        {
            Nummer = await db.Q<Buchung>().MaxAsync(x => (int?)x.Nummer, abbruch) + 1 ?? 1, Tag = tag, BetragCent = cent, Text = string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
            BuchungskategorieId = wohin?.KategorieId, EinheitId = wohin?.EinheitId, VeranstaltungId = wohin?.VeranstaltungId, KontoumsatzId = umsatz, BarkasseId = kasse, StornierteBuchungId = storniert,
        };
        b.Durch(vorgang);
        db.Add(b);
        return b;
    }

    /// <summary>Was ein Zahlungsanbieter von einer Auszahlung einbehalten hat; Rechte, Sperre und Speichern beim rufenden Dienst.</summary>
    internal async Task GebuehrBuchenAsync(Kontoumsatz umsatz, long cent, Kontierung wohin, Vorgang vorgang, CancellationToken abbruch) =>
        await BuchenAsync(await Jahresschluss.NachtragAsync(db, umsatz.Buchungstag, Heute, abbruch), -cent, "Gebühr, von der Auszahlung einbehalten", wohin, umsatz.Id, null, null, vorgang, abbruch);

    internal async Task GebuehrAufhebenAsync(Buchung b, Vorgang vorgang, CancellationToken abbruch) =>
        await BuchenAsync(await Jahresschluss.NachtragAsync(db, b.Tag, Heute, abbruch), -b.BetragCent, b.Text, new(b.BuchungskategorieId!.Value, b.EinheitId, b.VeranstaltungId), b.KontoumsatzId, null, b.Id, vorgang, abbruch);

    /// <summary>
    /// Verzicht auf die Erstattung einer Auslage: Ausgabe und Spende in gleicher Höhe am Tag des Verzichts. In einem abgeschlossenen Jahr geht das nicht mehr,
    /// weil die Zuwendung sonst im falschen Jahr stünde.
    /// </summary>
    internal async Task<(Guid Ausgabe, Guid Spende)> OhneGeldflussBuchenAsync(DateOnly tag, long cent, string ausgabetext, string spendentext, Guid ausgabeKategorieId, Guid spendenKategorieId, Guid? einheit, Guid? veranstaltung, Vorgang vorgang, CancellationToken abbruch)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (await Jahresschluss.LetztesAsync(db, abbruch) is { } zu && tag.Year <= zu)
        {
            throw new FachlicherFehler("JAHR_ABGESCHLOSSEN", $"Der Verzicht gehört ins Jahr {tag.Year}, und das ist abgeschlossen. Bitte mit der Steuerberatung klären; die Person kann Auslage oder Abrechnung zurückziehen.");
        }

        var spenden = await db.Q<Buchungskategorie>().Where(k => (k.Id == ausgabeKategorieId || k.Id == spendenKategorieId) && k.FuerSpenden).Select(k => k.Id).ToListAsync(abbruch);
        if (spenden is not [var einzige] || einzige != spendenKategorieId || ausgabeKategorieId == spendenKategorieId)
        {
            throw new FachlicherFehler("KATEGORIE_UNPASSEND", "Bitte für die Ausgabe eine gewöhnliche Kategorie und für die Einnahme eine Kategorie für Spenden wählen.", abhilfe: new("Kategorien", "finanzen/kategorien"));
        }

        var ausgabe = await BuchenAsync(tag, -cent, ausgabetext, new(ausgabeKategorieId, einheit, veranstaltung), null, null, null, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);   // die nächste Nummer zählt weiter
        var spende = await BuchenAsync(tag, cent, spendentext, new(spendenKategorieId, einheit, veranstaltung), null, null, null, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        return (ausgabe.Id, spende.Id);
    }

    /// <summary>
    /// Hebt eine Buchung durch eine Gegenbuchung auf; ein Kontoumsatz ist danach wieder offen. Bei einem Verzicht auf Erstattung fallen Ausgabe und Spende
    /// zusammen weg, sonst bliebe die eine Hälfte ohne die andere stehen.
    /// </summary>
    public async Task<NaechsteSchritte> StornierenAsync(Guid buchungId, string grund, CancellationToken abbruch = default)
    {
        var bereich = await FuehrenAsync(await KasseZuAsync(buchungId, abbruch), abbruch);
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
            if (!bereich.Fuehren)
            {
                throw new FachlicherFehler("SPENDE_ERFASST", "Zu dieser Buchung gibt es eine Spende. Das Storno macht deshalb die Kasse des Vereins.", "Kassenwart/in");
            }

            await SpendenDienst.BeendenAsync(db, spende, vorgang, abbruch);
        }

        if (b.KontoumsatzId is null && b.BarkasseId is null)
        {
            return await VerzichtStornierenAsync(b, tag, vorgang, transaktion, abbruch);
        }

        var neu = await BuchenAsync(tag, -b.BetragCent, b.Text, b.BuchungskategorieId is { } k ? new(k, b.EinheitId, b.VeranstaltungId) : null, b.KontoumsatzId, b.BarkasseId, b.Id,
            vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Buchung B{b.Nummer} ist durch B{neu.Nummer} aufgehoben.", b.KontoumsatzId is null ? new Folgeschritt("Barkassen", "/finanzen/kasse", true)
            : new Folgeschritt("Umsatz neu buchen", "/finanzen/auszug", true));
    }

    private async Task<NaechsteSchritte> VerzichtStornierenAsync(Buchung b, DateOnly tag, Vorgang vorgang, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaktion, CancellationToken abbruch)
    {
        // Die Spende kennt die Auslage, die Auslage ihre Ausgabe; eine gerade beendete Spende steht in der Datenbank noch als gültig.
        var paare = await (from a in db.Q<Auslage>()
                           join s in db.Q<Spende>() on (Guid?)a.Id equals s.AuslageId
                           where s.BeendetDurchId == null && a.BuchungId != null && (a.BuchungId == b.Id || s.BuchungId == b.Id)
                           select new { Ausgabe = a.BuchungId!.Value, Spende = s }).ToListAsync(abbruch);
        if (paare.Count == 0)
        {
            // Ein Verzicht auf Vergütung hat je Abteilung ein Paar, alle zusammen gehen zurück
            var abrechnung = await db.Q<Spende>().Where(s => s.BeendetDurchId == null && (s.AusgabeBuchungId == b.Id || s.BuchungId == b.Id)).Select(s => s.VerguetungsabrechnungId).FirstAsync(abbruch);
            paare = await db.Q<Spende>().Where(s => s.BeendetDurchId == null && s.VerguetungsabrechnungId == abrechnung).Select(s => new { Ausgabe = s.AusgabeBuchungId!.Value, Spende = s }).ToListAsync(abbruch);
        }

        foreach (var s in paare.Select(p => p.Spende).Where(s => !s.Beendet))
        {
            await SpendenDienst.BeendenAsync(db, s, vorgang, abbruch);
        }

        var betroffen = paare.SelectMany(p => new[] { p.Ausgabe, p.Spende.BuchungId }).ToList();
        var nummern = new List<(int Alt, int Neu)>();
        foreach (var x in await db.Q<Buchung>().AsNoTracking().Where(x => betroffen.Contains(x.Id)).OrderBy(x => x.Nummer).ToListAsync(abbruch))
        {
            nummern.Add((x.Nummer, (await BuchenAsync(tag, -x.BetragCent, x.Text, new(x.BuchungskategorieId!.Value, x.EinheitId, x.VeranstaltungId), null, null, x.Id, vorgang, abbruch)).Nummer));
            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Ausgabe und Spende gehören zusammen: {string.Join(" und ", nummern.Select(n => $"B{n.Alt} ist durch B{n.Neu}"))} aufgehoben. Der Verzicht ist wieder offen.",
            new Folgeschritt("Verzicht neu buchen", "/finanzen/verguetung/auszahlung#verzichte", true));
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
        var veranstaltungIds = liste.Select(x => x.Buchung.VeranstaltungId).OfType<Guid>().Distinct().ToList();
        var veranstaltungen = (await Veranstaltungsbezug.LadenAsync(db, db.Q<Veranstaltung>().Where(v => veranstaltungIds.Contains(v.Id)), abbruch)).ToDictionary(v => v.Id, v => v.Text);
        return liste.Select(x =>
        {
            var b = x.Buchung;
            return new Buchungszeile(b.Id, b.Nummer, b.Tag, b.BetragCent, x.Kategorie ?? (b.BetragCent < 0 ? $"Bargeld vom Konto in „{x.Kasse}“" : $"Bargeld aus „{x.Kasse}“ aufs Konto"), x.Sphaere,
                b.EinheitId is { } e ? (namen[e].FirstOrDefault(n => n.GiltAm(b.Tag)) ?? namen[e].First()).Name : null,
                b.Text ?? string.Join(": ", new[] { x.Gegenname, x.Verwendungszweck }.Where(t => !string.IsNullOrWhiteSpace(t))),
                b.KontoumsatzId is null ? x.Kasse ?? Buchungszeile.OhneGeldfluss : "Konto", x.StornoZu, x.Storniert, x.StornoZu is null ? null : x.Grund, belege[b.Id].ToList(), b.VeranstaltungId is { } v ? veranstaltungen[v] : null);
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

    public Task<NaechsteSchritte> BelegHinzufuegenAsync(Guid buchungId, string dateiname, byte[] inhalt, CancellationToken abbruch = default) =>
        BelegeHinzufuegenAsync(buchungId, [new(dateiname, inhalt)], abbruch);

    public async Task<NaechsteSchritte> BelegeHinzufuegenAsync(Guid buchungId, IReadOnlyList<Belegdatei> belege, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(belege);
        if (belege.Count == 0)
        {
            throw new FachlicherFehler("ANGABE_FEHLT", "Bitte einen Beleg wählen.");
        }

        await FuehrenAsync(await KasseZuAsync(buchungId, abbruch), abbruch);
        var nummer = await db.Q<Buchung>().Where(b => b.Id == buchungId).Select(b => (int?)b.Nummer).FirstOrDefaultAsync(abbruch) ?? throw BuchungFehlt();
        BelegeAnhaengen(buchungId, belege, db.NeuerVorgang("Beleg abgelegt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Beleg liegt bei Buchung B{nummer}.", new Folgeschritt("Buchungen", "/finanzen/buchungen", true));
    }

    private void BelegeAnhaengen(Guid buchungId, IReadOnlyList<Belegdatei> dateien, Vorgang vorgang)
    {
        foreach (var d in Belegpruefung.Pruefen(dateien))
        {
            var beleg = new Buchungsbeleg { BuchungId = buchungId, Dateiname = d.Dateiname, Format = Dateiformate.Erkennen(d.Inhalt)!.Value, Inhalt = d.Inhalt };
            beleg.Durch(vorgang);
            db.Add(beleg);
        }
    }

    public async Task<Buchungsbeleg> BelegAsync(Guid belegId, CancellationToken abbruch = default)
    {
        var buchung = await (from x in Belege(db)
                             join b in db.Q<Buchung>() on x.BuchungId equals b.Id
                             where x.Id == belegId
                             select new { b.Tag.Year, Einheit = b.KontoumsatzId != null ? null : db.Q<Barkasse>().Where(k => k.Id == b.BarkasseId).Select(k => k.EinheitId).FirstOrDefault() })
            .FirstOrDefaultAsync(abbruch) ?? throw new FachlicherFehler("BELEG_UNBEKANNT", "Diesen Beleg gibt es nicht.");
        if (!(await Kassenrechte.BereichAsync(db, ausfuehrung, Heute, abbruch)).Fuehrt(buchung.Einheit))
        {
            await JahrLesenAsync(buchung.Year, belegId, abbruch);
        }

        return await db.Q<Buchungsbeleg>().AsNoTracking().SingleAsync(b => b.Id == belegId, abbruch);
    }

    // ---- Jahr ----

    /// <summary>Kalenderjahr, gerechnet nach dem Tag des Geldflusses. Gezahlte Beiträge zählen zum ideellen Bereich, Startgelder zum Zweckbetrieb (⚑ prüfen).</summary>
    public async Task<Jahresuebersicht> JahrAsync(int jahr, CancellationToken abbruch = default)
    {
        var (von, bis) = Jahr(jahr);
        await JahrLesenAsync(jahr, null, abbruch);
        var bereiche = await db.Q<Buchungskategorie>().AsNoTracking().ToDictionaryAsync(k => k.Id, abbruch);
        var zeilen = (await Geldfluss.LadenAsync(db, von, bis, abbruch))
            .GroupBy(g => g.Quelle is { } q ? (Sphaere: q.Bereich(), Name: Anzeige.Text(q)) : (bereiche[g.KategorieId!.Value].Sphaere, bereiche[g.KategorieId.Value].Name))
            .Select(g => new Jahreszeile(g.Key.Sphaere, g.Key.Name, g.Where(b => b.Einnahme).Sum(b => b.BetragCent), g.Where(b => !b.Einnahme).Sum(b => b.BetragCent))).ToList();
        var zahlungen = db.Q<Zahlung>().Where(z => z.Buchungstag >= von && z.Buchungstag < bis);
        var offen = (await KontoauszugDienst.OffeneAsync(db, null, abbruch)).Count(o => o.Umsatz.Buchungstag >= von && o.Umsatz.Buchungstag < bis);
        // Gelöste Zuordnungen hinterlassen ein Paar aus Zahlung und Gegenzahlung; das fehlt nicht auf dem Konto.
        var ohneUmsatz = await zahlungen.Where(z => (z.Art == Zahlungsart.Ueberweisung || z.Art == Zahlungsart.Lastschrift)
                                                    && !db.Q<Umsatzzuordnung>().Any(x => x.ZahlungId == z.Id && x.BeendetDurchId == null))
            .GroupBy(z => z.ForderungId).CountAsync(g => g.Sum(z => z.BetragCent) != 0, abbruch);
        var ohneBeleg = await db.Q<Buchung>().CountAsync(b => b.Tag >= von && b.Tag < bis && b.BuchungskategorieId != null && b.BetragCent < 0 && b.StornierteBuchungId == null
                                                              && !db.Q<Buchung>().Any(x => x.StornierteBuchungId == b.Id) && !Belege(db).Any(x => x.BuchungId == b.Id), abbruch);
        var unterwegs = await GeldtransitDienst.Zahlungen(db).Where(z => z.Buchungstag < bis && !db.Q<Umsatzzuordnung>().Any(x => x.ZahlungId == z.Id && x.BeendetDurchId == null
                                                                                                        && db.Q<Kontoumsatz>().Any(u => u.Id == x.KontoumsatzId && u.Buchungstag < bis)))
            .SumAsync(z => z.BetragCent, abbruch);
        return new(jahr, zeilen.OrderBy(z => z.Sphaere).ThenByDescending(z => z.EinnahmenCent).ThenBy(z => z.AusgabenCent).ToList(), offen, ohneUmsatz, ohneBeleg, unterwegs);
    }

    private static (DateOnly Von, DateOnly Bis) Jahr(int jahr) => jahr is < 2000 or > 2200
        ? throw new FachlicherFehler("JAHR_UNGUELTIG", "Dieses Jahr gibt es hier nicht.") : (new(jahr, 1, 1), new(jahr + 1, 1, 1));

    private static NaechsteSchritte Gebucht(Buchung b, int belege = 0, Guid? kasse = null) => belege > 0
        ? NaechsteSchritte.Mit($"Gebucht als B{b.Nummer}: {Geld.Text(b.BetragCent)}, mit {(belege == 1 ? "Beleg" : $"{belege} Belegen")}.")
        : NaechsteSchritte.Mit($"Gebucht als B{b.Nummer}: {Geld.Text(b.BetragCent)}.", new Folgeschritt("Beleg ablegen", kasse is { } k ? $"/finanzen/kasse?kasse={k}" : "/finanzen/buchungen", true));

    private static string Pflicht(string? text, string sonst) => string.IsNullOrWhiteSpace(text) ? throw new FachlicherFehler("ANGABE_FEHLT", sonst)
        : text.Trim() is { Length: <= 400 } t ? t : throw new FachlicherFehler("ZU_LANG", "Der Text ist zu lang (höchstens 400 Zeichen).");

    private static FachlicherFehler KategorieFehlt() => new("KATEGORIE_UNBEKANNT", "Diese Kategorie gibt es nicht (mehr).", abhilfe: new("Kategorien", "finanzen/kategorien"));

    private static FachlicherFehler KasseFehlt() => new("KASSE_UNBEKANNT", "Diese Barkasse gibt es nicht (mehr).");

    private static FachlicherFehler BuchungFehlt() => new("BUCHUNG_UNBEKANNT", "Diese Buchung gibt es nicht.");
}
