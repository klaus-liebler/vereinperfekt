using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Versammlungen;

/// <param name="Id">Beschluss.</param>
/// <param name="EinheitId">Wer beschlossen hat.</param>
/// <param name="Einheit">Name dazu.</param>
/// <param name="Datum">Tag des Beschlusses.</param>
/// <param name="Text">Wortlaut.</param>
/// <param name="Ergebnis">Stimmen; leer bei nachgetragenen Beschlüssen.</param>
/// <param name="VersammlungId">Versammlung; leer bei Umlauf und Nachtrag.</param>
/// <param name="Versammlung">Name der Versammlung.</param>
/// <param name="Umlauf">Im Umlauf gefasst.</param>
/// <param name="Stand">Stand.</param>
/// <param name="StandSeit">Wann er sich geändert hat.</param>
/// <param name="Grund">Warum er sich geändert hat.</param>
/// <param name="ErsetztDurch">Jüngerer Beschluss.</param>
/// <param name="Pflegen">Darf den Stand ändern.</param>
/// <param name="Veroeffentlicht">Alle Mitglieder dürfen ihn lesen.</param>
/// <param name="Veroeffentlichen">Darf ihn für alle Mitglieder freigeben und das zurücknehmen.</param>
public sealed record Beschlusszeile(Guid Id, Guid EinheitId, string Einheit, DateOnly Datum, string Text, string? Ergebnis, Guid? VersammlungId, string? Versammlung, bool Umlauf, Beschlussstand Stand, DateTimeOffset? StandSeit,
    string? Grund, Guid? ErsetztDurch, bool Pflegen, bool Veroeffentlicht, bool Veroeffentlichen);

/// <param name="Id">Verfahren.</param>
/// <param name="Einheit">Gremium.</param>
/// <param name="Text">Wortlaut.</param>
/// <param name="Bemerkung">Begründung.</param>
/// <param name="Bis">Frist.</param>
/// <param name="Von">Wer es gestartet hat.</param>
/// <param name="Stimmen">Wer wie gestimmt hat; <c>null</c> = noch nicht.</param>
/// <param name="MeineStimme">Eigene Stimme.</param>
/// <param name="DarfAbstimmen">Gehört zum Gremium.</param>
/// <param name="AlleNoetig">Es braucht die Zustimmung aller.</param>
/// <param name="Beenden">Darf beenden oder zurückziehen.</param>
public sealed record Umlaufzeile(Guid Id, string Einheit, string Text, string? Bemerkung, DateOnly Bis, string Von, IReadOnlyList<(string Name, Optionsart? Stimme)> Stimmen, Optionsart? MeineStimme, bool DarfAbstimmen, bool AlleNoetig,
    bool Beenden);

public sealed record Beschlusslage(IReadOnlyList<Beschlusszeile> Beschluesse, IReadOnlyList<Umlaufzeile> Umlaeufe, IReadOnlyList<Einheitsangaben> Nachtragbar, IReadOnlyList<Einheitsangaben> Umlaufgremien);

