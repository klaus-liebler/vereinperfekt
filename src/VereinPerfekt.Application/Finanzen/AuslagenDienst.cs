using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Auslagen;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>Regelung, die den Anspruch auf Erstattung einräumt, und seit wann sie gilt.</summary>
public sealed record Verzichtgrundlage(string Laut, DateOnly Seit);

/// <summary>
/// Auslagen (UC-304, UC-309, FA-309): jede angemeldete Person reicht mit Belegfoto ein, eine zweite gibt frei, die Kasse überweist zusammen mit den
/// Abrechnungen (<see cref="AbrechnungsDienst"/>) oder zahlt bar aus. Wer auf die Erstattung verzichtet, spendet den Betrag; dann bucht die Kasse nur. Regeln und Oberfläche kommen aus coreperfect.
/// </summary>
public sealed class AuslagenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BuchhaltungsDienst buchhaltung, Postausgang postausgang) : IAuslagenquelle
{
    private const string WerFreigibt = "Abteilungsleitung, Vorstand, Geschäftsführung";

    private static readonly Auslagenregeln regeln = new();

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Ich => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    // ---- Einreichen ----

    public async Task<MeineAuslagen> MeineAuslagenAsync(CancellationToken abbruch = default)
    {
        var ich = Ich;
        var zeilen = await ZeilenAsync(db, Heute, db.Q<Auslage>().Where(a => a.PersonId == ich), abbruch);
        var ziele = await db.Gueltig<Einheitsangaben>(Heute).OrderBy(e => e.Art != Einheitsart.Verein).ThenBy(e => e.Name).Select(e => new Auslagenziel(e.EinheitId, e.Name)).ToListAsync(abbruch);
        ziele.AddRange((await WaehlbareAsync(abbruch)).Select(v => new Auslagenziel(v.Id, v.Text)));
        var grundlage = await VerzichtgrundlageAsync(abbruch);
        return new([.. zeilen.Select(z => grundlage is null || z.VerzichtAm is not null || !Auslagenregeln.Zurueckziehbar(z.Stand) ? z : z with { Verzicht = DarfVerzichten(z, grundlage) })
            .OrderByDescending(z => z.Tag).ThenByDescending(z => z.Id)], ziele, Freigabe.Ja);
    }

    /// <summary>Woraus sich der Anspruch auf Erstattung ergibt; leer = der Verein bietet den Verzicht als Aufwandsspende nicht an.</summary>
    public Task<Verzichtgrundlage?> VerzichtgrundlageAsync(CancellationToken abbruch = default) => VerzichtgrundlageAsync(db, Heute, abbruch);

    /// <summary>Auch für den Verzicht auf Vergütung (<see cref="AbrechnungsDienst"/>).</summary>
    internal static async Task<Verzichtgrundlage?> VerzichtgrundlageAsync(Datenbank db, DateOnly heute, CancellationToken abbruch)
    {
        var g = await db.Gueltig<Gemeinnuetzigkeit>(heute).AsNoTracking().FirstOrDefaultAsync(abbruch);
        return g is not { ErstattungLaut: { } laut, ErstattungSeit: { } seit } || (await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).Vorlage.Art == Vereinsart.Partei ? null : new(laut, seit);
    }

    private Freigabe DarfVerzichten(Auslagenzeile z, Verzichtgrundlage grundlage) =>
        regeln.Verzichten(z.Stand, z.Tag, z.VerzichtAm is not null, Heute) is { Erlaubt: false } nein ? nein
            : z.Tag < grundlage.Seit ? Freigabe.Nein("ANSPRUCH_FEHLT", $"Spenden geht hier nicht: Der Anspruch auf Erstattung ({grundlage.Laut}) gilt erst seit {grundlage.Seit:dd.MM.yyyy}.")
            : Freigabe.Ja;

