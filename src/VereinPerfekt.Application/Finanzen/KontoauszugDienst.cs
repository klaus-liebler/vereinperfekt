using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

public sealed record Umsatzbuchung(Guid ZuordnungId, int Forderung, string Zahler, Zahlungsart Art, long BetragCent, bool Loesbar);

/// <param name="Umsatz">Wie von der Bank geliefert.</param>
/// <param name="RestCent">Noch nicht zugeordnet.</param>
/// <param name="Buchungen">Wozu er gehört.</param>
/// <param name="Vorschlag">Nur für ganz offene Umsätze.</param>
/// <param name="Kontiert">Was davon sonst gebucht ist; Stornos stehen mit dabei.</param>
/// <param name="Zuletzt">So wurde der letzte Umsatz mit demselben Konto gebucht.</param>
public sealed record Umsatzzeile(Kontoumsatz Umsatz, long RestCent, IReadOnlyList<Umsatzbuchung> Buchungen, Zuordnungsvorschlag? Vorschlag, IReadOnlyList<Umsatzkontierung> Kontiert,
    Kontierung? Zuletzt);

/// <summary>Buchung der Buchhaltung zu einem Umsatz.</summary>
public sealed record Umsatzkontierung(int Nummer, string Wofuer, long BetragCent);

/// <param name="Bis">Tag des letzten Auszugs.</param>
/// <param name="SaldoCent">Endsaldo laut Bank.</param>
/// <param name="Luecke">Der erste Auszug, dessen Anfangssaldo nicht zum vorigen passt.</param>
public sealed record Auszugsstand(DateOnly Bis, long SaldoCent, DateOnly? Luecke);

public sealed record Kontoansicht(Auszugsstand? Stand, IReadOnlyList<Umsatzzeile> Umsaetze, int WeitereErledigte);

/// <summary>
/// Kontoauszüge einlesen und Umsätze den Forderungen zuordnen (UC-302). Das System schlägt vor, die Kasse bestätigt. Umsätze werden nie geändert
/// oder gelöscht; dieselbe Datei zweimal einzulesen ändert nichts.
/// </summary>
public sealed class KontoauszugDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, ZahlungsDienst zahlungen)
{
    private const int ErledigteHoechstens = 100;

    public Task<Freigabe> DarfFuehrenAsync(CancellationToken abbruch = default) => zahlungen.DarfFuehrenAsync(abbruch);

    public async Task<NaechsteSchritte> EinlesenAsync(byte[] datei, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var auszuege = CamtDatei.Lesen(datei);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var konten = await db.Q<Vereinskonto>().Select(k => k.Iban).Distinct().ToListAsync(abbruch);
        if (auszuege.Any(a => !konten.Contains(a.Iban)))
        {
            throw new FachlicherFehler("FREMDES_KONTO", "Der Auszug gehört nicht zum Vereinskonto. Es wurde nichts eingelesen.", abhilfe: new("Vereinskonto ansehen", "finanzen/konto"));
        }

        var vorgang = db.NeuerVorgang("Kontoauszug eingelesen", ausfuehrung, zeit);
        int neu = 0, bekannt = 0;
        foreach (var a in auszuege)
        {
            if (await db.Q<Kontoauszug>().AnyAsync(k => k.Iban == a.Iban && k.Kennung == a.Kennung && k.Bis == a.Bis && k.AnfangssaldoCent == a.AnfangssaldoCent
                                                        && k.EndsaldoCent == a.EndsaldoCent, abbruch))
            {
                bekannt += a.Umsaetze.Count;
                continue;
            }

            var auszug = new Kontoauszug { Iban = a.Iban, Kennung = a.Kennung, Bis = a.Bis, AnfangssaldoCent = a.AnfangssaldoCent, EndsaldoCent = a.EndsaldoCent };
            auszug.Durch(vorgang);
            db.Add(auszug);

            // Überschneidung mit früheren Auszügen: Gleiche Umsätze gelten als dieselben, zwei gleiche in einem Auszug als zwei.
            var tage = a.Umsaetze.Select(u => u.Buchungstag).Distinct().ToList();
            var vorhanden = (await (from u in db.Q<Kontoumsatz>()
                                    join k in db.Q<Kontoauszug>() on u.KontoauszugId equals k.Id
                                    where k.Iban == a.Iban && tage.Contains(u.Buchungstag)
                                    select u).AsNoTracking().ToListAsync(abbruch)).GroupBy(Merkmale).ToDictionary(g => g.Key, g => g.Count());
            foreach (var u in a.Umsaetze)
            {
                if (vorhanden.GetValueOrDefault(Merkmale(u)) is > 0 and var n)
                {
                    vorhanden[Merkmale(u)] = n - 1;
                    bekannt++;
                    continue;
                }

                u.KontoauszugId = auszug.Id;
                db.Add(u);
                neu++;
            }

            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{neu} {(neu == 1 ? "neuer Umsatz" : "neue Umsätze")} eingelesen." + (bekannt > 0 ? $" {bekannt} waren schon bekannt." : ""),
            new Folgeschritt("Vorschläge prüfen", "/finanzen/auszug", true));
    }