/// <summary>Beschlusssammlung (UC-1304, FA-1303) und Umlaufbeschlüsse der Gremien (UC-1208).</summary>
public sealed class BeschlussDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    /// <summary>
    /// Beschlüsse sieht, wer zur Einheit gehört, dazu Vorstand und Geschäftsführung; Beschlüsse eines Gremiums also nicht alle Mitglieder (Klaus,
    /// 20.12.2026). Ein veröffentlichter Gremienbeschluss steht allen Mitgliedern offen, aber nur mit Wortlaut, Datum und Stand: Stimmenzahl,
    /// Sitzung und Gründe bleiben im Gremium.
    /// </summary>
    public async Task<Beschlusslage> LageAsync(string? suche = null, bool nurGeltende = false, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var leitend = await Versammlungsrechte.EinheitenAsync(db, ich, Heute, abbruch);
        var meine = await Versammlungsrechte.MeineEinheitenAsync(db, ich, Heute, abbruch);
        var einheiten = (await db.Gueltig<Einheitsangaben>(Heute).AsNoTracking().ToListAsync(abbruch)).OrderBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture).ToList();
        bool Leitet(Guid e) => leitend is null || leitend.Contains(e);
        var name = einheiten.ToDictionary(e => e.EinheitId, e => e.Name);
        var gremien = einheiten.Where(e => e.Art == Einheitsart.Gremium).Select(e => e.EinheitId).ToHashSet();
        bool Intern(Guid e) => Leitet(e) || meine.Contains(e);
        var veroeffentlicht = (await db.Q<Beschlussveroeffentlichung>().Where(x => x.BeendetDurchId == null).Select(x => x.BeschlussId).ToListAsync(abbruch)).ToHashSet();

        var alle = (await (from b in db.Q<Beschluss>().AsNoTracking().Include(b => b.GeaendertDurch)
                           join a0 in db.Q<Abstimmung>() on b.AbstimmungId equals a0.Id into abstimmungen
                           from a in abstimmungen.DefaultIfEmpty()
                           join p0 in db.Q<Tagesordnungspunkt>() on a.TagesordnungspunktId equals p0.Id into punkte
                           from p in punkte.DefaultIfEmpty()
                           join v0 in db.Q<Versammlung>() on p.VersammlungId equals v0.Id into versammlungen
                           from v in versammlungen.DefaultIfEmpty()
                           join r0 in db.Q<Veranstaltung>() on v.VeranstaltungId equals r0.Id into rahmen
                           from r in rahmen.DefaultIfEmpty()
                           join u0 in db.Q<Umlaufverfahren>().Include(u => u.GeschlossenDurch) on b.UmlaufverfahrenId equals u0.Id into umlaeufe
                           from u in umlaeufe.DefaultIfEmpty()
                           select new { B = b, A = a, R = r, U = u, Versammlung = (Guid?)v.Id, UmlaufEnde = (DateTimeOffset?)u.GeschlossenDurch!.Zeitpunkt }).ToListAsync(abbruch))
            .Where(x => !nurGeltende || x.B.Stand == Beschlussstand.Gilt)
            .Select(x => (x.B, x.A, x.R, x.U, x.Versammlung, Einheit: x.B.EinheitId ?? x.U?.EinheitId ?? x.R!.EinheitId, Datum: x.B.Datum ?? x.R?.Datum ?? Tag(x.UmlaufEnde!.Value), Text: x.B.Text ?? x.U?.Text ?? x.A!.Text))
            .Where(x => Intern(x.Einheit) || (veroeffentlicht.Contains(x.B.Id) && meine.Count > 0))
            .Where(x => string.IsNullOrWhiteSpace(suche) || suche.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => x.Text.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        var ids = alle.Select(x => x.A?.Id).OfType<Guid>().ToList();
        var zahlen = (await db.Q<Abstimmungsoption>().AsNoTracking().Where(o => ids.Contains(o.AbstimmungId)).OrderBy(o => o.Reihenfolge).ToListAsync(abbruch)).ToLookup(o => o.AbstimmungId);
        var umlaufIds = alle.Select(x => x.U?.Id).OfType<Guid>().ToList();
        var umlaufzahlen = (await db.Q<Umlaufstimme>().AsNoTracking().Where(s => umlaufIds.Contains(s.UmlaufverfahrenId)).ToListAsync(abbruch)).ToLookup(s => s.UmlaufverfahrenId, s => s.Art);

        return new(alle.OrderByDescending(x => x.Datum).ThenByDescending(x => x.B.Id).Select(x => new Beschlusszeile(x.B.Id, x.Einheit, name.GetValueOrDefault(x.Einheit, "?"), x.Datum, x.Text,
                !Intern(x.Einheit) ? null : x.A is { } a ? string.Join(", ", zahlen[a.Id].Select(o => $"{Anzeige.Text(o.Art)} {o.Stimmen}"))
                    : x.U is { } u ? string.Join(", ", new[] { Optionsart.Ja, Optionsart.Nein, Optionsart.Enthaltung }.Select(o => $"{Anzeige.Text(o)} {umlaufzahlen[u.Id].Count(s => s == o)}")) : null,
                Intern(x.Einheit) ? x.Versammlung : null, Intern(x.Einheit) ? x.R?.Name : null, x.U is not null, x.B.Stand, x.B.GeaendertDurch?.Zeitpunkt, Intern(x.Einheit) ? x.B.GeaendertDurch?.Grund : null, x.B.ErsetzenderBeschlussId,
                Leitet(x.Einheit), veroeffentlicht.Contains(x.B.Id), leitend is null && gremien.Contains(x.Einheit))).ToList(),
            await UmlaeufeAsync(ich, leitend, meine, name, abbruch), einheiten.Where(e => Leitet(e.EinheitId)).ToList(),
            einheiten.Where(e => e.Art == Einheitsart.Gremium && (Leitet(e.EinheitId) || meine.Contains(e.EinheitId))).ToList());
    }

    /// <summary>Beschluss aus der Zeit vor dem Programm nachtragen.</summary>
    public async Task<NaechsteSchritte> NachtragenAsync(Guid einheitId, DateOnly datum, string text, CancellationToken abbruch = default)
    {
        (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, einheitId, abbruch)).Sicherstellen();
        if (datum > Heute || datum.Year < 1800)
        {
            throw new FachlicherFehler("DATUM_UNGUELTIG", "Das Datum eines Beschlusses kann nicht in der Zukunft liegen.");
        }

        var b = new Beschluss { EinheitId = einheitId, Datum = datum, Text = Wortlaut(text) };
        b.AngelegtVon(db.NeuerVorgang("Beschluss nachgetragen", ausfuehrung, zeit));
        db.Add(b);
        return await FertigAsync("Der Beschluss steht in der Sammlung.", abbruch);
    }

    /// <summary>Erledigt, aufgehoben oder durch einen jüngeren Beschluss ersetzt; auch zurück auf „gilt“.</summary>
    public async Task<NaechsteSchritte> StandSetzenAsync(Guid id, Beschlussstand stand, Guid? ersetztDurch, string grund, CancellationToken abbruch = default)
    {
        var lage = (await LageAsync(abbruch: abbruch)).Beschluesse.ToDictionary(x => x.Id);
        if (!lage.TryGetValue(id, out var zeile) || !zeile.Pflegen || !Enum.IsDefined(stand))
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Den Stand von Beschlüssen pflegen Vorstand und Geschäftsführung, in einer Abteilung auch die Abteilungsleitung.", "Vorstand");
        }

        if ((stand == Beschlussstand.Ersetzt) != ersetztDurch.HasValue || (ersetztDurch is { } e && (e == id || !lage.TryGetValue(e, out var neu) || neu.Datum < zeile.Datum || neu.ErsetztDurch == id)))
        {
            throw new FachlicherFehler("ERSATZ_FEHLT", "Bitte den jüngeren Beschluss wählen, der diesen ersetzt.");
        }

        var b = await db.Q<Beschluss>().SingleAsync(x => x.Id == id, abbruch);
        (b.Stand, b.ErsetzenderBeschlussId) = (stand, ersetztDurch);
        b.GeaendertVon(db.NeuerVorgang("Stand eines Beschlusses geändert", ausfuehrung, zeit, VersammlungsDienst.Kurz(grund, "Bitte einen Grund angeben")));
        return await FertigAsync($"Stand: {Anzeige.Text(stand)}.", abbruch);
    }

    /// <summary>Einen Gremienbeschluss für alle Mitglieder freigeben oder das zurücknehmen; nur Vorstand und Geschäftsführung.</summary>
    public async Task<NaechsteSchritte> VeroeffentlichenAsync(Guid id, bool oeffentlich, CancellationToken abbruch = default)
    {
        if ((await LageAsync(abbruch: abbruch)).Beschluesse.FirstOrDefault(x => x.Id == id) is not { Veroeffentlichen: true })
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Beschlüsse eines Gremiums veröffentlichen Vorstand und Geschäftsführung.", "Vorstand, Geschäftsführung");
        }

        var bisher = await db.Q<Beschlussveroeffentlichung>().FirstOrDefaultAsync(x => x.BeschlussId == id && x.BeendetDurchId == null, abbruch);
        if (oeffentlich && bisher is null)
        {
            bisher = new() { BeschlussId = id };
            bisher.AngelegtVon(db.NeuerVorgang("Beschluss für Mitglieder veröffentlicht", ausfuehrung, zeit));
            db.Add(bisher);
        }
        else if (!oeffentlich)
        {
            bisher?.BeendetVon(db.NeuerVorgang("Veröffentlichung eines Beschlusses zurückgenommen", ausfuehrung, zeit));
        }

        return await FertigAsync(oeffentlich ? "Alle Mitglieder können den Wortlaut jetzt lesen, ohne Stimmenzahl und Sitzung." : "Den Beschluss sehen wieder nur das Gremium, Vorstand und Geschäftsführung.", abbruch);
    }

    // ---- Umlauf ----

    public async Task<NaechsteSchritte> UmlaufStartenAsync(Guid gremiumId, string text, string? bemerkung, DateOnly bis, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var mitglieder = await GremiumAsync(gremiumId, abbruch);
        if (!mitglieder.Contains(ich))
        {
            (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, gremiumId, abbruch)).Sicherstellen();
        }

        if (bis < Heute || bis > Heute.AddDays(90) || bemerkung?.Length > 4000)
        {
            throw new FachlicherFehler("ANGABEN_UNVOLLSTAENDIG", "Bitte eine Frist in den nächsten 90 Tagen angeben.");
        }

        var vorgang = db.NeuerVorgang("Umlaufbeschluss gestartet", ausfuehrung, zeit);
        var u = new Umlaufverfahren { EinheitId = gremiumId, Text = Wortlaut(text), Bemerkung = VersammlungsDienst.Leer(bemerkung), Bis = bis };
        u.AngelegtVon(vorgang);
        db.Add(u);
        var an = mitglieder.Where(m => m != ich).ToList();
        await postausgang.PushEinstellenAsync(vorgang, an, "Umlaufbeschluss", $"Bitte bis {bis:dd.MM.} abstimmen.", "beschluesse", "Umlaufbeschluss", abbruch);
        foreach (var (person, mail) in await postausgang.MailadressenAsync(an, abbruch))
        {
            postausgang.Einstellen(vorgang, person, Domain.Kommunikation.Zustellweg.Mail, mail, "Umlaufbeschluss: Ihre Stimme fehlt",
                $"Guten Tag,\n\nbitte stimmen Sie bis {bis:dd.MM.yyyy} in VereinPerfekt unter „Beschlüsse“ ab. Worum es geht, steht aus Gründen der Vertraulichkeit nur dort.", "Umlaufbeschluss");
        }

        return await FertigAsync($"Der Umlauf ist gestartet, {an.Count} Personen sind benachrichtigt.", abbruch);
    }

    /// <summary>Stimme abgeben oder ändern. Haben alle abgestimmt, endet das Verfahren von selbst.</summary>
    public async Task<NaechsteSchritte> UmlaufAbstimmenAsync(Guid id, Optionsart stimme, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Umlauf {id}", abbruch);
        var u = await OffenAsync(id, abbruch);
        var mitglieder = await GremiumAsync(u.EinheitId, abbruch);
        if (!mitglieder.Contains(ich) || stimme is not (Optionsart.Ja or Optionsart.Nein or Optionsart.Enthaltung))
        {
            throw new FachlicherFehler("KEIN_STIMMRECHT", "Abstimmen können nur die Mitglieder dieses Gremiums.");
        }

        var vorgang = db.NeuerVorgang("Im Umlauf abgestimmt", ausfuehrung, zeit);
        var stimmen = await db.Q<Umlaufstimme>().Where(s => s.UmlaufverfahrenId == id).ToListAsync(abbruch);
        if (stimmen.FirstOrDefault(s => s.PersonId == ich) is { } meine)
        {
            meine.Art = stimme;
            meine.GeaendertVon(vorgang);
        }
        else
        {
            meine = new() { UmlaufverfahrenId = id, PersonId = ich, Art = stimme };
            meine.AngelegtVon(vorgang);
            db.Add(meine);
            stimmen.Add(meine);
        }

        var ende = mitglieder.All(m => stimmen.Any(s => s.PersonId == m)) ? await SchliessenAsync(u, stimmen, mitglieder, vorgang, abbruch) : null;
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"Ihre Stimme: {Anzeige.Text(stimme)}." + (ende is null ? " Sie können sie bis zum Ende ändern." : $" Alle haben abgestimmt. {ende}"));
    }

    public async Task<NaechsteSchritte> UmlaufBeendenAsync(Guid id, bool zurueckziehen, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Umlauf {id}", abbruch);
        var u = await OffenAsync(id, abbruch);
        var gestartet = await db.Q<Vorgang>().Where(v => v.Id == u.AngelegtDurchId).Select(v => v.HandelndePersonId).SingleAsync(abbruch);
        if (gestartet != Angemeldet())
        {
            (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, u.EinheitId, abbruch)).Sicherstellen();
        }

        var vorgang = db.NeuerVorgang(zurueckziehen ? "Umlaufbeschluss zurückgezogen" : "Umlaufbeschluss beendet", ausfuehrung, zeit);
        string meldung;
        if (zurueckziehen)
        {
            u.BeendetVon(vorgang);
            meldung = "Der Umlauf ist zurückgezogen.";
        }
        else
        {
            meldung = await SchliessenAsync(u, await db.Q<Umlaufstimme>().Where(s => s.UmlaufverfahrenId == id).ToListAsync(abbruch), await GremiumAsync(u.EinheitId, abbruch), vorgang, abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit(meldung);
    }

    private async Task<string> SchliessenAsync(Umlaufverfahren u, List<Umlaufstimme> stimmen, List<Guid> mitglieder, Vorgang vorgang, CancellationToken abbruch)
    {
        (u.GeschlossenDurch, u.GeschlossenDurchId) = (vorgang, vorgang.Id);
        var gueltig = stimmen.Where(s => mitglieder.Contains(s.PersonId)).ToList();
        var regeln = await Versammlungsrechte.RegelnAsync(db, u.EinheitId, Heute, abbruch);
        if (!Umlaufregel.Gefasst(gueltig.Count(s => s.Art == Optionsart.Ja), gueltig.Count(s => s.Art == Optionsart.Nein), mitglieder.Count, regeln.Ja(Satzungsregelart.UmlaufMitMehrheit)))
        {
            return regeln.Ja(Satzungsregelart.UmlaufMitMehrheit) ? "Der Beschluss ist nicht gefasst: Nicht mehr als die Hälfte hat zugestimmt." : "Der Beschluss ist nicht gefasst: Im Umlauf müssen alle zustimmen. Er kann in die nächste Sitzung.";
        }

        var b = new Beschluss { UmlaufverfahrenId = u.Id };
        b.AngelegtVon(vorgang);
        db.Add(b);
        return "Der Beschluss ist gefasst und steht in der Sammlung.";
    }

    private async Task<List<Umlaufzeile>> UmlaeufeAsync(Guid ich, HashSet<Guid>? leitend, HashSet<Guid> meine, Dictionary<Guid, string> einheiten, CancellationToken abbruch)
    {
        var offen = (await db.Q<Umlaufverfahren>().AsNoTracking().Include(u => u.AngelegtDurch).Where(u => u.BeendetDurchId == null && u.GeschlossenDurchId == null).OrderBy(u => u.Bis).ToListAsync(abbruch))
            .Where(u => leitend is null || leitend.Contains(u.EinheitId) || meine.Contains(u.EinheitId)).ToList();
        var ids = offen.Select(u => u.Id).ToList();
        var stimmen = (await db.Q<Umlaufstimme>().AsNoTracking().Where(s => ids.Contains(s.UmlaufverfahrenId)).ToListAsync(abbruch)).ToDictionary(s => (s.UmlaufverfahrenId, s.PersonId), s => s.Art);
        var zeilen = new List<Umlaufzeile>();
        foreach (var u in offen)
        {
            var mitglieder = await GremiumAsync(u.EinheitId, abbruch);
            var von = u.AngelegtDurch.HandelndePersonId;
            var namen = await Versammlungsrechte.NamenAsync(db, Heute, mitglieder.Append(von ?? ich).Distinct().ToList(), abbruch);
            Optionsart? Stimme(Guid p) => stimmen.TryGetValue((u.Id, p), out var s) ? s : null;
            zeilen.Add(new(u.Id, einheiten.GetValueOrDefault(u.EinheitId, "?"), u.Text, u.Bemerkung, u.Bis, von is { } v ? namen.GetValueOrDefault(v, "?") : "?",
                mitglieder.Select(m => (namen.GetValueOrDefault(m, "?"), Stimme(m))).OrderBy(x => x.Item1, StringComparer.CurrentCulture).ToList(), Stimme(ich), mitglieder.Contains(ich),
                !(await Versammlungsrechte.RegelnAsync(db, u.EinheitId, Heute, abbruch)).Ja(Satzungsregelart.UmlaufMitMehrheit), von == ich || leitend is null || leitend.Contains(u.EinheitId)));
        }

        return zeilen;
    }

    /// <summary>Offene Umläufe, in denen die eigene Stimme fehlt (Startseite).</summary>
    internal static async Task<int> OhneMeineStimmeAsync(Datenbank db, Guid person, DateOnly heute, CancellationToken abbruch) =>
        await (from u in db.Q<Umlaufverfahren>()
               where u.BeendetDurchId == null && u.GeschlossenDurchId == null && db.Gueltig<Funktion>(heute).Any(f => f.EinheitId == u.EinheitId && f.PersonId == person && f.Rolle != Rolle.Kassenpruefung)
                     && !db.Q<Umlaufstimme>().Any(s => s.UmlaufverfahrenId == u.Id && s.PersonId == person)
               select u).CountAsync(abbruch);

    private async Task<List<Guid>> GremiumAsync(Guid einheitId, CancellationToken abbruch) =>
        await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(e => e.EinheitId == einheitId && e.Art == Einheitsart.Gremium, abbruch)
            ? (await Versammlungsrechte.MitgliederAsync(db, einheitId, Heute, abbruch)).Select(m => m.PersonId).ToList()
            : throw new FachlicherFehler("KEIN_GREMIUM", "Im Umlauf beschließen nur Gremien wie der Vorstand. Für alle Mitglieder braucht es eine Versammlung.");

    private async Task<Umlaufverfahren> OffenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Umlaufverfahren>().FirstOrDefaultAsync(u => u.Id == id && u.BeendetDurchId == null && u.GeschlossenDurchId == null, abbruch) ?? throw new FachlicherFehler("UMLAUF_BEENDET", "Dieser Umlauf ist schon zu Ende.");

    private static string Wortlaut(string? text) => VersammlungsDienst.Leer(text) is { Length: <= 4000 } t ? t : throw new FachlicherFehler("WORTLAUT_FEHLT", "Bitte den Wortlaut des Beschlusses angeben (höchstens 4000 Zeichen).");

    private static DateOnly Tag(DateTimeOffset z) => DateOnly.FromDateTime(Vereinszeit.Lokal(z));

    private async Task<NaechsteSchritte> FertigAsync(string meldung, CancellationToken abbruch)
    {
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(meldung);
    }

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
}