    /// <summary>
    /// Verzicht auf die Erstattung als Aufwandsspende (FA-2101 ⚑ steuerlich prüfen). Freigegeben wird trotzdem: Auch hier muss die Ausgabe für den Verein nötig
    /// gewesen sein. Gebucht wird mit <see cref="VerzichtBuchenAsync"/>.
    /// </summary>
    public async Task<NaechsteSchritte> AufErstattungVerzichtenAsync(Guid id, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var (a, z) = await LadenAsync(id, abbruch);
        if (a.PersonId != Ich)
        {
            throw Unbekannt();
        }

        var grundlage = await VerzichtgrundlageAsync(abbruch) ?? throw new FachlicherFehler("NICHT_ANGEBOTEN", "Ihr Verein bietet den Verzicht als Spende nicht an.");
        DarfVerzichten(z, grundlage).Sicherstellen();
        a.VerzichtDurch = db.NeuerVorgang("Auf Erstattung verzichtet", ausfuehrung, zeit);
        a.VerzichtDurchId = a.VerzichtDurch.Id;
        a.BuchungId = null;   // eine stornierte Erstattung zählt nicht mehr
        a.GeaendertVon(a.VerzichtDurch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Danke! Sie spenden {Geld.Text(a.BetragCent)}. {(z.Stand == Auslagenstand.Eingereicht ? "Nach der Freigabe bucht" : "Jetzt bucht")} die Kasse die Spende und stellt auf Wunsch eine Zuwendungsbestätigung aus.");
    }

    /// <summary>Konto, auf das erstattet wird; gepflegt über <see cref="AbrechnungsDienst.KontoSetzenAsync"/>.</summary>
    public async Task<Auszahlungskonto?> KontoAsync(CancellationToken abbruch = default)
    {
        var ich = Ich;
        return await db.Gueltig<Auszahlungskonto>(Heute).AsNoTracking().FirstOrDefaultAsync(k => k.PersonId == ich, abbruch);
    }

    public async Task<NaechsteSchritte> AuslageEinreichenAsync(Auslagenangabe angabe, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angabe);
        var ich = Ich;
        regeln.Pruefen(angabe, Heute).Sicherstellen();
        var belege = Belegpruefung.Pruefen(angabe.Belege);
        var (einheit, veranstaltung) = (angabe.ZielId, (Guid?)null);
        if (!await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(e => e.EinheitId == angabe.ZielId, abbruch))
        {
            veranstaltung = (await WaehlbareAsync(abbruch)).FirstOrDefault(v => v.Id == angabe.ZielId)?.Id
                ?? throw new FachlicherFehler("KOSTENSTELLE_UNBEKANNT", "Bitte auswählen, für welche Abteilung, Gruppe oder Veranstaltung das war.");
            einheit = await db.Q<Veranstaltung>().Where(v => v.Id == veranstaltung).Select(v => v.EinheitId).SingleAsync(abbruch);
        }

        var vorgang = db.NeuerVorgang("Auslage eingereicht", ausfuehrung, zeit);
        var auslage = new Auslage { PersonId = ich, EinheitId = einheit, VeranstaltungId = veranstaltung, Tag = angabe.Tag, Zweck = angabe.Zweck.Trim(), BetragCent = angabe.BetragCent };
        auslage.AngelegtVon(vorgang);
        db.Add(auslage);
        foreach (var b in belege)
        {
            var beleg = new Buchungsbeleg { AuslageId = auslage.Id, Dateiname = b.Dateiname, Inhalt = b.Inhalt, Format = Dateiformate.Erkennen(b.Inhalt)!.Value };
            beleg.Durch(vorgang);
            db.Add(beleg);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Geld.Text(auslage.BetragCent)} sind eingereicht. Nach der Freigabe erstattet die Kasse; der Stand steht hier.");
    }

    /// <summary>Veranstaltungen, für die gerade eingekauft oder noch abgerechnet wird. Freigeben muss die Einheit, die sie verantwortet.</summary>
    private Task<List<Veranstaltungswahl>> WaehlbareAsync(CancellationToken abbruch) => Veranstaltungsbezug.WaehlbareAsync(db, Heute.AddMonths(-3), Heute.AddMonths(6), abbruch);

