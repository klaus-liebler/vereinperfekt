using System.ComponentModel;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Kalender;
using CorePerfect.Zahlungen;

namespace VereinPerfekt.Application.Finanzen;

public enum Abrechnungsstand
{
    [Description("wartet auf Freigabe")]
    Eingereicht,
    [Description("freigegeben")]
    Freigegeben,
    [Description("wird überwiesen")]
    InAuszahlung,
    [Description("vom Konto abgebucht")]
    Gebucht,
    [Description("gespendet")]
    Gespendet,
}

/// <summary>Vorschlag aus der Anwesenheit; <paramref name="AnwesenheitId"/> leer bei einer Monatspauschale.</summary>
public sealed record Leistung(Guid? AnwesenheitId, Guid EinheitId, string Einheit, DateOnly Tag, Verguetungsart Art, string Text, int? Minuten, Satzart Satzart, int SatzCent)
{
    public int BetragCent => Verguetungsregeln.BetragCent(Satzart, SatzCent, Minuten ?? 0);
}

public sealed record Positionsangabe(string Einheit, DateOnly Tag, Verguetungsart Art, string Text, int? Minuten, int? BetragCent, string? Abweichung);

/// <param name="SummeCent">Leer für die Abteilungsleitung: Sie sieht nur Stunden (FA-1906).</param>
/// <param name="VerzichtAm">Tag, an dem die Person auf die Auszahlung verzichtet hat.</param>
/// <param name="Verzicht">Ob sie jetzt noch verzichten kann, gesperrt mit Grund; leer = der Verein bietet es nicht an.</param>
public sealed record Abrechnungszeile(Guid Id, Guid PersonId, string Person, DateOnly Monat, Abrechnungsstand Stand, int Minuten, int? SummeCent, IReadOnlyList<Positionsangabe> Positionen, string? FreigegebenVon, DateOnly? Ausfuehrung,
    DateOnly? VerzichtAm = null, Freigabe? Verzicht = null)
{
    /// <summary>Was der Verein selbst auszahlt oder worauf verzichtet wird: alles außer Minijobs.</summary>
    public int AuszahlbarCent => Positionen.Where(p => Verguetungsregeln.UeberweistVerein(p.Art)).Sum(p => p.BetragCent ?? 0);
}

/// <param name="Offen">Vergangene Monate mit geleiteten Terminen oder Pauschale, noch nicht eingereicht.</param>
/// <param name="Zurueckgegeben">Zuletzt zurückgegeben, mit Grund, solange nicht neu eingereicht.</param>
/// <param name="Erklaerungen">Freibeträge, für die im laufenden Jahr die Erklärung fehlt.</param>
public sealed record MeineAbrechnung(IReadOnlyList<(DateOnly Monat, int Minuten, int SummeCent)> Offen, IReadOnlyList<(DateOnly Monat, string Grund)> Zurueckgegeben, IReadOnlyList<Abrechnungszeile> Abrechnungen,
    IReadOnlyList<Freibetragszeile> Freibetraege, Auszahlungskonto? Konto, IReadOnlyList<(Guid Id, string Name)> Einheiten, IReadOnlyList<(Guid Id, string Text)> Vereinbarungen)
{
    public IEnumerable<Freibetragszeile> Erklaerungen => Freibetraege.Where(f => f.AnderweitigCent is null);

    /// <summary>Wer eine Vereinbarung hat oder hatte.</summary>
    public bool Betrifft => Vereinbarungen.Count > 0 || Abrechnungen.Count > 0;
}

/// <param name="AnwesenheitId">Termin aus dem Vorschlag.</param>
/// <param name="Minuten">0 = nicht abrechnen.</param>
/// <param name="Abweichung">Pflicht, wenn die Minuten von der Anwesenheit abweichen.</param>
public sealed record Stundenangabe(Guid AnwesenheitId, int Minuten, string? Abweichung);

/// <summary>Weitere Posten (UC-1905); mit <paramref name="Kilometer"/> rechnet das System die Pauschale.</summary>
public sealed record Zusatzposten(Guid EinheitId, DateOnly Tag, string Text, int? BetragCent, int? Kilometer, Verguetungsart Art);

/// <param name="Zahlungen">Abrechnungen und Auslagen.</param>
/// <param name="Auslagen">Die Auslagen darin; jede wird einzeln gebucht, damit ihr Beleg an ihrer Buchung hängt.</param>
public sealed record Auszahlungszeile(Guid Id, DateOnly Ausfuehrung, int Zahlungen, int SummeCent, bool Gebucht, bool Verworfen, bool MitAbrechnungen, IReadOnlyList<(Guid Id, string Text)> Auslagen,
    IReadOnlyList<(Guid Id, string Text)> Umsaetze);

/// <param name="OhneKonto">Freigegeben, aber ohne Bankverbindung.</param>
/// <param name="Auslagen">Freigegebene Auslagen, noch nicht überwiesen oder bar erstattet.</param>
public sealed record Auszahlungsansicht(Freigabe Fuehren, IReadOnlyList<Abrechnungszeile> Bereit, IReadOnlyList<CorePerfect.Auslagen.Auslagenzeile> Auslagen, IReadOnlyList<string> OhneKonto, IReadOnlyList<Auszahlungszeile> Auszahlungen, IReadOnlyList<DateOnly> Minijobmonate);

/// <summary>
/// Monatsabrechnung der Übungsleitungen (UC-1902, UC-1903): Stunden aus der Anwesenheit, Freigabe durch eine zweite Person, Überweisung als Datei für die
/// Bank und Buchung je Kostenstelle. Minijobs gehen als Liste an das Lohnbüro (FA-1905).
/// </summary>
public sealed class AbrechnungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BuchhaltungsDienst buchhaltung)
{
    /// <summary>Auch für Auslagen: Beides geht in dieselbe Überweisung.</summary>
    internal const string Sperre = "Verguetung";

    /// <summary>So viele Monate zurück wird noch abgerechnet.</summary>
    private const int MonateZurueck = 6;

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private static DateOnly Erster(DateOnly tag) => new(tag.Year, tag.Month, 1);

    private Guid Ich => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    // ---- Meine Abrechnung ----

