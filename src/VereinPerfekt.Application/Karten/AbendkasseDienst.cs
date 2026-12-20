using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Karten;

/// <summary>Was die Abendkasse braucht.</summary>
/// <param name="Barkasse">Leer = nur Kartenzahlung.</param>
/// <param name="Offene">Reservierungen und unbezahlte Bestellungen.</param>
/// <param name="BarCent">Heute an dieser Kasse für diesen Verkauf eingenommen, abzüglich Rückgaben.</param>
public sealed record Abendkasse(Guid Id, string Name, DateOnly Datum, TimeOnly Beginn, (Guid Id, string Name)? Barkasse, Saalplanansicht? Plan, IReadOnlySet<Guid> Belegt, IReadOnlyList<Kartenpreis> Preise, Verkaufsstand Stand,
    IReadOnlyList<Bestellzeile> Offene, long BarCent, long KarteCent);

/// <param name="Zahlart">Bar oder Karte; leer = nur reservieren.</param>
/// <param name="GegebenCent">Was die Person gegeben hat; daraus rechnet die Kasse das Rückgeld.</param>
public sealed record Kassenverkauf(IReadOnlyList<Kartenwunsch> Karten, Zahlungsart? Zahlart, string? Name = null, string? Mail = null, int? GegebenCent = null);

/// <param name="RueckgeldCent">Leer ohne Angabe des gegebenen Betrags.</param>
public sealed record Kassenbon(Guid BestellungId, long SummeCent, long? RueckgeldCent, IReadOnlyList<Kartenzeile> Karten, string Meldung);

