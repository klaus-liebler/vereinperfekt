using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>
/// Beitragsordnung, Ermäßigungen, Zahler und Beitragslauf (UC-301, UC-310, FA-301, FA-310). Der Trockenlauf speichert nichts; erst die Freigabe durch
/// eine zweite Person legt Forderungen an, und zwar genau die, die sie gesehen hat (<see cref="Beitragsvorschau.Pruefwert"/>). Hat sich seit einer
/// Abrechnung etwas geändert, fordert oder verrechnet der nächste Lauf den Unterschied (FA-324).
/// </summary>
public sealed class BeitragsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, ZahlungsDienst zahlungen)
{
    internal const string Sperre = "Beitragslauf";

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfLesenAsync(CancellationToken abbruch = default) => Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch);

    public Task<Freigabe> DarfFuehrenAsync(CancellationToken abbruch = default) => Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch);

    // ---- Beitragsordnung ----

    public async Task<Ordnungsansicht> OrdnungAsync(DateOnly stichtag, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        var einheiten = await db.Gueltig<Einheitsangaben>(stichtag).Where(e => e.Art != Einheitsart.Gremium).ToListAsync(abbruch);
        einheiten = [.. einheiten.OrderBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture)];
        var saetze = (await db.Gueltig<Beitragssatz>(stichtag).ToListAsync(abbruch)).ToLookup(s => s.EinheitId);
        return new(await db.Gueltig<Beitragsordnung>(stichtag).FirstOrDefaultAsync(abbruch),
            einheiten.SelectMany(e => saetze[e.EinheitId].OrderBy(s => s.Status).ThenBy(s => s.AbAlter)
                .Select(s => new Satzzeile(e.EinheitId, e.Name, e.Art == Einheitsart.Verein, s.Status, s.AbAlter, s.JahresbetragCent))).ToList(),
            await ErmaessigungsregelnAsync(stichtag, abbruch), einheiten);
    }

    public async Task<NaechsteSchritte> OrdnungAendernAsync(Ordnungsentwurf entwurf, DateOnly ab, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(entwurf);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        BetragPruefen(entwurf.AufnahmegebuehrCent);
        BetragPruefen(entwurf.AbteilungenHoechstensCent);
        BetragPruefen(entwurf.FamilieHoechstensCent);
        var verein = await VereinAsync(ab, abbruch);
        var bisher = await db.Q<Beitragsordnung>().Where(o => o.EinheitId == verein && o.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Beitragsordnung
        {
            EinheitId = verein, Zeitraum = entwurf.Zeitraum, Anteilig = entwurf.Anteilig, AufnahmegebuehrCent = entwurf.AufnahmegebuehrCent,
            AbteilungenHoechstensCent = entwurf.AbteilungenHoechstensCent, FamilieHoechstensCent = entwurf.FamilieHoechstensCent,
        }, ab, null, db.NeuerVorgang("Beitragsordnung geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Die Regeln gelten ab {ab:dd.MM.yyyy}.", Trockenlauf);
    }

    /// <param name="einheit">Verein (Grundbeitrag), Abteilung oder Gruppe (Zusatzbeitrag).</param>
    /// <param name="status">Mitgliedsstatus in dieser Einheit.</param>
    /// <param name="abAlter">Beginn der Altersstufe.</param>
    /// <param name="jahresbetragCent"><c>null</c> = die Stufe entfällt ab dem Datum.</param>
    /// <param name="ab">Gilt ab.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> SatzSetzenAsync(Guid einheit, Mitgliedsstatus status, int abAlter, long? jahresbetragCent, DateOnly ab,
        CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        BetragPruefen(jahresbetragCent);
        if (abAlter is < 0 or > 120)
        {
            throw new FachlicherFehler("ALTER_UNGUELTIG", "Bitte ein Alter zwischen 0 und 120 angeben.");
        }

        if (!await db.Gueltig<Einheitsangaben>(ab).AnyAsync(e => e.EinheitId == einheit && e.Art != Einheitsart.Gremium, abbruch))
        {
            throw new FachlicherFehler("EINHEIT_UNBEKANNT", "Diese Abteilung oder Gruppe gibt es am gewählten Tag nicht.");
        }

        var bisher = await db.Q<Beitragssatz>().Where(s => s.EinheitId == einheit && s.Status == status && s.AbAlter == abAlter && s.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, jahresbetragCent is { } cent
            ? new Beitragssatz { EinheitId = einheit, Status = status, AbAlter = abAlter, JahresbetragCent = cent }
            : null, ab, null, db.NeuerVorgang("Beitragssatz geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(jahresbetragCent is { } c
            ? $"{Geld.Text(c)} im Jahr ab {abAlter} Jahren, gültig ab {ab:dd.MM.yyyy}."
            : $"Die Stufe ab {abAlter} Jahren entfällt ab {ab:dd.MM.yyyy}.", Trockenlauf);
    }

    /// <param name="art">Grund der Ermäßigung.</param>
    /// <param name="prozent">0 = keine Ermäßigung. Beim Härtefall ohne Bedeutung, dort entscheidet die Kasse je Person.</param>
    /// <param name="teile">Beitragsteile, für die sie gilt; mindestens einer.</param>
    /// <param name="ab">Gilt ab.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> ErmaessigungRegelnAsync(Ermaessigungsart art, int prozent, IReadOnlyCollection<Beitragsteil> teile, DateOnly ab, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(teile);
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        var haertefall = art == Ermaessigungsart.Haertefall;
        ProzentPruefen(haertefall ? 0 : prozent, 0);
        if (teile.Count == 0)
        {
            throw new FachlicherFehler("TEIL_FEHLT", "Bitte mindestens einen Beitragsteil wählen. Soll es keine Ermäßigung geben, tragen Sie 0 Prozent ein.");
        }

        var verein = await VereinAsync(ab, abbruch);
        var vorgang = db.NeuerVorgang("Ermäßigung in der Beitragsordnung geändert", ausfuehrung, zeit);
        if (!haertefall)
        {
            var bisher = await db.Q<Ermaessigungssatz>().Where(s => s.EinheitId == verein && s.Art == art && s.ErsetztDurchId == null).ToListAsync(abbruch);
            db.Anwenden(Zeitachse.Setzen(bisher, prozent == 0 ? null : new Ermaessigungssatz { EinheitId = verein, Art = art, Prozent = prozent }, ab, null,
                vorgang, Erfassungsart.AenderungAbDatum));
        }

        var zeilen = (await db.Q<Ermaessigungsteil>().Where(t => t.EinheitId == verein && t.Art == art && t.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(t => t.Teil);
        foreach (var teil in Enum.GetValues<Beitragsteil>())
        {
            db.Anwenden(Zeitachse.Setzen(zeilen[teil].ToList(), teile.Contains(teil) ? new Ermaessigungsteil { EinheitId = verein, Art = art, Teil = teil } : null, ab, null,
                vorgang, Erfassungsart.AenderungAbDatum));
        }

        await db.SaveChangesAsync(abbruch);
        var wofuer = string.Join(", ", teile.Distinct().Order().Select(t => Anzeige.Text(t)));
        return NaechsteSchritte.Mit($"{Anzeige.Text(art)}{(haertefall ? "" : $": {prozent} %")}, gilt ab {ab:dd.MM.yyyy} für: {wofuer}.", Trockenlauf);
    }

    private async Task<List<Ermaessigungsregel>> ErmaessigungsregelnAsync(DateOnly tag, CancellationToken abbruch)
    {
        var prozente = await db.Gueltig<Ermaessigungssatz>(tag).ToDictionaryAsync(s => s.Art, s => s.Prozent, abbruch);
        var teile = (await db.Gueltig<Ermaessigungsteil>(tag).ToListAsync(abbruch)).ToLookup(t => t.Art, t => t.Teil);
        return Enum.GetValues<Ermaessigungsart>().Select(a =>
            new Ermaessigungsregel(a, prozente.GetValueOrDefault(a), teile[a].Any() ? teile[a].Order().ToList() : Enum.GetValues<Beitragsteil>())).ToList();
    }

    /// <summary>
    /// Beitrag für jemanden, der Mitglied werden möchte (UC-310), ohne Anmeldung: Die Beitragsordnung ist kein Geheimnis. Gefragt wird nur nach dem Alter, nicht nach dem Grund einer
    /// Ermäßigung; die Auskunft nennt alle Gründe mit ihrem Beitrag (Q-26). <c>null</c> = keine Beitragsordnung oder kein Satz für das Alter.
    /// </summary>
    public async Task<Beitragsauskunft?> AuskunftAsync(int alter, IReadOnlyCollection<Guid> einheiten, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(einheiten);
        if (alter is < 0 or > 120 || einheiten.Count > 10 || await db.Gueltig<Beitragsordnung>(Heute).FirstOrDefaultAsync(abbruch) is not { } ordnung)
        {
            return null;
        }

        var saetze = await db.Gueltig<Beitragssatz>(Heute).ToListAsync(abbruch);
        var gewaehlt = await db.Gueltig<Einheitsangaben>(Heute).Where(e => einheiten.Contains(e.EinheitId) && e.Art != Einheitsart.Verein).OrderBy(e => e.Name).ToListAsync(abbruch);
        var person = new Beitragsmitglied(Guid.Empty, alter, Mitgliedsstatus.Aktiv, 12, true, gewaehlt.Select(e => new Abteilungsteilnahme(e.EinheitId, e.Name, Mitgliedsstatus.Aktiv)).ToList());
        var jahr = Abrechnungszeitraum.Um(Heute, Beitragszeitraum.Jahr);
        List<Beitragsposten> Rechnen(Beitragsmitglied m) => [.. Beitragsrechner.Rechnen(ordnung, saetze, [m], jahr).Posten];
        var posten = Rechnen(person);
        if (Beitragsrechner.Satz(saetze, ordnung.EinheitId, Mitgliedsstatus.Aktiv, alter) is null)
        {
            return null;
        }

        static long Jahresbetrag(List<Beitragsposten> p) => p.Where(x => x.Art is not (Positionsart.Aufnahmegebuehr or Positionsart.ErmaessigungAufnahme)).Sum(x => x.BetragCent);
        static long Aufnahme(List<Beitragsposten> p) => p.Where(x => x.Art is Positionsart.Aufnahmegebuehr or Positionsart.ErmaessigungAufnahme).Sum(x => x.BetragCent);
        var ermaessigt = (await ErmaessigungsregelnAsync(Heute, abbruch)).Where(r => r.Art != Ermaessigungsart.Haertefall && r.Prozent > 0)
            .Select(r => (r.Art, Posten: Rechnen(person with { ErmaessigungProzent = r.Prozent, ErmaessigungTeile = r.Teile })))
            .Select(r => new Ermaessigungsauskunft(Anzeige.Text(r.Art), Jahresbetrag(r.Posten), Aufnahme(r.Posten)))
            .Where(r => r.JahresbetragCent < Jahresbetrag(posten) || r.AufnahmegebuehrCent < Aufnahme(posten)).ToList();
        var ids = gewaehlt.Select(e => e.EinheitId).ToList();
        var namen = gewaehlt.ToDictionary(e => e.EinheitId, e => e.Name);
        var jeTermin = (await db.Gueltig<Terminbeitrag>(Heute).Where(t => ids.Contains(t.EinheitId) && t.AbAlter <= alter).ToListAsync(abbruch))
            .Select(t => new Terminauskunft(namen[t.EinheitId], t.BetragCent)).OrderBy(t => t.Einheit, StringComparer.CurrentCulture).ToList();
        return new(posten.Where(p => p.Art is not Positionsart.Aufnahmegebuehr).Select(p => new Auskunftszeile(p.Text.Replace(", 12 Monate", "", StringComparison.Ordinal), p.BetragCent)).ToList(),
            Jahresbetrag(posten), Aufnahme(posten), Anzeige.Text(ordnung.Zeitraum), ordnung.FamilieHoechstensCent, ermaessigt, jeTermin);
    }

    private static Folgeschritt Trockenlauf => new("Trockenlauf ansehen", "/finanzen/beitragslauf", true);

    // ---- Angaben zur Person ----

    /// <summary>Ermäßigung mit Grund und Zahler: nur für die Kasse (Q-26).</summary>
    public async Task<PersonBeitrag?> PersonAsync(Guid personId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (!await db.Q<Person>().AnyAsync(p => p.Id == personId, abbruch))
        {
            return null;
        }

        var fest = await db.Gueltig<Beitragszahler>(Heute).Where(z => z.PersonId == personId).Select(z => (Guid?)z.ZahlerPersonId).FirstOrDefaultAsync(abbruch);
        var zahler = (await Zahlerregel.ZahlerAsync(db, Heute, [personId], abbruch)).GetValueOrDefault(personId);
        // Zur Auswahl stehen Haushalt, Sorgeberechtigte und wer schon eingetragen ist.
        var haushalte = db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == personId).Select(h => h.HaushaltId);
        var moegliche = await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => haushalte.Contains(h.HaushaltId)).Select(h => h.PersonId).ToListAsync(abbruch);
        moegliche.AddRange((await Familienrechte.VertretungenAsync(db, Heute, s => s.KindId == personId, abbruch)).Select(v => v.PersonId));
        moegliche.AddRange([personId, fest ?? personId]);
        var volljaehrig = await Familienrechte.VolljaehrigeAsync(db, Heute, moegliche, abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, [.. moegliche, personId, zahler], abbruch);
        return new(personId, namen[personId],
            await db.Q<Ermaessigung>().AsNoTracking().Where(e => e.PersonId == personId && e.ErsetztDurchId == null).OrderByDescending(e => e.GueltigVon).ToListAsync(abbruch),
            fest, zahler == Guid.Empty ? null : namen[zahler],
            moegliche.Distinct().Where(volljaehrig.Contains).Select(p => new Zahlerwahl(p, namen[p])).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList());
    }

    /// <summary>Ermäßigungen, die in den nächsten 60 Tagen enden; nur für die Kasse (Q-26).</summary>
    public async Task<IReadOnlyList<AblaufenderNachweis>> AblaufendeNachweiseAsync(CancellationToken abbruch = default) =>
        (await DarfFuehrenAsync(abbruch)).Erlaubt ? await Ermaessigungsablauf.LadenAsync(db, Heute, Heute.AddDays(60), abbruch) : [];

    /// <param name="personId">Das Mitglied.</param>
    /// <param name="art"><c>null</c> = keine Ermäßigung mehr ab dem Datum.</param>
    /// <param name="prozent">Nur beim Härtefall.</param>
    /// <param name="ab">Gilt ab.</param>
    /// <param name="nachweisBis">Letzter Tag, für den der Nachweis gilt; nur bei Rente darf er fehlen.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> ErmaessigungSetzenAsync(Guid personId, Ermaessigungsart? art, int? prozent, DateOnly ab, DateOnly? nachweisBis,
        CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (art == Ermaessigungsart.Haertefall)
        {
            ProzentPruefen(prozent ?? 0, 1);
        }

        if (art is not null and not Ermaessigungsart.Rente && nachweisBis is null)
        {
            throw new FachlicherFehler("ABLAUF_FEHLT", "Bitte angeben, bis wann der Nachweis gilt. Danach gilt wieder der normale Beitrag.");
        }

        var bisher = await db.Q<Ermaessigung>().Where(e => e.PersonId == personId && e.ErsetztDurchId == null).ToListAsync(abbruch);
        var vorgang = db.NeuerVorgang("Ermäßigung geändert", ausfuehrung, zeit);
        // Erst alles ab dem Datum beenden, dann die neue bis zum Ablauf setzen; sonst lebte nach dem Ablauf eine alte wieder auf.
        db.Anwenden(Zeitachse.Setzen(bisher, null, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        if (art is { } a)
        {
            var neu = new Ermaessigung { PersonId = personId, Art = a, Prozent = a == Ermaessigungsart.Haertefall ? prozent : null };
            db.Add(Zeitachse.Erfassen(neu, ab, nachweisBis?.AddDays(1), vorgang));
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(art is null ? $"Ab {ab:dd.MM.yyyy} gilt der normale Beitrag." : "Die Ermäßigung ist eingetragen.", Trockenlauf);
    }

    /// <param name="personId">Das Mitglied.</param>
    /// <param name="zahler"><c>null</c> = Regel: Erwachsene selbst, sonst die Eltern.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> ZahlerSetzenAsync(Guid personId, Guid? zahler, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (zahler is { } z && !(await Familienrechte.VolljaehrigeAsync(db, Heute, [z], abbruch)).Contains(z))
        {
            throw new FachlicherFehler("ZAHLER_MINDERJAEHRIG", "Zahlen kann nur eine volljährige Person.");
        }

        var bisher = await db.Q<Beitragszahler>().Where(b => b.PersonId == personId && b.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, zahler is { } neu ? new Beitragszahler { PersonId = personId, ZahlerPersonId = neu } : null, Heute, null,
            db.NeuerVorgang("Beitragszahler geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Gespeichert, gilt ab dem nächsten Beitragslauf.", Trockenlauf);
    }

    // ---- Beitragslauf ----

    /// <summary>Trockenlauf für den Zeitraum, in dem der Tag liegt.</summary>
    public async Task<Beitragsvorschau> VorschauAsync(DateOnly tag, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        return await RechnenAsync(tag, abbruch);
    }

    /// <summary>Trockenlauf der Ersatzbeträge für nicht geleistete Pflichtstunden eines abgeschlossenen Jahres (UC-1403).</summary>
    public async Task<Beitragsvorschau> PflichtstundenVorschauAsync(int jahr, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        return await PflichtstundenAsync(jahr, abbruch);
    }

    public Task<(Guid LaufId, NaechsteSchritte Schritte)> VorlegenAsync(DateOnly tag, DateOnly faellig, CancellationToken abbruch = default) =>
        VorlegenAsync(Laufart.Beitrag, faellig, () => RechnenAsync(tag, abbruch), abbruch);

    public Task<(Guid LaufId, NaechsteSchritte Schritte)> PflichtstundenVorlegenAsync(int jahr, DateOnly faellig, CancellationToken abbruch = default) =>
        VorlegenAsync(Laufart.Pflichtstunden, faellig, () => PflichtstundenAsync(jahr, abbruch), abbruch);

    /// <summary>Trockenlauf der Beiträge für die besuchten Termine eines abgeschlossenen Quartals (UC-311).</summary>
    /// <param name="tag">Irgendein Tag des Quartals.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<Beitragsvorschau> TermineVorschauAsync(DateOnly tag, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        return await TermineAsync(tag, abbruch);
    }

    public Task<(Guid LaufId, NaechsteSchritte Schritte)> TermineVorlegenAsync(DateOnly tag, DateOnly faellig, CancellationToken abbruch = default) =>
        VorlegenAsync(Laufart.Termine, faellig, () => TermineAsync(tag, abbruch), abbruch);

    private async Task<(Guid LaufId, NaechsteSchritte Schritte)> VorlegenAsync(Laufart art, DateOnly faellig, Func<Task<Beitragsvorschau>> rechnen, CancellationToken abbruch)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (faellig < Heute)
        {
            throw new FachlicherFehler("FAELLIG_VERGANGEN", "Die Fälligkeit liegt in der Vergangenheit.");
        }

        await FristPruefenAsync(faellig, abbruch);

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        if (await db.Q<Beitragslauf>().AnyAsync(l => l.FreigegebenDurchId == null && l.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("LAUF_OFFEN", "Es wartet schon ein Beitragslauf auf Freigabe. Bitte erst freigeben oder verwerfen.",
                abhilfe: new("Zu den Finanzen", "finanzen"));
        }

        var vorschau = await rechnen();
        if (vorschau.Zahler.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_ZU_FORDERN", "Für diesen Zeitraum ist nichts zu fordern.");
        }

        var lauf = new Beitragslauf { Art = art, Von = vorschau.Zeitraum.Von, Bis = vorschau.Zeitraum.Bis, Faellig = faellig };
        lauf.AngelegtVon(db.NeuerVorgang("Beitragslauf vorgelegt", ausfuehrung, zeit));
        db.Add(lauf);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return (lauf.Id, NaechsteSchritte.Mit($"Der Beitragslauf {vorschau.Zeitraum.Text} wartet auf die Freigabe durch eine zweite Person.",
            new Folgeschritt("Lauf ansehen", $"/finanzen/beitragslauf/{lauf.Id}", true)));
    }

    /// <summary>Freigabe durch eine zweite Person: legt die Forderungen an, aber nur genau die gesehenen.</summary>
    public async Task<NaechsteSchritte> FreigebenAsync(Guid laufId, string pruefwert, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var lauf = await OffenerLaufAsync(laufId, abbruch);
        (await Kassenrechte.FreigebenAsync(db, ausfuehrung, Heute, lauf.AngelegtDurch.HandelndePersonId, abbruch)).Sicherstellen();
        var vorschau = await RechnenAsync(lauf, abbruch);
        if (vorschau.Pruefwert != pruefwert)
        {
            throw new FachlicherFehler("ZWISCHENZEITLICH_GEAENDERT",
                "Seit dem Öffnen der Seite haben sich Daten geändert. Bitte die neue Berechnung prüfen und dann freigeben.");
        }

        await FristPruefenAsync(lauf.Faellig, abbruch);
        var vorgang = db.NeuerVorgang("Beitragslauf freigegeben", ausfuehrung, zeit);
        (lauf.FreigegebenDurch, lauf.FreigegebenDurchId) = (vorgang, vorgang.Id);
        var nummer = await db.Q<Forderung>().MaxAsync(f => (int?)f.Nummer, abbruch) ?? 0;
        var neu = new List<(Forderung, Zahlervorschau)>();
        foreach (var z in vorschau.Zahler)
        {
            var f = new Forderung { Nummer = ++nummer, ZahlerPersonId = z.PersonId, Faellig = lauf.Faellig, BeitragslaufId = lauf.Id };
            f.Durch(vorgang);
            db.Add(f);
            neu.Add((f, z));
            db.AddRange(z.Posten.Select(p => new Forderungsposition
            {
                ForderungId = f.Id, PersonId = p.Posten.PersonId, EinheitId = p.Posten.EinheitId, Art = p.Posten.Art, BetragCent = p.Posten.BetragCent, Text = p.Posten.Text, LeistungAb = p.Posten.LeistungAb,
            }));
        }

        var ohneMail = await zahlungen.AnkuendigenAsync(vorgang, neu, lauf.Art, vorschau.Zeitraum, abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{vorschau.Zahler.Count} Forderungen über zusammen {Geld.Text(vorschau.SummeCent)} sind angelegt, fällig am {lauf.Faellig:dd.MM.yyyy}."
                                    + ZahlungsDienst.OhneMail(ohneMail),
            new Folgeschritt("Offene Forderungen", "/finanzen/offen"),
            new Folgeschritt("Alle Beitragsläufe", "/finanzen", true));
    }

    public async Task<NaechsteSchritte> VerwerfenAsync(Guid laufId, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var lauf = await OffenerLaufAsync(laufId, abbruch);
        lauf.BeendetVon(db.NeuerVorgang("Beitragslauf verworfen", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Der Beitragslauf ist verworfen, es wurde nichts gefordert.", new Folgeschritt("Neu vorbereiten", Vorbereitung(lauf.Art), true));
    }

    /// <summary>Storno statt Löschen. Danach sind die Mitglieder in diesem Zeitraum wieder frei und kommen in den nächsten Nachlauf.</summary>
    public async Task<NaechsteSchritte> StornierenAsync(Guid forderungId, string? grund, CancellationToken abbruch = default)
    {
        (await DarfFuehrenAsync(abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Ein Storno braucht einen Grund.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var f = await db.Q<Forderung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == forderungId, abbruch)
                ?? throw new FachlicherFehler("FORDERUNG_UNBEKANNT", "Diese Forderung gibt es nicht.");
        if (await db.Q<Forderungsstorno>().AnyAsync(s => s.ForderungId == forderungId, abbruch))
        {
            throw new FachlicherFehler("SCHON_STORNIERT", "Diese Forderung ist schon storniert.");
        }

        if (await db.Q<Zahlung>().Where(z => z.ForderungId == forderungId).SumAsync(z => z.BetragCent, abbruch) != 0
            || await ZahlungsDienst.OffeneLastschriften(db).AnyAsync(l => l.ForderungId == forderungId, abbruch)
            || await OnlinezahlungsDienst.Laufende(db).AnyAsync(o => o.ForderungId == forderungId, abbruch))
        {
            throw new FachlicherFehler("SCHON_GEZAHLT", "Zu dieser Forderung ist Geld eingegangen oder eine Zahlung läuft. Bitte erst erstatten, den Einzug verwerfen oder abwarten.",
                abhilfe: new("Offene Forderungen", "finanzen/offen"));
        }

        var storno = new Forderungsstorno { ForderungId = forderungId };
        storno.Durch(db.NeuerVorgang("Forderung storniert", ausfuehrung, zeit, grund));
        db.Add(storno);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        if (f.BeitragslaufId is null)
        {
            return NaechsteSchritte.Mit($"Forderung {f.Nummer} ist storniert. {(f.OrganisationId is null ? "Startplatz, Karten oder Artikel bleiben, bis die Leitung sie abmeldet oder storniert." : "Der Zeitraum lässt sich am Vertrag neu berechnen.")}", new Folgeschritt("Offene Forderungen", "/finanzen/offen", true));
        }

        var art = await db.Q<Beitragslauf>().Where(l => l.Id == f.BeitragslaufId).Select(l => l.Art).FirstOrDefaultAsync(abbruch);
        return NaechsteSchritte.Mit($"Forderung {f.Nummer} ist storniert.", new Folgeschritt("Nachlauf vorbereiten", Vorbereitung(art), true));
    }

    public async Task<IReadOnlyList<Laufzeile>> LaeufeAsync(CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        return await LaufzeilenAsync(await db.Q<Beitragslauf>().AsNoTracking().Include(l => l.AngelegtDurch).Include(l => l.FreigegebenDurch)
            .OrderByDescending(l => l.Id).ToListAsync(abbruch), abbruch);
    }

    public async Task<Laufansicht?> LaufAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfLesenAsync(abbruch)).Sicherstellen();
        var lauf = await db.Q<Beitragslauf>().AsNoTracking().Include(l => l.AngelegtDurch).Include(l => l.FreigegebenDurch).FirstOrDefaultAsync(l => l.Id == id, abbruch);
        if (lauf is null)
        {
            return null;
        }

        var zeile = (await LaufzeilenAsync([lauf], abbruch))[0];
        return new(zeile, zeile.Stand == Laufstand.Vorgelegt ? await RechnenAsync(lauf, abbruch) : null,
            await ForderungenAsync(db.Q<Forderung>().Where(f => f.BeitragslaufId == id), abbruch),
            await Kassenrechte.FreigebenAsync(db, ausfuehrung, Heute, lauf.AngelegtDurch.HandelndePersonId, abbruch), await DarfFuehrenAsync(abbruch));
    }

    private async Task<Beitragslauf> OffenerLaufAsync(Guid id, CancellationToken abbruch)
    {
        var lauf = await db.Q<Beitragslauf>().Include(l => l.AngelegtDurch).FirstOrDefaultAsync(l => l.Id == id, abbruch)
                   ?? throw new FachlicherFehler("LAUF_UNBEKANNT", "Diesen Beitragslauf gibt es nicht.");
        return lauf.FreigegebenDurchId is null && !lauf.Beendet ? lauf
            : throw new FachlicherFehler("LAUF_ERLEDIGT", "Dieser Beitragslauf ist schon freigegeben oder verworfen.");
    }

    private async Task<List<Laufzeile>> LaufzeilenAsync(List<Beitragslauf> laeufe, CancellationToken abbruch)
    {
        var ids = laeufe.Select(l => l.Id).ToList();
        var posten = (await (from f in db.Q<Forderung>()
                             where f.BeitragslaufId != null && ids.Contains(f.BeitragslaufId.Value) && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)
                             join p in db.Q<Forderungsposition>() on f.Id equals p.ForderungId
                             group p by new { Lauf = f.BeitragslaufId!.Value, f.Id } into g
                             select new { g.Key.Lauf, Summe = g.Sum(p => p.BetragCent) }).ToListAsync(abbruch)).ToLookup(g => g.Lauf, g => g.Summe);
        var namen = await Zahlerregel.NamenAsync(db, Heute, [.. laeufe.SelectMany(l => new[] { l.AngelegtDurch.HandelndePersonId, l.FreigegebenDurch?.HandelndePersonId }).OfType<Guid>()], abbruch);
        string? Wer(Vorgang? v) => v?.HandelndePersonId is { } p ? namen[p] : null;
        return laeufe.Select(l => new Laufzeile(l.Id, Zeitraum(l).Text, l.Faellig,
            l.Beendet ? Laufstand.Verworfen : l.FreigegebenDurchId is null ? Laufstand.Vorgelegt : Laufstand.Freigegeben,
            Wer(l.AngelegtDurch), Wer(l.FreigegebenDurch), posten[l.Id].Count(), posten[l.Id].Sum())).ToList();
    }

    private static string Vorbereitung(Laufart art) => art switch
    {
        Laufart.Pflichtstunden => "/finanzen/pflichtstunden", Laufart.Termine => "/finanzen/terminbeitraege", _ => "/finanzen/beitragslauf",
    };

    private static Abrechnungszeitraum Zeitraum(Beitragslauf l) => l.Art == Laufart.Pflichtstunden ? Stundenjahr(l.Von.Year) : l.Art == Laufart.Termine ? Terminquartal(l.Von) : Abrechnungszeitraum.Um(l.Von, new Abrechnungszeitraum(l.Von, l.Bis, "").Monate switch
    {
        12 => Beitragszeitraum.Jahr, 6 => Beitragszeitraum.Halbjahr, _ => Beitragszeitraum.Quartal,
    });

    private async Task<List<Forderungszeile>> ForderungenAsync(IQueryable<Forderung> auswahl, CancellationToken abbruch)
    {
        var forderungen = await auswahl.AsNoTracking().OrderBy(f => f.Nummer).ToListAsync(abbruch);
        var ids = forderungen.Select(f => f.Id).ToList();
        var positionen = (await db.Q<Forderungsposition>().AsNoTracking().Where(p => ids.Contains(p.ForderungId)).OrderBy(p => p.Id).ToListAsync(abbruch)).ToLookup(p => p.ForderungId);
        var storniert = (await db.Q<Forderungsstorno>().Where(s => ids.Contains(s.ForderungId)).Select(s => s.ForderungId).ToListAsync(abbruch)).ToHashSet();
        var namen = await Zahlerregel.NamenAsync(db, Heute, [.. forderungen.Select(f => f.Zahler), .. positionen.SelectMany(g => g).Select(p => p.PersonId).OfType<Guid>()], abbruch);
        return forderungen.Select(f => new Forderungszeile(f.Id, f.Nummer, namen[f.Zahler], f.Faellig, storniert.Contains(f.Id),
            positionen[f.Id].Select(p => new Positionszeile(namen[p.PersonId!.Value], p.Text, p.BetragCent)).ToList())).ToList();
    }

    // ---- Rechnen ----

    private static Abrechnungszeitraum Stundenjahr(int jahr) => new(new(jahr, 1, 1), new(jahr, 12, 31), $"Pflichtstunden {jahr}");

    private static Abrechnungszeitraum Terminquartal(DateOnly tag) => Terminabrechnung.Quartal(tag) is var q ? q with { Text = $"Besuchte Termine {q.Text}" } : q;

    private Task<Beitragsvorschau> RechnenAsync(Beitragslauf lauf, CancellationToken abbruch) => lauf.Art switch
    {
        Laufart.Pflichtstunden => PflichtstundenAsync(lauf.Von.Year, abbruch), Laufart.Termine => TermineAsync(lauf.Von, abbruch), _ => RechnenAsync(lauf.Von, abbruch),
    };

    private async Task<Beitragsvorschau> TermineAsync(DateOnly tag, CancellationToken abbruch)
    {
        var zeitraum = Terminquartal(tag);
        if (zeitraum.Bis >= Heute)
        {
            throw new FachlicherFehler("QUARTAL_LAEUFT", $"Abrechnen lassen sich nur abgeschlossene Quartale. Dieses kann ab dem {zeitraum.Bis.AddDays(1):dd.MM.yyyy} abgerechnet werden.");
        }

        var stand = await Terminabrechnung.RechnenAsync(db, zeitraum.Von, null, abbruch);
        if (stand.Saetze.Count == 0)
        {
            throw new FachlicherFehler("KEINE_REGEL", "Für dieses Quartal ist kein Beitrag je Termin festgelegt.");
        }

        var berechnet = await Terminabrechnung.BerechnetAsync(db, zeitraum.Von, abbruch);
        var posten = stand.Posten.Where(p => p.BetragCent > 0 && !berechnet.ContainsKey((p.PersonId, p.EinheitId!.Value))).ToList();
        // Vergleichen lässt sich nur, solange noch keine Anwesenheit des Quartals gelöscht ist.
        var geaendert = await Terminabrechnung.VollstaendigAsync(db, zeitraum.Von, Heute, abbruch)
            ? berechnet.Where(b => b.Value != (stand.Posten.FirstOrDefault(p => (p.PersonId, p.EinheitId) == (b.Key.PersonId, b.Key.EinheitId))?.BetragCent ?? 0)).Select(b => b.Key.PersonId).Distinct().ToList() : [];
        return await VorschauAsync(zeitraum, posten, stand.OhneAlter.Select(p => (p, Beitragsabweichung.AlterUnbekannt)).ToList(),
            geaendert.Select(p => (p, "Seit der Abrechnung haben sich Angaben geändert. Soll der neue Betrag gelten, bitte die Forderung stornieren und neu abrechnen")).ToList(),
            berechnet.Keys.Select(k => k.PersonId).Distinct().Count(), abbruch);
    }

    private async Task<Beitragsvorschau> PflichtstundenAsync(int jahr, CancellationToken abbruch)
    {
        if (jahr is < 2000 || jahr >= Heute.Year)
        {
            throw new FachlicherFehler("JAHR_LAEUFT", $"Abrechnen lassen sich nur abgeschlossene Jahre. {jahr} kann ab dem 01.01.{jahr + 1} abgerechnet werden.");
        }

        var stand = await Stundenrechnung.RechnenAsync(db, jahr, Heute, abbruch);
        if (stand.Geloescht)
        {
            throw new FachlicherFehler("STUNDEN_GELOESCHT", $"Die Stunden von {jahr} sind nach Ablauf der Frist gelöscht und lassen sich nicht mehr abrechnen.");
        }

        if (!stand.HatRegel)
        {
            throw new FachlicherFehler("KEINE_REGEL", $"Für {jahr} sind keine Pflichtstunden festgelegt.");
        }

        var zeitraum = Stundenjahr(jahr);
        var berechnet = await SchonBerechnetAsync(Laufart.Pflichtstunden, zeitraum, abbruch);
        var posten = stand.Konten.Values.Where(k => k.ErsatzCent > 0 && !berechnet.ContainsKey(k.PersonId)).OrderBy(k => k.PersonId)
            .Select(k => new Beitragsposten(k.PersonId, null, Positionsart.Pflichtstunden, k.ErsatzCent, $"Pflichtstunden {jahr}: {Stundenrechnung.Stunden(k.Fehlend)} nicht geleistet")).ToList();
        return await VorschauAsync(zeitraum, posten, stand.OhneAlter.Select(p => (p, Beitragsabweichung.AlterUnbekannt)).ToList(),
            posten.Where(p => stand.Unbestaetigt.Contains(p.PersonId)).Select(p => (p.PersonId, "Eine Schicht ist noch nicht bestätigt, der Betrag kann sich ändern")).ToList(), berechnet.Count, abbruch);
    }

    private async Task<Beitragsvorschau> RechnenAsync(DateOnly tag, CancellationToken abbruch)
    {
        // Es gilt die Ordnung am ersten Tag des Zeitraums; dessen Länge steht in der Ordnung selbst.
        var jetzt = await db.Gueltig<Beitragsordnung>(tag).FirstOrDefaultAsync(abbruch) ?? throw KeineOrdnung(tag);
        var beginn = Abrechnungszeitraum.Um(tag, jetzt.Zeitraum).Von;
        var ordnung = await db.Gueltig<Beitragsordnung>(beginn).FirstOrDefaultAsync(abbruch) ?? throw KeineOrdnung(beginn);
        var zeitraum = Abrechnungszeitraum.Um(beginn, ordnung.Zeitraum);
        var teile = new List<Zeitraumstand> { await StandAsync(ordnung, zeitraum, false, abbruch) };
        // Nachberechnung auch für frühere Zeiträume, höchstens zurück bis zum Beginn des Vorjahres (⚑ Verjährung)
        var grenze = new DateOnly(zeitraum.Von.Year - 1, 1, 1);
        foreach (var f in await db.Q<Beitragslauf>().Where(l => l.Art == Laufart.Beitrag && l.FreigegebenDurchId != null && l.Von >= grenze && l.Von < zeitraum.Von).Select(l => new { l.Von, l.Bis }).Distinct().OrderBy(l => l.Von).ToListAsync(abbruch))
        {
            if (await db.Gueltig<Beitragsordnung>(f.Von).FirstOrDefaultAsync(abbruch) is { } damals && Abrechnungszeitraum.Um(f.Von, damals.Zeitraum) is var z && (z.Von, z.Bis) == (f.Von, f.Bis))
            {
                teile.Add(await StandAsync(damals, z, true, abbruch));
            }
        }

        var posten = teile.SelectMany(t => t.Ergebnis.Posten).ToList();
        var texte = teile.ToDictionary(t => t.Zeitraum.Von, t => t.Zeitraum.Text);
        var geaendert = posten.Where(p => p.LeistungAb is not null).GroupBy(p => (p.PersonId, Ab: p.LeistungAb!.Value)).Select(g => (g.Key, Cent: g.Sum(p => p.BetragCent))).Where(g => g.Cent != 0)
            .Select(g => (g.Key.PersonId, $"Seit der Abrechnung haben sich Angaben geändert: {(g.Cent > 0 ? "+" : "")}{Geld.Text(g.Cent)} für {texte[g.Key.Ab]}"));
        return await VorschauAsync(zeitraum, posten, teile[0].Ergebnis.Abweichungen,
            [.. teile[0].Abgelaufen.Select(p => (p, "Nachweis für die Ermäßigung ist abgelaufen, es gilt der normale Beitrag")), .. geaendert], teile[0].Zahler.Count, abbruch,
            teile.SelectMany(t => t.Zahler.Select(x => (Key: (x.Key, t.Zeitraum.Von), x.Value))).ToDictionary(x => x.Key, x => x.Value));
    }

    /// <param name="Zahler">Wer für schon abgerechnete Mitglieder zuletzt gezahlt hat.</param>
    private sealed record Zeitraumstand(Abrechnungszeitraum Zeitraum, Beitragsergebnis Ergebnis, IReadOnlyList<Guid> Abgelaufen, IReadOnlyDictionary<Guid, Guid> Zahler);

    /// <param name="ordnung">Gilt am ersten Tag des Zeitraums.</param>
    /// <param name="zeitraum">Zeitraum.</param>
    /// <param name="nurBerechnete">Frühere Zeiträume: nur wer dort schon abgerechnet ist; wer damals fehlte, bleibt der Kasse überlassen.</param>
    /// <param name="abbruch">Abbruch.</param>
    private async Task<Zeitraumstand> StandAsync(Beitragsordnung ordnung, Abrechnungszeitraum zeitraum, bool nurBerechnete, CancellationToken abbruch)
    {
        var ende = zeitraum.Bis.AddDays(1);
        var mitgliedschaften = await db.Ueberschneidend<Mitgliedschaft>(zeitraum.Von, ende).AsNoTracking().ToListAsync(abbruch);
        var imVerein = mitgliedschaften.Where(m => m.EinheitId == ordnung.EinheitId).ToLookup(m => m.PersonId);
        var berechnet = (await (from p in db.Q<Forderungsposition>()
                                join f in db.Q<Forderung>() on p.ForderungId equals f.Id
                                join l in db.Q<Beitragslauf>() on f.BeitragslaufId equals l.Id
                                where l.Art == Laufart.Beitrag && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)
                                      && (p.LeistungAb == null ? l.Von <= zeitraum.Bis && zeitraum.Von <= l.Bis : p.LeistungAb >= zeitraum.Von && p.LeistungAb <= zeitraum.Bis)
                                orderby f.Nummer descending, p.Id
                                select new { PersonId = p.PersonId!.Value, p.EinheitId, p.Art, p.BetragCent, p.Text, Zahler = f.ZahlerPersonId!.Value, Vergleichbar = p.LeistungAb != null || (l.Von == zeitraum.Von && l.Bis == zeitraum.Bis) })
            .ToListAsync(abbruch)).ToLookup(b => b.PersonId);
        // Wechselte die Länge des Zeitraums, lassen sich die Beträge nicht vergleichen; dann bleibt es beim Geforderten.
        var personen = berechnet.Where(g => g.All(b => b.Vergleichbar)).Select(g => g.Key).Concat(nurBerechnete ? [] : imVerein.Select(g => g.Key).Where(p => !berechnet.Contains(p))).ToList();
        var ersterEintritt = await db.Q<Mitgliedschaft>().Where(m => m.EinheitId == ordnung.EinheitId && m.ErsetztDurchId == null && personen.Contains(m.PersonId))
            .GroupBy(m => m.PersonId).Select(g => new { g.Key, Von = g.Min(m => m.GueltigVon) }).ToDictionaryAsync(g => g.Key, g => g.Von, abbruch);
        var abteilungen = mitgliedschaften.Where(m => m.EinheitId != ordnung.EinheitId).ToLookup(m => m.PersonId);
        var einheiten = await db.Gueltig<Einheitsangaben>(zeitraum.Bis).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var kerne = (await db.Ueberschneidend<Personenkern>(zeitraum.Von, ende).AsNoTracking().Where(k => personen.Contains(k.PersonId)).ToListAsync(abbruch)).ToLookup(k => k.PersonId);
        var ermaessigungen = (await db.Q<Ermaessigung>().AsNoTracking().Where(e => e.ErsetztDurchId == null && personen.Contains(e.PersonId)).ToListAsync(abbruch)).ToLookup(e => e.PersonId);
        var regeln = (await ErmaessigungsregelnAsync(zeitraum.Von, abbruch)).ToDictionary(r => r.Art);
        // Die Hauptwohnung am Stichtag; wer da noch keine eingetragen hat, die erste danach (sonst zahlte eine Familie nach dem Import erst einmal zu viel). Ein späterer Umzug ändert keine alte Abrechnung.
        var haushalte = (await db.Ueberschneidend<Haushaltsmitgliedschaft>(zeitraum.Von, ende).Where(h => h.Hauptwohnung).ToListAsync(abbruch))
            .OrderBy(h => h.GueltigVon).ThenBy(h => h.HaushaltId).ToLookup(h => h.PersonId);
        DateOnly Stichtag(Guid p) => imVerein[p].Select(m => m.GueltigVon).Append(DateOnly.MaxValue).Min() is var von && von > zeitraum.Von && von < ende ? von : zeitraum.Von;
        Guid? Haushalt(Guid p) => (haushalte[p].FirstOrDefault(h => h.GiltAm(Stichtag(p))) ?? haushalte[p].FirstOrDefault(h => h.GueltigVon > Stichtag(p)))?.HaushaltId;

        var abgelaufen = new List<Guid>();
        var mitglieder = new List<Beitragsmitglied>();
        foreach (var p in personen)
        {
            var versionen = imVerein[p].OrderBy(m => m.GueltigVon).ToList();
            var stichtag = Stichtag(p);
            var kern = kerne[p].FirstOrDefault(k => k.GiltAm(stichtag));
            if (kern is null && berechnet.Contains(p))
            {
                continue;   // Angaben inzwischen gelöscht: nichts mehr zu vergleichen
            }

            var ermaessigung = ermaessigungen[p].FirstOrDefault(e => e.GiltAm(stichtag));
            if (ermaessigung is null && !berechnet.Contains(p) && ermaessigungen[p].Any(e => e.GueltigBis is { } bis && bis <= stichtag && bis > stichtag.AddYears(-1)))
            {
                abgelaufen.Add(p);
            }

            mitglieder.Add(new(p, kern is null ? null : Lebensalter.Alter(kern.Geburtsdatum, stichtag), versionen.Count > 0 ? versionen[0].Status : default,
                Enumerable.Range(0, zeitraum.Monate).Select(zeitraum.Von.AddMonths).Count(m => versionen.Any(v => v.Ueberschneidet(m, m.AddMonths(1)))),
                ersterEintritt.TryGetValue(p, out var erster) && erster >= zeitraum.Von,
                abteilungen[p].Where(a => a.GiltAm(stichtag) && einheiten.ContainsKey(a.EinheitId))
                    .Select(a => new Abteilungsteilnahme(a.EinheitId, einheiten[a.EinheitId], a.Status)).OrderBy(a => a.Name, StringComparer.Ordinal).ToList(),
                ermaessigung is null ? 0 : ermaessigung.Prozent ?? regeln[ermaessigung.Art].Prozent,
                Haushalt(p), ermaessigung is null ? null : regeln[ermaessigung.Art].Teile));
        }

        return new(zeitraum, Beitragsrechner.Rechnen(ordnung, await db.Gueltig<Beitragssatz>(zeitraum.Von).ToListAsync(abbruch), mitglieder, zeitraum,
                berechnet.SelectMany(g => g).Select(b => new Berechnet(b.PersonId, Haushalt(b.PersonId), b.EinheitId, b.Art, b.BetragCent, b.Text)).ToList()),
            abgelaufen, berechnet.ToDictionary(g => g.Key, g => g.First().Zahler));
    }

    /// <summary>Fasst Posten je zahlender Person zusammen, für alle Laufarten.</summary>
    private async Task<Beitragsvorschau> VorschauAsync(Abrechnungszeitraum zeitraum, IReadOnlyList<Beitragsposten> posten, IReadOnlyList<(Guid PersonId, Beitragsabweichung Grund)> abweichungen,
        IReadOnlyList<(Guid PersonId, string Text)> hinweise, int schonBerechnet, CancellationToken abbruch, IReadOnlyDictionary<(Guid PersonId, DateOnly Ab), Guid>? bisherigeZahler = null)
    {
        var betroffen = posten.Select(p => p.PersonId).Distinct().ToList();
        var zahler = await Zahlerregel.ZahlerAsync(db, Heute, betroffen, abbruch);
        var namen = await Zahlerregel.NamenAsync(db, Heute, [.. betroffen, .. abweichungen.Select(a => a.PersonId), .. hinweise.Select(h => h.PersonId), .. zahler.Values, .. bisherigeZahler?.Values ?? []], abbruch);
        // Eine Nachberechnung geht an die Person, die den Zeitraum bezahlt; eine Gutschrift bekommt sonst jemand anders.
        Guid? Zahlt(Beitragsposten p) => p.LeistungAb is { } ab ? bisherigeZahler![(p.PersonId, ab)] : zahler.TryGetValue(p.PersonId, out var z) ? z : null;
        var alle = posten.Where(p => Zahlt(p) is not null).GroupBy(p => Zahlt(p)!.Value)
            .Select(g => new Zahlervorschau(g.Key, namen[g.Key],
                g.OrderBy(p => p.PersonId != g.Key).ThenBy(p => namen[p.PersonId], StringComparer.Ordinal).ThenBy(p => p.PersonId)
                    .Select(p => new Vorschauposten(namen[p.PersonId], p)).ToList())).ToList();
        var gruppen = alle.Where(g => g.SummeCent > 0).OrderBy(g => g.Name, StringComparer.Ordinal).ThenBy(g => g.PersonId).ToList();
        List<Beitragshinweis> Hinweise(IEnumerable<(Guid Person, string Text)> liste) =>
            liste.Select(x => new Beitragshinweis(x.Person, namen[x.Person], x.Text)).OrderBy(x => x.Name, StringComparer.Ordinal).ToList();
        return new(zeitraum, gruppen,
            Hinweise(abweichungen.Select(a => (a.PersonId, Anzeige.Text(a.Grund)))
                .Concat(posten.Where(p => Zahlt(p) is null).Select(p => p.PersonId).Distinct().Select(p => (p, Anzeige.Text(Beitragsabweichung.KeinZahler))))),
            Hinweise([.. hinweise, .. alle.Where(g => g.SummeCent < 0).Select(g => (g.PersonId, $"Guthaben {Geld.Text(-g.SummeCent)}: mindert von selbst die nächste Forderung. Kommt keine mehr, die alte Forderung erstatten, stornieren und neu abrechnen"))]),
            schonBerechnet, Pruefwert(zeitraum, gruppen));
    }

    private static string Pruefwert(Abrechnungszeitraum zeitraum, List<Zahlervorschau> gruppen)
    {
        var text = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{zeitraum.Von:yyyy-MM-dd}|{zeitraum.Bis:yyyy-MM-dd}");
        foreach (var (z, p) in gruppen.SelectMany(g => g.Posten.Select(p => (g.PersonId, p.Posten))))
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{z:N}|{p.PersonId:N}|{p.EinheitId:N}|{p.Art}|{p.BetragCent}|{p.LeistungAb:yyyy-MM-dd}|{p.Text}");
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Mitglieder mit gültiger Forderung, deren Lauf den Zeitraum berührt, und was für sie ohne Aufnahmegebühr gefordert ist.</summary>
    private async Task<Dictionary<Guid, long>> SchonBerechnetAsync(Laufart art, Abrechnungszeitraum z, CancellationToken abbruch) =>
        await (from p in db.Q<Forderungsposition>()
               join f in db.Q<Forderung>() on p.ForderungId equals f.Id
               join l in db.Q<Beitragslauf>() on f.BeitragslaufId equals l.Id
               where l.Art == art && l.Von <= z.Bis && z.Von <= l.Bis && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)
               group p by p.PersonId!.Value into g
               select new { g.Key, Summe = g.Sum(p => p.Art == Positionsart.Aufnahmegebuehr || p.Art == Positionsart.ErmaessigungAufnahme ? 0 : p.BetragCent) }).ToDictionaryAsync(g => g.Key, g => g.Summe, abbruch);

    private async Task FristPruefenAsync(DateOnly faellig, CancellationToken abbruch)
    {
        var ab = await ZahlungsDienst.FruehesteFaelligkeitAsync(db, Heute, abbruch);
        if (faellig < ab)
        {
            throw new FachlicherFehler("FRIST_ZU_KURZ", $"Lastschriften müssen rechtzeitig angekündigt werden. Fällig sein kann der Beitrag frühestens am {ab:dd.MM.yyyy}.");
        }
    }

    private async Task<Guid> VereinAsync(DateOnly tag, CancellationToken abbruch) =>
        await db.Gueltig<Einheitsangaben>(tag).Where(e => e.Art == Einheitsart.Verein).Select(e => (Guid?)e.EinheitId).FirstOrDefaultAsync(abbruch)
        ?? throw new FachlicherFehler("KEIN_VEREIN", "Es ist noch kein Verein angelegt.");

    private static FachlicherFehler KeineOrdnung(DateOnly tag) => new("KEINE_ORDNUNG", $"Am {tag:dd.MM.yyyy} gilt keine Beitragsordnung.",
        abhilfe: new("Beitragsordnung eintragen", "finanzen/beitragsordnung"));

    private static void BetragPruefen(long? cent)
    {
        if (cent is < 0 or > 1_000_000)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Bitte einen Betrag zwischen 0 und 10.000 € angeben.");
        }
    }

    private static void ProzentPruefen(int prozent, int mindestens)
    {
        if (prozent < mindestens || prozent > 100)
        {
            throw new FachlicherFehler("PROZENT_UNGUELTIG", $"Bitte {mindestens} bis 100 Prozent angeben.");
        }
    }
}