    private static (DateOnly, long, string?, string?, string, string?, string?, string?) Merkmale(Kontoumsatz u) =>
        (u.Buchungstag, u.BetragCent, u.Gegenname, u.GegenIban, u.Verwendungszweck, u.EndToEndReferenz, u.Bankreferenz, u.Rueckgabecode);

    /// <summary>Offene Umsätze mit Vorschlag, auf Wunsch auch die jüngsten erledigten.</summary>
    public async Task<Kontoansicht> AnsichtAsync(bool auchErledigte = false, CancellationToken abbruch = default)
    {
        (await zahlungen.DarfLesenAsync(abbruch)).Sicherstellen();
        var offene = await OffeneAsync(db, null, abbruch);
        var vorschlaege = await VorschlaegeAsync(offene, abbruch);
        var ids = offene.Select(o => o.Umsatz.Id).ToList();
        var fertige = db.Q<Kontoumsatz>().AsNoTracking().Where(u => !ids.Contains(u.Id));
        var erledigte = auchErledigte ? await fertige.OrderByDescending(u => u.Buchungstag).ThenByDescending(u => u.Id).Take(ErledigteHoechstens).ToListAsync(abbruch) : [];
        var alle = offene.Concat(erledigte.Select(u => (Umsatz: u, Uebrig: 0L))).ToList();
        var umsatzIds = alle.Select(u => u.Umsatz.Id).ToList();
        var buchungen = await (from z in db.Q<Umsatzzuordnung>()
                               join g in db.Q<Zahlung>() on z.ZahlungId equals g.Id
                               join f in db.Q<Forderung>() on g.ForderungId equals f.Id
                               where z.BeendetDurchId == null && umsatzIds.Contains(z.KontoumsatzId)
                               orderby f.Nummer
                               select new { z.Id, z.KontoumsatzId, f.Nummer, Zahler = f.ZahlerPersonId ?? f.BestellungId ?? f.OrganisationId!.Value, g.Art, g.BetragCent }).ToListAsync(abbruch);
        var namen = await Zahlerregel.NamenAsync(db, zahlungen.Heute, buchungen.Select(b => b.Zahler).ToList(), abbruch);
        var je = buchungen.ToLookup(b => b.KontoumsatzId, b => new Umsatzbuchung(b.Id, b.Nummer, namen[b.Zahler], b.Art, b.BetragCent, b.Art == Zahlungsart.Ueberweisung));
        var kontiert = (await (from b in db.Q<Buchung>()
                               join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id into ks
                               from k in ks.DefaultIfEmpty()
                               where b.KontoumsatzId != null && umsatzIds.Contains(b.KontoumsatzId.Value)
                               orderby b.Nummer
                               select new { Umsatz = b.KontoumsatzId!.Value, b.Nummer, k.Name, b.BetragCent }).ToListAsync(abbruch))
            .ToLookup(b => b.Umsatz, b => new Umsatzkontierung(b.Nummer, b.Name ?? "Bargeld", b.BetragCent));
        var konten = offene.Select(o => o.Umsatz.GegenIban).OfType<string>().Distinct().ToList();
        var zuletzt = (await (from b in db.Q<Buchung>()
                              join u in db.Q<Kontoumsatz>() on b.KontoumsatzId equals u.Id
                              join k in db.Q<Buchungskategorie>() on b.BuchungskategorieId equals k.Id
                              where u.GegenIban != null && konten.Contains(u.GegenIban) && k.BeendetDurchId == null && b.StornierteBuchungId == null && b.BetragCent > 0 == u.BetragCent > 0
                                    && !db.Q<Buchung>().Any(x => x.StornierteBuchungId == b.Id)
                              select new { u.GegenIban, Eingang = u.BetragCent > 0, b.Nummer, KategorieId = k.Id, b.EinheitId }).ToListAsync(abbruch))
            .GroupBy(b => (b.GegenIban!, b.Eingang)).ToDictionary(g => g.Key, g => g.MaxBy(b => b.Nummer) is { } b ? new Kontierung(b.KategorieId, b.EinheitId) : null);
        return new(await StandAsync(abbruch),
            alle.OrderByDescending(u => u.Umsatz.Buchungstag).ThenByDescending(u => u.Umsatz.Id)
                .Select(u => new Umsatzzeile(u.Umsatz, u.Uebrig, je[u.Umsatz.Id].ToList(), vorschlaege.GetValueOrDefault(u.Umsatz.Id), kontiert[u.Umsatz.Id].ToList(),
                    u.Umsatz.GegenIban is { } i && u.Uebrig != 0 ? zuletzt.GetValueOrDefault((i, u.Umsatz.BetragCent > 0)) : null)).ToList(),
            await fertige.CountAsync(abbruch) - erledigte.Count);
    }