/// <summary>
/// Verkauf vor Ort (UC-1504, UC-1506): sofort bezahlte Karten, Einlösen von Reservierungen, Rückgabe und Tagesabschluss. Das dürfen Leitung und Kasse,
/// am Tag ihrer Schicht auch Helfende mit der Einweisung „Kasse“. Jeder Verkauf ist eine Zahlung zu einer Forderung wie jede andere. Ob die
/// Kassensicherungsverordnung eine TSE verlangt, hängt von Umsatz und Einsatz ab (⚑ prüfen).
/// </summary>
public sealed class AbendkasseDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen, KartenkaufDienst kauf, BuchhaltungsDienst buchhaltung)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private async Task<(Kartenverkauf Verkauf, Veranstaltung Veranstaltung)> ZurKasseAsync(Guid id, CancellationToken abbruch)
    {
        var (k, v) = await Kartenbestand.LadenAsync(db, id, abbruch);
        if (!(await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt && !(await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt && !await HatSchichtAsync(v, abbruch))
        {
            throw new FachlicherFehler("KEINE_KASSENSCHICHT", "Die Abendkasse öffnen Leitung und Kasse, und Helfende am Tag ihrer Schicht mit Einweisung Kasse.", "Veranstaltungsleitung");
        }

        return (k, v);
    }

    private async Task<bool> HatSchichtAsync(Veranstaltung v, CancellationToken abbruch)
    {
        if (ausfuehrung.PersonId is not { } ich)
        {
            return false;
        }

        var schichten = await db.Q<Schicht>().Where(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null && s.Qualifikation == Helferqualifikation.Kasse
                                                         && db.Q<Schichtzusage>().Any(z => z.SchichtId == s.Id && z.PersonId == ich && z.BeendetDurchId == null)).ToListAsync(abbruch);
        return schichten.Any(s => v.Datum.AddDays(s.Tagversatz) == Heute || (s.Ende <= s.Beginn && v.Datum.AddDays(s.Tagversatz + 1) == Heute));
    }

    /// <summary>Ob die angemeldete Person diese Kasse öffnen darf; für Knöpfe und Menüs.</summary>
    public async Task<bool> DarfAsync(Guid id, CancellationToken abbruch = default)
    {
        try
        {
            await ZurKasseAsync(id, abbruch);
            return true;
        }
        catch (FachlicherFehler)
        {
            return false;
        }
    }

    public async Task<Abendkasse> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var (k, v) = await ZurKasseAsync(id, abbruch);
        var kasse = k.BarkasseId is { } b ? await db.Q<Barkasse>().Where(x => x.Id == b && x.BeendetDurchId == null).Select(x => new { x.Id, x.Name }).FirstOrDefaultAsync(abbruch) : null;
        var heute = await KartenDienst.Zahlungen(db, id).Where(z => z.Buchungstag == Heute && (z.Art == Zahlungsart.Bar || z.Art == Zahlungsart.Karte)).GroupBy(z => z.Art).Select(g => new { g.Key, Cent = g.Sum(z => z.BetragCent) })
            .ToDictionaryAsync(g => g.Key, g => g.Cent, abbruch);
        return new(id, k.Bezeichnung, v.Datum, k.Beginn, kasse is null ? null : (kasse.Id, kasse.Name), k.SaalplanId is { } p ? await SaalplanDienst.LadenAsync(db, p, abbruch) : null,
            await KartenkaufDienst.BelegtAsync(db, id, abbruch), await Kartenbestand.PreiseAsync(db, id, abbruch), await KartenDienst.StandAsync(db, k, abbruch),
            (await KartenDienst.BestellungenAsync(db, k, v, abbruch)).Where(z => z.OffenCent > 0).OrderBy(z => z.Name, StringComparer.CurrentCulture).ToList(),
            heute.GetValueOrDefault(Zahlungsart.Bar), heute.GetValueOrDefault(Zahlungsart.Karte));
    }

    /// <summary>Verkauft oder reserviert am Tresen.</summary>
    public async Task<Kassenbon> VerkaufenAsync(Guid id, Kassenverkauf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var mail = VersammlungsDienst.Leer(e.Mail)?.ToLowerInvariant();
        if (mail is not null && !BestellDienst.MailGueltig(mail))
        {
            throw new FachlicherFehler("MAIL", "Bitte die E-Mail-Adresse prüfen oder weglassen.");
        }

        if (e.Karten.Count is 0 or > Kartenregeln.HoechstensJeVerkauf)
        {
            throw new FachlicherFehler("ANZAHL", $"Bitte 1 bis {Kartenregeln.HoechstensJeVerkauf} Karten auswählen.");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(id), abbruch);
        var (k, v) = await ZurKasseAsync(id, abbruch);
        if (v.Beendet || v.Datum < Heute)
        {
            throw new FachlicherFehler("VORBEI", v.Beendet ? "Die Veranstaltung ist abgesagt." : "Die Veranstaltung ist vorbei.");
        }

        var name = VersammlungsDienst.Leer(e.Name) is null ? null : VersammlungsDienst.Kurz(e.Name, "Bitte den Namen kürzer angeben");
        if (e.Zahlart is null && (name is null || zeit.GetUtcNow() >= Kartenbestand.Beginn(k, v).AddMinutes(-k.AbholungMinuten)))
        {
            throw new FachlicherFehler("RESERVIEREN", name is null ? "Für eine Reservierung bitte den Namen angeben, unter dem abgeholt wird." : "So kurz vor Beginn geht keine Reservierung mehr. Bitte gleich verkaufen.");
        }

        var vorgang = db.NeuerVorgang(e.Zahlart is null ? "Karten an der Kasse reserviert" : "Karten an der Kasse verkauft", ausfuehrung, zeit);
        var b = new Bestellung { Name = name, Mail = mail, Zahlweg = Zahlweg.VorOrt };
        b.AngelegtVon(vorgang);
        db.Add(b);
        var (cent, karten) = await Kartenbestand.HaltenAsync(db, vorgang, b.Id, k, e.Zahlart is null ? v.Datum : Heute, e.Karten, gast: false, abbruch);
        if (e.Zahlart is not null || cent == 0)
        {
            Kartenbestand.Ausstellen(vorgang, karten);
        }

        await db.SaveChangesAsync(abbruch);
        if (e.Zahlart is { } art)
        {
            await KassierenAsync(k, b.Id, art, vorgang, abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        var bon = await BonAsync(b.Id, cent, e, e.Zahlart is null ? "Reserviert" : "Verkauft", abbruch);
        await transaktion.CommitAsync(abbruch);
        return bon;
    }

    private async Task<Kassenbon> BonAsync(Guid bestellung, long cent, Kassenverkauf e, string was, CancellationToken abbruch)
    {
        long? zurueck = e is { Zahlart: Zahlungsart.Bar, GegebenCent: { } gegeben } ? gegeben - cent : null;
        return zurueck < 0 ? throw new FachlicherFehler("ZU_WENIG", $"Es fehlen noch {Geld.Text(-zurueck.Value)}.")
            : new(bestellung, cent, zurueck, (await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.BestellungId == bestellung), abbruch)).Where(x => !x.Ungueltig).ToList(),
                $"{was}: {Geld.Text(cent)}.{(zurueck > 0 ? $" Rückgeld {Geld.Text(zurueck.Value)}." : "")}");
    }

    /// <summary>Bucht die offenen Forderungen einer Bestellung als bezahlt.</summary>
    /// <returns>Kassierter Betrag.</returns>
    private async Task<long> KassierenAsync(Kartenverkauf k, Guid bestellung, Zahlungsart art, Vorgang vorgang, CancellationToken abbruch)
    {
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var ids = await Kartenbestand.Forderungen(db, [bestellung]).Select(f => f.Id).ToListAsync(abbruch);
        if (await OnlinezahlungsDienst.Laufende(db).AnyAsync(o => ids.Contains(o.ForderungId), abbruch))
        {
            throw new FachlicherFehler("ZAHLUNG_LAEUFT", "Für diese Bestellung läuft gerade eine Online-Zahlung. Bitte die Person fragen und kurz warten, sonst wird doppelt bezahlt.");
        }

        long summe = 0;
        foreach (var id in ids)
        {
            var offen = await db.Q<Forderungsposition>().Where(p => p.ForderungId == id).SumAsync(p => p.BetragCent, abbruch) - await db.Q<Zahlung>().Where(z => z.ForderungId == id).SumAsync(z => z.BetragCent, abbruch);
            if (offen > 0)
            {
                await ZahlenAsync(k, id, art, offen, vorgang, abbruch);
                summe += offen;
            }
        }

        return summe;
    }

    private async Task ZahlenAsync(Kartenverkauf k, Guid forderung, Zahlungsart art, long cent, Vorgang vorgang, CancellationToken abbruch)
    {
        if (art is not (Zahlungsart.Bar or Zahlungsart.Karte))
        {
            throw new FachlicherFehler("ART_UNGUELTIG", "An der Abendkasse geht bar oder mit Karte.");
        }

        await Jahresschluss.SicherstellenAsync(db, Heute, abbruch);
        Guid? kasse = null;
        if (art == Zahlungsart.Bar)
        {
            kasse = (await Kassenbuch.PruefenAsync(db, k.BarkasseId ?? throw new FachlicherFehler("KEINE_BARKASSE", "Für diesen Verkauf ist keine Barkasse eingetragen. Bitte Kartenzahlung, oder die Leitung trägt eine Barkasse ein.",
                "Veranstaltungsleitung"), Heute, cent, Heute, abbruch)).Kasse;
        }

        var z = new Zahlung { ForderungId = forderung, Art = art, BetragCent = cent, Buchungstag = Heute, BarkasseId = kasse };
        z.Durch(vorgang);
        db.Add(z);
    }

    /// <summary>Löst eine Reservierung ein: kassieren und Karten ausstellen (UC-1504).</summary>
    public async Task<Kassenbon> EinloesenAsync(Guid id, Guid bestellungId, Zahlungsart art, int? gegebenCent = null, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(id), abbruch);
        var (k, _) = await ZurKasseAsync(id, abbruch);
        var karten = await db.Q<Karte>().Where(x => x.KartenverkaufId == id && x.BestellungId == bestellungId && x.BeendetDurchId == null).ToListAsync(abbruch);
        if (karten.Count == 0)
        {
            throw new FachlicherFehler("VERFALLEN", "Diese Reservierung ist verfallen oder storniert. Die Plätze können trotzdem noch frei sein.");
        }

        var vorgang = db.NeuerVorgang("Reservierung eingelöst", ausfuehrung, zeit);
        var cent = await KassierenAsync(k, bestellungId, art, vorgang, abbruch);
        if (cent == 0)
        {
            throw new FachlicherFehler("SCHON_BEZAHLT", "Diese Bestellung ist schon bezahlt.");
        }

        Kartenbestand.Ausstellen(vorgang, karten);
        await db.SaveChangesAsync(abbruch);
        var bon = await BonAsync(bestellungId, cent, new([], art, GegebenCent: gegebenCent), "Eingelöst", abbruch);
        await transaktion.CommitAsync(abbruch);
        return bon;
    }

    /// <summary>
    /// Storniert Karten mit Grund. Wird das Geld gleich bar zurückgegeben, ist danach alles ausgeglichen; sonst steht die Bestellung zum Erstatten in der
    /// Liste der Leitung.
    /// </summary>
    public async Task<NaechsteSchritte> StornierenAsync(Guid id, Guid bestellungId, IReadOnlyCollection<Guid> kartenIds, string? grund, bool barZurueck, CancellationToken abbruch = default)
    {
        grund = VersammlungsDienst.Kurz(grund, "Bitte einen Grund angeben, z. B. „verklickt“");
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(id), abbruch);
        var (k, _) = await ZurKasseAsync(id, abbruch);
        var karten = await db.Q<Karte>().Where(x => x.KartenverkaufId == id && x.BestellungId == bestellungId && kartenIds.Contains(x.Id) && x.BeendetDurchId == null).ToListAsync(abbruch);
        if (karten.Count == 0 || karten.Any(x => x.EntwertetDurchId is not null))
        {
            throw new FachlicherFehler("KARTE_UNGUELTIG", karten.Count == 0 ? "Bitte gültige Karten auswählen." : "Eine der Karten war schon am Einlass.");
        }

        var vorgang = db.NeuerVorgang("Karten storniert", ausfuehrung, zeit, grund);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var geld = (await Kartenbestand.GeldAsync(db, [bestellungId], abbruch)).GetValueOrDefault(bestellungId);
        string meldung;
        if (barZurueck && geld is { IstCent: > 0 })
        {
            if (geld.OffenCent != 0 || geld.Laeuft)
            {
                throw new FachlicherFehler("NICHT_AUSGEGLICHEN", "Bei dieser Bestellung ist das Geld nicht ausgeglichen. Das klärt bitte die Kasse des Vereins.", "Kassenwart/in");
            }

            meldung = $"{Geld.Text(await BarZurueckAsync(k, bestellungId, karten, geld.IstCent, vorgang, abbruch))} bar zurückgeben.";
        }
        else
        {
            meldung = await Kartenbestand.BeendenAsync(db, vorgang, bestellungId, karten, abbruch) ? "Das Geld erstattet die Kasse des Vereins." : "Es war noch nichts bezahlt.";
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{(karten.Count == 1 ? "1 Karte ist" : $"{karten.Count} Karten sind")} storniert, die Plätze sind wieder frei. {meldung}", new Folgeschritt("Zur Abendkasse", $"{KartenDienst.Pfad(id)}/kasse", true));
    }

    /// <summary>
    /// Die alte Forderung wird voll erstattet und storniert, für die übrigen Karten entsteht eine neue, gleich bezahlte. So bleibt jede Forderung für sich
    /// ausgeglichen; in der Kasse fehlt am Ende genau der Wert der zurückgegebenen Karten.
    /// </summary>
    private async Task<long> BarZurueckAsync(Kartenverkauf k, Guid bestellung, List<Karte> karten, long gezahlt, Vorgang vorgang, CancellationToken abbruch)
    {
        karten.ForEach(x => x.BeendetVon(vorgang));
        var alte = await Kartenbestand.Forderungen(db, [bestellung]).Select(f => f.Id).ToListAsync(abbruch);
        await Kartenbestand.NeuFordernAsync(db, vorgang, bestellung, [.. karten.Select(x => x.Id)], abbruch);
        await db.SaveChangesAsync(abbruch);
        var rest = await KassierenAsync(k, bestellung, Zahlungsart.Bar, vorgang, abbruch);   // zuerst hinein, dann heraus: der Bestand wird nie negativ
        await db.SaveChangesAsync(abbruch);
        foreach (var id in alte)
        {
            var ist = await db.Q<Zahlung>().Where(z => z.ForderungId == id).SumAsync(z => z.BetragCent, abbruch);
            if (ist > 0)
            {
                await ZahlenAsync(k, id, Zahlungsart.Bar, -ist, vorgang, abbruch);
                await db.SaveChangesAsync(abbruch);
            }
        }

        return gezahlt - rest;
    }

    /// <summary>Tagesabschluss (FA-1504): gezählter Bestand der Barkasse gegen das Kassenbuch. Eine Differenz klärt die Kasse des Vereins.</summary>
    public async Task<(long DifferenzCent, NaechsteSchritte Schritte)> AbschliessenAsync(Guid id, IReadOnlyDictionary<int, int> stuecke, CancellationToken abbruch = default)
    {
        var (k, _) = await ZurKasseAsync(id, abbruch);
        var (soll, ist) = await buchhaltung.ZaehlenAsync(k.BarkasseId ?? throw new FachlicherFehler("KEINE_BARKASSE", "Für diesen Verkauf ist keine Barkasse eingetragen, es gibt nichts zu zählen."), stuecke, abbruch);
        return (ist - soll, NaechsteSchritte.Mit(ist == soll ? $"Die Kasse stimmt: {Geld.Text(ist)}. Der Abschluss ist gespeichert."
            : $"Gezählt {Geld.Text(ist)}, erwartet {Geld.Text(soll)}: {Geld.Text(Math.Abs(ist - soll))} {(ist > soll ? "zu viel" : "zu wenig")}. Der Abschluss ist gespeichert, die Kasse des Vereins klärt die Differenz.",
            new Folgeschritt("Zur Abendkasse", $"{KartenDienst.Pfad(id)}/kasse", true)));
    }

    /// <summary>Karten einer Bestellung zum Ausdrucken.</summary>
    public async Task<byte[]> PdfAsync(Guid id, Guid bestellungId, CancellationToken abbruch = default)
    {
        var (k, v) = await ZurKasseAsync(id, abbruch);
        return await kauf.PdfAsync(k, v, db.Q<Karte>().Where(x => x.KartenverkaufId == id && x.BestellungId == bestellungId), abbruch);
    }
}