    public async Task<MeineAbrechnung> MeineAsync(CancellationToken abbruch = default)
    {
        var ich = Ich;
        var ab = Erster(Heute).AddMonths(-MonateZurueck);
        var leistungen = await LeistungenAsync(ich, ab, Erster(Heute), abbruch);
        var alle = await db.Q<Verguetungsabrechnung>().AsNoTracking().Include(a => a.BeendetDurch).Where(a => a.PersonId == ich).ToListAsync(abbruch);
        var laufend = alle.Where(a => a.BeendetDurchId is null).ToList();
        var eingereicht = laufend.Select(a => a.Monat).ToHashSet();
        var offen = leistungen.GroupBy(l => Erster(l.Tag)).Where(g => !eingereicht.Contains(g.Key)).OrderBy(g => g.Key).Select(g => (g.Key, g.Sum(l => l.Minuten ?? 0), g.Sum(l => l.BetragCent))).ToList();
        var zurueck = alle.Where(a => a.BeendetDurch?.Grund is not null && !eingereicht.Contains(a.Monat)).GroupBy(a => a.Monat).Select(g => (g.Key, g.MaxBy(a => a.BeendetDurch!.Zeitpunkt)!.BeendetDurch!.Grund!)).ToList();
        var vereinbarungen = await db.Q<Verguetungsvereinbarung>().AsNoTracking().Where(v => v.PersonId == ich && v.ErsetztDurchId == null && (v.GueltigBis == null || v.GueltigBis > ab)).ToListAsync(abbruch);
        var namen = await EinheitenAsync(abbruch);
        var zeilen = await ZeilenAsync(laufend, true, abbruch);
        if (await AuslagenDienst.VerzichtgrundlageAsync(db, Heute, abbruch) is { } grundlage)
        {
            zeilen = [.. zeilen.Select(z => z.VerzichtAm is null && z.Stand is Abrechnungsstand.Eingereicht or Abrechnungsstand.Freigegeben ? z with { Verzicht = DarfVerzichten(z, grundlage) } : z)];
        }

        return new(offen, zurueck, zeilen, await VerguetungsDienst.FreibetraegeAsync(db, Heute, [ich], abbruch),
            await db.Gueltig<Auszahlungskonto>(Heute).AsNoTracking().FirstOrDefaultAsync(k => k.PersonId == ich, abbruch),
            vereinbarungen.Select(v => v.EinheitId).Distinct().Select(e => (e, namen.GetValueOrDefault(e, "?"))).ToList(),
            vereinbarungen.Where(v => v.GueltigBis is null || v.GueltigBis > Heute).Select(v => (v.Id, $"{Anzeige.Text(v.Art)}, {namen.GetValueOrDefault(v.EinheitId, "?")}")).ToList());
    }

    /// <summary>Was in einem Monat zusammenkam, aus der Anwesenheit und den Vereinbarungen gerechnet.</summary>
    public Task<IReadOnlyList<Leistung>> VorschlagAsync(DateOnly monat, CancellationToken abbruch = default) => LeistungenAsync(Ich, Erster(monat), Erster(monat).AddMonths(1), abbruch);

