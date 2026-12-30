using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Naechster">Schon beschlossener Satz ab einem späteren Tag.</param>
public sealed record Stufenzeile(Guid Id, string Name, Qualifikation? Qualifikation, int SatzCent, (DateOnly Ab, int SatzCent)? Naechster);

/// <param name="Satz">„18,00 € je Stunde (Trainer C)“.</param>
/// <param name="Hinweis">Fehlender oder ablaufender Nachweis für die Stufe.</param>
public sealed record Vereinbarungszeile(Guid Id, Guid PersonId, string Person, Guid EinheitId, string Einheit, Verguetungsart Art, string Satz, DateOnly Ab, DateOnly? Bis, string? Hinweis,
    Satzart Satzart, Guid? StufeId, int? SatzCent);

/// <param name="Monatlich">Minijob: Grenze je Monat.</param>
/// <param name="AnderweitigCent">Leer, wenn die Erklärung für das Jahr fehlt.</param>
public sealed record Freibetragszeile(Guid PersonId, string Person, Verguetungsart Art, int GenutztCent, int? AnderweitigCent, int GrenzeCent, bool Monatlich)
{
    public int SummeCent => GenutztCent + (AnderweitigCent ?? 0);

    public bool Warnung => SummeCent * 100L >= GrenzeCent * (long)Verguetungsregeln.WarnProzent;
}

public sealed record Nachweiszeile(Guid PersonId, string Person, Qualifikation Qualifikation, DateOnly Ab, DateOnly? Bis);

public sealed record Grenzzeile(Verguetungsart Art, int BetragCent, DateOnly? Ab);

public sealed record Verguetungsuebersicht(Freigabe Verwalten, IReadOnlyList<Stufenzeile> Stufen, IReadOnlyList<Vereinbarungszeile> Vereinbarungen, IReadOnlyList<Freibetragszeile> Freibetraege,
    IReadOnlyList<Nachweiszeile> Nachweise, IReadOnlyList<Grenzzeile> Grenzen);

public sealed record Vereinbarungsentwurf(Guid PersonId, Guid EinheitId, Verguetungsart Art, Satzart Satzart, Guid? StufeId, int? SatzCent, DateOnly Ab, DateOnly? Bis);

public sealed record Vereinbarungsdruck(string Verein, Vereinbarungszeile Zeile, Postanschrift? Anschrift, int? GrenzeCent);

