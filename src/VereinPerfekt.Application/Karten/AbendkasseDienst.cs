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
public sealed record Kassenverkauf(IReadOnlyList<Kartenwunsch> Karten, Zahlungsart? Zahlart, string? Name = null, string? Mail = null, int? GegebenCent = null, string? Gutschein = null);

/// <param name="GutscheinCent">Davon mit Gutschein bezahlt.</param>
/// <param name="RueckgeldCent">Leer ohne Angabe des gegebenen Betrags.</param>
public sealed record Kassenbon(Guid BestellungId, long SummeCent, long GutscheinCent, long? RueckgeldCent, IReadOnlyList<Kartenzeile> Karten, string Meldung);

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

        var schichten = await db.Q<Schicht>().Where(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null && s.Qualifikation == Qualifikation.Kasse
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
        var (positionen, karten) = await Kartenbestand.HaltenAsync(db, vorgang, b.Id, k, e.Karten, gast: false, abbruch);
        var (cent, _) = await BestellDienst.FordernAsync(db, vorgang, b.Id, e.Zahlart is null ? v.Datum : Heute, positionen, abbruch);
        if (e.Zahlart is not null || cent == 0)
        {
            Kartenbestand.Ausstellen(vorgang, karten);
        }

        await db.SaveChangesAsync(abbruch);
        var gutschein = e.Zahlart is { } art ? (await KassierenAsync(k, b.Id, art, e.Gutschein, vorgang, abbruch)).GutscheinCent : 0;

        await db.SaveChangesAsync(abbruch);
        var bon = await BonAsync(b.Id, cent, gutschein, e, e.Zahlart is null ? "Reserviert" : "Verkauft", abbruch);
        await transaktion.CommitAsync(abbruch);
        return bon;
    }

    private async Task<Kassenbon> BonAsync(Guid bestellung, long cent, long gutschein, Kassenverkauf e, string was, CancellationToken abbruch)
    {
        long? zurueck = e is { Zahlart: Zahlungsart.Bar, GegebenCent: { } gegeben } ? gegeben - (cent - gutschein) : null;
        return zurueck < 0 ? throw new FachlicherFehler("ZU_WENIG", $"Es fehlen noch {Geld.Text(-zurueck.Value)}.")
            : new(bestellung, cent, gutschein, zurueck, (await Kartenbestand.ZeilenAsync(db, db.Q<Karte>().Where(x => x.BestellungId == bestellung), abbruch)).Where(x => !x.Ungueltig).ToList(),
                $"{was}: {Geld.Text(cent)}.{(gutschein > 0 ? $" Mit Gutschein {Geld.Text(gutschein)}, zu kassieren {Geld.Text(cent - gutschein)}." : "")}{(zurueck > 0 ? $" Rückgeld {Geld.Text(zurueck.Value)}." : "")}");
    }

    private async Task<(long Cent, long GutscheinCent)> KassierenAsync(Kartenverkauf k, Guid bestellung, Zahlungsart art, string? gutschein, Vorgang vorgang, CancellationToken abbruch) =>
        await Bestellgeld.KassierenAsync(db, [.. (await Kartenbestand.ForderungenAsync(db, bestellung, abbruch)).Select(f => f.Id)], new(art, k.BarkasseId, gutschein), Heute, vorgang, abbruch);

    /// <summary>Löst eine Reservierung ein: kassieren und Karten ausstellen (UC-1504).</summary>
    public async Task<Kassenbon> EinloesenAsync(Guid id, Guid bestellungId, Zahlungsart art, int? gegebenCent = null, string? gutschein = null, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await Bestellgeld.SperrenAsync(db, bestellungId, abbruch);
        var (k, _) = await ZurKasseAsync(id, abbruch);
        var karten = await db.Q<Karte>().Where(x => x.KartenverkaufId == id && x.BestellungId == bestellungId && x.BeendetDurchId == null).ToListAsync(abbruch);
        if (karten.Count == 0)
        {
            throw new FachlicherFehler("VERFALLEN", "Diese Reservierung ist verfallen oder storniert. Die Plätze können trotzdem noch frei sein.");
        }

        var vorgang = db.NeuerVorgang("Reservierung eingelöst", ausfuehrung, zeit);
        var (cent, mitGutschein) = await KassierenAsync(k, bestellungId, art, gutschein, vorgang, abbruch);
        if (cent == 0)
        {
            throw new FachlicherFehler("SCHON_BEZAHLT", "Diese Bestellung ist schon bezahlt.");
        }

        Kartenbestand.Ausstellen(vorgang, karten);
        await db.SaveChangesAsync(abbruch);
        var bon = await BonAsync(bestellungId, cent, mitGutschein, new([], art, GegebenCent: gegebenCent), "Eingelöst", abbruch);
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
        await Bestellgeld.SperrenAsync(db, bestellungId, abbruch);
        var (k, _) = await ZurKasseAsync(id, abbruch);
        var b = await db.Q<Bestellung>().FirstOrDefaultAsync(x => x.Id == bestellungId, abbruch) ?? throw new FachlicherFehler("KARTE_UNGUELTIG", "Bitte gültige Karten auswählen.");
        var karten = await db.Q<Karte>().Where(x => x.KartenverkaufId == id && x.BestellungId == bestellungId && kartenIds.Contains(x.Id) && x.BeendetDurchId == null).ToListAsync(abbruch);
        if (karten.Count == 0 || karten.Any(x => x.EntwertetDurchId is not null))
        {
            throw new FachlicherFehler("KARTE_UNGUELTIG", karten.Count == 0 ? "Bitte gültige Karten auswählen." : "Eine der Karten war schon am Einlass.");
        }

        var vorgang = db.NeuerVorgang("Karten storniert", ausfuehrung, zeit, grund);
        var geld = (await Kartenbestand.GeldAsync(db, [bestellungId], abbruch)).GetValueOrDefault(bestellungId);
        string meldung;
        if (barZurueck && geld is { EchtCent: > 0 })
        {
            if (geld.OffenCent != 0 || geld.Laeuft)
            {
                throw new FachlicherFehler("NICHT_AUSGEGLICHEN", "Bei dieser Bestellung ist das Geld nicht ausgeglichen. Das klärt bitte die Kasse des Vereins.", "Kassenwart/in");
            }

            karten.ForEach(x => x.BeendetVon(vorgang));
            var alte = await Kartenbestand.ForderungenAsync(db, bestellungId, abbruch);
            var zurueck = await Bestellgeld.BarZurueckAsync(db, [.. alte.Select(f => f.Id)], async () =>
            {
                await Bestellgeld.NeuFordernAsync(db, vorgang, b, alte, abbruch);
                return (await Kartenbestand.ForderungenAsync(db, bestellungId, abbruch)).Select(f => f.Id).ToList();
            }, k.BarkasseId, Heute, vorgang, abbruch);
            meldung = $"{Geld.Text(zurueck)} bar zurückgeben.";
        }
        else
        {
            meldung = await Kartenbestand.BeendenAsync(db, vorgang, b, karten, abbruch) ? "Das Geld erstattet die Kasse des Vereins." : geld?.IstCent > 0 ? "Der Betrag ist wieder auf dem Gutschein." : "Es war noch nichts bezahlt.";
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{(karten.Count == 1 ? "1 Karte ist" : $"{karten.Count} Karten sind")} storniert, die Plätze sind wieder frei. {meldung}", new Folgeschritt("Zur Abendkasse", $"{KartenDienst.Pfad(id)}/kasse", true));
    }

    /// <summary>Nimmt einen irrtümlichen Einlass zurück, wenn das Gerät am Einlass es nicht mehr kann; die Karte gilt wieder.</summary>
    public async Task<NaechsteSchritte> EinlassZuruecknehmenAsync(Guid id, Guid karteId, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Kartenbestand.Sperre(id), abbruch);
        await ZurKasseAsync(id, abbruch);
        var k = await db.Q<Karte>().FirstOrDefaultAsync(x => x.Id == karteId && x.KartenverkaufId == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("KARTE_UNBEKANNT", "Diese Karte gibt es nicht (mehr).");
        if (k.EntwertetDurchId is null)
        {
            throw new FachlicherFehler("NICHT_DRIN", "Mit dieser Karte ist niemand eingelassen.");
        }

        EinlassDienst.Loesen(k, db.NeuerVorgang(EinlassDienst.Zuruecknahme, ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Der Einlass ist zurückgenommen, die Karte gilt wieder.", new Folgeschritt("Zum Kartenverkauf", $"/veranstaltungen/karten/{id}", true));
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