    private async Task<IReadOnlyList<Leistung>> LeistungenAsync(Guid person, DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        var vereinbarungen = await db.Q<Verguetungsvereinbarung>().AsNoTracking().Where(v => v.PersonId == person && v.ErsetztDurchId == null).ToListAsync(abbruch);
        if (vereinbarungen.Count == 0)
        {
            return [];
        }

        var saetze = (await db.Q<Stufensatz>().AsNoTracking().Where(s => s.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(s => s.VerguetungsstufeId);
        var angaben = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, abbruch);
        int? Satz(Verguetungsvereinbarung v, DateOnly tag) => v.SatzCent ?? VerguetungsDienst.Satz(saetze[v.VerguetungsstufeId!.Value], tag);
        var termine = await (from a in db.Q<Anwesenheit>()
                             join g in db.Q<Gruppentermin>() on a.GruppenterminId equals g.Id
                             join r in db.Q<Regeltermin>() on g.RegelterminId equals (Guid?)r.Id into regel
                             from r in regel.DefaultIfEmpty()
                             let tag = g.NeuesDatum ?? g.Datum
                             where a.PersonId == person && a.Rolle == Anwesenheitsrolle.Leitung && a.Stand == Anwesenheitsstand.Anwesend && a.Minuten != null && tag >= von && tag < bis
                             orderby tag
                             select new { a.Id, Tag = tag, EinheitId = g.EinheitId ?? r!.EinheitId, Minuten = a.Minuten!.Value }).ToListAsync(abbruch);
        var ergebnis = new List<Leistung>();
        foreach (var t in termine)
        {
            // Die engste Vereinbarung gilt: Gruppe vor Abteilung vor Verein
            for (Guid? e = t.EinheitId; e is { } id; e = angaben.GetValueOrDefault(id)?.UebergeordneteEinheitId)
            {
                if (vereinbarungen.Where(v => v.EinheitId == id).AlsStichtag(t.Tag).FirstOrDefault() is { } v)
                {
                    if (v.Satzart != Satzart.Monat && Satz(v, t.Tag) is { } satz)
                    {
                        ergebnis.Add(new(t.Id, t.EinheitId, angaben.GetValueOrDefault(t.EinheitId)?.Name ?? "?", t.Tag, v.Art, "Termin geleitet", t.Minuten, v.Satzart, satz));
                    }

                    break;
                }
            }
        }

        for (var m = von; m < bis; m = m.AddMonths(1))
        {
            ergebnis.AddRange(vereinbarungen.Where(v => v.Satzart == Satzart.Monat && v.Ueberschneidet(m, m.AddMonths(1))).GroupBy(v => v.EinheitId).Select(g => g.MaxBy(v => v.GueltigVon)!)
                .Select(v => new Leistung(null, v.EinheitId, angaben.GetValueOrDefault(v.EinheitId)?.Name ?? "?", m.AddMonths(1).AddDays(-1), v.Art, "Monatspauschale", null, Satzart.Monat, v.SatzCent!.Value)));
        }

        return ergebnis;
    }

    /// <summary>Reicht einen abgeschlossenen Monat ein.</summary>
    public async Task<NaechsteSchritte> EinreichenAsync(DateOnly monat, IReadOnlyCollection<Stundenangabe> stunden, IReadOnlyCollection<Zusatzposten> zusatz, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(stunden);
        ArgumentNullException.ThrowIfNull(zusatz);
        var ich = Ich;
        var m = Erster(monat);
        if (m >= Erster(Heute) || m < Erster(Heute).AddMonths(-MonateZurueck))
        {
            throw new FachlicherFehler("MONAT_UNGUELTIG", $"Abgerechnet wird ein abgeschlossener Monat, höchstens {MonateZurueck} Monate zurück.");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        if (await db.Q<Verguetungsabrechnung>().AnyAsync(a => a.PersonId == ich && a.Monat == m && a.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_EINGEREICHT", $"{Monatsname(m)} ist schon eingereicht.");
        }

        var ich2 = await MeineAsync(abbruch);
        if (ich2.Erklaerungen.FirstOrDefault() is { } fehlt)
        {
            throw new FachlicherFehler("ERKLAERUNG_FEHLT", $"Bitte zuerst erklären, ob Sie die {Anzeige.Text(fehlt.Art)} {Heute.Year} auch woanders nutzen.");
        }

        var jeId = stunden.ToDictionary(s => s.AnwesenheitId);
        var posten = new List<Abrechnungsposition>();
        foreach (var l in await LeistungenAsync(ich, m, m.AddMonths(1), abbruch))
        {
            var angabe = l.AnwesenheitId is { } id ? jeId.GetValueOrDefault(id) ?? throw new FachlicherFehler("VERALTET", "Es ist ein Termin dazugekommen. Bitte die Seite neu laden.") : null;
            var minuten = angabe?.Minuten ?? l.Minuten;
            var abweichung = string.IsNullOrWhiteSpace(angabe?.Abweichung) ? null : angabe.Abweichung.Trim();
            if (minuten is < 0 or > 24 * 60 || minuten != l.Minuten && abweichung is null || abweichung?.Length > 200)
            {
                throw new FachlicherFehler("GRUND_FEHLT", $"{l.Tag:dd.MM.}: Weicht die Zeit von der Anwesenheit ab, bitte kurz den Grund angeben (höchstens 200 Zeichen).");
            }

            posten.Add(new() { EinheitId = l.EinheitId, Tag = l.Tag, Art = l.Art, Text = l.Text, Minuten = minuten, BetragCent = (l with { Minuten = minuten }).BetragCent, Abweichung = minuten == l.Minuten ? null : abweichung });
        }

        foreach (var z in zusatz)
        {
            var cent = z.Kilometer is { } km ? km * Verguetungsregeln.KilometerCent : z.BetragCent;
            if (string.IsNullOrWhiteSpace(z.Text) || z.Text.Trim().Length > 200 || cent is not (> 0 and <= 10_000_00) || z.Kilometer is < 1 or > 5000 || Erster(z.Tag) != m || !Enum.IsDefined(z.Art) || ich2.Einheiten.All(e => e.Id != z.EinheitId))
            {
                throw new FachlicherFehler("POSTEN_UNGUELTIG", "Weitere Posten brauchen einen Tag in diesem Monat, einen kurzen Text und einen Betrag oder Kilometer.");
            }

            posten.Add(new() { EinheitId = z.EinheitId, Tag = z.Tag, Art = z.Kilometer is null ? z.Art : Verguetungsart.Aufwandsersatz, Text = z.Kilometer is { } k ? $"Fahrt {k} km: {z.Text.Trim()}" : z.Text.Trim(), BetragCent = cent.Value });
        }

        if (posten.Sum(p => p.BetragCent) == 0)
        {
            throw new FachlicherFehler("NICHTS_ABZURECHNEN", $"Für {Monatsname(m)} gibt es nichts abzurechnen.");
        }

        var abrechnung = new Verguetungsabrechnung { PersonId = ich, Monat = m };
        abrechnung.AngelegtVon(db.NeuerVorgang("Abrechnung eingereicht", ausfuehrung, zeit));
        posten.ForEach(p => p.VerguetungsabrechnungId = abrechnung.Id);
        db.Add(abrechnung);
        db.AddRange(posten);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Meine($"{Monatsname(m)} ist eingereicht: {Geld.Text(posten.Sum(p => p.BetragCent))}. Die Abteilungsleitung oder der Vorstand gibt frei.{(ich2.Konto is null ? " Bitte noch Ihr Konto angeben, sonst kann nichts überwiesen werden." : "")}");
    }

    public async Task<NaechsteSchritte> ZurueckziehenAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        if (a.PersonId != Ich || a.AuszahlungId is not null || await db.Q<Spende>().AnyAsync(s => s.VerguetungsabrechnungId == id && s.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("NICHT_MOEGLICH", "Zurückziehen können Sie nur eine eigene Abrechnung, die noch nicht überwiesen oder als Spende gebucht wird.");
        }

        a.BeendetVon(db.NeuerVorgang("Abrechnung zurückgezogen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Meine($"{Monatsname(a.Monat)} ist zurückgezogen und kann neu eingereicht werden.");
    }

    // ---- Verzicht als Spende (FA-1908) ----

    private Freigabe DarfVerzichten(Abrechnungszeile z, Verzichtgrundlage grundlage) =>
        z.VerzichtAm is not null ? Freigabe.Nein("SCHON_VERZICHTET", "Auf diese Auszahlung ist schon verzichtet.")
            : z.Stand is not (Abrechnungsstand.Eingereicht or Abrechnungsstand.Freigegeben) ? Freigabe.Nein("NICHT_MOEGLICH", "Verzichten geht nur, solange noch nichts überwiesen wird.")
            : z.AuszahlbarCent <= 0 ? Freigabe.Nein("NUR_MINIJOB", "Auf den Lohn aus einem Minijob können Sie hier nicht verzichten.")
            : z.Monat < grundlage.Seit ? Freigabe.Nein("ANSPRUCH_FEHLT", $"Spenden geht hier nicht: Die Regelung dazu ({grundlage.Laut}) gilt erst seit {grundlage.Seit:dd.MM.yyyy}.")
            : z.Monat.AddMonths(1 + Verguetungsregeln.VerzichtMonate) <= Heute ? Freigabe.Nein("VERZICHT_ZU_SPAET", $"Verzichten geht bis {Verguetungsregeln.VerzichtMonate} Monate nach dem Ende des Monats. Nach der Auszahlung können Sie den Betrag stattdessen überweisen.")
            : Freigabe.Ja;

    /// <summary>Verzicht auf die Auszahlung zugunsten des Vereins ⚑ steuerlich prüfen. Freigegeben wird trotzdem; gebucht wird mit <see cref="VerzichtBuchenAsync"/>.</summary>
    public async Task<NaechsteSchritte> AufAuszahlungVerzichtenAsync(Guid id, CancellationToken abbruch = default)
    {
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var a = await LadenAsync(id, abbruch);
        if (a.PersonId != Ich)
        {
            throw Unbekannt();
        }

        var grundlage = await AuslagenDienst.VerzichtgrundlageAsync(db, Heute, abbruch) ?? throw new FachlicherFehler("NICHT_ANGEBOTEN", "Ihr Verein bietet den Verzicht als Spende nicht an.");
        var z = (await ZeilenAsync([a], true, abbruch))[0];
        DarfVerzichten(z, grundlage).Sicherstellen();
        a.VerzichtDurch = db.NeuerVorgang("Auf Auszahlung verzichtet", ausfuehrung, zeit);
        a.VerzichtDurchId = a.VerzichtDurch.Id;
        a.GeaendertVon(a.VerzichtDurch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Meine($"Danke! Sie spenden {Geld.Text(z.AuszahlbarCent)}. {(z.Stand == Abrechnungsstand.Eingereicht ? "Nach der Freigabe bucht" : "Jetzt bucht")} die Kasse die Spende und stellt auf Wunsch eine Zuwendungsbestätigung aus.");
    }

    private static IQueryable<Verguetungsabrechnung> UngebuchteVerzichte(Datenbank db) =>
        db.Q<Verguetungsabrechnung>().Where(a => a.BeendetDurchId == null && a.VerzichtDurchId != null && !db.Q<Spende>().Any(s => s.VerguetungsabrechnungId == a.Id && s.BeendetDurchId == null));

    /// <summary>Freigegebene Abrechnungen, auf deren Auszahlung verzichtet wurde und deren Spende noch zu buchen ist.</summary>
    public async Task<IReadOnlyList<Abrechnungszeile>> VerzichteAsync(CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        return await ZeilenAsync(await UngebuchteVerzichte(db).AsNoTracking().Where(a => a.FreigegebenDurchId != null).ToListAsync(abbruch), true, abbruch);
    }

    /// <summary>Verzichte, die bis zum Ende des Jahres erklärt und noch nicht gebucht sind; sie gehören in dieses Jahr.</summary>
    internal static async Task<int> UngebuchteVerzichteAsync(Datenbank db, int bisJahr, CancellationToken abbruch) =>
        (await UngebuchteVerzichte(db).Select(a => a.VerzichtDurch!.Zeitpunkt).ToListAsync(abbruch)).Count(z => Vereinszeit.Lokal(z).Year <= bisJahr);

    /// <summary>Bucht einen Verzicht: je Abteilung die Vergütung und in gleicher Höhe die Spende, am Tag des Verzichts und ohne Geldfluss.</summary>
    public async Task<NaechsteSchritte> VerzichtBuchenAsync(Guid id, Guid ausgabeKategorieId, Guid spendenKategorieId, CancellationToken abbruch = default)
    {
        (await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var a = await LadenAsync(id, abbruch);
        var z = (await ZeilenAsync([a], true, abbruch))[0];
        if (z.VerzichtAm is not { } tag || z.Stand != Abrechnungsstand.Freigegeben)
        {
            throw new FachlicherFehler("KEIN_VERZICHT", "Als Spende buchen geht nur, wenn die Person verzichtet hat, die Abrechnung freigegeben und noch nicht gebucht ist.");
        }

        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).ToListAsync(abbruch);
        var posten = await db.Q<Abrechnungsposition>().Where(p => p.VerguetungsabrechnungId == id && p.Art != Verguetungsart.Minijob && p.BetragCent > 0).ToListAsync(abbruch);
        var vorgang = db.NeuerVorgang("Verzicht als Spende gebucht", ausfuehrung, zeit);
        foreach (var g in posten.GroupBy(p => verein.Contains(p.EinheitId) ? (Guid?)null : p.EinheitId))
        {
            var (ausgabe, einnahme) = await buchhaltung.OhneGeldflussBuchenAsync(tag, g.Sum(p => (long)p.BetragCent), $"Vergütung {Monatsname(a.Monat)}", $"Verzicht auf Vergütung {Monatsname(a.Monat)}",
                ausgabeKategorieId, spendenKategorieId, g.Key, null, vorgang, abbruch);
            var spende = new Spende { BuchungId = einnahme, AusgabeBuchungId = ausgabe, SpenderPersonId = a.PersonId, VerguetungsabrechnungId = id };
            spende.AngelegtVon(vorgang);
            db.Add(spende);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Geld.Text(z.AuszahlbarCent)} von {z.Person} sind als Vergütung und als Spende gebucht.", new Folgeschritt("Danken und bestätigen", "/finanzen/spenden", true));
    }

    public async Task<NaechsteSchritte> ErklaerenAsync(Verguetungsart art, int anderweitigCent, CancellationToken abbruch = default)
    {
        if (!Verguetungsregeln.HatFreibetrag(art) || anderweitigCent is < 0 or > 100_000_00)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Bitte einen Betrag ab 0 € angeben.");
        }

        var e = new Freibetragserklaerung { PersonId = Ich, Jahr = Heute.Year, Art = art, AnderweitigCent = anderweitigCent };
        e.Durch(db.NeuerVorgang("Nutzung des Freibetrags erklärt", ausfuehrung, zeit));
        db.Add(e);
        await db.SaveChangesAsync(abbruch);
        return Meine($"Danke. {Anzeige.Text(art)} {Heute.Year}: {(anderweitigCent == 0 ? "nur hier genutzt" : $"{Geld.Text(anderweitigCent)} woanders genutzt")}.");
    }

    public async Task<NaechsteSchritte> KontoSetzenAsync(string inhaber, string iban, string? bic, CancellationToken abbruch = default)
    {
        var ich = Ich;
        ZahlungsDienst.BankverbindungPruefen(inhaber, iban, bic);
        var bisher = await db.Q<Auszahlungskonto>().Where(k => k.PersonId == ich && k.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Auszahlungskonto { PersonId = ich, Kontoinhaber = inhaber.Trim(), Iban = Iban.Normalisieren(iban), Bic = ZahlungsDienst.Leer(bic) }, Heute, null,
            db.NeuerVorgang("Auszahlungskonto geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Ihr Konto für Auszahlungen ist gespeichert.");
    }

    // ---- Freigabe ----

    /// <summary>Eingereichte Abrechnungen, die ich freigeben darf; nie die eigene (FA-1902).</summary>
    public async Task<IReadOnlyList<Abrechnungszeile>> ZurFreigabeAsync(CancellationToken abbruch = default) =>
        await ZeilenAsync(await FreigebbarAsync(db, Ich, Heute, abbruch), (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt, abbruch);

    private static async Task<List<Verguetungsabrechnung>> FreigebbarAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        if (await FreigabebereichAsync(db, ich, heute, abbruch) is not { } zustaendig)
        {
            return [];
        }

        var offen = await db.Q<Verguetungsabrechnung>().Where(a => a.BeendetDurchId == null && a.FreigegebenDurchId == null && a.PersonId != ich).OrderBy(a => a.Monat).ToListAsync(abbruch);
        // Die Abteilungsleitung nur, wenn alles zu ihrer Abteilung gehört
        var ids = offen.Select(a => a.Id).ToList();
        var je = (await db.Q<Abrechnungsposition>().Where(p => ids.Contains(p.VerguetungsabrechnungId)).Select(p => new { p.VerguetungsabrechnungId, p.EinheitId }).Distinct().ToListAsync(abbruch)).ToLookup(p => p.VerguetungsabrechnungId, p => p.EinheitId);
        return offen.Where(a => je[a.Id].All(zustaendig)).ToList();
    }

    /// <summary>
    /// Für welche Kostenstellen die Person Geld freigibt: Vorstand und Geschäftsführung für alle, die Abteilungsleitung für ihre Abteilung und alles darunter;
    /// <c>null</c> = für keine.
    /// </summary>
    internal static async Task<Func<Guid, bool>?> FreigabebereichAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var funktionen = await db.Gueltig<Funktion>(heute).Where(f => f.PersonId == ich && (f.Rolle == Rolle.Vorstand || f.Rolle == Rolle.Geschaeftsfuehrung || f.Rolle == Rolle.Abteilungsleitung)).Select(f => new { f.Rolle, f.EinheitId }).ToListAsync(abbruch);
        if (funktionen.Count == 0)
        {
            return null;
        }

        if (funktionen.Any(f => f.Rolle != Rolle.Abteilungsleitung))
        {
            return _ => true;
        }

        var geleitet = funktionen.Select(f => f.EinheitId).ToHashSet();
        var eltern = await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch);
        bool Zustaendig(Guid? e) => e is { } id && (geleitet.Contains(id) || Zustaendig(eltern.GetValueOrDefault(id)));
        return e => Zustaendig(e);
    }

    public async Task<NaechsteSchritte> FreigebenAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await FreizugebenAsync(id, abbruch);
        var vorgang = db.NeuerVorgang("Abrechnung freigegeben", ausfuehrung, zeit);
        (a.FreigegebenDurch, a.FreigegebenDurchId) = (vorgang, vorgang.Id);
        a.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        return Freigaben($"{Monatsname(a.Monat)} ist freigegeben. Die Kasse überweist.");
    }

    public async Task<NaechsteSchritte> ZurueckgebenAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        if (string.IsNullOrWhiteSpace(grund) || grund.Trim().Length > 400)
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte kurz schreiben, was nicht stimmt (höchstens 400 Zeichen).");
        }

        var a = await FreizugebenAsync(id, abbruch);
        a.BeendetVon(db.NeuerVorgang("Abrechnung zurückgegeben", ausfuehrung, zeit, grund.Trim()));
        await db.SaveChangesAsync(abbruch);
        return Freigaben($"{Monatsname(a.Monat)} ist zurückgegeben. Die Person sieht den Grund auf „Heute“.");
    }

    private async Task<Verguetungsabrechnung> FreizugebenAsync(Guid id, CancellationToken abbruch) =>
        (await FreigebbarAsync(db, Ich, Heute, abbruch)).FirstOrDefault(a => a.Id == id)
        ?? throw new FachlicherFehler("KEINE_FREIGABE", "Freigeben können die Abteilungsleitung für ihre Gruppen, Vorstand und Geschäftsführung, niemand die eigene Abrechnung.", "Abteilungsleitung, Vorstand");

    // ---- Auszahlung ----

    public async Task<Auszahlungsansicht> AuszahlungenAsync(CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var bereit = await BereitAsync(abbruch);
        var auslagen = await AuslagenDienst.BereitAsync(db, Heute, abbruch);
        var konten = await KontenAsync([.. bereit.Select(b => b.PersonId), .. auslagen.Select(a => a.PersonId)], abbruch);
        var laeufe = await db.Q<Auszahlung>().AsNoTracking().OrderByDescending(a => a.Ausfuehrung).ThenByDescending(a => a.Id).Take(24).ToListAsync(abbruch);
        var posten = (await PostenAsync(laeufe.Select(l => l.Id).ToList(), abbruch)).ToLookup(p => p.AuszahlungId);
        var gebucht = await GebuchteUmsaetzeAsync(laeufe.Select(l => l.KontoumsatzId), abbruch);
        var umsaetze = laeufe.Any(l => !l.Beendet && !Gebucht(l, gebucht)) ? await KontoauszugDienst.OffeneAsync(db, null, abbruch) : [];
        var zeilen = laeufe.Select(l =>
        {
            var summe = (int)posten[l.Id].Sum(p => p.BetragCent);
            return new Auszahlungszeile(l.Id, l.Ausfuehrung, posten[l.Id].Select(p => p.BelegId).Distinct().Count(), summe, Gebucht(l, gebucht), l.Beendet,
                posten[l.Id].Any(p => p.Auslage is null), posten[l.Id].Where(p => p.Auslage is not null).Select(p => (p.BelegId, $"{p.Auslage}, {Geld.Text(p.BetragCent)}")).ToList(),
                l.Beendet || Gebucht(l, gebucht) ? [] : umsaetze.Where(u => u.Uebrig == -summe).Select(u => (u.Umsatz.Id, $"{u.Umsatz.Buchungstag:dd.MM.yyyy}, {Geld.Text(u.Uebrig)}")).ToList());
        }).ToList();
        var monate = await (from p in db.Q<Abrechnungsposition>() join a in db.Q<Verguetungsabrechnung>() on p.VerguetungsabrechnungId equals a.Id
                            where p.Art == Verguetungsart.Minijob && a.BeendetDurchId == null && a.FreigegebenDurchId != null select a.Monat).Distinct().OrderByDescending(m => m).Take(12).ToListAsync(abbruch);
        return new(await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch), bereit, auslagen,
            bereit.Select(b => (b.PersonId, b.Person)).Concat(auslagen.Select(a => (a.PersonId, a.Person))).Where(p => !konten.ContainsKey(p.PersonId)).Select(p => p.Person).Distinct().ToList(), zeilen, monate);
    }