    private async Task<Auszugsstand?> StandAsync(CancellationToken abbruch)
    {
        if (await ZahlungsDienst.KontoAsync(db, zahlungen.Heute, abbruch) is not { } konto)
        {
            return null;
        }

        var liste = await db.Q<Kontoauszug>().AsNoTracking().Where(k => k.Iban == konto.Iban).OrderBy(k => k.Bis).ThenBy(k => k.Id).ToListAsync(abbruch);
        // Ein Auszug schließt an, wenn sein Anfangssaldo irgendein früherer Endsaldo ist oder er denselben Anfang hat wie ein früherer (Überschneidung).
        var bekannt = new HashSet<long>();
        DateOnly? luecke = null;
        foreach (var k in liste)
        {
            if (bekannt.Count > 0 && !bekannt.Contains(k.AnfangssaldoCent))
            {
                luecke ??= k.Bis;
            }

            bekannt.Add(k.AnfangssaldoCent);
            bekannt.Add(k.EndsaldoCent);
        }

        return liste.Count == 0 ? null : new(liste[^1].Bis, liste[^1].EndsaldoCent, luecke);
    }

    /// <summary>Bestätigt Vorschläge, wie sie angezeigt wurden. Was sich inzwischen geändert hat, bleibt offen.</summary>
    /// <param name="bestaetigt">Umsatz und Text des gesehenen Vorschlags.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> BestaetigenAsync(IReadOnlyDictionary<Guid, string> bestaetigt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(bestaetigt);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var offene = await OffeneAsync(db, null, abbruch);
        var vorschlaege = await VorschlaegeAsync(offene, abbruch);
        var gueltig = offene.Where(o => vorschlaege.TryGetValue(o.Umsatz.Id, out var v) && bestaetigt.GetValueOrDefault(o.Umsatz.Id) == v.Text).ToList();
        if (gueltig.Count == 0)
        {
            throw new FachlicherFehler("VORSCHLAG_VERALTET", "Dazu gibt es keinen passenden Vorschlag mehr. Bitte die Liste neu ansehen.");
        }

        // Eine Rückgabe setzt die Gutschrift voraus: Beides darf zusammen bestätigt werden, die Rückgabe allein nicht.
        var gezahlt = (await zahlungen.AlleForderungenAsync(abbruch)).ToDictionary(f => f.Id, f => f.GezahltCent);
        foreach (var z in gueltig.SelectMany(o => vorschlaege[o.Umsatz.Id].Ziele).Where(z => z.ZahlungId is null))
        {
            gezahlt[z.ForderungId] += z.BetragCent;
        }

        if (gezahlt.Values.Any(c => c < 0))
        {
            throw new FachlicherFehler("ERST_EINGANG", "Zu einer Rückgabe oder Erstattung ist der Eingang noch nicht zugeordnet. Bitte zuerst den Eingang bestätigen.");
        }

        var vorgang = db.NeuerVorgang("Kontoumsätze zugeordnet", ausfuehrung, zeit);
        foreach (var o in gueltig)
        {
            foreach (var z in vorschlaege[o.Umsatz.Id].Ziele)
            {
                await VerknuepfenAsync(o.Umsatz, z, vorgang, abbruch);
            }
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var veraltet = bestaetigt.Count - gueltig.Count;
        return NaechsteSchritte.Mit($"{gueltig.Count} {(gueltig.Count == 1 ? "Umsatz ist" : "Umsätze sind")} zugeordnet." + (veraltet > 0 ? $" {veraltet} haben sich geändert und sind noch offen." : ""),
            new Folgeschritt("Offene Forderungen", "/finanzen/offen", true));
    }

