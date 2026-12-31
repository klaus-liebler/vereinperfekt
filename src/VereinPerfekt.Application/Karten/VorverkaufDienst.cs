using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Karten;

/// <param name="NichtAbgerechnetCent">Verkauft, aber noch nicht abgerechnet; das Geld liegt bei der Stelle.</param>
/// <param name="OffenCent">Abgerechnet, aber noch nicht bezahlt.</param>
public sealed record Stellenzeile(Guid Id, string Name, int Kontingent, int Verkauft, long NichtAbgerechnetCent, long OffenCent);

/// <summary>Karten, die eine Stelle in einem Zug verkauft hat.</summary>
/// <param name="Id">Kennung des Verkaufs, zum Drucken und Stornieren.</param>
public sealed record Stellenverkauf(Guid Id, DateTimeOffset Wann, IReadOnlyList<Kartenzeile> Karten, Freigabe Stornieren)
{
    public long Cent => Karten.Sum(k => (long)k.BetragCent);
}

/// <summary>Seite der Vorverkaufsstelle.</summary>
/// <param name="Frei">So viele darf sie jetzt noch verkaufen.</param>
/// <param name="Rechnungen">Abgerechnetes, das noch zu bezahlen ist.</param>
public sealed record Vorverkauf(string Stelle, string Verein, string Name, DateOnly Datum, TimeOnly Beginn, string Ort, string? Barrierefreiheit, Freigabe Offen, Saalplanansicht? Plan, IReadOnlySet<Guid> Belegt, IReadOnlyList<Kartenpreis> Preise,
    int Frei, IReadOnlyList<Stellenverkauf> Verkaeufe, long NichtAbgerechnetCent, IReadOnlyList<(OffeneForderung Forderung, Ueberweisungsangaben? Ueberweisung)> Rechnungen);

/// <summary>
/// Vorverkaufsstellen (FA-2513): Ein Laden verkauft Karten über einen eigenen Link, ohne Konto und ohne Namen der Gäste. Die Karten gelten sofort. Das
/// Geld nimmt der Laden ein; die Leitung rechnet ab, wann sie will, und fordert dann alles seit der letzten Abrechnung auf einmal.
/// </summary>
public sealed class VorverkaufDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, KartenDienst karten, KartenkaufDienst kauf, ZahlungsDienst zahlungen)
{
    /// <summary>So lange hat die Stelle nach der Abrechnung Zeit.</summary>
    public const int ZahlungszielTage = 14;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Leitung ----