    private static bool Gebucht(Auszahlung a, HashSet<Guid> gebucht) => a.KontoumsatzId is { } u && gebucht.Contains(u);

    /// <summary>Umsätze mit einer Buchung, die nicht storniert ist.</summary>
    private async Task<HashSet<Guid>> GebuchteUmsaetzeAsync(IEnumerable<Guid?> umsaetze, CancellationToken abbruch)
    {
        var ids = umsaetze.OfType<Guid>().ToList();
        return (await db.Q<Buchung>().Where(b => b.KontoumsatzId != null && ids.Contains(b.KontoumsatzId.Value) && b.StornierteBuchungId == null && !db.Q<Buchung>().Any(s => s.StornierteBuchungId == b.Id)).Select(b => b.KontoumsatzId!.Value).ToListAsync(abbruch)).ToHashSet();
    }

    /// <summary>Freigegeben, noch nicht überwiesen und nicht nur Minijob.</summary>
    private async Task<List<Abrechnungszeile>> BereitAsync(CancellationToken abbruch)
    {
        var a = await db.Q<Verguetungsabrechnung>().AsNoTracking().Include(x => x.FreigegebenDurch).Where(x => x.BeendetDurchId == null && x.FreigegebenDurchId != null && x.AuszahlungId == null && x.VerzichtDurchId == null
            && db.Q<Abrechnungsposition>().Any(p => p.VerguetungsabrechnungId == x.Id && p.Art != Verguetungsart.Minijob && p.BetragCent > 0)).ToListAsync(abbruch);
        return await ZeilenAsync(a, true, abbruch);
    }

