using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Zahlungen;

namespace VereinPerfekt.Application.Finanzen;

public enum Forderungsstand
{
    [Description("offen")]
    Offen,
    [Description("im Einzug")]
    ImEinzug,
    [Description("Lastschrift zurückgegeben")]
    Zurueckgegeben,
    [Description("bezahlt")]
    Bezahlt,
}

/// <summary>Forderung mit allem, was über ihre Bezahlung bekannt ist. <paramref name="Hindernis"/>: warum sie gerade nicht eingezogen werden kann.</summary>
/// <param name="ZahlerPersonId">Leer, wenn ein Gast zahlt.</param>
public sealed record OffeneForderung(Guid Id, int Nummer, Guid? ZahlerPersonId, string Zahler, DateOnly Faellig, long BetragCent, long GezahltCent, Forderungsstand Stand,
    string? Hindernis, int Erinnerungen = 0, DateOnly? ErinnertBis = null)
{
    public long OffenCent => BetragCent - GezahltCent;
}

/// <summary>Angaben für eine Überweisung; <paramref name="GiroCode"/> ist der Inhalt des QR-Codes.</summary>
public sealed record Ueberweisungsangaben(string Empfaenger, string Iban, string Verwendungszweck, string GiroCode);

/// <summary>Eigene Forderung. Ohne <paramref name="Ueberweisung"/> ist nichts zu tun: bezahlt oder der Einzug kommt von selbst.</summary>
public sealed record MeinBeitrag(OffeneForderung Forderung, IReadOnlyList<Positionszeile> Positionen, string? Konto, Ueberweisungsangaben? Ueberweisung);

public sealed record Einzugszeile(Guid Id, DateOnly Ausfuehrung, int Lastschriften, long SummeCent, bool Verworfen, int Gebucht);

public sealed record Lastschriftzeile(Guid Id, int Forderung, Guid ZahlerPersonId, string Zahler, string Konto, long BetragCent, DateOnly? GebuchtAm, DateOnly? ZurueckAm, string? Grund);

public sealed record Einzugsansicht(Einzugszeile Einzug, IReadOnlyList<Lastschriftzeile> Lastschriften);

public sealed record Kontoentwurf(string Kontoinhaber, string Iban, string? Bic, string? GlaeubigerId, int VorankuendigungTage);

public sealed record Mandatsentwurf(string Kontoinhaber, string Iban, string? Bic, DateOnly UnterschriebenAm, string? Referenz = null);

/// <summary>
/// Vereinskonto, SEPA-Mandate, Lastschrifteinzug und Zahlungseingänge (FA-302, FA-315). Eingezogen wird nur, was über einen freigegebenen
/// Beitragslauf gefordert ist. Alles darf nur die Kasse; die übrigen Berechtigten lesen mit.
/// </summary>
public sealed class ZahlungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang)
{
    internal const string Sperre = "Zahlungsverkehr";

    /// <summary>So viel Zeit lässt eine Zahlungserinnerung mindestens.</summary>
    public const int MindestfristTage = 7;