    /// <summary>Ordnet von Hand zu: einen Eingang bis zur Höhe des Offenen, einen Ausgang als Erstattung bis zur Höhe des Gezahlten.</summary>
    public async Task<NaechsteSchritte> ZuordnenAsync(Guid umsatzId, Guid forderungId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var (umsatz, rest) = (await OffeneAsync(db, umsatzId, abbruch)).FirstOrDefault();
        if (umsatz is null)
        {
            throw new FachlicherFehler("UMSATZ_ERLEDIGT", "Dieser Umsatz ist schon ganz zugeordnet.");
        }

        var f = (await zahlungen.AlleForderungenAsync(abbruch)).FirstOrDefault(x => x.Id == forderungId)
                ?? throw new FachlicherFehler("FORDERUNG_UNBEKANNT", "Diese Forderung gibt es nicht oder sie ist storniert.");
        if (f.Stand == Forderungsstand.ImEinzug)
        {
            throw new FachlicherFehler("IM_EINZUG", "Für diese Forderung läuft eine Lastschrift. Bitte erst den Einzug buchen oder verwerfen.", abhilfe: new("Zu den Einzügen", "finanzen/einzug"));
        }

        var cent = rest > 0 ? Math.Min(rest, f.OffenCent) : Math.Max(rest, -f.GezahltCent);
        if (cent == 0)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", rest > 0 ? "Diese Forderung ist schon bezahlt." : "Zu dieser Forderung ist nichts gezahlt, was erstattet werden könnte.");
        }