    private Task<Dictionary<Guid, Auszahlungskonto>> KontenAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        db.Gueltig<Auszahlungskonto>(Heute).AsNoTracking().Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, abbruch);

    /// <summary>Stellt alle freigegebenen Abrechnungen und Auslagen mit Bankverbindung zu einer Überweisungsdatei zusammen.</summary>
    public async Task<NaechsteSchritte> AuszahlenAsync(DateOnly am, CancellationToken abbruch = default)
    {
        (await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        if (am < Heute || am > Heute.AddDays(60) || !Bankkalender.Geschaeftstag(am))
        {
            throw new FachlicherFehler("AUSFUEHRUNG_UNGUELTIG", "Bitte einen Bankgeschäftstag ab heute wählen, höchstens 60 Tage voraus.");
        }

        _ = await ZahlungsDienst.KontoAsync(db, Heute, abbruch) ?? throw KeinKonto();
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var bereit = await BereitAsync(abbruch);
        var auslagen = await AuslagenDienst.BereitAsync(db, Heute, abbruch);
        var konten = await KontenAsync([.. bereit.Select(b => b.PersonId), .. auslagen.Select(a => a.PersonId)], abbruch);
        var ids = bereit.Where(b => konten.ContainsKey(b.PersonId)).Select(b => b.Id).ToList();
        var auslagenIds = auslagen.Where(a => konten.ContainsKey(a.PersonId)).Select(a => a.Id).ToList();
        var anzahl = ids.Count + auslagenIds.Count;
        if (anzahl == 0)
        {
            throw new FachlicherFehler("NICHTS_AUSZUZAHLEN", "Es gibt keine freigegebene Abrechnung oder Auslage mit Bankverbindung.");
        }

        var lauf = new Auszahlung { Ausfuehrung = am };
        var vorgang = db.NeuerVorgang("Auszahlung erstellt", ausfuehrung, zeit);
        lauf.AngelegtVon(vorgang);
        db.Add(lauf);
        foreach (var a in await db.Q<Verguetungsabrechnung>().Where(a => ids.Contains(a.Id)).ToListAsync(abbruch))
        {
            a.AuszahlungId = lauf.Id;
            a.GeaendertVon(vorgang);
        }

        foreach (var a in await db.Q<Auslage>().Where(a => auslagenIds.Contains(a.Id)).ToListAsync(abbruch))
        {
            (a.AuszahlungId, a.BuchungId) = (lauf.Id, null);   // eine stornierte Erstattung zählt nicht mehr
            a.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return Auszahlungen($"{(anzahl == 1 ? "1 Zahlung ist" : $"{anzahl} Zahlungen sind")} zusammengestellt. Laden Sie die Datei herunter und reichen Sie sie bei der Bank ein.");
    }

    /// <param name="BelegId">Abrechnung oder Auslage.</param>
    /// <param name="Tag">Monat der Abrechnung oder Tag des Kaufs.</param>
    /// <param name="Auslage">Zweck der Auslage; leer = Abrechnung.</param>
    private sealed record Posten(Guid AuszahlungId, Guid BelegId, Guid PersonId, DateOnly Tag, Guid EinheitId, long BetragCent, string? Auslage, Guid? VeranstaltungId = null);

    /// <summary>Was überwiesen wird: Auslagen und alles aus Abrechnungen außer Minijobs.</summary>
    private async Task<List<Posten>> PostenAsync(IReadOnlyCollection<Guid> auszahlungen, CancellationToken abbruch) =>
    [
        .. await (from a in db.Q<Verguetungsabrechnung>()
               join p in db.Q<Abrechnungsposition>() on a.Id equals p.VerguetungsabrechnungId
               where a.AuszahlungId != null && auszahlungen.Contains(a.AuszahlungId.Value) && p.Art != Verguetungsart.Minijob && p.BetragCent > 0
               select new Posten(a.AuszahlungId!.Value, a.Id, a.PersonId, a.Monat, p.EinheitId, p.BetragCent, null, null)).ToListAsync(abbruch),
        .. await db.Q<Auslage>().Where(a => a.AuszahlungId != null && auszahlungen.Contains(a.AuszahlungId.Value)).OrderBy(a => a.Id)
            .Select(a => new Posten(a.AuszahlungId!.Value, a.Id, a.PersonId, a.Tag, a.EinheitId, a.BetragCent, a.Zweck, a.VeranstaltungId)).ToListAsync(abbruch),
    ];

    /// <summary>pain.001 mit den Konten, wie sie beim Erstellen bekannt waren; dieselbe Datei auch beim zweiten Herunterladen.</summary>
    public async Task<(string Name, byte[] Inhalt)> DateiAsync(Guid id, CancellationToken abbruch = default)
    {
        var lauf = await AuszahlungAsync(id, abbruch);
        var erstellt = lauf.AngelegtDurch.Zeitpunkt;
        var tag = DateOnly.FromDateTime(Vereinszeit.Lokal(erstellt));
        var konto = await db.AlsStichtag<Vereinskonto>(tag, erstellt).AsNoTracking().FirstOrDefaultAsync(abbruch) ?? throw KeinKonto();
        var posten = await PostenAsync([id], abbruch);
        var personen = posten.Select(p => p.PersonId).ToList();
        var konten = await db.AlsStichtag<Auszahlungskonto>(tag, erstellt).AsNoTracking().Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, abbruch);
        return ($"ueberweisung-{lauf.Ausfuehrung:yyyy-MM-dd}.xml", SepaDatei.Ueberweisung(lauf.Id.ToString("N"), erstellt, lauf.Ausfuehrung, konto.Auftraggeber(), posten.GroupBy(p => (p.BelegId, p.PersonId, p.Tag, p.Auslage)).Select(g =>
            new Ueberweisungsposten(g.Key.BelegId.ToString("N"), g.Sum(p => p.BetragCent), konten[g.Key.PersonId].Kontoinhaber, konten[g.Key.PersonId].Iban, konten[g.Key.PersonId].Bic, g.Key.Auslage is { } zweck ? $"Auslage {g.Key.Tag:dd.MM.yyyy}: {zweck}" : $"Abrechnung {g.Key.Tag:MM/yyyy}")).ToList()));
    }

    /// <summary>Bucht die Abbuchung vom Vereinskonto: Vergütung je Kostenstelle, jede Auslage einzeln.</summary>
    /// <param name="kategorieId">Für die Vergütung; leer, wenn nur Auslagen überwiesen wurden.</param>
    /// <param name="auslagen">Kategorie je Auslage.</param>
    public async Task<NaechsteSchritte> BuchenAsync(Guid id, Guid umsatzId, Guid? kategorieId, IReadOnlyDictionary<Guid, Guid> auslagen, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(auslagen);
        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var lauf = await AuszahlungAsync(id, abbruch);
        if (Gebucht(lauf, await GebuchteUmsaetzeAsync([lauf.KontoumsatzId], abbruch)))
        {
            throw new FachlicherFehler("SCHON_GEBUCHT", "Diese Auszahlung ist schon gebucht.");
        }

        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).ToListAsync(abbruch);
        Guid? Stelle(Posten p) => verein.Contains(p.EinheitId) ? null : p.EinheitId;
        var posten = await PostenAsync([id], abbruch);
        var ausgelegt = posten.Where(p => p.Auslage is not null).ToList();
        if (posten.Count > ausgelegt.Count && kategorieId is null || ausgelegt.Any(p => !auslagen.ContainsKey(p.BelegId)))
        {
            throw new FachlicherFehler("KATEGORIE_FEHLT", "Bitte für die Vergütung und für jede Auslage eine Kategorie wählen.");
        }

        var teile = ausgelegt.Select(p => (new Kontierung(auslagen[p.BelegId], Stelle(p), p.VeranstaltungId), -p.BetragCent, (string?)$"Auslage: {p.Auslage}"))
            .Concat(posten.Where(p => p.Auslage is null).GroupBy(Stelle).Select(g => (new Kontierung(kategorieId!.Value, g.Key), -g.Sum(p => p.BetragCent), (string?)$"Vergütung, Auszahlung {lauf.Ausfuehrung:dd.MM.yyyy}"))).ToList();
        var (buchungen, schritte) = await buchhaltung.AufteilenAsync(umsatzId, teile, abbruch);
        var vorgang = db.NeuerVorgang("Auszahlung gebucht", ausfuehrung, zeit);
        var zeilen = await db.Q<Auslage>().Where(a => a.AuszahlungId == id).ToDictionaryAsync(a => a.Id, abbruch);
        foreach (var (p, buchung) in ausgelegt.Zip(buchungen))
        {
            zeilen[p.BelegId].BuchungId = buchung;
            zeilen[p.BelegId].GeaendertVon(vorgang);
        }

        lauf.KontoumsatzId = umsatzId;
        lauf.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return schritte;
    }

    public async Task<NaechsteSchritte> VerwerfenAsync(Guid id, CancellationToken abbruch = default)
    {
        var lauf = await AuszahlungAsync(id, abbruch);
        if (lauf.KontoumsatzId is not null)
        {
            throw new FachlicherFehler("SCHON_GEBUCHT", "Diese Auszahlung ist vom Konto abgebucht und kann nicht mehr verworfen werden.");
        }

        var vorgang = db.NeuerVorgang("Auszahlung verworfen", ausfuehrung, zeit);
        lauf.BeendetVon(vorgang);
        foreach (var a in await db.Q<Verguetungsabrechnung>().Where(a => a.AuszahlungId == id).ToListAsync(abbruch))
        {
            a.AuszahlungId = null;
            a.GeaendertVon(vorgang);
        }

        foreach (var a in await db.Q<Auslage>().Where(a => a.AuszahlungId == id).ToListAsync(abbruch))
        {
            a.AuszahlungId = null;
            a.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        return Auszahlungen("Die Auszahlung ist verworfen. Bitte die Datei nicht mehr bei der Bank einreichen.");
    }

    /// <summary>Minijobs eines Monats für Lohnbüro oder Steuerberatung (FA-1905).</summary>
    public async Task<byte[]> LohnlisteAsync(DateOnly monat, CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var m = Erster(monat);
        var zeilen = await ZeilenAsync(await db.Q<Verguetungsabrechnung>().AsNoTracking().Include(a => a.FreigegebenDurch).Where(a => a.Monat == m && a.BeendetDurchId == null && a.FreigegebenDurchId != null).ToListAsync(abbruch), true, abbruch);
        var text = new StringBuilder("Monat;Person;Tag;Gruppe;Stunden;Betrag;Text\r\n");
        foreach (var (z, p) in zeilen.SelectMany(z => z.Positionen.Where(p => p.Art == Verguetungsart.Minijob).Select(p => (z, p))))
        {
            text.Append(CultureInfo.InvariantCulture, $"{m:yyyy-MM};{Csv.Feld(z.Person)};{p.Tag:dd.MM.yyyy};{Csv.Feld(p.Einheit)};{Dezimal((p.Minuten ?? 0) / 60m)};{Dezimal((p.BetragCent ?? 0) / 100m)};{Csv.Feld(p.Text)}\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string Dezimal(decimal d) => d.ToString("0.00", CultureInfo.GetCultureInfo("de-DE"));

    // ---- Gemeinsames ----

    /// <summary>Für „Heute“: abzurechnende Monate, Freigaben und ablaufende Nachweise.</summary>
    internal async Task<List<ZuTun>> ZuTunAsync(CancellationToken abbruch)
    {
        var ich = Ich;
        var ergebnis = new List<ZuTun>();
        if (await db.Q<Verguetungsvereinbarung>().AnyAsync(v => v.PersonId == ich && v.ErsetztDurchId == null, abbruch))
        {
            var meine = await MeineAsync(abbruch);
            ergebnis.AddRange(meine.Zurueckgegeben.Select(z => new ZuTun($"Abrechnung {Monatsname(z.Monat)} zurückgegeben: {z.Grund}", "abrechnung")));
            ergebnis.AddRange(meine.Offen.Where(o => meine.Zurueckgegeben.All(z => z.Monat != o.Monat)).Select(o => new ZuTun($"Stunden abrechnen: {Monatsname(o.Monat)}", "abrechnung")));
        }

        if ((await FreigebbarAsync(db, ich, Heute, abbruch)).Count is > 0 and var anzahl)
        {
            ergebnis.Add(new(anzahl == 1 ? "1 Abrechnung wartet auf Freigabe" : $"{anzahl} Abrechnungen warten auf Freigabe", "abrechnung/freigabe"));
        }

        if (await UngebuchteVerzichte(db).CountAsync(a => a.FreigegebenDurchId != null, abbruch) is > 0 and var verzichte && (await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt)
        {
            ergebnis.Add(new(verzichte == 1 ? "1 Verzicht auf Vergütung als Spende buchen" : $"{verzichte} Verzichte auf Vergütung als Spende buchen", "finanzen/verguetung/auszahlung#verzichte"));
        }

        var bis = Heute.AddDays(Verguetungsregeln.NachweisVorlaufTage);
        var ablaufend = await (from n in db.Gueltig<Qualifikationsnachweis>(Heute)
                               join v in db.Gueltig<Verguetungsvereinbarung>(Heute) on n.PersonId equals v.PersonId
                               join s in db.Q<Verguetungsstufe>() on v.VerguetungsstufeId equals (Guid?)s.Id
                               where s.Qualifikation == n.Qualifikation && n.GueltigBis <= bis
                               select new { n.PersonId, n.Qualifikation, n.GueltigBis }).Distinct().ToListAsync(abbruch);
        ergebnis.AddRange(ablaufend.Where(n => n.PersonId == ich).Select(n => new ZuTun($"Nachweis verlängern: {Anzeige.Text(n.Qualifikation)}, gültig bis {n.GueltigBis!.Value.AddDays(-1):dd.MM.yyyy}", "abrechnung")));
        if (ablaufend.Count(n => n.PersonId != ich) is > 0 and var viele && (await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt)
        {
            ergebnis.Add(new(viele == 1 ? "1 Trainernachweis läuft bald ab" : $"{viele} Trainernachweise laufen bald ab", "finanzen/verguetung#nachweise"));
        }

        return ergebnis;
    }

    private async Task<List<Abrechnungszeile>> ZeilenAsync(IReadOnlyCollection<Verguetungsabrechnung> abrechnungen, bool mitBetrag, CancellationToken abbruch)
    {
        var ids = abrechnungen.Select(a => a.Id).ToList();
        var posten = (await db.Q<Abrechnungsposition>().AsNoTracking().Where(p => ids.Contains(p.VerguetungsabrechnungId)).OrderBy(p => p.Tag).ThenBy(p => p.Id).ToListAsync(abbruch)).ToLookup(p => p.VerguetungsabrechnungId);
        var laufIds = abrechnungen.Select(a => a.AuszahlungId).OfType<Guid>().ToList();
        var laeufe = await db.Q<Auszahlung>().AsNoTracking().Where(l => laufIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, abbruch);
        var gebucht = await GebuchteUmsaetzeAsync(laeufe.Values.Select(l => l.KontoumsatzId), abbruch);
        var vorgaenge = abrechnungen.SelectMany(a => new[] { a.FreigegebenDurchId, a.VerzichtDurchId }).OfType<Guid>().ToList();
        var durch = await db.Q<Vorgang>().Where(v => vorgaenge.Contains(v.Id)).Select(v => new { v.Id, v.HandelndePersonId, v.Zeitpunkt }).ToDictionaryAsync(v => v.Id, abbruch);
        var gespendet = (await db.Q<Spende>().Where(s => s.VerguetungsabrechnungId != null && ids.Contains(s.VerguetungsabrechnungId.Value) && s.BeendetDurchId == null).Select(s => s.VerguetungsabrechnungId!.Value).ToListAsync(abbruch)).ToHashSet();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, abrechnungen.Select(a => a.PersonId).Concat(durch.Values.Select(v => v.HandelndePersonId).OfType<Guid>()).Distinct().ToList(), abbruch);
        var einheiten = await EinheitenAsync(abbruch);
        return abrechnungen.Select(a =>
        {
            var lauf = a.AuszahlungId is { } l ? laeufe[l] : null;
            return new Abrechnungszeile(a.Id, a.PersonId, namen.GetValueOrDefault(a.PersonId, "?"), a.Monat,
                gespendet.Contains(a.Id) ? Abrechnungsstand.Gespendet : lauf is not null ? Gebucht(lauf, gebucht) ? Abrechnungsstand.Gebucht : Abrechnungsstand.InAuszahlung : a.FreigegebenDurchId is null ? Abrechnungsstand.Eingereicht : Abrechnungsstand.Freigegeben,
                posten[a.Id].Sum(p => p.Minuten ?? 0), mitBetrag ? posten[a.Id].Sum(p => p.BetragCent) : null,
                posten[a.Id].Select(p => new Positionsangabe(einheiten.GetValueOrDefault(p.EinheitId, "?"), p.Tag, p.Art, p.Text, p.Minuten, mitBetrag ? p.BetragCent : null, p.Abweichung)).ToList(),
                a.FreigegebenDurchId is { } f && durch[f].HandelndePersonId is { } wer ? namen.GetValueOrDefault(wer) : null, lauf?.Ausfuehrung,
                a.VerzichtDurchId is { } vz ? DateOnly.FromDateTime(Vereinszeit.Lokal(durch[vz].Zeitpunkt)) : null);
        }).OrderByDescending(z => z.Monat).ThenBy(z => z.Person, StringComparer.CurrentCulture).ToList();
    }

    private Task<Dictionary<Guid, string>> EinheitenAsync(CancellationToken abbruch) => db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);

    private async Task<Verguetungsabrechnung> LadenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Verguetungsabrechnung>().FirstOrDefaultAsync(a => a.Id == id && a.BeendetDurchId == null, abbruch) ?? throw Unbekannt();

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diese Abrechnung gibt es nicht mehr.");

    private async Task<Auszahlung> AuszahlungAsync(Guid id, CancellationToken abbruch)
    {
        (await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        return await db.Q<Auszahlung>().Include(a => a.AngelegtDurch).FirstOrDefaultAsync(a => a.Id == id && a.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Auszahlung gibt es nicht oder sie ist verworfen.");
    }

    public static string Monatsname(DateOnly m) => m.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("de-DE"));

    private static FachlicherFehler KeinKonto() => new("KEIN_KONTO", "Zuerst das Vereinskonto eintragen.", abhilfe: new("Vereinskonto", "finanzen/konto"));

    private static NaechsteSchritte Meine(string text) => NaechsteSchritte.Mit(text, new Folgeschritt("Meine Abrechnung", "/abrechnung", true));

    private static NaechsteSchritte Freigaben(string text) => NaechsteSchritte.Mit(text, new Folgeschritt("Weitere Freigaben", "/abrechnung/freigabe", true));

    private static NaechsteSchritte Auszahlungen(string text) => NaechsteSchritte.Mit(text, new Folgeschritt("Auszahlungen", "/finanzen/verguetung/auszahlung", true));
}