/// <summary>
/// Wer wofür wie viel bekommt (Modul 19): Stufen, Vereinbarungen, Grenzen und Nachweise. Beträge sehen nur Kasse, Vorstand und Geschäftsführung, die
/// Person sieht ihre eigenen unter „Meine Abrechnung“ (FA-1906). Eigene Sätze ändert niemand selbst.
/// </summary>
public sealed class VerguetungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfLesenAsync(CancellationToken abbruch = default) => Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch);

    public async Task<Verguetungsuebersicht> UebersichtAsync(CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        var saetze = (await db.Q<Stufensatz>().AsNoTracking().Where(s => s.ErsetztDurchId == null).OrderBy(s => s.GueltigVon).ToListAsync(abbruch)).ToLookup(s => s.VerguetungsstufeId);
        var stufen = (await db.Q<Verguetungsstufe>().AsNoTracking().Where(s => s.BeendetDurchId == null).OrderBy(s => s.Name).ToListAsync(abbruch)).Select(s =>
            new Stufenzeile(s.Id, s.Name, s.Qualifikation, Satz(saetze[s.Id], Heute) ?? saetze[s.Id].First().SatzCent, saetze[s.Id].Where(x => x.GueltigVon > Heute).Select(x => ((DateOnly, int)?)(x.GueltigVon, x.SatzCent)).FirstOrDefault())).ToList();
        var vereinbarungen = await ZeilenAsync(db.Q<Verguetungsvereinbarung>().Where(v => v.ErsetztDurchId == null && (v.GueltigBis == null || v.GueltigBis > Heute)), stufen, abbruch);
        var personen = vereinbarungen.Select(v => v.PersonId).Distinct().ToList();
        var nachweise = await db.Gueltig<Qualifikationsnachweis>(Heute).AsNoTracking().Where(n => personen.Contains(n.PersonId)).ToListAsync(abbruch);
        var namen = vereinbarungen.DistinctBy(v => v.PersonId).ToDictionary(v => v.PersonId, v => v.Person);
        var gesetzt = await db.Gueltig<Verguetungsgrenze>(Heute).AsNoTracking().ToListAsync(abbruch);
        return new(await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch), stufen, vereinbarungen, (await FreibetraegeAsync(db, Heute, personen, abbruch)).OrderByDescending(f => f.SummeCent * 100L / f.GrenzeCent).ToList(),
            nachweise.Select(n => new Nachweiszeile(n.PersonId, namen[n.PersonId], n.Qualifikation, n.GueltigVon, n.GueltigBis?.AddDays(-1))).OrderBy(n => n.Bis ?? DateOnly.MaxValue).ThenBy(n => n.Person, StringComparer.CurrentCulture).ToList(),
            Enum.GetValues<Verguetungsart>().Where(a => Verguetungsregeln.Vorgabe(a) is not null)
                .Select(a => gesetzt.FirstOrDefault(g => g.Art == a) is { } g ? new Grenzzeile(a, g.BetragCent, g.GueltigVon) : new(a, Verguetungsregeln.Vorgabe(a)!.Value, null)).ToList());
    }

    internal static int? Satz(IEnumerable<Stufensatz> versionen, DateOnly tag) => versionen.AlsStichtag(tag).FirstOrDefault()?.SatzCent;

    private async Task<List<Vereinbarungszeile>> ZeilenAsync(IQueryable<Verguetungsvereinbarung> abfrage, IReadOnlyList<Stufenzeile> stufen, CancellationToken abbruch)
    {
        var alle = await abfrage.AsNoTracking().ToListAsync(abbruch);
        var personen = alle.Select(v => v.PersonId).Distinct().ToList();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch);
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var nachweise = (await db.Q<Qualifikationsnachweis>().AsNoTracking().Where(n => personen.Contains(n.PersonId) && n.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(n => n.PersonId);
        return alle.Select(v =>
        {
            var stufe = stufen.FirstOrDefault(s => s.Id == v.VerguetungsstufeId);
            string? hinweis = null;
            if (stufe?.Qualifikation is { } q)
            {
                var n = nachweise[v.PersonId].Where(x => x.Qualifikation == q).AlsStichtag(Heute).FirstOrDefault();
                hinweis = n is null ? $"Nachweis „{Anzeige.Text(q)}“ fehlt oder ist abgelaufen"
                    : n.GueltigBis is { } b && b <= Heute.AddDays(Verguetungsregeln.NachweisVorlaufTage) ? $"Nachweis „{Anzeige.Text(q)}“ läuft am {b.AddDays(-1):dd.MM.yyyy} ab" : null;
            }

            return new Vereinbarungszeile(v.Id, v.PersonId, namen.GetValueOrDefault(v.PersonId, "?"), v.EinheitId, einheiten.GetValueOrDefault(v.EinheitId, "?"), v.Art,
                $"{Geld.Text(v.SatzCent ?? stufe?.SatzCent ?? 0)} {Anzeige.Text(v.Satzart)}{(stufe is null ? "" : $" ({stufe.Name})")}", v.GueltigVon, v.GueltigBis?.AddDays(-1), hinweis,
                v.Satzart, v.VerguetungsstufeId, v.SatzCent);
        }).OrderBy(z => z.Person, StringComparer.CurrentCulture).ThenBy(z => z.Einheit, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>
    /// Wie weit die Freibeträge des Jahres und die Minijob-Grenze des letzten abgerechneten Monats genutzt sind. Für den Freibetrag zählt der Tag der Zahlung oder des Verzichts ⚑;
    /// noch nicht Bezahltes zählt zum laufenden Jahr.
    /// </summary>
    internal static async Task<List<Freibetragszeile>> FreibetraegeAsync(Datenbank db, DateOnly heute, IReadOnlyCollection<Guid> personen, CancellationToken abbruch)
    {
        var posten = await (from p in db.Q<Abrechnungsposition>()
                            join a in db.Q<Verguetungsabrechnung>() on p.VerguetungsabrechnungId equals a.Id
                            join z in db.Q<Auszahlung>() on a.AuszahlungId equals z.Id into zahlungen
                            from z in zahlungen.DefaultIfEmpty()
                            where personen.Contains(a.PersonId) && a.BeendetDurchId == null
                            select new { a.PersonId, a.Monat, p.Art, p.BetragCent, Bezahlt = z == null ? (DateOnly?)null : z.Ausfuehrung, Verzicht = a.VerzichtDurch == null ? (DateTimeOffset?)null : a.VerzichtDurch.Zeitpunkt }).ToListAsync(abbruch);
        var erklaert = (await db.Q<Freibetragserklaerung>().AsNoTracking().Where(e => personen.Contains(e.PersonId) && e.Jahr == heute.Year).OrderBy(e => e.Id).ToListAsync(abbruch)).ToLookup(e => (e.PersonId, e.Art));
        var arten = await db.Q<Verguetungsvereinbarung>().Where(v => personen.Contains(v.PersonId) && v.ErsetztDurchId == null && (v.GueltigBis == null || v.GueltigBis > heute)).Select(v => new { v.PersonId, v.Art }).Distinct().ToListAsync(abbruch);
        var grenzen = await db.Gueltig<Verguetungsgrenze>(heute).ToDictionaryAsync(g => g.Art, g => g.BetragCent, abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, heute, personen, abbruch);
        var letzterMonat = posten.Where(p => p.Art == Verguetungsart.Minijob).Select(p => (DateOnly?)p.Monat).Max();
        return arten.Select(a => (a.PersonId, a.Art)).Union(posten.Select(p => (p.PersonId, p.Art))).Where(x => Verguetungsregeln.Vorgabe(x.Art) is not null).Select(x =>
        {
            var monatlich = x.Art == Verguetungsart.Minijob;
            var genutzt = posten.Where(p => p.PersonId == x.PersonId && p.Art == x.Art && (monatlich ? p.Monat == letzterMonat : (p.Bezahlt?.Year ?? (p.Verzicht is { } v ? Vereinszeit.Lokal(v).Year : heute.Year)) == heute.Year)).Sum(p => p.BetragCent);
            return new Freibetragszeile(x.PersonId, namen.GetValueOrDefault(x.PersonId, "?"), x.Art, genutzt, monatlich ? 0 : erklaert[(x.PersonId, x.Art)].LastOrDefault()?.AnderweitigCent,
                grenzen.GetValueOrDefault(x.Art, Verguetungsregeln.Vorgabe(x.Art)!.Value), monatlich);
        }).ToList();
    }

    // ---- Pflegen ----

    public async Task<NaechsteSchritte> StufeAnlegenAsync(string? name, Qualifikation? qualifikation, int satzCent, CancellationToken abbruch = default)
    {
        await VerwaltenAsync(null, abbruch);
        var n = name?.Trim();
        if (n is not { Length: > 0 and <= 100 } || satzCent is < 1 or > 1_000_00 || qualifikation is { } q && !Enum.IsDefined(q))
        {
            throw new FachlicherFehler("STUFE_UNGUELTIG", "Bitte einen Namen und einen Satz bis 1.000 € je Stunde angeben.");
        }

        if (await db.Q<Verguetungsstufe>().AnyAsync(s => s.Name == n && s.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("STUFE_VORHANDEN", $"Die Stufe „{n}“ gibt es schon. Ihren Satz ändern Sie in der Liste.");
        }

        var vorgang = db.NeuerVorgang("Vergütungsstufe angelegt", ausfuehrung, zeit);
        var stufe = new Verguetungsstufe { Name = n, Qualifikation = qualifikation };
        stufe.AngelegtVon(vorgang);
        // Gilt auch für Zeiten vor heute, damit der Vormonat noch abgerechnet werden kann
        db.AddRange(stufe, Zeitachse.Erfassen(new Stufensatz { VerguetungsstufeId = stufe.Id, SatzCent = satzCent }, new(Heute.Year, 1, 1), null, vorgang));
        await db.SaveChangesAsync(abbruch);
        return Schritte($"Die Stufe „{n}“ ist angelegt.");
    }

    public async Task<NaechsteSchritte> StufeUmbenennenAsync(Guid stufeId, string? name, CancellationToken abbruch = default)
    {
        await VerwaltenAsync(null, abbruch);
        var stufe = await db.Q<Verguetungsstufe>().FirstOrDefaultAsync(s => s.Id == stufeId && s.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("STUFE_UNBEKANNT", "Diese Stufe gibt es nicht mehr.");
        var n = name?.Trim();
        if (n is not { Length: > 0 and <= 100 })
        {
            throw new FachlicherFehler("STUFE_UNGUELTIG", "Bitte einen Namen mit höchstens 100 Zeichen angeben.");
        }

        if (await db.Q<Verguetungsstufe>().AnyAsync(s => s.Id != stufeId && s.Name == n && s.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("STUFE_VORHANDEN", $"Die Stufe „{n}“ gibt es schon.");
        }

        var bisher = stufe.Name;
        stufe.Name = n;
        stufe.GeaendertVon(db.NeuerVorgang("Vergütungsstufe umbenannt", ausfuehrung, zeit, $"vorher: {bisher}"));
        await db.SaveChangesAsync(abbruch);
        return Schritte($"„{bisher}“ heißt jetzt „{n}“.");
    }

    /// <summary>Die Stufe wird nicht mehr angeboten; geht erst, wenn keine laufende Vereinbarung mehr danach bezahlt.</summary>
    public async Task<NaechsteSchritte> StufeBeendenAsync(Guid stufeId, CancellationToken abbruch = default)
    {
        await VerwaltenAsync(null, abbruch);
        var stufe = await db.Q<Verguetungsstufe>().FirstOrDefaultAsync(s => s.Id == stufeId && s.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("STUFE_UNBEKANNT", "Diese Stufe gibt es nicht mehr.");
        var laufend = await db.Q<Verguetungsvereinbarung>().CountAsync(v => v.VerguetungsstufeId == stufeId && v.ErsetztDurchId == null && (v.GueltigBis == null || v.GueltigBis > Heute), abbruch);
        if (laufend > 0)
        {
            throw new FachlicherFehler("STUFE_IN_GEBRAUCH", $"Nach „{stufe.Name}“ werden noch {laufend} Vereinbarungen bezahlt. Bitte diese zuerst beenden oder auf eine andere Stufe umstellen.");
        }

        stufe.BeendetVon(db.NeuerVorgang("Vergütungsstufe beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte($"„{stufe.Name}“ wird nicht mehr angeboten; alte Abrechnungen behalten sie.");
    }

    public async Task<NaechsteSchritte> SatzAendernAsync(Guid stufeId, int satzCent, DateOnly ab, CancellationToken abbruch = default)
    {
        await VerwaltenAsync(null, abbruch);
        var stufe = await db.Q<Verguetungsstufe>().FirstOrDefaultAsync(s => s.Id == stufeId && s.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("STUFE_UNBEKANNT", "Diese Stufe gibt es nicht mehr.");
        if (satzCent is < 1 or > 1_000_00 || ab < new DateOnly(Heute.Year, Heute.Month, 1))
        {
            throw new FachlicherFehler("SATZ_UNGUELTIG", "Der Satz gilt frühestens ab dem Ersten dieses Monats und beträgt höchstens 1.000 € je Stunde.");
        }

        var bisher = await db.Q<Stufensatz>().Where(s => s.VerguetungsstufeId == stufeId && s.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Stufensatz { VerguetungsstufeId = stufeId, SatzCent = satzCent }, ab, null, db.NeuerVorgang("Vergütungssatz geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return Schritte($"„{stufe.Name}“: {Geld.Text(satzCent)} je Stunde ab {ab:dd.MM.yyyy}.");
    }

    public async Task<NaechsteSchritte> VereinbarenAsync(Vereinbarungsentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        await VerwaltenAsync(e.PersonId, abbruch);
        if (!Enum.IsDefined(e.Art) || !Enum.IsDefined(e.Satzart) || e.Art == Verguetungsart.Aufwandsersatz || e.StufeId is null == e.SatzCent is null || e.SatzCent is < 1 or > 10_000_00 || e.Bis < e.Ab || e.StufeId is not null && e.Satzart != Satzart.Stunde)
        {
            throw new FachlicherFehler("VEREINBARUNG_UNGUELTIG", "Bitte Person, Art und entweder eine Stufe (je Stunde) oder einen eigenen Satz angeben; das Ende liegt nach dem Anfang.");
        }

        if (e.StufeId is { } s && !await db.Q<Verguetungsstufe>().AnyAsync(x => x.Id == s && x.BeendetDurchId == null, abbruch)
            || !await db.Gueltig<Einheitsangaben>(e.Ab > Heute ? e.Ab : Heute).AnyAsync(x => x.EinheitId == e.EinheitId, abbruch)
            || !await db.Gueltig<Personenkern>(Heute).AnyAsync(p => p.PersonId == e.PersonId, abbruch))
        {
            throw new FachlicherFehler("AUSWAHL_UNBEKANNT", "Die Stufe, die Gruppe oder die Person gibt es nicht (mehr).");
        }

        var bisher = await BisherAsync(e.PersonId, e.EinheitId, abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Verguetungsvereinbarung { PersonId = e.PersonId, EinheitId = e.EinheitId, Art = e.Art, Satzart = e.Satzart, VerguetungsstufeId = e.StufeId, SatzCent = e.SatzCent },
            e.Ab, e.Bis?.AddDays(1), db.NeuerVorgang("Vergütung vereinbart", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        var id = await db.Q<Verguetungsvereinbarung>().Where(v => v.PersonId == e.PersonId && v.EinheitId == e.EinheitId && v.ErsetztDurchId == null && v.GueltigVon == e.Ab).Select(v => v.Id).FirstAsync(abbruch);
        return NaechsteSchritte.Mit("Die Vereinbarung ist gespeichert.", new Folgeschritt("Zum Unterschreiben drucken", $"/finanzen/verguetung/vereinbarung/{id}", true));
    }

    public async Task<NaechsteSchritte> BeendenAsync(Guid vereinbarungId, DateOnly letzterTag, CancellationToken abbruch = default)
    {
        var v = await db.Q<Verguetungsvereinbarung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == vereinbarungId && x.ErsetztDurchId == null, abbruch) ?? throw Unbekannt();
        await VerwaltenAsync(v.PersonId, abbruch);
        if (letzterTag < v.GueltigVon.AddDays(-1))
        {
            throw new FachlicherFehler("DATUM", $"Die Vereinbarung gilt erst ab {v.GueltigVon:dd.MM.yyyy}.");
        }

        db.Anwenden(Zeitachse.Setzen(await BisherAsync(v.PersonId, v.EinheitId, abbruch), null, letzterTag.AddDays(1), null, db.NeuerVorgang("Vergütung beendet", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return Schritte($"Die Vereinbarung endet am {letzterTag:dd.MM.yyyy}.");
    }

    public async Task<NaechsteSchritte> NachweisAsync(Guid personId, Qualifikation qualifikation, DateOnly ab, DateOnly? bis, CancellationToken abbruch = default)
    {
        await VerwaltenAsync(null, abbruch);
        if (ab > Heute || bis < ab || !Enum.IsDefined(qualifikation) || !await db.Gueltig<Personenkern>(Heute).AnyAsync(p => p.PersonId == personId, abbruch))
        {
            throw new FachlicherFehler("DATUM_UNGUELTIG", "Bitte Person und Nachweis wählen; ausgestellt nicht in der Zukunft, gültig bis danach.");
        }

        await EintragenAsync(db, personId, qualifikation, ab, bis, db.NeuerVorgang("Nachweis eingetragen", ausfuehrung, zeit, "Nachweis gesehen"), abbruch);
        await db.SaveChangesAsync(abbruch);
        return Schritte($"Nachweis „{Anzeige.Text(qualifikation)}“ ist eingetragen.");
    }

    /// <summary>Trägt einen Nachweis ein, auch aus der Schichtplanung; speichert noch nicht.</summary>
    internal static async Task EintragenAsync(Datenbank db, Guid personId, Qualifikation qualifikation, DateOnly ab, DateOnly? bis, Vorgang vorgang, CancellationToken abbruch)
    {
        var bisher = await db.Q<Qualifikationsnachweis>().Where(n => n.PersonId == personId && n.Qualifikation == qualifikation).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Qualifikationsnachweis { PersonId = personId, Qualifikation = qualifikation }, ab, bis?.AddDays(1), vorgang, Erfassungsart.Korrektur));
    }

    public async Task<NaechsteSchritte> GrenzeSetzenAsync(Verguetungsart art, int betragCent, DateOnly ab, CancellationToken abbruch = default)
    {
        await VerwaltenAsync(null, abbruch);
        if (Verguetungsregeln.Vorgabe(art) is null || betragCent is < 1 or > 100_000_00)
        {
            throw new FachlicherFehler("GRENZE_UNGUELTIG", "Bitte einen Betrag größer als 0 angeben.");
        }

        var bisher = await db.Q<Verguetungsgrenze>().Where(g => g.Art == art && g.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Verguetungsgrenze { Art = art, BetragCent = betragCent }, ab, null, db.NeuerVorgang("Grenze für Vergütung geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return Schritte($"{Anzeige.Text(art)}: {Geld.Text(betragCent)} ab {ab:dd.MM.yyyy}.");
    }

    /// <summary>Zum Ausdrucken für beide Seiten; auch die Person selbst darf sie öffnen.</summary>
    public async Task<Vereinbarungsdruck> DruckAsync(Guid vereinbarungId, CancellationToken abbruch = default)
    {
        var v = await db.Q<Verguetungsvereinbarung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == vereinbarungId && x.ErsetztDurchId == null, abbruch) ?? throw Unbekannt();
        if (v.PersonId != ausfuehrung.PersonId)
        {
            (await DarfLesenAsync(abbruch)).Sicherstellen();
        }

        var saetze = v.VerguetungsstufeId is { } s ? await db.Q<Stufensatz>().AsNoTracking().Where(x => x.VerguetungsstufeId == s && x.ErsetztDurchId == null).OrderBy(x => x.GueltigVon).ToListAsync(abbruch) : [];
        var stufen = v.VerguetungsstufeId is { } id ? await db.Q<Verguetungsstufe>().Where(x => x.Id == id).Select(x => new { x.Id, x.Name }).ToListAsync(abbruch) : [];
        var zeile = (await ZeilenAsync(db.Q<Verguetungsvereinbarung>().Where(x => x.Id == vereinbarungId), stufen.Select(x => new Stufenzeile(x.Id, x.Name, null, Satz(saetze, v.GueltigVon) ?? saetze[0].SatzCent, null)).ToList(), abbruch)).Single();
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "";
        return new(verein, zeile, (await Briefe.AnschriftenAsync(db, Heute, [v.PersonId], abbruch)).GetValueOrDefault(v.PersonId),
            Verguetungsregeln.HatFreibetrag(v.Art) ? (await db.Gueltig<Verguetungsgrenze>(Heute).FirstOrDefaultAsync(g => g.Art == v.Art, abbruch))?.BetragCent ?? Verguetungsregeln.Vorgabe(v.Art) : null);
    }

    /// <summary>Personen und Gruppen für eine Vereinbarung.</summary>
    public async Task<(IReadOnlyList<(Guid Id, string Name)> Personen, IReadOnlyList<(Guid Id, string Name)> Einheiten)> WaehlbarAsync(CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        var ids = await db.Gueltig<Funktion>(Heute).Select(f => f.PersonId).Union(db.Gueltig<Mitgliedschaft>(Heute).Select(m => m.PersonId)).ToListAsync(abbruch);
        return ((await Versammlungsrechte.NamenAsync(db, Heute, ids, abbruch)).Select(n => (n.Key, n.Value)).OrderBy(n => n.Value, StringComparer.CurrentCulture).ToList(),
            (await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art != Einheitsart.Gremium).Select(e => new { e.EinheitId, e.Name, e.Art }).ToListAsync(abbruch)).OrderBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture).Select(e => (e.EinheitId, e.Name)).ToList());
    }

    private Task<List<Verguetungsvereinbarung>> BisherAsync(Guid person, Guid einheit, CancellationToken abbruch) =>
        db.Q<Verguetungsvereinbarung>().Where(v => v.PersonId == person && v.EinheitId == einheit && v.ErsetztDurchId == null).ToListAsync(abbruch);

    private async Task VerwaltenAsync(Guid? person, CancellationToken abbruch)
    {
        (await Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        if (person is not null && person == ausfuehrung.PersonId)
        {
            throw new FachlicherFehler("EIGENE_VERGUETUNG", "Die eigene Vergütung vereinbart eine andere Person aus Vorstand oder Geschäftsführung.", "Vorstand, Geschäftsführung");
        }
    }

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diese Vereinbarung gibt es nicht mehr.", abhilfe: new("Vergütung", "finanzen/verguetung"));

    private static NaechsteSchritte Schritte(string text) => NaechsteSchritte.Mit(text, new Folgeschritt("Vergütung", "/finanzen/verguetung", true));
}