        await VerknuepfenAsync(umsatz, new(f.Id, Zahlungsart.Ueberweisung, cent), db.NeuerVorgang("Kontoumsatz zugeordnet", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Geld.Text(cent)} gehören jetzt zu RE{f.Nummer}." + (rest == cent ? "" : $" {Geld.Text(rest - cent)} sind noch offen."),
            new Folgeschritt("Kontoauszug", "/finanzen/auszug", true));
    }

    /// <summary>
    /// Löst eine falsche Zuordnung. Ist die Zahlung erst mit ihr entstanden, wird sie durch eine Gegenzahlung aufgehoben; eine vorher von Hand
    /// eingetragene bleibt bestehen.
    /// </summary>
    public async Task<NaechsteSchritte> LoesenAsync(Guid zuordnungId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var z = await db.Q<Umsatzzuordnung>().FirstOrDefaultAsync(x => x.Id == zuordnungId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("ZUORDNUNG_UNBEKANNT", "Diese Zuordnung gibt es nicht mehr.");
        var zahlung = await db.Q<Zahlung>().AsNoTracking().SingleAsync(x => x.Id == z.ZahlungId, abbruch);
        if (zahlung.Art != Zahlungsart.Ueberweisung)
        {
            throw new FachlicherFehler("NUR_UEBERWEISUNG", "Lastschriften lassen sich hier nicht lösen. Eine Rückgabe buchen Sie beim Einzug.");
        }

        var vorgang = db.NeuerVorgang("Zuordnung eines Kontoumsatzes gelöst", ausfuehrung, zeit);
        z.BeendetVon(vorgang);
        if (zahlung.VorgangId == z.AngelegtDurchId)
        {
            zahlungen.Zahlung(zahlung.ForderungId, zahlung.Art, -zahlung.BetragCent, await Jahresschluss.NachtragAsync(db, zahlung.Buchungstag, zahlungen.Heute, abbruch), null, vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Die Zuordnung ist gelöst.", new Folgeschritt("Kontoauszug", "/finanzen/auszug", true));
    }

    private async Task VerknuepfenAsync(Kontoumsatz umsatz, Zuordnungsziel z, Vorgang vorgang, CancellationToken abbruch)
    {
        var tag = await Jahresschluss.NachtragAsync(db, umsatz.Buchungstag, zahlungen.Heute, abbruch);
        var zuordnung = new Umsatzzuordnung
        {
            KontoumsatzId = umsatz.Id, ZahlungId = z.ZahlungId ?? zahlungen.Zahlung(z.ForderungId, z.Art, z.BetragCent, tag, z.LastschriftId, vorgang),
        };
        zuordnung.AngelegtVon(vorgang);
        db.Add(zuordnung);
    }

    /// <summary>Umsätze, die noch nicht oder nur zum Teil zugeordnet sind, in der Reihenfolge der Vorschläge.</summary>
    internal static async Task<List<(Kontoumsatz Umsatz, long Uebrig)>> OffeneAsync(Datenbank db, Guid? nur, CancellationToken abbruch) =>
        (await (from u in db.Q<Kontoumsatz>().AsNoTracking()
                let zugeordnet = (from z in db.Q<Umsatzzuordnung>()
                                  join g in db.Q<Zahlung>() on z.ZahlungId equals g.Id
                                  where z.KontoumsatzId == u.Id && z.BeendetDurchId == null
                                  select g.BetragCent).Sum() + db.Q<Buchung>().Where(b => b.KontoumsatzId == u.Id).Sum(b => b.BetragCent)
                where (nur == null || u.Id == nur) && zugeordnet != u.BetragCent
                orderby u.Buchungstag, u.Id
                select new { u, Rest = u.BetragCent - zugeordnet }).ToListAsync(abbruch)).Select(x => (x.u, x.Rest)).ToList();

    private async Task<IReadOnlyDictionary<Guid, Zuordnungsvorschlag>> VorschlaegeAsync(List<(Kontoumsatz Umsatz, long Uebrig)> offene, CancellationToken abbruch)
    {
        if (offene.Count == 0)
        {
            return new Dictionary<Guid, Zuordnungsvorschlag>();
        }

        var aktiv = db.Q<Umsatzzuordnung>().Where(z => z.BeendetDurchId == null);
        var ohneUmsatz = (await db.Q<Zahlung>().AsNoTracking().Where(z => !aktiv.Any(a => a.ZahlungId == z.Id)).ToListAsync(abbruch)).ToLookup(z => z.Art);
        var frei = ohneUmsatz[Zahlungsart.Lastschrift].Where(z => z.BetragCent > 0).ToDictionary(z => z.LastschriftId!.Value, z => z.Id);
        var posten = await zahlungen.EinzugspostenAsync(null, abbruch);
        var gebucht = (await db.Q<Zahlung>().Where(z => z.LastschriftId != null).Select(z => new { Id = z.LastschriftId!.Value, Zurueck = z.BetragCent < 0 }).ToListAsync(abbruch))
            .ToLookup(z => z.Id, z => z.Zurueck);
        // Wer eine Zahlung storniert hat, hat zwei freie mit entgegengesetztem Betrag; zusammen sind sie nichts, was auf dem Konto steht.
        var handzahlungen = ohneUmsatz[Zahlungsart.Ueberweisung].GroupBy(z => (z.ForderungId, Math.Abs(z.BetragCent)))
            .SelectMany(g => g.Where(z => Math.Sign(z.BetragCent) == Math.Sign(g.Sum(x => x.BetragCent))).OrderBy(z => z.Id).Take((int)(Math.Abs(g.Sum(x => x.BetragCent)) / g.Key.Item2)))
            .Select(z => new FreieZahlung(z.Id, z.ForderungId, z.BetragCent)).ToList();
        var konten = await db.Q<SepaMandat>().Where(m => m.Iban != "").Select(m => new { m.Iban, Person = m.PersonId })
            .Union(from z in aktiv
                   join u in db.Q<Kontoumsatz>() on z.KontoumsatzId equals u.Id
                   join g in db.Q<Zahlung>() on z.ZahlungId equals g.Id
                   join f in db.Q<Forderung>() on g.ForderungId equals f.Id
                   where u.GegenIban != null && f.ZahlerPersonId != null
                   select new { Iban = u.GegenIban!, Person = f.ZahlerPersonId!.Value }).ToListAsync(abbruch);
        return Zuordnungsvorschlaege.Bilden(offene.Where(o => o.Uebrig == o.Umsatz.BetragCent).Select(o => o.Umsatz), await zahlungen.AlleForderungenAsync(abbruch),
            posten.Select(p => new Abgleichslastschrift(p.Id, p.ForderungId, p.Nummer, p.LaufId, p.Ausfuehrung, p.Erst, p.BetragCent,
                frei.TryGetValue(p.Id, out var z) ? z : null, gebucht[p.Id].Any(), gebucht[p.Id].Any(zurueck => zurueck))).ToList(),
            handzahlungen, konten.ToLookup(k => k.Iban, k => k.Person));
    }
}