    private async Task<(Vorverkaufsstelle Stelle, Kartenverkauf Verkauf, string Name)> ZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var s = await db.Q<Vorverkaufsstelle>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("STELLE_UNBEKANNT", "Diese Vorverkaufsstelle gibt es nicht (mehr).");
        return (s, (await karten.ZumLeitenAsync(s.KartenverkaufId, abbruch)).Verkauf, await NameAsync(s, abbruch));
    }

    private Task<string> NameAsync(Vorverkaufsstelle s, CancellationToken abbruch) => db.Q<Organisation>().Where(o => o.Id == s.OrganisationId).Select(o => o.Name).SingleAsync(abbruch);

    private static Folgeschritt Zurueck(Guid verkauf) => new("Zum Kartenverkauf", KartenDienst.Pfad(verkauf), true);

    public async Task<IReadOnlyList<Stellenzeile>> ListeAsync(Guid verkaufId, CancellationToken abbruch = default)
    {
        await karten.ZumLeitenAsync(verkaufId, abbruch);
        var liste = new List<Stellenzeile>();
        foreach (var s in await db.Q<Vorverkaufsstelle>().AsNoTracking().Where(s => s.KartenverkaufId == verkaufId && s.BeendetDurchId == null).ToListAsync(abbruch))
        {
            var bestellungen = await Bestellungen(s.Id).Select(b => b.Id).ToListAsync(abbruch);
            liste.Add(new(s.Id, await NameAsync(s, abbruch), s.Kontingent, await VerkauftAsync(s.Id, abbruch), await NichtAbgerechnetAsync(s.Id, abbruch),
                (await Bestellgeld.StandAsync(db, bestellungen, abbruch)).Values.Sum(g => Math.Max(0, g.OffenCent))));
        }

        return liste.OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList();
    }

    private IQueryable<Bestellung> Bestellungen(Guid stelle) => db.Q<Bestellung>().Where(b => b.VorverkaufsstelleId == stelle);

    /// <summary>Die Bestellung, in der gerade gesammelt wird: gefordert ist noch nichts.</summary>
    private Task<Bestellung?> OffeneAsync(Guid stelle, CancellationToken abbruch) =>
        Bestellungen(stelle).FirstOrDefaultAsync(b => !db.Q<Forderung>().Any(f => f.BestellungId == b.Id), abbruch);

    private Task<int> VerkauftAsync(Guid stelle, CancellationToken abbruch) =>
        db.Q<Karte>().CountAsync(k => k.BeendetDurchId == null && Bestellungen(stelle).Any(b => b.Id == k.BestellungId), abbruch);

    private async Task<long> NichtAbgerechnetAsync(Guid stelle, CancellationToken abbruch) =>
        await OffeneAsync(stelle, abbruch) is not { } b ? 0
            : await (from k in db.Q<Karte>() join p in db.Q<Kartenpreis>() on k.KartenpreisId equals p.Id where k.BestellungId == b.Id && k.BeendetDurchId == null select (long)p.BetragCent).SumAsync(abbruch);

    /// <returns>Code des Links; er wird nur jetzt gezeigt.</returns>
    public async Task<Ergebnis<string>> AnlegenAsync(Guid verkaufId, string? name, int kontingent, CancellationToken abbruch = default)
    {
        var bezeichnung = VersammlungsDienst.Kurz(name, "Bitte den Namen des Ladens angeben");
        KontingentPruefen(kontingent);
        db.NeuBeginnen();
        var (k, _) = await karten.ZumLeitenAsync(verkaufId, abbruch);
        var vorgang = db.NeuerVorgang("Vorverkaufsstelle eingerichtet", ausfuehrung, zeit);
        var o = await OrganisationsDienst.FindenOderAnlegenAsync(db, bezeichnung, vorgang, abbruch);
        if (await db.Q<Vorverkaufsstelle>().AnyAsync(s => s.KartenverkaufId == verkaufId && s.OrganisationId == o.Id && s.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("STELLE_DOPPELT", $"„{o.Name}“ verkauft für diese Veranstaltung schon. Bitte dort das Kontingent ändern oder einen neuen Link erstellen.");
        }

        var stelle = new Vorverkaufsstelle { KartenverkaufId = k.Id, OrganisationId = o.Id, Kontingent = kontingent };
        stelle.AngelegtVon(vorgang);
        db.Add(stelle);
        var code = Link(stelle, vorgang);
        await db.SaveChangesAsync(abbruch);
        return new(code, NaechsteSchritte.Mit($"„{o.Name}“ kann jetzt verkaufen. Bitte den Link weitergeben, er wird nur jetzt gezeigt.", Zurueck(verkaufId)));
    }

    private static void KontingentPruefen(int kontingent)
    {
        if (kontingent is < 1 or > 10_000)
        {
            throw new FachlicherFehler("KONTINGENT", "Bitte angeben, wie viele Karten die Stelle höchstens verkaufen darf (1 bis 10.000).");
        }
    }

    private string Link(Vorverkaufsstelle s, Vorgang vorgang)
    {
        var code = Zugangslink.LangerCode();
        var link = new Zugangslink { Art = Zugangslinkart.Vorverkauf, VorverkaufsstelleId = s.Id, CodeHash = Zugangslink.Hash(code) };
        link.AngelegtVon(vorgang);
        db.Add(link);
        return code;
    }

    private async Task LinksBeendenAsync(Guid stelle, Vorgang vorgang, CancellationToken abbruch) =>
        (await db.Q<Zugangslink>().Where(z => z.VorverkaufsstelleId == stelle && z.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(z => z.BeendetVon(vorgang));

    /// <summary>Neuer Link, der alte gilt nicht mehr.</summary>
    public async Task<Ergebnis<string>> NeuerLinkAsync(Guid stelleId, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var (s, k, name) = await ZumLeitenAsync(stelleId, abbruch);
        var vorgang = db.NeuerVorgang("Link der Vorverkaufsstelle erneuert", ausfuehrung, zeit);
        await LinksBeendenAsync(s.Id, vorgang, abbruch);
        var code = Link(s, vorgang);
        await db.SaveChangesAsync(abbruch);
        return new(code, NaechsteSchritte.Mit($"Neuer Link für „{name}“. Der alte gilt nicht mehr.", Zurueck(k.Id)));
    }

    public async Task<NaechsteSchritte> KontingentAsync(Guid stelleId, int kontingent, CancellationToken abbruch = default)
    {
        KontingentPruefen(kontingent);
        db.NeuBeginnen();
        var (s, k, name) = await ZumLeitenAsync(stelleId, abbruch);
        s.Kontingent = kontingent;
        s.GeaendertVon(db.NeuerVorgang("Kontingent geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{name}“ darf jetzt höchstens {kontingent} Karten verkaufen.", Zurueck(k.Id));
    }

    /// <summary>Beendet den Verkauf dort. Vorher muss abgerechnet sein; die Karten gelten weiter.</summary>
    public async Task<NaechsteSchritte> BeendenAsync(Guid stelleId, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var (s, k, name) = await ZumLeitenAsync(stelleId, abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(k.Id), abbruch);
        if (await NichtAbgerechnetAsync(s.Id, abbruch) is > 0 and var cent)
        {
            throw new FachlicherFehler("NICHT_ABGERECHNET", $"„{name}“ hat noch {Geld.Text(cent)} für den Verein. Bitte zuerst abrechnen.");
        }

        var vorgang = db.NeuerVorgang("Vorverkaufsstelle beendet", ausfuehrung, zeit);
        await LinksBeendenAsync(s.Id, vorgang, abbruch);
        s.BeendetVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"„{name}“ verkauft nicht mehr. Die verkauften Karten gelten weiter.", Zurueck(k.Id));
    }

    /// <summary>Fordert von der Stelle alles seit der letzten Abrechnung. Danach sammelt sie in einer neuen Bestellung weiter.</summary>
    /// <param name="stelleId">Stelle.</param>
    /// <param name="bar">Das Geld ist gerade bar übergeben worden und kommt in die Barkasse des Verkaufs; sonst überweist die Stelle.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> AbrechnenAsync(Guid stelleId, bool bar, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var (s, k, name) = await ZumLeitenAsync(stelleId, abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(k.Id), abbruch);
        if (await OffeneAsync(s.Id, abbruch) is not { } b || await NichtAbgerechnetAsync(s.Id, abbruch) == 0)
        {
            throw new FachlicherFehler("NICHTS_ABZURECHNEN", $"„{name}“ hat seit der letzten Abrechnung nichts verkauft.");
        }

        var vorgang = db.NeuerVorgang("Vorverkauf abgerechnet", ausfuehrung, zeit);
        var zeilen = await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.BestellungId == b.Id && x.BeendetDurchId == null), abbruch);
        var (cent, forderung) = await BestellDienst.FordernAsync(db, vorgang, b.Id, bar ? Heute : Heute.AddDays(ZahlungszielTage), zeilen.Select(z => Kartenbestand.Position(z.Id, z.BetragCent)), abbruch);
        await db.SaveChangesAsync(abbruch);
        if (bar)
        {
            await Bestellgeld.KassierenAsync(db, [forderung!.Value], new(Zahlungsart.Bar, k.BarkasseId), Heute, vorgang, abbruch);
            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzahl(zeilen.Count)} abgerechnet: {Geld.Text(cent)}. {(bar ? "Das Geld steht in der Barkasse." : "Die Stelle sieht auf ihrer Seite, wohin sie überweist; der Eingang wird im Kontoauszug erkannt.")}", Zurueck(k.Id));
    }

    private static string Anzahl(int n) => n == 1 ? "1 Karte" : $"{n} Karten";

    // ---- Stelle ----

    private static FachlicherFehler LinkUngueltig() => new("LINK_UNGUELTIG", "Dieser Link gilt nicht (mehr). Bitte beim Verein nach dem neuen fragen.");

    private async Task<(Guid Link, Vorverkaufsstelle Stelle, Kartenverkauf Verkauf, Veranstaltung Veranstaltung)?> ZugangAsync(string? code, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return null;
        }

        var hash = Zugangslink.Hash(code);
        if (await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(z => z.CodeHash == hash && z.Art == Zugangslinkart.Vorverkauf && z.BeendetDurchId == null, abbruch) is not { } link)
        {
            return null;
        }

        var s = await db.Q<Vorverkaufsstelle>().SingleAsync(x => x.Id == link.VorverkaufsstelleId, abbruch);
        if (!await db.Q<Kartenverkauf>().AnyAsync(k => k.Id == s.KartenverkaufId && k.BeendetDurchId == null, abbruch))
        {
            return null;
        }

        var (verkauf, v) = await Kartenbestand.LadenAsync(db, s.KartenverkaufId, abbruch);
        return (link.Id, s, verkauf, v);
    }

    public async Task<Vorverkauf?> AnsichtAsync(string code, CancellationToken abbruch = default)
    {
        if (await ZugangAsync(code, abbruch) is not { } z)
        {
            return null;
        }

        var (s, k, v) = (z.Stelle, z.Verkauf, z.Veranstaltung);
        var plan = k.SaalplanId is { } p ? await SaalplanDienst.LadenAsync(db, p, abbruch) : null;
        var rechnungen = new List<(OffeneForderung, Ueberweisungsangaben?)>();
        foreach (var b in await Bestellungen(s.Id).Where(b => db.Q<Forderung>().Any(f => f.BestellungId == b.Id)).Select(b => b.Id).ToListAsync(abbruch))
        {
            rechnungen.AddRange((await zahlungen.BestellungAsync(b, abbruch)).Where(f => f.Forderung.OffenCent > 0));
        }

        return new(await NameAsync(s, abbruch), await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch), k.Bezeichnung, v.Tag(k), k.Beginn, v.OrtVon(k), v.Barrierefreiheit, kauf.Offen(k, v), plan, await KartenkaufDienst.BelegtAsync(db, k.Id, abbruch),
            (await Kartenbestand.PreiseAsync(db, k.Id, abbruch)).Where(x => x.Art != Kartenart.Freikarte).ToList(),
            Math.Max(0, Math.Min(s.Kontingent - await VerkauftAsync(s.Id, abbruch), (await KartenDienst.StandAsync(db, k, abbruch)).Frei)), await VerkaeufeAsync(s, k, v, abbruch), await NichtAbgerechnetAsync(s.Id, abbruch), rechnungen);
    }

    /// <summary>Verkäufe seit der letzten Abrechnung, jüngste zuerst.</summary>
    private async Task<IReadOnlyList<Stellenverkauf>> VerkaeufeAsync(Vorverkaufsstelle s, Kartenverkauf k, Veranstaltung v, CancellationToken abbruch)
    {
        if (await OffeneAsync(s.Id, abbruch) is not { } b)
        {
            return [];
        }

        var verkauft = await db.Q<Karte>().Where(x => x.BestellungId == b.Id && x.BeendetDurchId == null).Select(x => new { x.Id, x.AngelegtDurchId, x.AngelegtDurch.Zeitpunkt }).ToListAsync(abbruch);
        var zeilen = (await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.BestellungId == b.Id && x.BeendetDurchId == null), abbruch)).ToDictionary(x => x.Id);
        return verkauft.GroupBy(x => (x.AngelegtDurchId, x.Zeitpunkt)).OrderByDescending(g => g.Key.Zeitpunkt)
            .Select(g => (g.Key, Karten: g.Select(x => zeilen[x.Id]).ToList())).Select(g => new Stellenverkauf(g.Key.AngelegtDurchId, g.Key.Zeitpunkt, g.Karten, StornierenDarf(g.Karten, k, v))).ToList();
    }

    private Freigabe StornierenDarf(IReadOnlyList<Kartenzeile> zeilen, Kartenverkauf k, Veranstaltung v) =>
        zeilen.Any(x => x.Entwertet) || zeit.GetUtcNow() >= Kartenbestand.Beginn(k, v) ? Freigabe.Nein("SCHON_BEGONNEN", "Die Veranstaltung hat schon begonnen. Bitte beim Verein melden.") : Freigabe.Ja;

    /// <summary>Verkauft Karten; sie gelten sofort.</summary>
    /// <returns>Kennung des Verkaufs, zum Drucken.</returns>
    public async Task<Ergebnis<Guid>> VerkaufenAsync(string code, IReadOnlyList<Kartenwunsch> wuensche, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(wuensche);
        db.NeuBeginnen();
        var z = await ZugangAsync(code, abbruch) ?? throw LinkUngueltig();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(z.Verkauf.Id), abbruch);
        kauf.Offen(z.Verkauf, z.Veranstaltung).Sicherstellen();
        if (wuensche.Count is 0 or > Kartenregeln.HoechstensJeBestellung)
        {
            throw new FachlicherFehler("ANZAHL", $"Bitte 1 bis {Kartenregeln.HoechstensJeBestellung} Karten auswählen.");
        }

        if (z.Stelle.Kontingent - await VerkauftAsync(z.Stelle.Id, abbruch) is var rest && rest < wuensche.Count)
        {
            throw new FachlicherFehler("KONTINGENT_LEER", rest <= 0 ? "Ihr Kontingent ist verkauft. Bitte beim Verein nach mehr fragen." : $"Ihr Kontingent reicht nur noch für {Anzahl(rest)}.");
        }

        var vorgang = Vorgang.Neu("Karten im Vorverkauf verkauft", zeit.GetUtcNow(), Kanal.Zugangslink, zugangslink: z.Link);
        db.Add(vorgang);
        if (await OffeneAsync(z.Stelle.Id, abbruch) is not { } b)
        {
            b = new Bestellung { Name = await NameAsync(z.Stelle, abbruch), Zahlweg = Zahlweg.Ueberweisung, VorverkaufsstelleId = z.Stelle.Id };
            b.AngelegtVon(vorgang);
            db.Add(b);
        }

        var (positionen, neue) = await Kartenbestand.HaltenAsync(db, vorgang, b.Id, z.Verkauf, wuensche, gast: true, abbruch);
        Kartenbestand.Ausstellen(vorgang, neue);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new(vorgang.Id, NaechsteSchritte.Mit($"{Anzahl(neue.Count)} verkauft. Bitte {Geld.Text(positionen.Sum(p => (long)p.BetragCent))} kassieren und die Karten ausdrucken."));
    }

    /// <summary>Nimmt einen Verkauf zurück, solange er nicht abgerechnet ist; das Geld gibt die Stelle selbst zurück.</summary>
    public async Task<NaechsteSchritte> StornierenAsync(string code, Guid verkaufId, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        var z = await ZugangAsync(code, abbruch) ?? throw LinkUngueltig();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(z.Verkauf.Id), abbruch);
        var verkauf = (await VerkaeufeAsync(z.Stelle, z.Verkauf, z.Veranstaltung, abbruch)).FirstOrDefault(x => x.Id == verkaufId)
            ?? throw new FachlicherFehler("VERKAUF_UNBEKANNT", "Dieser Verkauf ist schon abgerechnet oder storniert. Bitte beim Verein melden.");
        verkauf.Stornieren.Sicherstellen();
        var ids = verkauf.Karten.Select(k => k.Id).ToList();
        var vorgang = Vorgang.Neu("Karten im Vorverkauf storniert", zeit.GetUtcNow(), Kanal.Zugangslink, zugangslink: z.Link);
        db.Add(vorgang);
        (await db.Q<Karte>().Where(k => ids.Contains(k.Id)).ToListAsync(abbruch)).ForEach(k => k.BeendetVon(vorgang));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Anzahl(ids.Count)} storniert. Bitte {Geld.Text(verkauf.Cent)} zurückgeben und die Ausdrucke einbehalten.");
    }

    /// <summary>Karten eines Verkaufs zum Ausdrucken.</summary>
    public async Task<byte[]> PdfAsync(string code, Guid verkaufId, CancellationToken abbruch = default)
    {
        var z = await ZugangAsync(code, abbruch) ?? throw LinkUngueltig();
        return await kauf.PdfAsync(z.Verkauf, z.Veranstaltung, db.Q<Karte>().Where(k => k.AngelegtDurchId == verkaufId && Bestellungen(z.Stelle.Id).Any(b => b.Id == k.BestellungId)), abbruch);
    }
}