    private const long HoechsteRueckgabekostenCent = 2000;

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfLesenAsync(CancellationToken abbruch = default) => Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch);

    public Task<Freigabe> DarfFuehrenAsync(CancellationToken abbruch = default) => Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch);

    // ---- Vereinskonto ----

    public async Task<Vereinskonto?> KontoAsync(CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        return await KontoAsync(db, Heute, abbruch);
    }

    internal static Task<Vereinskonto?> KontoAsync(Datenbank db, DateOnly tag, CancellationToken abbruch) =>
        db.Gueltig<Vereinskonto>(tag).AsNoTracking().FirstOrDefaultAsync(abbruch);

    public async Task<NaechsteSchritte> KontoAendernAsync(Kontoentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        BankverbindungPruefen(e.Kontoinhaber, e.Iban, e.Bic);
        if (!string.IsNullOrWhiteSpace(e.GlaeubigerId) && !Iban.GlaeubigerIdGueltig(e.GlaeubigerId))
        {
            throw new FachlicherFehler("GLAEUBIGER_ID_UNGUELTIG", "Die Gläubiger-ID stimmt nicht (Prüfziffer). Sie steht im Schreiben der Bundesbank.");
        }

        if (e.VorankuendigungTage is < 1 or > 60)
        {
            throw new FachlicherFehler("FRIST_UNGUELTIG", "Die Vorankündigung braucht 1 bis 60 Tage.");
        }

        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(x => x.Art == Einheitsart.Verein).Select(x => (Guid?)x.EinheitId).FirstOrDefaultAsync(abbruch)
                     ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");
        var bisher = await db.Q<Vereinskonto>().Where(k => k.EinheitId == verein && k.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Vereinskonto
        {
            EinheitId = verein, Kontoinhaber = e.Kontoinhaber.Trim(), Iban = Iban.Normalisieren(e.Iban), Bic = Leer(e.Bic), GlaeubigerId = Leer(e.GlaeubigerId),
            VorankuendigungTage = e.VorankuendigungTage,
        }, Heute, null, db.NeuerVorgang("Vereinskonto geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Das Vereinskonto ist gespeichert.", new Folgeschritt("Zu den Finanzen", "/finanzen", true));
    }

    // ---- Mandate ----

    public async Task<SepaMandat?> MandatAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        return await db.Q<SepaMandat>().AsNoTracking().FirstOrDefaultAsync(m => m.PersonId == personId && m.BeendetDurchId == null, abbruch);
    }

    /// <summary>Trägt ein unterschriebenes Mandat ein; ein bisheriges endet damit.</summary>
    public async Task<NaechsteSchritte> MandatErfassenAsync(Guid personId, Mandatsentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        BankverbindungPruefen(e.Kontoinhaber, e.Iban, e.Bic);
        if (e.UnterschriebenAm > Heute || e.UnterschriebenAm.AddMonths(SepaMandat.VerfallMonate) < Heute)
        {
            throw new FachlicherFehler("UNTERSCHRIFT_DATUM", "Das Datum der Unterschrift liegt in der Zukunft oder mehr als 36 Monate zurück.");
        }

        if (!(await Personen.Familienrechte.VolljaehrigeAsync(db, Heute, [personId], abbruch)).Contains(personId))
        {
            throw new FachlicherFehler("ZAHLER_MINDERJAEHRIG", "Ein Mandat kann nur eine volljährige Person erteilen.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var referenz = SepaDatei.Text(e.Referenz, 35).ToUpperInvariant();
        if (referenz.Length == 0)
        {
            referenz = $"VP-{await db.Q<SepaMandat>().CountAsync(abbruch) + 1:00000}";
        }

        if (await db.Q<SepaMandat>().AnyAsync(m => m.Referenz == referenz, abbruch))
        {
            throw new FachlicherFehler("REFERENZ_VERGEBEN", $"Die Mandatsreferenz „{referenz}“ gibt es schon.");
        }

        var vorgang = db.NeuerVorgang("SEPA-Mandat erfasst", ausfuehrung, zeit);
        if (await db.Q<SepaMandat>().FirstOrDefaultAsync(m => m.PersonId == personId && m.BeendetDurchId == null, abbruch) is { } alt)
        {
            alt.BeendetVon(vorgang);
            await db.SaveChangesAsync(abbruch);   // erst beenden: höchstens ein gültiges Mandat je Person
        }

        var mandat = new SepaMandat
        {
            PersonId = personId, Referenz = referenz, Kontoinhaber = e.Kontoinhaber.Trim(), Iban = Iban.Normalisieren(e.Iban), Bic = Leer(e.Bic), UnterschriebenAm = e.UnterschriebenAm,
        };
        mandat.AngelegtVon(vorgang);
        db.Add(mandat);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Das Mandat {referenz} ist eingetragen.", new Folgeschritt("Offene Forderungen", "/finanzen/offen", true));
    }

    public async Task<NaechsteSchritte> MandatWiderrufenAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var mandat = await db.Q<SepaMandat>().FirstOrDefaultAsync(m => m.PersonId == personId && m.BeendetDurchId == null, abbruch)
                     ?? throw new FachlicherFehler("KEIN_MANDAT", "Es gibt kein gültiges Mandat.");
        mandat.BeendetVon(db.NeuerVorgang("SEPA-Mandat widerrufen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Das Mandat {mandat.Referenz} ist beendet. Künftig wird überwiesen.", new Folgeschritt("Offene Forderungen", "/finanzen/offen", true));
    }

    // ---- Vorankündigung (aufgerufen von der Freigabe des Beitragslaufs, in deren Transaktion) ----

    /// <summary>Stellt je Forderung eine Mail ein: Ankündigung des Einzugs oder Bitte um Überweisung. Liefert, wer keine Mailadresse hat.</summary>
    internal async Task<int> AnkuendigenAsync(Vorgang vorgang, IReadOnlyCollection<(Forderung Forderung, Zahlervorschau Zahler)> forderungen, Laufart art, Abrechnungszeitraum zeitraum, CancellationToken abbruch)
    {
        if (await KontoAsync(db, Heute, abbruch) is not { } konto)
        {
            return forderungen.Count;
        }

        var personen = forderungen.Select(f => f.Forderung.Zahler).ToList();
        var mandate = konto.GlaeubigerId is null ? [] : await GueltigeMandateAsync(personen, abbruch);
        var vertretung = await Personen.Familienrechte.ZustellberechtigteAsync(db, Heute, personen, abbruch);   // z. B. rechtliche Betreuung
        var mails = await postausgang.MailadressenAsync([.. personen, .. vertretung.SelectMany(g => g)], abbruch);
        var verein = await Verein.VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        var (betreff, wofuer) = art switch
        {
            Laufart.Pflichtstunden => ($"Ersatzbetrag {zeitraum.Text}", $"der Ersatzbetrag für nicht geleistete Pflichtstunden {zeitraum.Von.Year}"),
            Laufart.Termine => ($"Beitrag, {zeitraum.Text}", $"der Beitrag je besuchtem Termin im {Terminabrechnung.Quartal(zeitraum.Von).Text}"),
            _ => ($"Beitrag {zeitraum.Text}", $"der Beitrag für {zeitraum.Text}"),
        };
        var ohne = 0;
        foreach (var (f, z) in forderungen)
        {
            var empfaenger = vertretung[f.Zahler].Append(f.Zahler).Where(mails.ContainsKey).Distinct().ToList();
            ohne += empfaenger.Count == 0 ? 1 : 0;
            var posten = string.Join("\n", z.Posten.Select(p => $"- {p.Mitglied}: {p.Posten.Text}, {Geld.Text(p.Posten.BetragCent)}"));
            var zahlung = mandate.TryGetValue(f.Zahler, out var m)
                ? $"Wir buchen den Betrag am {Bankkalender.Ab(f.Faellig):dd.MM.yyyy} oder kurz danach vom Konto {Iban.Verdeckt(m.Iban)} ab.\n" +
                  $"Mandatsreferenz: {m.Referenz}\nGläubiger-ID: {konto.GlaeubigerId}\n\nSie müssen nichts tun."
                : $"Bitte überweisen Sie bis zum {f.Faellig:dd.MM.yyyy} an:\n{konto.Kontoinhaber}\nIBAN: {Iban.Lesbar(konto.Iban)}\nVerwendungszweck: {Verwendungszweck(f.Nummer)}";
            var text = $"Guten Tag,\n\n{wofuer} beträgt {Geld.Text(z.SummeCent)}:\n\n{posten}\n\n{zahlung}\n\n" +
                       $"Wenn der Betrag gerade nicht passt, melden Sie sich bitte bei der Kasse. Das bleibt vertraulich.\n\nViele Grüße\n{verein}";
            foreach (var p in empfaenger)
            {
                postausgang.Einstellen(vorgang, p, Zustellweg.Mail, mails[p], $"{verein}: {betreff}", text, "Beitrag");
            }
        }

        return ohne;
    }

    /// <summary>Wann der Einzug frühestens sein darf, damit die Vorankündigung rechtzeitig kommt; ohne Lastschrift heute.</summary>
    internal static async Task<DateOnly> FruehesteFaelligkeitAsync(Datenbank db, DateOnly heute, CancellationToken abbruch) =>
        await KontoAsync(db, heute, abbruch) is { GlaeubigerId: not null } k ? heute.AddDays(k.VorankuendigungTage) : heute;

    internal static string Verwendungszweck(int forderung, bool gast = false, bool sponsor = false) => $"{(sponsor ? "Rechnung" : gast ? "Bestellung" : "Beitrag")} RE{forderung}";

    private async Task<Dictionary<Guid, SepaMandat>> GueltigeMandateAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        await db.Q<SepaMandat>().AsNoTracking().Include(m => m.AngelegtDurch).Where(m => personen.Contains(m.PersonId) && m.BeendetDurchId == null).ToDictionaryAsync(m => m.PersonId, abbruch);

    // ---- Offene Forderungen ----

    /// <summary>Nicht stornierte Forderungen, zuerst die ältesten; auf Wunsch auch bezahlte.</summary>
    public async Task<IReadOnlyList<OffeneForderung>> ForderungenAsync(bool auchBezahlte = false, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        return (await StaendeAsync(null, Heute, abbruch)).Select(s => s.Zeile).Where(z => auchBezahlte || z.Stand != Forderungsstand.Bezahlt).ToList();
    }

    /// <summary>Auch bezahlte, ohne Rechteprüfung.</summary>
    internal async Task<List<OffeneForderung>> AlleForderungenAsync(CancellationToken abbruch) => (await StaendeAsync(null, Heute, abbruch)).Select(s => s.Zeile).ToList();

    /// <param name="Zeile">Anzeige.</param>
    /// <param name="Mandat">Gültiges Mandat der zahlenden Person.</param>
    /// <param name="Angekuendigt">Der Einzug stand schon in der Beitragsmail; sonst kündigt ihn erst der Einzug an.</param>
    private sealed record Stand(OffeneForderung Zeile, SepaMandat? Mandat, bool Angekuendigt);

    private async Task<List<Stand>> StaendeAsync(Guid? nur, DateOnly einzugAm, CancellationToken abbruch)
    {
        var forderungen = await (from f in db.Q<Forderung>()
                                 where (nur == null || f.Id == nur) && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)
                                 orderby f.Nummer
                                 select new
                                 {
                                     f.Id, f.Nummer, f.ZahlerPersonId, Zahler = f.ZahlerPersonId ?? f.BestellungId ?? f.OrganisationId!.Value, f.Faellig, f.Vorgang.Zeitpunkt, Betrag = db.Q<Forderungsposition>().Where(p => p.ForderungId == f.Id).Sum(p => p.BetragCent),
                                     Ware = db.Q<Forderungsposition>().Any(p => p.ForderungId == f.Id && p.Art == Positionsart.Ware),
                                 }).ToListAsync(abbruch);
        var ids = forderungen.Select(f => f.Id).ToList();
        var zahlungen = (await db.Q<Zahlung>().AsNoTracking().Where(z => ids.Contains(z.ForderungId)).ToListAsync(abbruch)).ToLookup(z => z.ForderungId);
        var lastschriften = (await (from l in db.Q<Lastschrift>()
                                    join e in db.Q<Lastschriftlauf>() on l.LastschriftlaufId equals e.Id
                                    where ids.Contains(l.ForderungId) && e.BeendetDurchId == null
                                    select l).AsNoTracking().ToListAsync(abbruch)).ToLookup(l => l.ForderungId);
        var personen = forderungen.Select(f => f.ZahlerPersonId).OfType<Guid>().Distinct().ToList();
        var online = (await OnlinezahlungsDienst.Laufende(db).Where(o => ids.Contains(o.ForderungId)).Select(o => o.ForderungId).ToListAsync(abbruch)).ToHashSet();
        var mandate = await GueltigeMandateAsync(personen, abbruch);
        var tage = (await KontoAsync(db, Heute, abbruch))?.VorankuendigungTage ?? 0;
        var einzugSeit = await db.Q<Vereinskonto>().Where(k => k.GlaeubigerId != null).MinAsync(k => (DateTimeOffset?)k.ErfasstDurch.Zeitpunkt, abbruch);
        var mandatIds = mandate.Values.Select(m => m.Id).ToList();
        var genutzt = await (from l in db.Q<Lastschrift>()
                             join e in db.Q<Lastschriftlauf>() on l.LastschriftlaufId equals e.Id
                             where mandatIds.Contains(l.SepaMandatId) && e.BeendetDurchId == null
                             group e.Ausfuehrung by l.SepaMandatId into g
                             select new { g.Key, Zuletzt = g.Max() }).ToDictionaryAsync(g => g.Key, g => g.Zuletzt, abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, forderungen.Select(f => f.Zahler).Distinct().ToList(), abbruch);
        var erinnert = (await db.Q<Zahlungserinnerung>().Where(e => ids.Contains(e.ForderungId)).GroupBy(e => e.ForderungId)
            .Select(g => new { g.Key, Zahl = g.Count(), Bis = g.Max(e => e.ZahlbarBis) }).ToListAsync(abbruch)).ToDictionary(e => e.Key);
        // Kosten einer Rücklastschrift nicht wieder von dem Konto holen, das sie ausgelöst hat
        var kostenMandat = await (from p in db.Q<Forderungsposition>()
                                  join l in db.Q<Lastschrift>() on p.LastschriftId equals l.Id
                                  where ids.Contains(p.ForderungId)
                                  select new { p.ForderungId, l.SepaMandatId }).ToDictionaryAsync(p => p.ForderungId, p => p.SepaMandatId, abbruch);
        return forderungen.Select(f =>
        {
            var gezahlt = zahlungen[f.Id].Sum(z => z.BetragCent);
            var gebucht = zahlungen[f.Id].Where(z => z.LastschriftId is not null).ToLookup(z => z.LastschriftId!.Value, z => z.BetragCent);
            var zurueck = lastschriften[f.Id].Where(l => gebucht[l.Id].Any(b => b < 0)).ToList();
            var mandat = f.ZahlerPersonId is { } zahler ? mandate.GetValueOrDefault(zahler) : null;
            var stand = gezahlt >= f.Betrag ? Forderungsstand.Bezahlt
                : lastschriften[f.Id].Any(l => !gebucht[l.Id].Any()) ? Forderungsstand.ImEinzug
                : zurueck.Count > 0 ? Forderungsstand.Zurueckgegeben : Forderungsstand.Offen;
            // Zu einer Bestellung im Shop gibt es keine Beitragsmail, die den Einzug schon ankündigt.
            var angekuendigt = !f.Ware && mandat is not null && mandat.AngelegtDurch.Zeitpunkt <= f.Zeitpunkt && einzugSeit <= f.Zeitpunkt;
            var hindernis = stand switch
            {
                Forderungsstand.Bezahlt or Forderungsstand.ImEinzug => Anzeige.Text(stand),
                _ when mandat is null => "kein Mandat",
                _ when online.Contains(f.Id) => "Online-Zahlung begonnen",
                // Nach einer Rückgabe nicht noch einmal vom selben Konto versuchen, das kostet wieder Gebühren.
                _ when zurueck.Any(l => l.SepaMandatId == mandat.Id) || kostenMandat.GetValueOrDefault(f.Id) == mandat.Id => "Lastschrift mit diesem Mandat wurde zurückgegeben",
                _ when (genutzt.TryGetValue(mandat.Id, out var zuletzt) ? zuletzt : mandat.GenutztVorher).AddMonths(SepaMandat.VerfallMonate) < einzugAm =>
                    "Mandat verfallen (36 Monate nicht genutzt)",
                _ when f.Faellig > einzugAm => $"erst am {f.Faellig:dd.MM.yyyy} fällig",
                _ when !angekuendigt && einzugAm < Heute.AddDays(tage) => $"noch nicht angekündigt, Einzug frühestens am {Bankkalender.Ab(Heute.AddDays(tage)):dd.MM.yyyy}",
                _ => null,
            };
            return new Stand(new(f.Id, f.Nummer, f.ZahlerPersonId, namen[f.Zahler], f.Faellig, f.Betrag, gezahlt, stand, hindernis,
                erinnert.GetValueOrDefault(f.Id)?.Zahl ?? 0, erinnert.GetValueOrDefault(f.Id)?.Bis), mandat, angekuendigt);
        }).ToList();
    }

    /// <summary>Lastschriften in nicht verworfenen Einzügen, die noch nicht gebucht sind.</summary>
    internal static IQueryable<Lastschrift> OffeneLastschriften(Datenbank db) =>
        from l in db.Q<Lastschrift>()
        join e in db.Q<Lastschriftlauf>() on l.LastschriftlaufId equals e.Id
        where e.BeendetDurchId == null && !db.Q<Zahlung>().Any(z => z.LastschriftId == l.Id)
        select l;

    // ---- Eigene Beiträge ----

    /// <summary>Was die angemeldete Person für sich und ihre Familie zahlt, mit dem Weg zum Bezahlen.</summary>
    public async Task<IReadOnlyList<MeinBeitrag>> MeineAsync(CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } ich)
        {
            throw new FachlicherFehler("KEIN_ZUGRIFF", "Bitte anmelden.");
        }

        var eigene = await db.Q<Forderung>().Where(f => f.ZahlerPersonId == ich).Select(f => f.Id).ToListAsync(abbruch);
        var konto = await KontoAsync(db, Heute, abbruch);
        var positionen = (await db.Q<Forderungsposition>().AsNoTracking().Where(p => eigene.Contains(p.ForderungId)).OrderBy(p => p.Id).ToListAsync(abbruch)).ToLookup(p => p.ForderungId);
        var namen = await Zahlerregel.NamenAsync(db, Heute, positionen.SelectMany(g => g).Select(p => p.PersonId).OfType<Guid>().ToList(), abbruch);
        var ergebnis = new List<MeinBeitrag>();
        foreach (var id in eigene)
        {
            if ((await StaendeAsync(id, Bankkalender.Ab(Heute.AddYears(1)), abbruch)).FirstOrDefault() is not { } s)
            {
                continue;   // storniert
            }

            // Ohne Hindernis in einem Jahr: Der Einzug kommt von selbst.
            var zahlen = s.Zeile.Stand is Forderungsstand.Offen or Forderungsstand.Zurueckgegeben && (s.Zeile.Hindernis is not null || konto?.GlaeubigerId is null);
            ergebnis.Add(new(s.Zeile, positionen[id].Select(p => new Positionszeile(namen[p.PersonId!.Value], p.Text, p.BetragCent)).ToList(),
                s.Mandat is { } m ? Iban.Verdeckt(m.Iban) : null,
                zahlen && konto is not null ? Ueberweisung(konto, s.Zeile) : null));
        }

        return ergebnis.OrderByDescending(b => b.Forderung.Nummer).ToList();
    }

    private static Ueberweisungsangaben Ueberweisung(Vereinskonto konto, OffeneForderung f)
    {
        var zweck = Verwendungszweck(f.Nummer, f.ZahlerPersonId is null);
        return new(konto.Kontoinhaber, Iban.Lesbar(konto.Iban), zweck, GiroCode.Text(konto.Kontoinhaber, konto.Iban, konto.Bic, f.OffenCent, zweck));
    }

    /// <summary>Forderungen einer Bestellung mit dem Weg zum Bezahlen; die Rechte prüft der rufende Dienst (Link des Gastes).</summary>
    internal async Task<IReadOnlyList<(OffeneForderung Forderung, Ueberweisungsangaben? Ueberweisung)>> BestellungAsync(Guid bestellungId, CancellationToken abbruch)
    {
        var konto = await KontoAsync(db, Heute, abbruch);
        var liste = new List<(OffeneForderung, Ueberweisungsangaben?)>();
        foreach (var id in await db.Q<Forderung>().Where(f => f.BestellungId == bestellungId).OrderBy(f => f.Nummer).Select(f => f.Id).ToListAsync(abbruch))
        {
            if ((await StaendeAsync(id, Heute, abbruch)).FirstOrDefault()?.Zeile is { } f)
            {
                liste.Add((f, f.OffenCent > 0 && konto is not null ? Ueberweisung(konto, f) : null));
            }
        }

        return liste;
    }

    // ---- Zahlungen von Hand ----

    /// <summary>Überweisung oder Barzahlung; ein negativer Betrag ist eine Erstattung. Ohne Barkasse gilt die einzige.</summary>
    public async Task<NaechsteSchritte> ZahlungEintragenAsync(Guid forderungId, Zahlungsart art, long betragCent, DateOnly tag, Guid? barkasseId = null, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (art is not (Zahlungsart.Ueberweisung or Zahlungsart.Bar))
        {
            throw new FachlicherFehler("ART_UNGUELTIG", "Von Hand buchen Sie nur Überweisung und Barzahlung.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var f = (await StaendeAsync(forderungId, Heute, abbruch)).FirstOrDefault()?.Zeile ?? throw new FachlicherFehler("FORDERUNG_UNBEKANNT", "Diese Forderung gibt es nicht oder sie ist storniert.");
        await TagPruefenAsync(tag, abbruch);
        if (f.Stand == Forderungsstand.ImEinzug)
        {
            throw new FachlicherFehler("IM_EINZUG", "Für diese Forderung läuft eine Lastschrift. Bitte erst den Einzug buchen oder verwerfen.", abhilfe: new("Zu den Einzügen", "finanzen/einzug"));
        }

        var erstattbar = f.GezahltCent - await db.Q<Zahlung>().Where(z => z.ForderungId == forderungId && z.Art == Zahlungsart.Gutschein).SumAsync(z => z.BetragCent, abbruch);
        if (betragCent == 0 || betragCent > f.OffenCent || -betragCent > erstattbar)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", betragCent < 0
                ? $"Erstattet werden kann höchstens, was gezahlt ist ({Geld.Text(erstattbar)}{(erstattbar < f.GezahltCent ? ", ohne Gutschein" : "")})."
                : $"Offen sind {Geld.Text(f.OffenCent)}. Mehr oder nichts lässt sich nicht buchen.");
        }

        var kasse = art == Zahlungsart.Bar ? (await Kassenbuch.PruefenAsync(db, barkasseId, tag, betragCent, Heute, abbruch)).Kasse : (Guid?)null;
        Zahlung(forderungId, art, betragCent, tag, null, db.NeuerVorgang(betragCent < 0 ? "Erstattung eingetragen" : "Zahlung eingetragen", ausfuehrung, zeit), kasse);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var rest = f.OffenCent - betragCent;
        return NaechsteSchritte.Mit(rest == 0 ? $"Forderung {f.Nummer} ist bezahlt." : $"Gebucht. Für Forderung {f.Nummer} sind noch {Geld.Text(rest)} offen.",
            new Folgeschritt("Offene Forderungen", "/finanzen/offen", true));
    }

    // ---- Einzug ----

    /// <summary>Frühester sinnvoller Einzug: morgen oder die früheste Fälligkeit, am nächsten Bankgeschäftstag.</summary>
    public async Task<(DateOnly Ausfuehrung, IReadOnlyList<OffeneForderung> Forderungen)> EinzugVorschauAsync(DateOnly? ausfuehrung = null, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        var tag = ausfuehrung;
        if (tag is null)
        {
            var faellig = (await StaendeAsync(null, DateOnly.MaxValue.AddYears(-10), abbruch)).Where(s => s.Mandat is not null && s.Zeile.Stand is Forderungsstand.Offen)
                .Select(s => s.Zeile.Faellig).DefaultIfEmpty(Heute).Min();
            tag = faellig > Heute ? faellig : Heute.AddDays(1);
        }

        var am = Bankkalender.Ab(tag.Value);
        return (am, (await StaendeAsync(null, am, abbruch)).Select(s => s.Zeile).Where(z => z.Stand is Forderungsstand.Offen or Forderungsstand.Zurueckgegeben).ToList());
    }

    public async Task<(Guid EinzugId, NaechsteSchritte Schritte)> EinzugErstellenAsync(DateOnly am, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (am <= Heute || !Bankkalender.Geschaeftstag(am))
        {
            throw new FachlicherFehler("AUSFUEHRUNG_UNGUELTIG", "Der Einzug braucht einen Bankgeschäftstag ab morgen.");
        }

        if (await KontoAsync(db, Heute, abbruch) is not { GlaeubigerId: not null } konto)
        {
            throw KeinKonto();
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var bereit = (await StaendeAsync(null, am, abbruch)).Where(s => s.Zeile.Hindernis is null).ToList();
        if (bereit.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_EINZUZIEHEN", $"Zum {am:dd.MM.yyyy} gibt es nichts einzuziehen.");
        }

        var lauf = new Lastschriftlauf { Ausfuehrung = am };
        var vorgang = db.NeuerVorgang("Einzug erstellt", ausfuehrung, zeit);
        lauf.AngelegtVon(vorgang);
        db.Add(lauf);
        db.AddRange(bereit.Select(s => new Lastschrift { LastschriftlaufId = lauf.Id, ForderungId = s.Zeile.Id, SepaMandatId = s.Mandat!.Id, BetragCent = s.Zeile.OffenCent }));
        var ohne = await EinzugAnkuendigenAsync(vorgang, konto, bereit.Where(s => !s.Angekuendigt).ToList(), am, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return (lauf.Id, NaechsteSchritte.Mit($"{Anzahl(bereit.Count, "Lastschrift ist", "Lastschriften sind")} vorbereitet, zusammen {Geld.Text(bereit.Sum(s => s.Zeile.OffenCent))}." + OhneMail(ohne),
            new Folgeschritt("SEPA-Datei laden", $"/finanzen/einzug/{lauf.Id}", true)));
    }

    internal static string OhneMail(int anzahl) => anzahl == 0 ? string.Empty
        : $" {Anzahl(anzahl, "Person hat", "Personen haben")} keine Mailadresse: Bitte den Beitrag auf anderem Weg ankündigen.";

    private static string Anzahl(int n, string einzahl, string mehrzahl) => $"{n} {(n == 1 ? einzahl : mehrzahl)}";

    /// <summary>Für Forderungen, deren Beitragsmail noch um Überweisung bat, weil es das Mandat erst danach gab.</summary>
    private async Task<int> EinzugAnkuendigenAsync(Vorgang vorgang, Vereinskonto konto, List<Stand> liste, DateOnly am, CancellationToken abbruch)
    {
        var personen = liste.Select(s => s.Mandat!.PersonId).Distinct().ToList();   // eingezogen wird nur mit Mandat, also nie bei Gästen
        var mails = await postausgang.MailadressenAsync(personen, abbruch);
        var verein = await Verein.VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        foreach (var s in liste.Where(s => mails.ContainsKey(s.Mandat!.PersonId)))
        {
            postausgang.Einstellen(vorgang, s.Mandat!.PersonId, Zustellweg.Mail, mails[s.Mandat.PersonId], $"{verein}: Abbuchung am {am:dd.MM.yyyy}",
                $"Guten Tag,\n\nwir buchen {Geld.Text(s.Zeile.OffenCent)} für {Verwendungszweck(s.Zeile.Nummer)} am {am:dd.MM.yyyy} vom Konto {Iban.Verdeckt(s.Mandat.Iban)} ab. " +
                $"Bitte überweisen Sie nicht zusätzlich.\nMandatsreferenz: {s.Mandat.Referenz}\nGläubiger-ID: {konto.GlaeubigerId}\n\nViele Grüße\n{verein}", "Beitrag");
        }

        return personen.Count(p => !mails.ContainsKey(p));
    }

    public async Task<IReadOnlyList<Einzugszeile>> EinzuegeAsync(CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        return await EinzugszeilenAsync(null, abbruch);
    }

    private Task<List<Einzugszeile>> EinzugszeilenAsync(Guid? id, CancellationToken abbruch) =>
        db.Q<Lastschriftlauf>().Where(l => id == null || l.Id == id).OrderByDescending(l => l.Id).Select(l => new Einzugszeile(l.Id, l.Ausfuehrung,
            db.Q<Lastschrift>().Count(x => x.LastschriftlaufId == l.Id), db.Q<Lastschrift>().Where(x => x.LastschriftlaufId == l.Id).Sum(x => x.BetragCent), l.BeendetDurchId != null,
            db.Q<Lastschrift>().Count(x => x.LastschriftlaufId == l.Id && db.Q<Zahlung>().Any(z => z.LastschriftId == x.Id)))).ToListAsync(abbruch);

    public async Task<Einzugsansicht?> EinzugAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        if ((await EinzugszeilenAsync(id, abbruch)).FirstOrDefault() is not { } zeile)
        {
            return null;
        }

        var liste = await (from l in db.Q<Lastschrift>()
                           join f in db.Q<Forderung>() on l.ForderungId equals f.Id
                           join m in db.Q<SepaMandat>() on l.SepaMandatId equals m.Id
                           where l.LastschriftlaufId == id
                           orderby f.Nummer
                           select new { l.Id, f.Nummer, ZahlerPersonId = m.PersonId, m.Iban, l.BetragCent }).ToListAsync(abbruch);
        var ids = liste.Select(l => (Guid?)l.Id).ToList();
        var zahlungen = (await db.Q<Zahlung>().AsNoTracking().Include(z => z.Vorgang).Where(z => ids.Contains(z.LastschriftId)).ToListAsync(abbruch)).ToLookup(z => z.LastschriftId!.Value);
        var namen = await Zahlerregel.NamenAsync(db, Heute, liste.Select(l => l.ZahlerPersonId).ToList(), abbruch);
        return new(zeile, liste.Select(l =>
        {
            var zurueck = zahlungen[l.Id].FirstOrDefault(z => z.BetragCent < 0);
            return new Lastschriftzeile(l.Id, l.Nummer, l.ZahlerPersonId, namen[l.ZahlerPersonId], Iban.Verdeckt(l.Iban), l.BetragCent,
                zahlungen[l.Id].FirstOrDefault(z => z.BetragCent > 0)?.Buchungstag, zurueck?.Buchungstag, zurueck?.Vorgang.Grund);
        }).ToList());
    }

    /// <summary>
    /// Die pain.008-Datei zum Einreichen bei der Bank. Sie wird aus den gespeicherten Lastschriften erzeugt und ist bei jedem Abruf gleich: Das
    /// Vereinskonto gilt mit dem Stand, der beim Erstellen bekannt war.
    /// </summary>
    public async Task<(string Name, byte[] Inhalt)> DateiAsync(Guid einzugId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var lauf = await LaufAsync(einzugId, abbruch);
        if (lauf.Beendet)
        {
            throw new FachlicherFehler("EINZUG_VERWORFEN", "Dieser Einzug ist verworfen.");
        }

        var erstellt = lauf.AngelegtDurch.Zeitpunkt;
        var konto = await db.AlsStichtag<Vereinskonto>(DateOnly.FromDateTime(Vereinszeit.Lokal(erstellt)), erstellt).AsNoTracking().FirstOrDefaultAsync(abbruch);
        if (konto?.GlaeubigerId is null)
        {
            throw KeinKonto();
        }

        var posten = await EinzugspostenAsync(einzugId, abbruch);
        if (posten.Exists(p => p.Mandat.Iban.Length == 0))
        {
            throw new FachlicherFehler("BANKDATEN_GELOESCHT", "Die Bankdaten zu diesem Einzug sind nach Ablauf der Frist gelöscht; die Datei lässt sich nicht mehr erzeugen.");
        }

        return ($"lastschrift-{lauf.Ausfuehrung:yyyy-MM-dd}.xml", SepaDatei.Lastschrift(lauf.Id.ToString("N"), erstellt, lauf.Ausfuehrung, konto.Auftraggeber(),
            posten.Select(p => new Lastschriftposten(p.Id.ToString("N"), p.BetragCent, p.Mandat.Referenz, p.Mandat.UnterschriebenAm, p.Erst,
                p.Mandat.Kontoinhaber, p.Mandat.Iban, p.Mandat.Bic, Verwendungszweck(p.Nummer))).ToList()));
    }

    internal sealed record Einzugsposten(Guid Id, Guid ForderungId, int Nummer, Guid LaufId, DateOnly Ausfuehrung, long BetragCent, SepaMandat Mandat, bool Erst);

    /// <summary>Lastschriften eines oder aller nicht verworfenen Einzüge; <c>Erst</c> = erste Nutzung des Mandats.</summary>
    internal async Task<List<Einzugsposten>> EinzugspostenAsync(Guid? einzugId, CancellationToken abbruch)
    {
        var posten = await (from l in db.Q<Lastschrift>()
                            join lauf in db.Q<Lastschriftlauf>() on l.LastschriftlaufId equals lauf.Id
                            join f in db.Q<Forderung>() on l.ForderungId equals f.Id
                            join m in db.Q<SepaMandat>() on l.SepaMandatId equals m.Id
                            where (einzugId == null || lauf.Id == einzugId) && lauf.BeendetDurchId == null
                            orderby f.Nummer, l.Id
                            select new
                            {
                                l.Id, l.ForderungId, f.Nummer, LaufId = lauf.Id, lauf.Ausfuehrung, l.BetragCent, Mandat = m,
                                Frueher = (from x in db.Q<Lastschrift>()
                                           join e in db.Q<Lastschriftlauf>() on x.LastschriftlaufId equals e.Id
                                           where x.SepaMandatId == m.Id && e.BeendetDurchId == null && e.AngelegtDurch.Zeitpunkt < lauf.AngelegtDurch.Zeitpunkt
                                           select x.Id).Any(),
                            }).AsNoTracking().ToListAsync(abbruch);
        // Zwei Forderungen mit demselben neuen Mandat: Nur die erste ist die Erstlastschrift.
        var erste = new HashSet<(Guid, Guid)>();
        return posten.Select(p => new Einzugsposten(p.Id, p.ForderungId, p.Nummer, p.LaufId, p.Ausfuehrung, p.BetragCent, p.Mandat, !p.Frueher && erste.Add((p.LaufId, p.Mandat.Id)))).ToList();
    }

    /// <summary>Die Bank hat den Einzug gutgeschrieben: bucht alle noch offenen Lastschriften als bezahlt.</summary>
    public async Task<NaechsteSchritte> EinzugBuchenAsync(Guid einzugId, DateOnly tag, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var lauf = await LaufAsync(einzugId, abbruch);
        await TagPruefenAsync(tag, abbruch);
        if (lauf.Beendet || tag < lauf.Ausfuehrung)
        {
            throw new FachlicherFehler("NOCH_NICHT", lauf.Beendet ? "Dieser Einzug ist verworfen." : $"Der Einzug wird erst am {lauf.Ausfuehrung:dd.MM.yyyy} ausgeführt.");
        }

        var offen = await db.Q<Lastschrift>().AsNoTracking().Where(l => l.LastschriftlaufId == einzugId && !db.Q<Zahlung>().Any(z => z.LastschriftId == l.Id)).ToListAsync(abbruch);
        if (offen.Count == 0)
        {
            throw new FachlicherFehler("SCHON_GEBUCHT", "Dieser Einzug ist schon gebucht.");
        }

        var vorgang = db.NeuerVorgang("Einzug gebucht", ausfuehrung, zeit);
        offen.ForEach(l => Zahlung(l.ForderungId, Zahlungsart.Lastschrift, l.BetragCent, tag, l.Id, vorgang));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{offen.Count} Lastschriften über zusammen {Geld.Text(offen.Sum(l => l.BetragCent))} sind als bezahlt gebucht.",
            new Folgeschritt("Offene Forderungen", "/finanzen/offen", true));
    }

    /// <summary>Datei nicht eingereicht oder von der Bank abgelehnt: Die Forderungen sind wieder offen.</summary>
    public async Task<NaechsteSchritte> EinzugVerwerfenAsync(Guid einzugId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var lauf = await LaufAsync(einzugId, abbruch);
        if (lauf.Beendet || await db.Q<Lastschrift>().AnyAsync(l => l.LastschriftlaufId == einzugId && db.Q<Zahlung>().Any(z => z.LastschriftId == l.Id), abbruch))
        {
            throw new FachlicherFehler("SCHON_GEBUCHT", "Dieser Einzug ist schon gebucht oder verworfen.");
        }

        lauf.BeendetVon(db.NeuerVorgang("Einzug verworfen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Der Einzug ist verworfen, die Forderungen sind wieder offen.", new Folgeschritt("Neuer Einzug", "/finanzen/einzug", true));
    }

    /// <summary>Rücklastschrift (UC-303, Anfang): Die Forderung ist wieder offen und wird mit diesem Mandat nicht noch einmal eingezogen.</summary>
    public async Task<NaechsteSchritte> RueckgabeBuchenAsync(Guid lastschriftId, DateOnly tag, string? grund, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var l = await db.Q<Lastschrift>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == lastschriftId, abbruch) ?? throw new FachlicherFehler("LASTSCHRIFT_UNBEKANNT", "Diese Lastschrift gibt es nicht.");
        await TagPruefenAsync(tag, abbruch);
        var gebucht = await db.Q<Zahlung>().AsNoTracking().Where(z => z.LastschriftId == lastschriftId).ToListAsync(abbruch);
        if (gebucht.Sum(z => z.BetragCent) != l.BetragCent || gebucht.Any(z => z.Buchungstag > tag))
        {
            throw new FachlicherFehler("NICHT_GEBUCHT", "Zurückgegeben werden kann nur eine gebuchte Lastschrift, frühestens am Buchungstag.");
        }

        Zahlung(l.ForderungId, Zahlungsart.Lastschrift, -l.BetragCent, tag, l.Id, db.NeuerVorgang("Rücklastschrift", ausfuehrung, zeit, grund));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Die Rücklastschrift ist gebucht, die Forderung ist wieder offen.", new Folgeschritt("Offene Forderungen", "/finanzen/offen", true));
    }

    /// <summary>
    /// Freundliche Zahlungserinnerung mit neuer Frist (UC-303), nach einer Rücklastschrift auf Wunsch samt den Kosten der Bank als eigener Forderung.
    /// ⚑ prüfen: weitergeben darf der Verein nur, was ihm die Bank tatsächlich berechnet hat.
    /// </summary>
    public async Task<NaechsteSchritte> ErinnernAsync(Guid forderungId, DateOnly zahlbarBis, long kostenCent = 0, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (zahlbarBis < Heute.AddDays(MindestfristTage) || zahlbarBis > Heute.AddDays(90))
        {
            throw new FachlicherFehler("FRIST_UNGUELTIG", $"Bitte mindestens {MindestfristTage} und höchstens 90 Tage Zeit geben.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var f = (await StaendeAsync(forderungId, Heute, abbruch)).FirstOrDefault()?.Zeile ?? throw new FachlicherFehler("FORDERUNG_UNBEKANNT", "Diese Forderung gibt es nicht oder sie ist storniert.");
        if (f.ZahlerPersonId is not { } zahler || f.Stand is Forderungsstand.Bezahlt or Forderungsstand.ImEinzug || (f.Stand == Forderungsstand.Offen && f.Faellig >= Heute))
        {
            throw new FachlicherFehler("NICHTS_ZU_ERINNERN", "Erinnern können Sie Mitglieder an fällige offene Forderungen, nicht während eines Einzugs.");
        }

        if (f.ErinnertBis >= Heute)
        {
            throw new FachlicherFehler("FRIST_LAEUFT", $"Die letzte Erinnerung gibt noch Zeit bis zum {f.ErinnertBis:dd.MM.yyyy}.");
        }

        var konto = await KontoAsync(db, Heute, abbruch) ?? throw new FachlicherFehler("KEIN_KONTO", "Für die Überweisung fehlt das Vereinskonto.", abhilfe: new("Vereinskonto eintragen", "finanzen/konto"));
        var vorgang = db.NeuerVorgang("Zahlungserinnerung", ausfuehrung, zeit);
        var kosten = kostenCent == 0 ? null : await KostenFordernAsync(f, kostenCent, zahlbarBis, vorgang, abbruch);
        var e = new Zahlungserinnerung { ForderungId = forderungId, ZahlbarBis = zahlbarBis };
        e.Durch(vorgang);
        db.Add(e);

        var verein = await Verein.VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        var betroffen = (await Personen.Familienrechte.ZustellberechtigteAsync(db, Heute, [zahler], abbruch))[zahler].Append(zahler).Distinct().ToList();
        var mails = await postausgang.MailadressenAsync(betroffen, abbruch);
        var anlass = f.Stand == Forderungsstand.Zurueckgegeben ? "die Bank hat unsere Lastschrift zurückgegeben" : $"für die Forderung vom {f.Faellig:dd.MM.yyyy} ist noch kein Geld angekommen";
        var weitere = kosten is null ? "" : $"\n- {Geld.Text(kostenCent)} Kosten der Bank für die Rückgabe, Verwendungszweck: {Verwendungszweck(kosten.Nummer)}";
        var text = $"Guten Tag,\n\n{anlass}. Das kann viele Gründe haben.\n\nBitte überweisen Sie bis zum {zahlbarBis:dd.MM.yyyy} an:\n{konto.Kontoinhaber}\nIBAN: {Iban.Lesbar(konto.Iban)}\n" +
                   $"- {Geld.Text(f.OffenCent)}, Verwendungszweck: {Verwendungszweck(f.Nummer)}{weitere}\n\n" +
                   "Einfacher geht es unter „Meine Beiträge“: Dort steht ein QR-Code für die Banking-App. Wenn der Betrag gerade nicht passt, melden Sie sich bitte bei der Kasse. " +
                   $"Wir finden eine Lösung, und das bleibt vertraulich. Haben Sie schon gezahlt, ist alles gut.\n\nViele Grüße\n{verein}";
        var betreff = $"{verein}: {(f.Erinnerungen == 0 ? "" : $"{f.Erinnerungen + 1}. ")}Zahlungserinnerung";
        foreach (var (person, mail) in mails)
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, betreff, text, "Zahlungserinnerung");
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit(mails.Count > 0 ? $"Die Erinnerung geht per Mail an {f.Zahler}, Frist {zahlbarBis:dd.MM.yyyy}." : $"{f.Zahler} hat keine Mailadresse: Bitte anrufen oder schreiben. Frist {zahlbarBis:dd.MM.yyyy}.",
            [.. mails.Count > 0 ? [new Folgeschritt("Postausgang ansehen", "/postausgang", true)] : Array.Empty<Folgeschritt>(), new Folgeschritt("Offene Forderungen", "/finanzen/offen", mails.Count == 0)]);
    }

    private async Task<Forderung> KostenFordernAsync(OffeneForderung f, long cent, DateOnly faellig, Vorgang vorgang, CancellationToken abbruch)
    {
        var lastschrift = await (from z in db.Q<Zahlung>()
                                 where z.ForderungId == f.Id && z.LastschriftId != null && z.BetragCent < 0
                                 orderby z.Buchungstag descending, z.Id descending
                                 select z.LastschriftId).FirstOrDefaultAsync(abbruch)
                          ?? throw new FachlicherFehler("KEINE_RUECKGABE", "Kosten gibt es nur nach einer Rücklastschrift.");
        if (cent is < 0 or > HoechsteRueckgabekostenCent)
        {
            throw new FachlicherFehler("KOSTEN_UNGUELTIG", $"Weitergeben können Sie nur, was die Bank berechnet hat, höchstens {Geld.Text(HoechsteRueckgabekostenCent)}.");
        }

        if (await db.Q<Forderungsposition>().AnyAsync(p => p.LastschriftId == lastschrift && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == p.ForderungId), abbruch))
        {
            throw new FachlicherFehler("SCHON_BERECHNET", "Die Kosten dieser Rücklastschrift sind schon gefordert.");
        }

        await db.SperrenAsync(BeitragsDienst.Sperre, abbruch);   // auch der Beitragslauf vergibt Nummern
        var neu = new Forderung { Nummer = (await db.Q<Forderung>().MaxAsync(x => (int?)x.Nummer, abbruch) ?? 0) + 1, ZahlerPersonId = f.ZahlerPersonId, Faellig = faellig };
        neu.Durch(vorgang);
        db.AddRange(neu, new Forderungsposition
        {
            ForderungId = neu.Id, PersonId = f.ZahlerPersonId, LastschriftId = lastschrift, Art = Positionsart.Ruecklastschrift, BetragCent = cent, Text = $"Kosten der Bank für die Rücklastschrift zu RE{f.Nummer}",
        });
        return neu;
    }

    internal Guid Zahlung(Guid forderung, Zahlungsart art, long cent, DateOnly tag, Guid? lastschrift, Vorgang vorgang, Guid? barkasse = null)
    {
        var z = new Zahlung { ForderungId = forderung, Art = art, BetragCent = cent, Buchungstag = tag, LastschriftId = lastschrift, BarkasseId = barkasse };
        z.Durch(vorgang);
        db.Add(z);
        return z.Id;
    }

    private async Task<Lastschriftlauf> LaufAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Lastschriftlauf>().Include(l => l.AngelegtDurch).FirstOrDefaultAsync(l => l.Id == id, abbruch) ?? throw new FachlicherFehler("EINZUG_UNBEKANNT", "Diesen Einzug gibt es nicht.");

    private async Task TagPruefenAsync(DateOnly tag, CancellationToken abbruch)
    {
        if (tag > Heute)
        {
            throw new FachlicherFehler("TAG_ZUKUNFT", "Der Buchungstag liegt in der Zukunft.");
        }

        await Jahresschluss.SicherstellenAsync(db, tag, abbruch);
    }

    private static FachlicherFehler KeinKonto() => new("KEIN_KONTO", "Für Lastschriften fehlen Vereinskonto oder Gläubiger-ID.", abhilfe: new("Vereinskonto eintragen", "finanzen/konto"));

    internal static void BankverbindungPruefen(string inhaber, string iban, string? bic)
    {
        if (string.IsNullOrWhiteSpace(inhaber))
        {
            throw new FachlicherFehler("INHABER_FEHLT", "Bitte den Namen angeben, auf den das Konto läuft.");
        }

        if (!Iban.Gueltig(iban))
        {
            throw new FachlicherFehler("IBAN_UNGUELTIG", "Die IBAN stimmt nicht (Länge oder Prüfziffer).");
        }

        if (Leer(bic) is { } b && (b.Length is not (8 or 11) || !b.All(char.IsAsciiLetterOrDigit)))
        {
            throw new FachlicherFehler("BIC_UNGUELTIG", "Ein BIC hat 8 oder 11 Zeichen. Bei deutschen Konten darf er fehlen.");
        }
    }

    internal static string? Leer(string? text) => Iban.Normalisieren(text) is { Length: > 0 } s ? s : null;
}