    public async Task<NaechsteSchritte> AuslageZurueckziehenAsync(Guid id, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var (a, z) = await LadenAsync(id, abbruch);
        if (a.PersonId != Ich)
        {
            throw Unbekannt();
        }

        if (!Auslagenregeln.Zurueckziehbar(z.Stand))
        {
            throw new FachlicherFehler("NICHT_MOEGLICH", "Diese Auslage ist schon unterwegs, erstattet oder beendet.");
        }

        a.BuchungId = null;
        a.BeendetVon(db.NeuerVorgang("Auslage zurückgezogen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Die Auslage ist zurückgezogen.");
    }

    // ---- Freigeben ----

    public async Task<IReadOnlyList<Auslagenzeile>> AuslagenZurFreigabeAsync(CancellationToken abbruch = default)
    {
        var ids = await FreigebbarAsync(db, Ich, Heute, abbruch);
        return [.. (await ZeilenAsync(db, Heute, db.Q<Auslage>().Where(a => ids.Contains(a.Id)), abbruch)).OrderBy(z => z.Id)];
    }

    public async Task<NaechsteSchritte> AuslageFreigebenAsync(Guid id, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var (a, z) = await EntscheidenAsync(id, abbruch);
        a.FreigegebenDurch = db.NeuerVorgang("Auslage freigegeben", ausfuehrung, zeit);
        a.FreigegebenDurchId = a.FreigegebenDurch.Id;
        a.GeaendertVon(a.FreigegebenDurch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{z.Zweck}, {Geld.Text(a.BetragCent)}, ist freigegeben. {(z.VerzichtAm is null ? "Die Kasse erstattet." : "Die Kasse bucht die Spende.")}");
    }

    public async Task<NaechsteSchritte> AuslageZurueckgebenAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        var g = Auslagenregeln.Grund(grund);
        await using var transaktion = await SperrenAsync(abbruch);
        var (a, z) = await EntscheidenAsync(id, abbruch);
        var vorgang = db.NeuerVorgang("Auslage zurückgegeben", ausfuehrung, zeit, g);
        a.BeendetVon(vorgang);
        await Familienpost.AnAsync(db, postausgang, vorgang, Heute, [a.PersonId], "auslagen", "Auslage zurückgegeben",
            $"Ihre Auslage „{a.Zweck}“ über {Geld.Text(a.BetragCent)} wurde zurückgegeben:\n\n{g}\n\nBitte reichen Sie sie mit der Korrektur noch einmal ein.", "Auslage", abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{z.Zweck} ist zurückgegeben. {z.Person} bekommt Bescheid.");
    }

    private async Task<(Auslage Auslage, Auslagenzeile Zeile)> EntscheidenAsync(Guid id, CancellationToken abbruch)
    {
        var ich = Ich;
        var (a, z) = await LadenAsync(id, abbruch);
        var zustaendig = await AbrechnungsDienst.FreigabebereichAsync(db, ich, Heute, abbruch);
        Auslagenregeln.Entscheiden(ich, a.PersonId, zustaendig?.Invoke(a.EinheitId) == true, z.Stand, WerFreigibt).Sicherstellen();
        return (a, z);
    }

    private static async Task<List<Guid>> FreigebbarAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        if (await AbrechnungsDienst.FreigabebereichAsync(db, ich, heute, abbruch) is not { } zustaendig)
        {
            return [];
        }

        var offen = await db.Q<Auslage>().Where(a => a.BeendetDurchId == null && a.FreigegebenDurchId == null && a.PersonId != ich).Select(a => new { a.Id, a.EinheitId }).ToListAsync(abbruch);
        return offen.Where(a => zustaendig(a.EinheitId)).Select(a => a.Id).ToList();
    }

    // ---- Erstatten ----

    /// <summary>Zahlt eine freigegebene Auslage aus einer Barkasse aus und bucht sie; der Beleg hängt damit an der Buchung.</summary>
    public async Task<NaechsteSchritte> BarErstattenAsync(Guid id, Guid kasseId, Guid kategorieId, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var (a, z) = await LadenAsync(id, abbruch);
        if (z.VerzichtAm is not null)
        {
            throw new FachlicherFehler("SCHON_VERZICHTET", $"{z.Person} hat auf die Erstattung verzichtet. Bitte als Spende buchen.");
        }

        if (z.Stand != Auslagenstand.Freigegeben)
        {
            throw new FachlicherFehler("NICHT_FREIGEGEBEN", "Bar erstatten geht nur, wenn die Auslage freigegeben und nicht schon in einer Überweisung ist.");
        }

        var verein = await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(e => e.EinheitId == a.EinheitId && e.Art == Einheitsart.Verein, abbruch);
        var (buchung, schritte) = await buchhaltung.BarBuchenAsync(kasseId, Heute, -a.BetragCent, new(kategorieId, verein ? null : a.EinheitId, a.VeranstaltungId), $"Auslage: {a.Zweck}", abbruch);
        a.BuchungId = buchung;
        a.GeaendertVon(db.NeuerVorgang("Auslage bar erstattet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return schritte;
    }

    /// <summary>Freigegeben und noch nicht erstattet; eine stornierte Erstattung zählt nicht.</summary>
    internal static async Task<List<Auslagenzeile>> BereitAsync(Datenbank db, DateOnly heute, CancellationToken abbruch) =>
        await ZeilenAsync(db, heute, Ungebucht(db).Where(a => a.FreigegebenDurchId != null && a.VerzichtDurchId == null && a.AuszahlungId == null), abbruch);

    private static IQueryable<Auslage> Ungebucht(Datenbank db) =>
        db.Q<Auslage>().Where(a => a.BeendetDurchId == null && (a.BuchungId == null || db.Q<Buchung>().Any(s => s.StornierteBuchungId == a.BuchungId)));

    /// <summary>Freigegebene Auslagen, auf deren Erstattung verzichtet wurde und deren Spende noch zu buchen ist.</summary>
    public async Task<IReadOnlyList<Auslagenzeile>> VerzichteAsync(CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        return [.. (await ZeilenAsync(db, Heute, Ungebucht(db).Where(a => a.FreigegebenDurchId != null && a.VerzichtDurchId != null), abbruch)).OrderBy(z => z.VerzichtAm).ThenBy(z => z.Id)];
    }

    /// <summary>Verzichte, die bis zum Ende des Jahres erklärt und noch nicht gebucht sind; sie gehören in dieses Jahr.</summary>
    internal static async Task<int> UngebuchteVerzichteAsync(Datenbank db, int bisJahr, CancellationToken abbruch) =>
        (await Ungebucht(db).Where(a => a.VerzichtDurchId != null).Select(a => a.VerzichtDurch!.Zeitpunkt).ToListAsync(abbruch)).Count(z => Vereinszeit.Lokal(z).Year <= bisJahr);

    /// <summary>Bucht einen Verzicht: die Ausgabe mit dem Beleg und in gleicher Höhe die Spende, beide am Tag des Verzichts und ohne Geldfluss.</summary>
    public async Task<NaechsteSchritte> VerzichtBuchenAsync(Guid id, Guid ausgabeKategorieId, Guid spendenKategorieId, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var (a, z) = await LadenAsync(id, abbruch);
        if (z.VerzichtAm is not { } tag || z.Stand != Auslagenstand.Freigegeben)
        {
            throw new FachlicherFehler("KEIN_VERZICHT", "Als Spende buchen geht nur, wenn die Person verzichtet hat, die Auslage freigegeben und noch nicht gebucht ist.");
        }

        var verein = await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(e => e.EinheitId == a.EinheitId && e.Art == Einheitsart.Verein, abbruch);
        var vorgang = db.NeuerVorgang("Verzicht als Spende gebucht", ausfuehrung, zeit);
        var (ausgabe, einnahme) = await buchhaltung.OhneGeldflussBuchenAsync(tag, a.BetragCent, $"Auslage: {a.Zweck}", $"Verzicht auf Erstattung: {a.Zweck}", ausgabeKategorieId, spendenKategorieId, verein ? null : a.EinheitId, a.VeranstaltungId, vorgang, abbruch);
        a.BuchungId = ausgabe;
        a.GeaendertVon(vorgang);
        var spende = new Spende { BuchungId = einnahme, SpenderPersonId = a.PersonId, AuslageId = a.Id };
        spende.AngelegtVon(vorgang);
        db.Add(spende);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Geld.Text(a.BetragCent)} von {z.Person} sind als Ausgabe und als Spende gebucht.", new Folgeschritt("Danken und bestätigen", "/finanzen/spenden", true));
    }

    // ---- Beleg ----

    /// <summary>Beleg ansehen: die einreichende Person, wer die Auslage freigeben darf, die Kasse; sonst über die Buchung (Kassenprüfung).</summary>
    public async Task<Buchungsbeleg> BelegAsync(Guid belegId, CancellationToken abbruch = default)
    {
        var ich = Ich;
        var a = await (from b in db.Q<Buchungsbeleg>() join x in db.Q<Auslage>() on b.AuslageId equals (Guid?)x.Id where b.Id == belegId select new { x.PersonId, x.EinheitId }).FirstOrDefaultAsync(abbruch) ?? throw BelegFehlt();
        return a.PersonId == ich || (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt || (await AbrechnungsDienst.FreigabebereichAsync(db, ich, Heute, abbruch))?.Invoke(a.EinheitId) == true
            ? await db.Q<Buchungsbeleg>().AsNoTracking().SingleAsync(b => b.Id == belegId, abbruch)
            : throw BelegFehlt();
    }

    // ---- Heute ----

    internal static async Task<List<ZuTun>> ZuTunAsync(Datenbank db, IAusfuehrung ausfuehrung, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var ergebnis = new List<ZuTun>();
        if (await db.Q<Auslage>().AnyAsync(a => a.PersonId == ich && a.BeendetDurchId == null && a.BuchungId == null && a.AuszahlungId == null && a.VerzichtDurchId == null, abbruch)
            && !await db.Gueltig<Auszahlungskonto>(heute).AnyAsync(k => k.PersonId == ich, abbruch))
        {
            ergebnis.Add(new("Bankverbindung angeben, damit Ihre Auslage erstattet werden kann", "auslagen"));
        }

        if ((await FreigebbarAsync(db, ich, heute, abbruch)).Count is > 0 and var anzahl)
        {
            ergebnis.Add(new(anzahl == 1 ? "1 Auslage wartet auf Freigabe" : $"{anzahl} Auslagen warten auf Freigabe", "auslagen/freigabe"));
        }

        if (await Ungebucht(db).CountAsync(a => a.FreigegebenDurchId != null && a.VerzichtDurchId != null, abbruch) is > 0 and var verzichte && (await Kassenrechte.FuehrenAsync(db, ausfuehrung, heute, abbruch)).Erlaubt)
        {
            ergebnis.Add(new(verzichte == 1 ? "1 Verzicht auf Erstattung als Spende buchen" : $"{verzichte} Verzichte auf Erstattung als Spende buchen", "finanzen/verguetung/auszahlung#verzichte"));
        }

        return ergebnis;
    }

    // ---- Zeilen ----

    private async Task<(Auslage Auslage, Auslagenzeile Zeile)> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var zeile = (await ZeilenAsync(db, Heute, db.Q<Auslage>().Where(a => a.Id == id), abbruch)).FirstOrDefault() ?? throw Unbekannt();
        return (await db.Q<Auslage>().SingleAsync(a => a.Id == id, abbruch), zeile);
    }

    private static async Task<List<Auslagenzeile>> ZeilenAsync(Datenbank db, DateOnly heute, IQueryable<Auslage> auswahl, CancellationToken abbruch)
    {
        var zeilen = await auswahl.AsNoTracking().Include(a => a.BeendetDurch).Include(a => a.FreigegebenDurch).Include(a => a.VerzichtDurch).ToListAsync(abbruch);
        var ids = zeilen.Select(a => (Guid?)a.Id).ToList();
        var belege = (await db.Q<Buchungsbeleg>().Where(b => ids.Contains(b.AuslageId)).OrderBy(b => b.Id).Select(b => new { b.AuslageId, b.Id, b.Dateiname }).ToListAsync(abbruch)).ToLookup(b => b.AuslageId!.Value);
        var laufIds = zeilen.Select(a => a.AuszahlungId).OfType<Guid>().ToList();
        var laeufe = await db.Q<Auszahlung>().Where(l => laufIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Ausfuehrung, abbruch);
        var buchungIds = zeilen.Select(a => a.BuchungId).OfType<Guid>().ToList();
        var buchungen = await db.Q<Buchung>().Where(b => buchungIds.Contains(b.Id) && !db.Q<Buchung>().Any(s => s.StornierteBuchungId == b.Id)).ToDictionaryAsync(b => b.Id, b => b.Tag, abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, heute, zeilen.Select(a => a.PersonId).Concat(zeilen.Select(a => a.FreigegebenDurch?.HandelndePersonId).OfType<Guid>()).Distinct().ToList(), abbruch);
        var einheitIds = zeilen.Select(a => a.EinheitId).Distinct().ToList();
        var einheiten = (await db.Q<Einheitsangaben>().Where(e => einheitIds.Contains(e.EinheitId) && e.ErsetztDurchId == null).OrderBy(e => e.GueltigVon).Select(e => new { e.EinheitId, e.Name }).ToListAsync(abbruch))
            .GroupBy(e => e.EinheitId).ToDictionary(g => g.Key, g => g.Last().Name);
        var veranstaltungIds = zeilen.Select(a => a.VeranstaltungId).OfType<Guid>().ToList();
        var veranstaltungen = (await Veranstaltungsbezug.LadenAsync(db, db.Q<Veranstaltung>().Where(v => veranstaltungIds.Contains(v.Id)), abbruch)).ToDictionary(v => v.Id, v => v.Text);
        return zeilen.Select(a =>
        {
            DateOnly? gebucht = a.BuchungId is { } b && buchungen.TryGetValue(b, out var tag) ? tag : null;
            var lauf = a.AuszahlungId is { } l ? laeufe[l] : (DateOnly?)null;
            var zurueckgezogen = a.Beendet && a.BeendetDurch!.HandelndePersonId == a.PersonId;
            return new Auslagenzeile(a.Id, a.PersonId, namen.GetValueOrDefault(a.PersonId, "?"), a.Tag, a.Zweck, a.BetragCent, einheiten.GetValueOrDefault(a.EinheitId, "?") + (a.VeranstaltungId is { } fest ? $", {veranstaltungen[fest]}" : ""),
                Auslagenregeln.Stand(a.Beendet && !zurueckgezogen, zurueckgezogen, a.FreigegebenDurchId is not null, lauf is not null, gebucht is not null, a.VerzichtDurchId is not null), a.BeendetDurch?.Grund,
                a.FreigegebenDurch?.HandelndePersonId is { } p ? namen.GetValueOrDefault(p) : null, lauf ?? gebucht, [.. belege[a.Id].Select(x => new Belegverweis(x.Id, x.Dateiname))],
                a.VerzichtDurch is { } v ? DateOnly.FromDateTime(Vereinszeit.Lokal(v.Zeitpunkt)) : null);
        }).ToList();
    }

    /// <summary>Dieselbe Sperre wie die Überweisung, damit nichts doppelt erstattet wird.</summary>
    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> SperrenAsync(CancellationToken abbruch)
    {
        db.NeuBeginnen();
        var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(AbrechnungsDienst.Sperre, abbruch);
        return transaktion;
    }

    private static FachlicherFehler Unbekannt() => new("AUSLAGE_UNBEKANNT", "Diese Auslage gibt es nicht.");

    private static FachlicherFehler BelegFehlt() => new("BELEG_UNBEKANNT", "Diesen Beleg gibt es nicht.");
}
