using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Jahr">Kalenderjahr.</param>
/// <param name="Abgeschlossen">Festgeschrieben, auch durch den Abschluss eines späteren Jahres.</param>
/// <param name="PruefungId">Leer, solange keine Prüfung eröffnet ist.</param>
/// <param name="Geprueft">Der Bericht liegt vor.</param>
public sealed record Jahreszustand(int Jahr, bool Abgeschlossen, Guid? PruefungId, bool Geprueft);

/// <param name="Jahre">Jahre mit Buchungen oder Zahlungen, das neueste zuerst.</param>
/// <param name="Pruefende">Namen der heute gewählten Kassenprüfung.</param>
/// <param name="Punkte">Prüfliste des Vereins.</param>
/// <param name="BarCent">Schwelle für Barbeträge.</param>
/// <param name="RundCent">Schwelle für glatte Beträge.</param>
/// <param name="DarfAbschliessen">Kasse.</param>
/// <param name="DarfEroeffnen">Vorstand; gilt auch für Prüfliste und Schwellen.</param>
public sealed record Pruefungsuebersicht(IReadOnlyList<Jahreszustand> Jahre, IReadOnlyList<string> Pruefende, IReadOnlyList<(Guid Id, string Text)> Punkte, long BarCent, long RundCent,
    Freigabe DarfAbschliessen, Freigabe DarfEroeffnen);

public sealed record Punktzeile(Guid Id, string Text, Pruefurteil? Urteil);

public sealed record Stichprobenzeile(Guid Id, int Startwert, Buchungszeile Buchung, Pruefurteil? Urteil);

public sealed record Feststellungszeile(Guid Id, string Text, int? Buchung, bool Erledigt, IReadOnlyList<(string Wer, DateOnly Tag, string Text)> Antworten);

/// <param name="AnfangCent">Bestand zu Beginn des Jahres.</param>
/// <param name="BestandCent">Bestand am Ende.</param>
/// <param name="Buch">Kassenbuch des Jahres (UC-2203).</param>
public sealed record Kassenstand(string Name, long AnfangCent, long BestandCent, DateOnly? LetzterSturz, long? DifferenzCent, IReadOnlyList<Kassenbuchzeile> Buch);

/// <summary>Was im Jahr freigegeben wurde (UC-2204). Zeigt nur, wer es war; ob das in Ordnung ist, entscheidet die Kassenprüfung.</summary>
/// <param name="Vorgelegt">Wer eingereicht oder den Lauf vorgelegt hat.</param>
/// <param name="Selbst">Dieselbe Person hat vorgelegt und freigegeben oder das Geld bekommen.</param>
public sealed record Freigabezeile(Guid Id, string Art, string Was, long? BetragCent, string? Vorgelegt, string? Freigegeben, DateOnly Am, bool Selbst);

/// <param name="PunktId">Tagesordnungspunkt „Entlastung“.</param>
/// <param name="Liegt">Der Bericht liegt schon dort.</param>
public sealed record Entlastungspunkt(Guid PunktId, string Text, bool Liegt);

public sealed record Pruefungsansicht(int Jahr, bool Abgeschlossen, bool Beendet, Jahresuebersicht Zahlen, (DateOnly Tag, long Cent)? Kontostand, IReadOnlyList<Kassenstand> Kassen,
    IReadOnlyList<(Auffaelligkeit Was, string Text)> Auffaelligkeiten, IReadOnlyList<Punktzeile> Punkte, IReadOnlyList<Stichprobenzeile> Stichprobe, IReadOnlyList<Feststellungszeile> Feststellungen,
    Freigabe DarfPruefen, bool DarfAntworten, IReadOnlyList<Freigabezeile> Freigaben);

/// <summary>Jahresabschluss und Kassenprüfung (Modul 22). Geprüft wird nur lesend; Auffälligkeiten werden jedes Mal neu gerechnet und nie gespeichert.</summary>
public sealed class PruefungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BuchhaltungsDienst buchhaltung, Postausgang postausgang, IPdfErzeuger pdf)
{
    private static readonly string[] UeblichePunkte =
    [
        "Der Kontostand zum Jahresende stimmt mit dem Kontoauszug überein.", "Die Barkassen stimmen mit dem letzten Kassensturz überein.", "Alle Kontoumsätze sind zugeordnet.",
        "Zu den Ausgaben gibt es Belege.", "Größere Ausgaben sind durch Beschlüsse gedeckt.", "Einnahmen und Ausgaben stehen im richtigen steuerlichen Bereich.",
        "Freibeträge für Übungsleitung und Ehrenamt sind eingehalten.", "Zuwendungsbestätigungen stimmen mit den Spenden überein.", "Zweckgebundene Spenden sind wie gewünscht verwendet.",
        "Feststellungen des Vorjahres sind erledigt.",
    ];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfSehenAsync(CancellationToken abbruch = default) => Kassenrechte.PruefungenSehenAsync(db, ausfuehrung, Heute, abbruch);

    // ---- Übersicht, Abschluss, Eröffnung ----

    public async Task<Pruefungsuebersicht> UebersichtAsync(CancellationToken abbruch = default)
    {
        (await DarfSehenAsync(abbruch)).Sicherstellen();
        var jahre = (await db.Q<Buchung>().Select(b => b.Tag.Year).Distinct().ToListAsync(abbruch))
            .Union(await db.Q<Zahlung>().Select(z => z.Buchungstag.Year).Distinct().ToListAsync(abbruch)).Append(Heute.Year).Distinct().OrderDescending().ToList();
        var zu = await Jahresschluss.LetztesAsync(db, abbruch);
        var pruefungen = await db.Q<Kassenpruefung>().AsNoTracking().ToDictionaryAsync(p => p.Jahr, abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, await PruefendeAsync(abbruch), abbruch);
        var (bar, rund) = await SchwellenAsync(abbruch);
        return new(jahre.Select(j => new Jahreszustand(j, j <= zu, pruefungen.GetValueOrDefault(j)?.Id, pruefungen.GetValueOrDefault(j)?.Beendet ?? false)).ToList(),
            namen.Values.Order(StringComparer.CurrentCulture).ToList(),
            (await db.Q<Pruefpunkt>().Where(p => p.BeendetDurchId == null).OrderBy(p => p.Reihenfolge).Select(p => new { p.Id, p.Text }).ToListAsync(abbruch)).Select(p => (p.Id, p.Text)).ToList(),
            bar, rund, await buchhaltung.DarfFuehrenAsync(abbruch), await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch));
    }

    private Task<List<Guid>> PruefendeAsync(CancellationToken abbruch)
    {
        var einheiten = db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein || e.Art == Einheitsart.Gremium).Select(e => e.EinheitId);
        return db.Gueltig<Funktion>(Heute).Where(f => f.Rolle == Rolle.Kassenpruefung && einheiten.Contains(f.EinheitId)).Select(f => f.PersonId).Distinct().ToListAsync(abbruch);
    }

    /// <summary>Schreibt das Jahr und alle früheren fest. Geht erst, wenn alle Kontoumsätze bis dahin zugeordnet sind.</summary>
    public async Task<NaechsteSchritte> AbschliessenAsync(int jahr, CancellationToken abbruch = default)
    {
        (await buchhaltung.DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (jahr >= Heute.Year || jahr < 2000)
        {
            throw new FachlicherFehler("JAHR_LAEUFT", "Abschließen lässt sich nur ein vergangenes Jahr.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (await Jahresschluss.LetztesAsync(db, abbruch) >= jahr)
        {
            throw new FachlicherFehler("SCHON_ABGESCHLOSSEN", $"Das Jahr {jahr} ist schon abgeschlossen.");
        }

        if ((await KontoauszugDienst.OffeneAsync(db, null, abbruch)).Count(o => o.Umsatz.Buchungstag.Year <= jahr) is > 0 and var offen)
        {
            throw new FachlicherFehler("UMSAETZE_OFFEN", $"{offen} {(offen == 1 ? "Kontoumsatz ist" : "Kontoumsätze sind")} noch nicht zugeordnet.", abhilfe: new("Kontoauszug", "finanzen/auszug"));
        }

        if (await AuslagenDienst.UngebuchteVerzichteAsync(db, jahr, abbruch) + await AbrechnungsDienst.UngebuchteVerzichteAsync(db, jahr, abbruch) is > 0 and var verzichte)
        {
            throw new FachlicherFehler("VERZICHTE_OFFEN", $"{verzichte} {(verzichte == 1 ? "Verzicht" : "Verzichte")} auf Auszahlung aus {jahr} oder früher {(verzichte == 1 ? "ist" : "sind")} noch nicht freigegeben oder als Spende gebucht.",
                abhilfe: new("Auszahlungen", "finanzen/verguetung/auszahlung"));
        }

        var a = new Jahresabschluss { Jahr = jahr };
        a.Durch(db.NeuerVorgang("Jahr abgeschlossen", ausfuehrung, zeit));
        db.Add(a);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Das Jahr {jahr} ist abgeschlossen. Stornos und Nachträge zählen ab jetzt zum laufenden Jahr.", new Folgeschritt("Kassenprüfung", "/finanzen/pruefung", true));
    }

    /// <summary>Gibt der gewählten Kassenprüfung Leserecht auf das Jahr und lädt sie per Mail ein.</summary>
    public async Task<(Guid Id, NaechsteSchritte Schritte)> EroeffnenAsync(int jahr, CancellationToken abbruch = default)
    {
        (await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        if (jahr > Heute.Year || jahr < 2000)
        {
            throw new FachlicherFehler("JAHR_UNGUELTIG", "Dieses Jahr lässt sich noch nicht prüfen.");
        }

        if (await db.Q<Kassenpruefung>().AnyAsync(p => p.Jahr == jahr, abbruch))
        {
            throw new FachlicherFehler("SCHON_EROEFFNET", $"Für {jahr} gibt es schon eine Kassenprüfung.");
        }

        var pruefende = await PruefendeAsync(abbruch);
        if (pruefende.Count == 0)
        {
            throw new FachlicherFehler("NIEMAND_GEWAEHLT", "Es ist niemand für die Kassenprüfung eingetragen. Bitte zuerst den gewählten Personen die Funktion „Kassenprüfung“ geben.");
        }

        var vorgang = db.NeuerVorgang("Kassenprüfung eröffnet", ausfuehrung, zeit);
        var p = new Kassenpruefung { Jahr = jahr };
        p.AngelegtVon(vorgang);
        db.Add(p);
        if (!await db.Q<Pruefpunkt>().AnyAsync(abbruch))
        {
            foreach (var (text, i) in UeblichePunkte.Select((t, i) => (t, i)))
            {
                var punkt = new Pruefpunkt { Text = text, Reihenfolge = i + 1 };
                punkt.AngelegtVon(vorgang);
                db.Add(punkt);
            }
        }

        var mails = await postausgang.MailadressenAsync(pruefende, abbruch);
        var verein = await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        foreach (var (person, adresse) in mails)
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, adresse, $"Kassenprüfung {jahr}", $"Guten Tag,\n\ndie Kasse des Jahres {jahr} ist bereit für Ihre Prüfung. Sie finden alles nach der " +
                "Anmeldung unter „Finanzen“, „Kassenprüfung“. Ihr Leserecht für das Jahr endet mit dem Prüfbericht.\n\n" + verein, "Kassenprüfung");
        }

        await db.SaveChangesAsync(abbruch);
        return (p.Id, NaechsteSchritte.Mit($"Die Kassenprüfung {jahr} ist eröffnet, {mails.Count} von {pruefende.Count} per Mail eingeladen.", new Folgeschritt("Prüfung ansehen", $"/finanzen/pruefung/{p.Id}", true)));
    }

    // ---- Prüfliste und Schwellen ----

    public async Task<NaechsteSchritte> PunktAnlegenAsync(string text, CancellationToken abbruch = default)
    {
        (await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var p = new Pruefpunkt { Text = Pflicht(text), Reihenfolge = (await db.Q<Pruefpunkt>().MaxAsync(x => (int?)x.Reihenfolge, abbruch) ?? 0) + 1 };
        p.AngelegtVon(db.NeuerVorgang("Prüfpunkt angelegt", ausfuehrung, zeit));
        db.Add(p);
        await db.SaveChangesAsync(abbruch);
        return Weiter("Der Punkt steht auf der Prüfliste.");
    }

    public async Task<NaechsteSchritte> PunktBeendenAsync(Guid id, CancellationToken abbruch = default)
    {
        (await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var p = await db.Q<Pruefpunkt>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        p.BeendetVon(db.NeuerVorgang("Prüfpunkt beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Weiter("Der Punkt steht nicht mehr auf der Prüfliste. Schon beurteilte Prüfungen behalten ihn.");
    }

    public async Task<NaechsteSchritte> SchwellenAendernAsync(long barCent, long rundCent, CancellationToken abbruch = default)
    {
        (await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        if (barCent is < 100 or > 100_000_000 || rundCent is < 10_000 or > 100_000_000)
        {
            throw new FachlicherFehler("SCHWELLE_UNGUELTIG", "Bitte Beträge ab 1 € (bar) und ab 100 € (glatte Beträge) angeben.");
        }

        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).FirstAsync(abbruch);
        var bisher = await db.Q<Pruefschwelle>().Where(s => s.EinheitId == verein && s.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Pruefschwelle { EinheitId = verein, BarCent = barCent, RundCent = rundCent }, Heute, null,
            db.NeuerVorgang("Schwellen der Kassenprüfung geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return Weiter("Die Beträge sind gespeichert.");
    }

    private async Task<(long BarCent, long RundCent)> SchwellenAsync(CancellationToken abbruch) =>
        await db.Gueltig<Pruefschwelle>(Heute).FirstOrDefaultAsync(abbruch) is { } s ? (s.BarCent, s.RundCent) : Pruefregeln.Vorgabe;

    // ---- Prüfung ----

    public async Task<Pruefungsansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var p = await db.Q<Kassenpruefung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw Unbekannt();
        // Prüft das Recht auf das Jahr und protokolliert den Zugriff der Kassenprüfung.
        var zahlen = await buchhaltung.JahrAsync(p.Jahr, abbruch);
        var buchungen = (await buchhaltung.ZeilenDesJahresAsync(p.Jahr, abbruch)).ToDictionary(b => b.Id);
        var ende = new DateOnly(p.Jahr, 12, 31);

        var nummern = await db.Q<Buchung>().Select(b => b.Nummer).ToListAsync(abbruch);
        var fehlende = Enumerable.Range(1, nummern.Count == 0 ? 0 : nummern.Max()).Except(nummern);
        var (bar, rund) = await SchwellenAsync(abbruch);
        var auffaellig = Pruefregeln.Auswerten(buchungen.Values.Select(b => new Pruefbuchung(b.Id, b.Nummer, b.BetragCent, b.Ort is not ("Konto" or Buchungszeile.OhneGeldfluss) || b.Sphaere is null, b.Sphaere is null, b.StornoZu is not null,
            b.Storniert, b.Belege.Count > 0)).ToList(), fehlende, bar, rund);

        var kassen = new List<Kassenstand>();
        foreach (var k in await db.Q<Barkasse>().AsNoTracking().OrderBy(k => k.Name).ToListAsync(abbruch))
        {
            var bis = (await buchhaltung.BuchAsync(k.Id, abbruch)).Where(b => b.Tag <= ende).ToList();
            if (bis.Count > 0)
            {
                var sturz = await db.Q<Kassensturz>().Where(s => s.BarkasseId == k.Id && s.Tag <= ende).OrderByDescending(s => s.Id)
                    .Select(s => new { s.Tag, s.SollCent, Ist = db.Q<Kassenzaehlung>().Where(z => z.KassensturzId == s.Id).Sum(z => (long)z.StueckCent * z.Anzahl) }).FirstOrDefaultAsync(abbruch);
                kassen.Add(new(k.Name, bis.Where(b => b.Tag.Year < p.Jahr).Sum(b => b.BetragCent), bis[^1].BestandCent, sturz?.Tag, sturz?.Ist - sturz?.SollCent, bis.Where(b => b.Tag.Year == p.Jahr).ToList()));
            }
        }

        var konto = await ZahlungsDienst.KontoAsync(db, Heute, abbruch);
        var auszug = konto is null ? null : await db.Q<Kontoauszug>().AsNoTracking().Where(a => a.Iban == konto.Iban && a.Bis <= ende).OrderByDescending(a => a.Bis).ThenByDescending(a => a.Id).FirstOrDefaultAsync(abbruch);
        var stichprobe = await (from s in db.Q<Stichprobe>()
                                join x in db.Q<Stichprobenposition>() on s.Id equals x.StichprobeId
                                where s.KassenpruefungId == id
                                select new { x.Id, s.Startwert, x.BuchungId, x.Urteil }).ToListAsync(abbruch);
        var darf = p.Beendet ? Freigabe.Nein("PRUEFUNG_BEENDET", "Der Bericht liegt vor, die Prüfung ist beendet.") : await Kassenrechte.PruefenAsync(db, ausfuehrung, Heute, p.Jahr, abbruch);
        return new(p.Jahr, await Jahresschluss.LetztesAsync(db, abbruch) >= p.Jahr, p.Beendet, zahlen, auszug is null ? null : (auszug.Bis, auszug.EndsaldoCent), kassen,
            auffaellig.Select(a => (a, a.BuchungId is { } b ? $"B{a.Nummer} vom {buchungen[b].Tag:dd.MM.}: {Geld.Text(buchungen[b].BetragCent)}, {buchungen[b].Wofuer}" : $"B{a.Nummer} fehlt")).ToList(),
            await PunkteAsync(p, abbruch), stichprobe.Where(s => buchungen.ContainsKey(s.BuchungId)).Select(s => new Stichprobenzeile(s.Id, s.Startwert, buchungen[s.BuchungId], s.Urteil)).OrderBy(s => s.Buchung.Nummer).ToList(),
            await FeststellungenAsync(id, abbruch), darf, !p.Beendet && (darf.Erlaubt || (await buchhaltung.DarfFuehrenAsync(abbruch)).Erlaubt), await FreigabenAsync(p.Jahr, abbruch));
    }

    private async Task<List<Freigabezeile>> FreigabenAsync(int jahr, CancellationToken abbruch)
    {
        var (von, bis) = (Vereinszeit.Zeitpunkt(new DateOnly(jahr, 1, 1).ToDateTime(default)), Vereinszeit.Zeitpunkt(new DateOnly(jahr + 1, 1, 1).ToDateTime(default)));
        var laeufe = (await db.Q<Beitragslauf>().Where(x => x.BeendetDurchId == null && x.FreigegebenDurch!.Zeitpunkt >= von && x.FreigegebenDurch.Zeitpunkt < bis)
            .Select(x => new { x.Id, x.Art, x.Von, x.Bis, Vor = x.AngelegtDurch.HandelndePersonId, Frei = x.FreigegebenDurch!.HandelndePersonId, Am = x.FreigegebenDurch.Zeitpunkt }).ToListAsync(abbruch))
            .Select(x => (x.Id, Art: "Beitragslauf", Was: $"{Anzeige.Text(x.Art)}, {x.Von:dd.MM.yyyy} bis {x.Bis:dd.MM.yyyy}", Cent: (long?)null, x.Vor, x.Frei, x.Am, Fuer: (Guid?)null));
        var auslagen = (await db.Q<Auslage>().Where(x => x.BeendetDurchId == null && x.FreigegebenDurch!.Zeitpunkt >= von && x.FreigegebenDurch.Zeitpunkt < bis)
            .Select(x => new { x.Id, x.Zweck, x.BetragCent, x.PersonId, Vor = x.AngelegtDurch.HandelndePersonId, Frei = x.FreigegebenDurch!.HandelndePersonId, Am = x.FreigegebenDurch.Zeitpunkt }).ToListAsync(abbruch))
            .Select(x => (x.Id, Art: "Auslage", Was: x.Zweck, Cent: (long?)x.BetragCent, x.Vor, x.Frei, x.Am, Fuer: (Guid?)x.PersonId));
        var abrechnungen = (await db.Q<Verguetungsabrechnung>().Where(x => x.BeendetDurchId == null && x.FreigegebenDurch!.Zeitpunkt >= von && x.FreigegebenDurch.Zeitpunkt < bis)
            .Select(x => new { x.Id, x.Monat, x.PersonId, Cent = db.Q<Abrechnungsposition>().Where(z => z.VerguetungsabrechnungId == x.Id).Sum(z => z.BetragCent), Vor = x.AngelegtDurch.HandelndePersonId, Frei = x.FreigegebenDurch!.HandelndePersonId, Am = x.FreigegebenDurch.Zeitpunkt }).ToListAsync(abbruch))
            .Select(x => (x.Id, Art: "Vergütung", Was: $"{x.Monat:MM/yyyy}", Cent: (long?)x.Cent, x.Vor, x.Frei, x.Am, Fuer: (Guid?)x.PersonId));
        var alle = laeufe.Concat(auslagen).Concat(abrechnungen).ToList();
        var namen = await Zahlerregel.NamenAsync(db, Heute, alle.SelectMany(x => new[] { x.Vor, x.Frei }).OfType<Guid>().Distinct().ToList(), abbruch);
        return alle.Select(x => new Freigabezeile(x.Id, x.Art, x.Was, x.Cent, x.Vor is { } v ? namen.GetValueOrDefault(v) : null, x.Frei is { } f ? namen.GetValueOrDefault(f) : null, DateOnly.FromDateTime(Vereinszeit.Lokal(x.Am)),
            x.Frei is not null && (x.Frei == x.Vor || x.Frei == x.Fuer))).OrderByDescending(x => x.Selbst).ThenBy(x => x.Am).ToList();
    }

    /// <summary>Die Prüfliste von heute und dazu, was schon beurteilt wurde; nach dem Bericht nur noch das Beurteilte.</summary>
    private async Task<List<Punktzeile>> PunkteAsync(Kassenpruefung p, CancellationToken abbruch) =>
        (await (from punkt in db.Q<Pruefpunkt>()
                join e in db.Q<Pruefergebnis>().Where(e => e.KassenpruefungId == p.Id) on punkt.Id equals e.PruefpunktId into es
                from e in es.DefaultIfEmpty()
                where e != null || (punkt.BeendetDurchId == null && p.BeendetDurchId == null)
                orderby punkt.Reihenfolge
                select new { punkt.Id, punkt.Text, Urteil = (Pruefurteil?)e.Urteil }).ToListAsync(abbruch)).Select(x => new Punktzeile(x.Id, x.Text, x.Urteil)).ToList();

    private async Task<List<Feststellungszeile>> FeststellungenAsync(Guid pruefung, CancellationToken abbruch)
    {
        var liste = await (from f in db.Q<Feststellung>()
                           join b in db.Q<Buchung>() on f.BuchungId equals b.Id into bs
                           from b in bs.DefaultIfEmpty()
                           where f.KassenpruefungId == pruefung
                           orderby f.Id
                           select new { f.Id, f.Text, Nummer = (int?)b.Nummer, Erledigt = f.BeendetDurchId != null }).ToListAsync(abbruch);
        var ids = liste.Select(f => f.Id).ToList();
        var antworten = await db.Q<Feststellungsantwort>().Where(a => ids.Contains(a.FeststellungId)).OrderBy(a => a.Id)
            .Select(a => new { a.FeststellungId, a.Text, a.Vorgang.Zeitpunkt, a.Vorgang.HandelndePersonId }).ToListAsync(abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, antworten.Select(a => a.HandelndePersonId).OfType<Guid>().ToList(), abbruch);
        var je = antworten.ToLookup(a => a.FeststellungId, a => (a.HandelndePersonId is { } w ? namen[w] : "System", DateOnly.FromDateTime(Vereinszeit.Lokal(a.Zeitpunkt)), a.Text));
        return liste.Select(f => new Feststellungszeile(f.Id, f.Text, f.Nummer, f.Erledigt, je[f.Id].ToList())).ToList();
    }

    private async Task<Kassenpruefung> PruefendAsync(Guid id, CancellationToken abbruch)
    {
        var p = await db.Q<Kassenpruefung>().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw Unbekannt();
        if (p.Beendet)
        {
            throw new FachlicherFehler("PRUEFUNG_BEENDET", "Der Bericht liegt vor, die Prüfung ist beendet.");
        }

        (await Kassenrechte.PruefenAsync(db, ausfuehrung, Heute, p.Jahr, abbruch)).Sicherstellen();
        return p;
    }

    public async Task<NaechsteSchritte> PunktBeurteilenAsync(Guid pruefungId, Guid punktId, Pruefurteil urteil, CancellationToken abbruch = default)
    {
        await PruefendAsync(pruefungId, abbruch);
        if (!await db.Q<Pruefpunkt>().AnyAsync(p => p.Id == punktId, abbruch))
        {
            throw Unbekannt();
        }

        var vorgang = db.NeuerVorgang("Prüfpunkt beurteilt", ausfuehrung, zeit);
        if (await db.Q<Pruefergebnis>().FirstOrDefaultAsync(e => e.KassenpruefungId == pruefungId && e.PruefpunktId == punktId, abbruch) is { } e)
        {
            e.Urteil = urteil;
            e.GeaendertVon(vorgang);
        }
        else
        {
            e = new Pruefergebnis { KassenpruefungId = pruefungId, PruefpunktId = punktId, Urteil = urteil };
            e.AngelegtVon(vorgang);
            db.Add(e);
        }

        await db.SaveChangesAsync(abbruch);
        return Weiter("Gespeichert.", pruefungId);
    }

    /// <summary>Zieht weitere Buchungen, die noch in keiner Stichprobe dieser Prüfung stehen.</summary>
    public async Task<NaechsteSchritte> ZiehenAsync(Guid pruefungId, int anzahl, CancellationToken abbruch = default)
    {
        var p = await PruefendAsync(pruefungId, abbruch);
        if (anzahl is < 1 or > 200)
        {
            throw new FachlicherFehler("ANZAHL_UNGUELTIG", "Bitte 1 bis 200 Buchungen ziehen.");
        }

        var schon = from s in db.Q<Stichprobe>()
                    join x in db.Q<Stichprobenposition>() on s.Id equals x.StichprobeId
                    where s.KassenpruefungId == pruefungId
                    select x.BuchungId;
        var (von, bis) = (new DateOnly(p.Jahr, 1, 1), new DateOnly(p.Jahr, 12, 31));
        var offen = await db.Q<Buchung>().Where(b => b.Tag >= von && b.Tag <= bis && !schon.Contains(b.Id)).ToDictionaryAsync(b => b.Nummer, b => b.Id, abbruch);
        if (offen.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_ZU_ZIEHEN", "Es gibt keine weiteren Buchungen in diesem Jahr.");
        }

        var vorgang = db.NeuerVorgang("Stichprobe gezogen", ausfuehrung, zeit);
        var stichprobe = new Stichprobe { KassenpruefungId = pruefungId, Startwert = RandomNumberGenerator.GetInt32(1, 1_000_000) };
        stichprobe.Durch(vorgang);
        db.Add(stichprobe);
        var gezogen = Pruefregeln.Ziehen(offen.Keys, stichprobe.Startwert, anzahl);
        foreach (var n in gezogen)
        {
            var x = new Stichprobenposition { StichprobeId = stichprobe.Id, BuchungId = offen[n] };
            x.AngelegtVon(vorgang);
            db.Add(x);
        }

        await db.SaveChangesAsync(abbruch);
        return Weiter($"{gezogen.Count} Buchungen gezogen, Startwert {stichprobe.Startwert}.", pruefungId);
    }

    public async Task<NaechsteSchritte> StichprobeBeurteilenAsync(Guid positionId, Pruefurteil urteil, CancellationToken abbruch = default)
    {
        var x = await db.Q<Stichprobenposition>().FirstOrDefaultAsync(p => p.Id == positionId, abbruch) ?? throw Unbekannt();
        var pruefung = await db.Q<Stichprobe>().Where(s => s.Id == x.StichprobeId).Select(s => s.KassenpruefungId).FirstAsync(abbruch);
        await PruefendAsync(pruefung, abbruch);
        x.Urteil = urteil;
        x.GeaendertVon(db.NeuerVorgang("Stichprobe beurteilt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Weiter("Gespeichert.", pruefung);
    }

    /// <param name="pruefungId">Prüfung.</param>
    /// <param name="buchungsnummer">Auf Wunsch die Nummer einer Buchung dieses Jahres.</param>
    /// <param name="text">Feststellung oder Frage.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> FeststellenAsync(Guid pruefungId, int? buchungsnummer, string text, CancellationToken abbruch = default)
    {
        var p = await PruefendAsync(pruefungId, abbruch);
        var t = Pflicht(text);
        Guid? buchung = null;
        if (buchungsnummer is { } n)
        {
            buchung = await db.Q<Buchung>().Where(b => b.Nummer == n && b.Tag.Year == p.Jahr).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(abbruch)
                      ?? throw new FachlicherFehler("BUCHUNG_UNBEKANNT", $"Die Buchung B{n} gibt es in diesem Jahr nicht.");
        }

        var f = new Feststellung { KassenpruefungId = pruefungId, BuchungId = buchung, Text = t };
        f.AngelegtVon(db.NeuerVorgang("Feststellung eingetragen", ausfuehrung, zeit));
        db.Add(f);
        await db.SaveChangesAsync(abbruch);
        return Weiter("Eingetragen. Die Kasse kann hier antworten.", pruefungId);
    }

    /// <summary>Antwort der Kasse oder Nachfrage der Kassenprüfung.</summary>
    public async Task<NaechsteSchritte> AntwortenAsync(Guid feststellungId, string text, CancellationToken abbruch = default)
    {
        var f = await db.Q<Feststellung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == feststellungId, abbruch) ?? throw Unbekannt();
        if (!(await buchhaltung.DarfFuehrenAsync(abbruch)).Erlaubt)
        {
            await PruefendAsync(f.KassenpruefungId, abbruch);
        }

        if (f.Beendet || await db.Q<Kassenpruefung>().AnyAsync(p => p.Id == f.KassenpruefungId && p.BeendetDurchId != null, abbruch))
        {
            throw new FachlicherFehler("ERLEDIGT", "Diese Feststellung ist schon erledigt oder die Prüfung beendet.");
        }

        var a = new Feststellungsantwort { FeststellungId = feststellungId, Text = Pflicht(text) };
        a.Durch(db.NeuerVorgang("Auf Feststellung geantwortet", ausfuehrung, zeit));
        db.Add(a);
        await db.SaveChangesAsync(abbruch);
        return Weiter("Die Antwort ist eingetragen.", f.KassenpruefungId);
    }

    public async Task<NaechsteSchritte> ErledigenAsync(Guid feststellungId, CancellationToken abbruch = default)
    {
        var f = await db.Q<Feststellung>().FirstOrDefaultAsync(x => x.Id == feststellungId && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        await PruefendAsync(f.KassenpruefungId, abbruch);
        f.BeendetVon(db.NeuerVorgang("Feststellung erledigt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Weiter("Erledigt.", f.KassenpruefungId);
    }

    // ---- Bericht ----

    /// <summary>Schreibt den Bericht und beendet die Prüfung; das Leserecht der Kassenprüfung endet damit.</summary>
    public async Task<NaechsteSchritte> BerichtenAsync(Guid pruefungId, bool entlastungEmpfohlen, string? bemerkung, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var p = await PruefendAsync(pruefungId, abbruch);
        var a = await AnsichtAsync(pruefungId, abbruch);
        if (!a.Abgeschlossen)
        {
            throw new FachlicherFehler("JAHR_OFFEN", $"Die Kasse muss das Jahr {p.Jahr} zuerst abschließen, damit sich die geprüften Zahlen nicht mehr ändern.", "Kassenwart/in");
        }

        if (a.Punkte.Count(x => x.Urteil is null) + a.Stichprobe.Count(x => x.Urteil is null) is > 0 and var offen)
        {
            throw new FachlicherFehler("PRUEFUNG_UNVOLLSTAENDIG", $"{offen} {(offen == 1 ? "Punkt ist" : "Punkte sind")} noch nicht beurteilt.");
        }

        if (bemerkung?.Length > 4000)
        {
            throw new FachlicherFehler("ZU_LANG", "Die Bemerkung ist zu lang (höchstens 4000 Zeichen).");
        }

        var vorgang = db.NeuerVorgang("Prüfbericht erstellt", ausfuehrung, zeit);
        var bericht = new Pruefbericht { KassenpruefungId = p.Id, EntlastungEmpfohlen = entlastungEmpfohlen, Bemerkung = string.IsNullOrWhiteSpace(bemerkung) ? null : bemerkung.Trim() };
        bericht.Inhalt = pdf.Erzeugen(await SchriftstueckAsync(a, bericht, abbruch));
        bericht.Durch(vorgang);
        db.Add(bericht);
        p.BeendetVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Weiter($"Der Prüfbericht {p.Jahr} ist fertig. Bitte drucken und unterschreiben. Der Vorstand kann ihn zum Punkt „Entlastung“ der nächsten Versammlung legen.");
    }

    public async Task<(string Name, byte[] Inhalt)> BerichtAsync(Guid pruefungId, CancellationToken abbruch = default)
    {
        (await DarfSehenAsync(abbruch)).Sicherstellen();
        var b = await (from x in db.Q<Pruefbericht>()
                       join p in db.Q<Kassenpruefung>() on x.KassenpruefungId equals p.Id
                       where p.Id == pruefungId
                       select new { p.Jahr, x.Inhalt }).FirstOrDefaultAsync(abbruch) ?? throw Unbekannt();
        return ($"pruefbericht-{b.Jahr}.pdf", b.Inhalt);
    }

    // ---- Bericht zur Entlastung (UC-2206) ----

    /// <summary>Kommende Versammlungen des Vereins mit dem Punkt „Entlastung“; leer, wer keine Versammlung vorbereitet.</summary>
    public async Task<IReadOnlyList<Entlastungspunkt>> EntlastungspunkteAsync(Guid pruefungId, CancellationToken abbruch = default)
    {
        (await DarfSehenAsync(abbruch)).Sicherstellen();
        if (!(await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt)
        {
            return [];
        }

        var berichte = db.Q<Pruefbericht>().Where(b => b.KassenpruefungId == pruefungId).Select(b => b.Id);
        var verein = db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId);
        return (await (from p in db.Q<Tagesordnungspunkt>()
                       join v in db.Q<Versammlung>() on p.VersammlungId equals v.Id
                       join r in db.Q<Veranstaltung>() on v.VeranstaltungId equals r.Id
                       where p.Art == Punktart.Entlastung && p.BeendetDurchId == null && v.BeendetDurchId == null && v.GeschlossenDurchId == null && r.BeendetDurchId == null && r.ErsterTag.AddDays(v.Tagversatz) >= Heute && verein.Contains(r.EinheitId)
                       orderby r.ErsterTag.AddDays(v.Tagversatz), p.Reihenfolge
                       select new { p.Id, p.Titel, Name = v.Bezeichnung ?? r.Name, Datum = r.ErsterTag.AddDays(v.Tagversatz), Liegt = db.Q<Versammlungsunterlage>().Any(u => u.TagesordnungspunktId == p.Id && u.PruefberichtId != null && berichte.Contains(u.PruefberichtId.Value)) }).ToListAsync(abbruch))
            .Select(x => new Entlastungspunkt(x.Id, $"{x.Name} am {x.Datum:dd.MM.yyyy}: {x.Titel}", x.Liegt)).ToList();
    }

    /// <summary>Legt den fertigen Bericht als Unterlage zum Punkt „Entlastung“: ein Verweis, keine Kopie. Ihn lesen dann alle, die zur Versammlung gehören.</summary>
    public async Task<NaechsteSchritte> ZurEntlastungLegenAsync(Guid pruefungId, Guid punktId, CancellationToken abbruch = default)
    {
        var punkt = (await EntlastungspunkteAsync(pruefungId, abbruch)).FirstOrDefault(p => p.PunktId == punktId) ?? throw new FachlicherFehler("PUNKT_FEHLT", "Den Bericht legt der Vorstand zu einer kommenden Versammlung mit dem Punkt „Entlastung“.", "Vorstand");
        if (punkt.Liegt)
        {
            throw new FachlicherFehler("SCHON_DORT", "Der Bericht liegt schon bei diesem Punkt.");
        }

        var bericht = await (from b in db.Q<Pruefbericht>()
                             join p in db.Q<Kassenpruefung>() on b.KassenpruefungId equals p.Id
                             where p.Id == pruefungId
                             select new { b.Id, p.Jahr }).FirstOrDefaultAsync(abbruch) ?? throw new FachlicherFehler("KEIN_BERICHT", "Der Bericht der Kassenprüfung ist noch nicht fertig.", "Kassenprüfung");
        var u = new Versammlungsunterlage { TagesordnungspunktId = punktId, Dateiname = $"pruefbericht-{bericht.Jahr}.pdf", Format = Dateiformat.Pdf, PruefberichtId = bericht.Id };
        u.Durch(db.NeuerVorgang("Prüfbericht zur Versammlung gelegt", ausfuehrung, zeit));
        db.Add(u);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Prüfbericht {bericht.Jahr} liegt bei „{punkt.Text}“.", new Folgeschritt("Versammlungen", "veranstaltungen?t.enthaelt=Versammlung", true));
    }

    private async Task<Schriftstueck> SchriftstueckAsync(Pruefungsansicht a, Pruefbericht b, CancellationToken abbruch)
    {
        var verein = await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        var anschrift = await db.Gueltig<Vereinsanschrift>(Heute).FirstOrDefaultAsync(abbruch);
        var namen = (await Zahlerregel.NamenAsync(db, Heute, await PruefendeAsync(abbruch), abbruch)).Values.Order(StringComparer.CurrentCulture).ToList();
        var offen = a.Feststellungen.Where(f => !f.Erledigt).ToList();
        var absaetze = new List<Absatz>
        {
            new($"Wir haben die Kasse für das Jahr {a.Jahr} geprüft."),
            new(string.Join('\n', Enum.GetValues<Sphaere>().Where(s => a.Zahlen.Zeilen.Any(z => z.Sphaere == s)).Select(s => $"{Anzeige.Text(s)}: {Geld.Text(a.Zahlen.Ergebnis(s))}").Append($"Ergebnis des Jahres: {Geld.Text(a.Zahlen.Ergebnis())}")
                .Concat(a.Kontostand is { } k ? [$"Kontostand am {k.Tag:dd.MM.yyyy}: {Geld.Text(k.Cent)}"] : []).Concat(a.Kassen.Select(k => $"Barkasse „{k.Name}“ zum Jahresende: {Geld.Text(k.BestandCent)}"))), Fett: true),
            new(a.Stichprobe.Count == 0 ? "Eine Stichprobe wurde nicht gezogen." : $"In der Stichprobe waren {a.Stichprobe.Count} Buchungen, davon {a.Stichprobe.Count(s => s.Urteil == Pruefurteil.Beanstandet)} beanstandet " +
                $"(Startwert {string.Join(", ", a.Stichprobe.Select(s => s.Startwert).Distinct())})."),
            new(a.Feststellungen.Count == 0 ? "Es gibt keine Feststellungen." : $"Feststellungen: {a.Feststellungen.Count}, davon erledigt: {a.Feststellungen.Count - offen.Count}."),
        };
        absaetze.AddRange(offen.Select(f => new Absatz($"Offen: {f.Text}{(f.Buchung is { } n ? $" (Buchung B{n})" : "")}")));
        if (b.Bemerkung is { } bemerkung)
        {
            absaetze.AddRange(bemerkung.ReplaceLineEndings("\n").Split("\n\n").Select(t => new Absatz(t)));
        }

        absaetze.Add(new(b.EntlastungEmpfohlen ? "Wir empfehlen der Versammlung, den Vorstand zu entlasten." : "Wir empfehlen der Versammlung nicht, den Vorstand zu entlasten.", Fett: true));
        absaetze.AddRange(namen.Select(n => new Absatz($"\n\n______________________________________________\n{(n.Split(", ") is [var nach, var vor] ? $"{vor} {nach}" : n)}, Kassenprüfung")));
        return new(anschrift is null ? [verein] : [verein, $"{anschrift.Strasse}, {anschrift.Postleitzahl} {anschrift.Ort}"], ["An die Versammlung"], $"{Heute:dd.MM.yyyy}", $"Bericht der Kassenprüfung {a.Jahr}", absaetze,
            [new("Prüfliste", ["Punkt", "Ergebnis"], a.Punkte.Select(x => (IReadOnlyList<string>)[x.Text, x.Urteil is { } u ? Anzeige.Text(u) : "offen"]).ToList())]);
    }

    private static NaechsteSchritte Weiter(string meldung, Guid? pruefung = null) =>
        NaechsteSchritte.Mit(meldung, new Folgeschritt(pruefung is null ? "Kassenprüfung" : "Weiter prüfen", pruefung is null ? "/finanzen/pruefung" : $"/finanzen/pruefung/{pruefung}", true));

    private static string Pflicht(string? text) => string.IsNullOrWhiteSpace(text) ? throw new FachlicherFehler("ANGABE_FEHLT", "Bitte einen Text angeben.")
        : text.Trim() is { Length: <= 1000 } t ? t : throw new FachlicherFehler("ZU_LANG", "Der Text ist zu lang (höchstens 1000 Zeichen).");

    private static FachlicherFehler Unbekannt() => new("PRUEFUNG_UNBEKANNT", "Das gibt es hier nicht (mehr).");
}
