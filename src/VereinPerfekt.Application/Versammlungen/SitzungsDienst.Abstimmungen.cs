using Umfrageregeln = CorePerfect.Abstimmungen.Umfrageregeln;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Versammlungen;

/// <param name="Text">Wortlaut des Beschlusses oder was gewählt wird.</param>
/// <param name="Verfahren">Wie abgestimmt wird.</param>
/// <param name="Mehrheit">Nötige Mehrheit.</param>
/// <param name="Sitze">Nur bei Wahlen.</param>
/// <param name="Bewerbungen">Nur bei Wahlen.</param>
/// <param name="Rolle">Amt im Programm, das die Gewählten bekommen; leer = keines.</param>
/// <param name="EinheitId">Einheit, in der das Amt gilt.</param>
/// <param name="OhneStimme">Wer nicht mitstimmt, weil es um die eigene Person geht (§ 34 BGB ⚑); bei der Entlastung Pflicht.</param>
/// <param name="Listen">Nur bei einer Listenwahl, dann statt <paramref name="Bewerbungen"/>.</param>
public sealed record Abstimmungsentwurf(string Text, Abstimmungsverfahren Verfahren, Mehrheit Mehrheit, int? Sitze, IReadOnlyList<Guid> Bewerbungen, Rolle? Rolle, Guid? EinheitId,
    IReadOnlyList<Guid>? OhneStimme = null, IReadOnlyList<Listenvorschlag>? Listen = null);

/// <summary>Vorschlagsliste mit den Personen in ihrer Reihenfolge.</summary>
public sealed record Listenvorschlag(string Name, IReadOnlyList<Guid> Personen);

/// <param name="Id">Antwort.</param>
/// <param name="Art">Art.</param>
/// <param name="Name">„Ja“, „Nein“, „Enthaltung“ oder der Name.</param>
/// <param name="Waehlbar">Steht auf dem Stimmzettel; Personen einer Blockwahl nicht.</param>
/// <param name="Stimmen">Nach dem Ende.</param>
/// <param name="Gewaehlt">Gewählt.</param>
/// <param name="Angenommen">Wahl angenommen.</param>
/// <param name="Liste">Bei einer Listenwahl die Liste der Person.</param>
public sealed record Optionszeile(Guid Id, Optionsart Art, string Name, bool Waehlbar, int? Stimmen, bool Gewaehlt, bool? Angenommen, Guid? Liste);

/// <summary>Vorgabe der Satzung zur Zusammensetzung, nach der Wahl.</summary>
/// <param name="Wer">„Frauen“ oder „Männer“.</param>
/// <param name="Noetig">Sitze nach der Vorgabe.</param>
/// <param name="Gewaehlt">So viele sind gewählt; ohne Angabe zum Geschlecht zählt niemand mit.</param>
public sealed record Anteilsstand(string Wer, int Noetig, int Gewaehlt)
{
    public bool Erreicht => Gewaehlt >= Noetig;
}

/// <param name="Id">Abstimmung.</param>
/// <param name="Text">Wortlaut.</param>
/// <param name="Verfahren">Verfahren.</param>
/// <param name="Mehrheit">Nötige Mehrheit.</param>
/// <param name="Sitze">Nur bei Wahlen.</param>
/// <param name="Rolle">Amt.</param>
/// <param name="EinheitId">Einheit des Amts.</param>
/// <param name="Offen">Läuft noch.</param>
/// <param name="Stimmen">Stimmen im Saal, nach dem Ende die zu diesem Zeitpunkt.</param>
/// <param name="Abgegeben">Am Handy abgegebene Stimmen; 0, wenn die Stimmzettel nach der Frist gelöscht sind.</param>
/// <param name="Optionen">Antworten.</param>
/// <param name="Ergebnis">Nach dem Ende.</param>
/// <param name="BeendetAm">Ende.</param>
/// <param name="MeineStimmen">Für wen die angemeldete Person abstimmen kann, selbst und mit Vollmacht. Ob es geschehen ist, weiß nur ihr Handy.</param>
/// <param name="Urne">Nur am Handy, bis die Stimmzettel nach der Frist gelöscht sind.</param>
/// <param name="OhneStimme">Stimmen nicht mit, weil es um sie selbst geht.</param>
/// <param name="Anteile">Nach einer Wahl: Mindestanteile aus der Satzung, nur für die Leitung.</param>
public sealed record Abstimmungsansicht(Guid Id, string Text, Abstimmungsverfahren Verfahren, Mehrheit Mehrheit, int? Sitze, Rolle? Rolle, Guid? EinheitId, bool Offen, int Stimmen, int Abgegeben,
    IReadOnlyList<Optionszeile> Optionen, Abstimmungsergebnis? Ergebnis, DateTimeOffset? BeendetAm, IReadOnlyList<Personenwahl> MeineStimmen, Urnenansicht? Urne,
    IReadOnlyList<Personenwahl> OhneStimme, IReadOnlyList<Anteilsstand> Anteile)
{
    /// <summary>Auf dem Stimmzettel stehen Listen, je Stimme ein Kreuz.</summary>
    public bool Listenwahl => Optionen.Any(o => o.Art == Optionsart.Liste);

    /// <summary>Mehrere Bewerbungen um weniger Sitze: Auf dem Stimmzettel stehen Namen statt Ja und Nein.</summary>
    public bool Auswahl => Sitze is { } s && !Listenwahl && !Abstimmungsregeln.Blockwahl(Optionen.Count(o => o.Art == Optionsart.Person), s);
}

/// <param name="Id">Urne; Adresse für die Stimmen.</param>
/// <param name="Schluessel">Öffentlicher Schlüssel.</param>
/// <param name="Ausgegeben">Ausgegebene Stimmzettel.</param>
/// <param name="Fuer">Personen aus <see cref="Abstimmungsansicht.MeineStimmen"/>, deren Stimmzettel schon ausgegeben ist.</param>
/// <param name="Pruefbar">Beendet, und die angemeldete Person darf die Prüfcodes sehen.</param>
public sealed record Urnenansicht(Guid Id, byte[] Schluessel, int Ausgegeben, IReadOnlyCollection<Guid> Fuer, bool Pruefbar);

/// <param name="Unterschriften">Stimmen mit gültiger Unterschrift und eigener Nummer.</param>
/// <param name="Stand">Was in der Urne liegt.</param>
/// <param name="Abweichungen">Was nicht passt; leer = Ergebnis bestätigt.</param>
public sealed record Nachzaehlung(int Unterschriften, Urnenstand Stand, IReadOnlyList<string> Abweichungen);

/// <summary>Wer das Amt heute hat; zum Beenden beim Eintragen der Gewählten.</summary>
public sealed record Amtsinhaber(Guid PersonId, string Name, DateOnly Seit);

public sealed partial class SitzungsDienst
{
    private static string Sperre(Guid abstimmungId) => $"Abstimmung {abstimmungId}";

    private async Task<ILookup<Guid, Abstimmungsansicht>> AbstimmungenAsync(List<Guid> punkte, Geladen g, Saal saal, List<Versammlungsteilnahme> da, Guid ich, CancellationToken abbruch)
    {
        var alle = await db.Q<Abstimmung>().AsNoTracking().Include(a => a.GeschlossenDurch).Where(a => punkte.Contains(a.TagesordnungspunktId) && a.BeendetDurchId == null).OrderBy(a => a.Id).ToListAsync(abbruch);
        var ids = alle.Select(a => a.Id).ToList();
        var optionen = (await db.Q<Abstimmungsoption>().AsNoTracking().Where(o => ids.Contains(o.AbstimmungId)).OrderBy(o => o.Reihenfolge).ToListAsync(abbruch)).ToLookup(o => o.AbstimmungId);
        var urnen = await db.Q<Stimmurne>().AsNoTracking().Where(u => u.AbstimmungId != null && ids.Contains(u.AbstimmungId.Value)).ToDictionaryAsync(u => u.AbstimmungId!.Value, abbruch);
        var urnenIds = urnen.Values.Select(u => u.Id).ToList();
        var vermerke = (await db.Q<Stimmvermerk>().AsNoTracking().Where(v => urnenIds.Contains(v.StimmurneId)).Select(v => new { v.StimmurneId, v.PersonId }).ToListAsync(abbruch)).ToLookup(v => v.StimmurneId, v => v.PersonId);
        var abgegeben = await db.Q<Stimmnachweis>().Where(n => urnenIds.Contains(n.StimmurneId)).GroupBy(n => n.StimmurneId).Select(x => new { x.Key, Zahl = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Zahl, abbruch);
        var meine = da.Where(t => (t.BevollmaechtigtePersonId ?? t.PersonId) == ich && saal.Stimmrecht(t.PersonId)).Select(t => t.PersonId).ToList();
        var ohne = await OhneStimmeAsync(ids, abbruch);
        var geschlecht = saal.Regeln[Satzungsregelart.MindestanteilFrauen].Wert + saal.Regeln[Satzungsregelart.MindestanteilMaenner].Wert == 0 || !g.Leiten.Erlaubt ? []
            : await GeschlechterAsync(optionen.SelectMany(o => o).Select(o => o.PersonId).OfType<Guid>().Distinct().ToList(), g.Rahmen.Datum, abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, optionen.SelectMany(o => o).Select(o => o.PersonId).OfType<Guid>().Concat(meine).Concat(ohne.SelectMany(x => x)).Distinct().ToList(), abbruch);
        var warDa = saal.Teilnahmen.Any(t => (t.BevollmaechtigtePersonId ?? t.PersonId) == ich);
        return alle.ToLookup(a => a.TagesordnungspunktId, a =>
        {
            var o = optionen[a.Id].ToList();
            var urne = urnen.GetValueOrDefault(a.Id);
            var ergebnis = a.GeschlossenDurchId is null ? null : Auswerten(a, o, saal.Regeln);
            var betroffen = ohne[a.Id].ToList();
            var fuer = da.Where(t => meine.Contains(t.PersonId) && Saal.Stimmt(t, betroffen)).Select(t => t.PersonId).ToList();
            return new Abstimmungsansicht(a.Id, a.Text, a.Verfahren, a.Mehrheit, a.Sitze, a.Rolle, a.EinheitId, ergebnis is null, saal.Stimmen(a.GeschlossenDurch?.Zeitpunkt, betroffen), urne is null ? 0 : abgegeben.GetValueOrDefault(urne.Id),
                o.Select(x => new Optionszeile(x.Id, x.Art, x.PersonId is { } p ? namen.GetValueOrDefault(p, "?") : x.Listenname ?? Anzeige.Text(x.Art), Waehlbar(a, o, x), x.Stimmen, ergebnis?.Gewaehlt.Contains(x.Id) ?? false, x.Angenommen, x.ListeId)).ToList(),
                ergebnis, a.GeschlossenDurch?.Zeitpunkt,
                ergebnis is not null || a.Verfahren != Abstimmungsverfahren.Elektronisch || g.V.GeschlossenDurchId is not null ? []
                    : fuer.Select(p => new Personenwahl(p, namen.GetValueOrDefault(p, "?"))).ToList(),
                urne is null ? null : new(urne.Id, urne.OeffentlicherSchluessel, vermerke[urne.Id].Count(), vermerke[urne.Id].Intersect(meine).ToList(), ergebnis is not null && (g.Leiten.Erlaubt || warDa)),
                betroffen.Select(p => new Personenwahl(p, namen.GetValueOrDefault(p, "?"))).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList(),
                geschlecht.Count == 0 || a.Sitze is not { } sitze || ergebnis is not { Gewaehlt.Count: > 0 } ? [] : new (string Wer, Geschlecht Wert, Satzungsregelart Regel)[]
                    {
                        ("Frauen", Geschlecht.Weiblich, Satzungsregelart.MindestanteilFrauen), ("Männer", Geschlecht.Maennlich, Satzungsregelart.MindestanteilMaenner),
                    }.Select(x => new Anteilsstand(x.Wer, Abstimmungsregeln.NoetigeSitze(sitze, saal.Regeln[x.Regel].Wert),
                        o.Count(y => ergebnis.Gewaehlt.Contains(y.Id) && geschlecht.GetValueOrDefault(y.PersonId!.Value, Geschlecht.OhneAngabe) == x.Wert))).Where(x => x.Noetig > 0).ToList());
        });
    }

    private async Task<ILookup<Guid, Guid>> OhneStimmeAsync(IReadOnlyCollection<Guid> abstimmungen, CancellationToken abbruch) =>
        (await db.Q<Stimmausschluss>().Where(x => abstimmungen.Contains(x.AbstimmungId)).Select(x => new { x.AbstimmungId, x.PersonId }).ToListAsync(abbruch)).ToLookup(x => x.AbstimmungId, x => x.PersonId);

    private Task<Dictionary<Guid, Geschlecht>> GeschlechterAsync(IReadOnlyCollection<Guid> personen, DateOnly tag, CancellationToken abbruch) =>
        db.Gueltig<Personenkern>(tag).Where(k => personen.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => k.Geschlecht, abbruch);

    /// <summary>
    /// Wen die Entlastung betrifft: Vorstand und Kasse seit Beginn des Vorjahres, in einer Abteilung ihre Leitung (⚑ prüfen: Satzung). Ein Vorschlag, die Leitung entscheidet.
    /// </summary>
    public async Task<IReadOnlyList<Personenwahl>> EntlastbareAsync(Guid id, CancellationToken abbruch = default) => await EntlastbareAsync(await ZumLeitenAsync(id, abbruch), abbruch);

    private async Task<List<Personenwahl>> EntlastbareAsync(Geladen g, CancellationToken abbruch)
    {
        var (seit, bis) = (new DateOnly(g.Rahmen.Datum.Year - 1, 1, 1), g.Rahmen.Datum);
        var einheiten = await db.Gueltig<Einheitsangaben>(bis).ToListAsync(abbruch);
        var verein = einheiten.Single(e => e.EinheitId == g.Rahmen.EinheitId).Art == Einheitsart.Verein;
        var ziele = verein ? einheiten.Where(e => e.Art is Einheitsart.Verein or Einheitsart.Gremium).Select(e => e.EinheitId).ToList() : [g.Rahmen.EinheitId];
        Rolle[] rollen = verein ? [Rolle.Vorstand, Rolle.Kassenwart] : [Rolle.Vorstand, Rolle.Abteilungsleitung, Rolle.Kassenwart];
        var personen = await db.Q<Funktion>().Where(f => f.ErsetztDurchId == null && ziele.Contains(f.EinheitId) && rollen.Contains(f.Rolle) && f.GueltigVon <= bis && (f.GueltigBis == null || f.GueltigBis > seit))
            .Select(f => f.PersonId).Distinct().ToListAsync(abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch)).Select(n => new Personenwahl(n.Key, n.Value)).OrderBy(n => n.Name, StringComparer.CurrentCulture).ToList();
    }

    public async Task<NaechsteSchritte> AbstimmungEroeffnenAsync(Guid punktId, Abstimmungsentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var punkt = await db.Q<Tagesordnungspunkt>().Where(p => p.Id == punktId && p.BeendetDurchId == null && p.Stand != Punktstand.Vertagt).Select(p => new { p.VersammlungId, p.Art }).FirstOrDefaultAsync(abbruch)
                    ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Punkt gibt es nicht oder er ist vertagt.");
        var versammlung = punkt.VersammlungId;
        if (punkt.Art == Punktart.Aufstellung && e.Verfahren != Abstimmungsverfahren.Papier)
        {
            throw new FachlicherFehler("NUR_AUF_PAPIER", "Wer für eine öffentliche Wahl aufgestellt wird, wird geheim mit Stimmzetteln aus Papier gewählt.", "Verfahren „Stimmzettel aus Papier“ wählen");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre(versammlung), abbruch);
        var g = await LaufendAsync(versammlung, abbruch);
        var saal = await SaalAsync(g, abbruch);
        var noetig = saal.Regeln.NoetigeStimmen(saal.Stimmberechtigte);
        if (saal.Stimmen() < noetig)
        {
            throw new FachlicherFehler("NICHT_BESCHLUSSFAEHIG", $"Die Versammlung ist nicht beschlussfähig: {saal.Stimmen()} von {noetig} nötigen Stimmen sind da.", "Anwesende anmelden oder den Punkt vertagen");
        }

        // Vor jedem Stimmzettel: Wer betroffen ist, steht mit der Eröffnung fest (§ 34 BGB)
        List<Guid> ohne = [.. (e.OhneStimme ?? []).Distinct()];
        if (punkt.Art == Punktart.Entlastung && ohne.Count == 0)
        {
            throw new FachlicherFehler("ENTLASTETE_FEHLEN", "Bitte ankreuzen, wer entlastet wird. Diese Personen stimmen nicht mit ab (§ 34 BGB).");
        }

        if (ohne.Count > 0 && (e.Sitze is not null || (await EntlastbareAsync(g, abbruch)).Select(p => p.PersonId).Concat(saal.Mitglieder.Keys).ToHashSet() is var bekannt && ohne.Any(p => !bekannt.Contains(p))))
        {
            throw new FachlicherFehler("AUSSCHLUSS_UNGUELTIG", e.Sitze is null ? "Vom Abstimmen ausnehmen lassen sich nur Mitglieder dieser Versammlung und wer entlastet wird." : "Bei einer Wahl stimmen auch alle mit, die sich bewerben.");
        }

        var stimmen = saal.Stimmen(ohne: ohne);
        if (stimmen == 0)
        {
            throw new FachlicherFehler("NIEMAND_STIMMT", "Von den Anwesenden darf hier niemand abstimmen: Alle sind selbst betroffen.", "Weitere Stimmberechtigte anmelden oder den Punkt vertagen");
        }

        if (e.Verfahren == Abstimmungsverfahren.Elektronisch && stimmen < Umfrageregeln.MindestensAnonym)
        {
            throw new FachlicherFehler("ZU_WENIGE_STIMMEN", $"Geheim am Handy geht erst ab {Umfrageregeln.MindestensAnonym} Stimmen, jetzt sind {stimmen} da. Sonst verrät schon das Ergebnis, wer wie gestimmt hat.", "Mit Stimmzetteln aus Papier abstimmen");
        }

        if (await (from a in db.Q<Abstimmung>()
                   join p in db.Q<Tagesordnungspunkt>() on a.TagesordnungspunktId equals p.Id
                   where p.VersammlungId == versammlung && a.BeendetDurchId == null && a.GeschlossenDurchId == null
                   select a).AnyAsync(abbruch))
        {
            throw new FachlicherFehler("ABSTIMMUNG_LAEUFT", "Es läuft schon eine Abstimmung. Bitte zuerst beenden.");
        }

        await EntwurfPruefenAsync(e, g, saal.Regeln, abbruch);
        var vorgang = db.NeuerVorgang(e.Sitze is null ? "Abstimmung eröffnet" : "Wahl eröffnet", ausfuehrung, zeit);
        var neu = new Abstimmung { TagesordnungspunktId = punktId, Text = e.Text.Trim(), Verfahren = e.Verfahren, Mehrheit = e.Mehrheit, Sitze = e.Sitze, Rolle = e.Rolle, EinheitId = e.EinheitId };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        foreach (var p in ohne)
        {
            var x = new Stimmausschluss { AbstimmungId = neu.Id, PersonId = p };
            x.Durch(vorgang);
            db.Add(x);
        }

        var listen = (e.Listen ?? []).Select(l => (Liste: new Abstimmungsoption { Art = Optionsart.Liste, Listenname = l.Name.Trim() }, l.Personen)).ToList();
        var jaNein = listen.Count == 0 && (e.Sitze is not { } s || Abstimmungsregeln.Blockwahl(e.Bewerbungen.Count, s));
        var optionen = listen.SelectMany(l => l.Personen.Select(p => new Abstimmungsoption { Art = Optionsart.Person, PersonId = p, ListeId = l.Liste.Id }).Prepend(l.Liste))
            .Concat(e.Bewerbungen.Select(p => new Abstimmungsoption { Art = Optionsart.Person, PersonId = p }))
            .Concat((jaNein ? [Optionsart.Ja, Optionsart.Nein, Optionsart.Enthaltung] : new[] { Optionsart.Enthaltung }).Select(a => new Abstimmungsoption { Art = a })).ToList();
        foreach (var (o, i) in optionen.Select((o, i) => (o, i)))
        {
            (o.AbstimmungId, o.Reihenfolge) = (neu.Id, i + 1);
            o.AngelegtVon(vorgang);
            db.Add(o);
        }

        if (e.Verfahren == Abstimmungsverfahren.Elektronisch)
        {
            wahlurne.Aufstellen(vorgang, abstimmung: neu.Id);
        }

        var schritte = await FertigAsync(versammlung, e.Verfahren == Abstimmungsverfahren.Elektronisch ? "Die Abstimmung läuft auf den Handys der Anwesenden." : "Die Abstimmung läuft. Bitte zählen und das Ergebnis eintragen.", abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(versammlung);
        return schritte;
    }

    private async Task EntwurfPruefenAsync(Abstimmungsentwurf e, Geladen g, Satzungsregeln regeln, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(e.Text) || e.Text.Length > 4000 || !Enum.IsDefined(e.Verfahren) || !Enum.IsDefined(e.Mehrheit))
        {
            throw new FachlicherFehler("WORTLAUT_FEHLT", "Bitte den Wortlaut angeben, über den abgestimmt wird (höchstens 4000 Zeichen).");
        }

        if (e.Sitze is null)
        {
            if (e.Bewerbungen.Count > 0 || e.Listen is { Count: > 0 } || e.Rolle is not null || e.EinheitId is not null)
            {
                throw new FachlicherFehler("KEINE_WAHL", "Personen und Ämter gehören nur zu einer Wahl.");
            }

            return;
        }

        if (e.Listen is { Count: > 0 } listen)
        {
            if (!regeln.Ja(Satzungsregelart.Listenwahl))
            {
                throw new FachlicherFehler("KEINE_LISTENWAHL", "Eine Listenwahl braucht eine Regel in der Satzung.", "Vorstand trägt die Regel ein", new("Regeln aus der Satzung", "verwaltung/satzungsregeln"));
            }

            if (listen.Count is < 2 or > 20 || e.Bewerbungen.Count > 0 || listen.Any(l => string.IsNullOrWhiteSpace(l.Name) || l.Name.Length > 100 || l.Personen.Count == 0)
                || listen.Select(l => l.Name.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase).Count() != listen.Count)
            {
                throw new FachlicherFehler("LISTEN_UNVOLLSTAENDIG", "Eine Listenwahl braucht mindestens zwei Listen mit verschiedenen Namen und je mindestens einer Person.");
            }
        }

        var bewerbungen = e.Listen is { Count: > 0 } l2 ? l2.SelectMany(l => l.Personen).ToList() : e.Bewerbungen;
        if (e.Sitze is < 1 or > 50 || bewerbungen.Count is 0 or > 100 || bewerbungen.Distinct().Count() != bewerbungen.Count
            || await db.Gueltig<Mitgliedschaft>(g.Rahmen.Datum).Where(m => bewerbungen.Contains(m.PersonId)).Select(m => m.PersonId).Distinct().CountAsync(abbruch) != bewerbungen.Count)
        {
            throw new FachlicherFehler("BEWERBUNG_FEHLT", "Bitte die Zahl der Sitze und mindestens ein Mitglied angeben, das sich bewirbt, jede Person nur einmal.");
        }

        if ((e.Rolle is null) != (e.EinheitId is null) || (e.Rolle is { } r && !(await AemterAsync(g, abbruch)).Any(a => a.Rolle == r && a.EinheitId == e.EinheitId)))
        {
            throw new FachlicherFehler("AMT_UNGUELTIG", "Dieses Amt kann diese Versammlung nicht besetzen.");
        }
    }

    /// <summary>Ämter, die diese Versammlung besetzen kann: eine Abteilung nur ihre eigenen, damit niemand sich weitere Rechte wählt.</summary>
    public async Task<IReadOnlyList<(Rolle Rolle, Guid EinheitId, string Name)>> AemterAsync(Guid id, CancellationToken abbruch = default) => await AemterAsync(await ZumLeitenAsync(id, abbruch), abbruch);

    private async Task<List<(Rolle Rolle, Guid EinheitId, string Name)>> AemterAsync(Geladen g, CancellationToken abbruch)
    {
        var einheiten = await db.Gueltig<Einheitsangaben>(g.Rahmen.Datum).ToListAsync(abbruch);
        var tagt = einheiten.Single(e => e.EinheitId == g.Rahmen.EinheitId);
        var rollen = Wahlregeln.Waehlbar(tagt.Art);
        var ziele = tagt.Art == Einheitsart.Verein ? einheiten.Where(e => e.Art is Einheitsart.Verein or Einheitsart.Gremium).OrderBy(e => e.Art) : einheiten.Where(e => e.EinheitId == tagt.EinheitId);
        return ziele.SelectMany(z => rollen.Select(r => (r, z.EinheitId, $"{Anzeige.Text(r)} ({z.Name})"))).ToList();
    }

    /// <summary>Personen, die sich bewerben können: Mitglieder der tagenden Einheit, beim Vorstand alle Mitglieder des Vereins.</summary>
    public async Task<IReadOnlyList<Personenwahl>> BewerbbareAsync(Guid id, CancellationToken abbruch = default)
    {
        var g = await ZumLeitenAsync(id, abbruch);
        var gremium = await db.Gueltig<Einheitsangaben>(g.Rahmen.Datum).AnyAsync(e => e.EinheitId == g.Rahmen.EinheitId && e.Art == Einheitsart.Gremium, abbruch);
        var ids = await db.Gueltig<Mitgliedschaft>(g.Rahmen.Datum).Where(m => gremium || m.EinheitId == g.Rahmen.EinheitId).Select(m => m.PersonId).Distinct().ToListAsync(abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, ids, abbruch)).Select(n => new Personenwahl(n.Key, n.Value)).OrderBy(n => n.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>
    /// Gibt den Stimmzettel für die geheime Abstimmung aus (FA-1202, WK-1121): unterschreibt die verdeckte Nummer des Handys. Die Stimme selbst kommt später ohne
    /// Anmeldung an <see cref="StimmabgabeDienst"/>. Kein Vorgang, kein Zeitpunkt.
    /// </summary>
    /// <param name="abstimmungId">Abstimmung.</param>
    /// <param name="fuerPersonId">Die eigene Person oder ein Mitglied, das eine Vollmacht gegeben hat.</param>
    /// <param name="verdeckt">Verdeckte Nummer.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<byte[]> StimmzettelAusgebenAsync(Guid abstimmungId, Guid fuerPersonId, byte[] verdeckt, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre(abstimmungId), abbruch);
        var (a, _, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
        var g = await LadenAsync(versammlung, abbruch);
        if (a.GeschlossenDurchId is not null || a.Verfahren != Abstimmungsverfahren.Elektronisch)
        {
            throw new FachlicherFehler("ABSTIMMUNG_BEENDET", "Diese Abstimmung ist beendet oder läuft nicht am Handy.");
        }

        var saal = await SaalAsync(g, abbruch);
        if (!saal.Stimmrecht(fuerPersonId) || !saal.Teilnahmen.Any(t => t.BeendetDurchId is null && t.PersonId == fuerPersonId && (t.BevollmaechtigtePersonId ?? t.PersonId) == ausfuehrung.PersonId))
        {
            throw new FachlicherFehler("KEIN_STIMMRECHT", "Abstimmen können nur angemeldete Stimmberechtigte.", "Versammlungsleitung");
        }

        var betroffen = (await OhneStimmeAsync([abstimmungId], abbruch))[abstimmungId].ToList();
        if (saal.Teilnahmen.Any(t => t.BeendetDurchId is null && t.PersonId == fuerPersonId && !Saal.Stimmt(t, betroffen)))
        {
            throw new FachlicherFehler("STIMMVERBOT", "Wer selbst betroffen ist, stimmt hier nicht mit, auch nicht mit Vollmacht für andere (§ 34 BGB).");
        }

        // Kein Ereignis: Wie viele abgestimmt haben, fragt nur die Seite der Leitung nach.
        var unterschrift = await wahlurne.AusgebenAsync(await UrneAsync(abstimmungId, abbruch), fuerPersonId, verdeckt, abbruch);
        await transaktion.CommitAsync(abbruch);
        return unterschrift;
    }

    /// <summary>Prüft einen Stimmzettel und liefert seine Kreuze; ohne Person, für <see cref="StimmabgabeDienst"/>.</summary>
    internal static async Task<IReadOnlyList<Stimmkreuz>> KreuzeAsync(Datenbank db, Guid abstimmungId, IReadOnlyCollection<Guid> optionen, CancellationToken abbruch)
    {
        var a = await db.Q<Abstimmung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == abstimmungId && x.BeendetDurchId == null && x.GeschlossenDurchId == null, abbruch) ?? throw Wahlurne.Beendet();
        var alle = await db.Q<Abstimmungsoption>().AsNoTracking().Where(o => o.AbstimmungId == abstimmungId).ToListAsync(abbruch);
        var gewaehlt = alle.Where(o => optionen.Contains(o.Id)).ToList();
        var personen = gewaehlt.Count(o => o.Art == Optionsart.Person);
        if (gewaehlt.Count != optionen.Count || gewaehlt.Count == 0 || gewaehlt.Any(o => !Waehlbar(a, alle, o)) || (personen > 0 ? personen != gewaehlt.Count || personen > a.Sitze : gewaehlt.Count != 1))
        {
            throw new FachlicherFehler("STIMMZETTEL_UNGUELTIG", a.Sitze > 1 && alle.Any(o => Waehlbar(a, alle, o) && o.Art == Optionsart.Person) ? $"Bitte höchstens {a.Sitze} Personen ankreuzen oder sich enthalten." : "Bitte genau eine Antwort ankreuzen.");
        }

        return [.. gewaehlt.Select(o => new Stimmkreuz { AbstimmungsoptionId = o.Id })];
    }

    private Task<Guid> UrneAsync(Guid abstimmungId, CancellationToken abbruch) => db.Q<Stimmurne>().Where(u => u.AbstimmungId == abstimmungId).Select(u => u.Id).SingleAsync(abbruch);

    // ---- Nachprüfen ----

    private async Task<(Abstimmung A, List<Abstimmungsoption> Optionen, Stimmurne Urne, Geladen G)> AusgezaehltAsync(Guid abstimmungId, CancellationToken abbruch)
    {
        var (a, alle, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
        var g = await LadenAsync(versammlung, abbruch);
        var urne = a.GeschlossenDurchId is null ? null : await db.Q<Stimmurne>().AsNoTracking().FirstOrDefaultAsync(u => u.AbstimmungId == abstimmungId, abbruch);
        return (a, alle, urne ?? throw new FachlicherFehler("KEINE_STIMMZETTEL", "Nachprüfen geht nach dem Ende einer geheimen Abstimmung am Handy, bis die Stimmzettel nach der Frist im Vereinsprofil gelöscht sind."), g);
    }

    /// <summary>Prüfcodes aller gezählten Stimmen, ohne die Stimme; für alle, die da oder vertreten waren, und die Leitung.</summary>
    public async Task<IReadOnlyList<string>> PruefcodesAsync(Guid abstimmungId, CancellationToken abbruch = default)
    {
        var (_, _, urne, g) = await AusgezaehltAsync(abstimmungId, abbruch);
        var ich = ausfuehrung.PersonId;
        if (!g.Leiten.Erlaubt && !await db.Q<Versammlungsteilnahme>().AnyAsync(t => t.VersammlungId == g.V.Id && (t.BevollmaechtigtePersonId ?? t.PersonId) == ich, abbruch))
        {
            throw new FachlicherFehler("NICHT_DABEI", "Die Prüfcodes sehen nur, wer an der Versammlung teilgenommen hat, und die Leitung.");
        }

        return [.. (await db.Q<Stimmnachweis>().Where(n => n.StimmurneId == urne.Id).Select(n => n.Nummer).ToListAsync(abbruch)).Select(CorePerfect.Stimmgeheimnis.Pruefcode.Aus).Order(StringComparer.Ordinal)];
    }

    /// <summary>Zählt die aufbewahrten Stimmzettel neu und prüft jede Unterschrift; ändert nichts.</summary>
    public async Task<Nachzaehlung> NachzaehlenAsync(Guid abstimmungId, CancellationToken abbruch = default)
    {
        var (a, alle, urne, g) = await AusgezaehltAsync(abstimmungId, abbruch);
        g.Leiten.Sicherstellen();
        var stand = await wahlurne.StandAsync(urne.Id, abbruch);
        var gueltig = (await db.Q<Stimmnachweis>().AsNoTracking().Where(n => n.StimmurneId == urne.Id).ToListAsync(abbruch))
            .Count(n => CorePerfect.Stimmgeheimnis.VerdeckteUnterschrift.Gueltig(urne.OeffentlicherSchluessel, n.Nummer, n.Unterschrift));
        var zettel = await db.Q<Stimmzettel>().CountAsync(z => z.StimmurneId == urne.Id, abbruch);
        List<string> abweichungen = [];
        if (gueltig != stand.Abgegeben)
        {
            abweichungen.Add($"{stand.Abgegeben - gueltig} Stimmen haben keine gültige Unterschrift.");
        }

        if (zettel != stand.Abgegeben)
        {
            abweichungen.Add($"Es gibt {zettel} Stimmzettel, aber {stand.Abgegeben} Nummern.");
        }

        if (stand.Abgegeben > stand.Ausgegeben)
        {
            abweichungen.Add($"Es gibt {stand.Abgegeben} Stimmen, aber nur {stand.Ausgegeben} ausgegebene Stimmzettel.");
        }

        abweichungen.AddRange(alle.Where(o => Waehlbar(a, alle, o) && stand.JeAntwort.GetValueOrDefault(o.Id) != o.Stimmen)
            .Select(o => $"Antwort {o.Reihenfolge}: eingetragen {o.Stimmen}, nachgezählt {stand.JeAntwort.GetValueOrDefault(o.Id)}."));
        return new(gueltig, stand, abweichungen);
    }

    /// <summary>
    /// Alles zum Nachzählen auf einem anderen Rechner (werkzeuge/stimmen-nachzaehlen.mjs): Schlüssel, Nummern mit Unterschrift und, davon getrennt, die Stimmzettel.
    /// </summary>
    public async Task<(string Name, byte[] Inhalt)> StimmenDateiAsync(Guid abstimmungId, CancellationToken abbruch = default)
    {
        var (a, alle, urne, g) = await AusgezaehltAsync(abstimmungId, abbruch);
        g.Leiten.Sicherstellen();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, alle.Select(o => o.PersonId).OfType<Guid>().ToList(), abbruch);
        var nachweise = await db.Q<Stimmnachweis>().AsNoTracking().Where(n => n.StimmurneId == urne.Id).OrderBy(n => n.Id).ToListAsync(abbruch);
        var zettel = await db.Q<Stimmzettel>().Where(z => z.StimmurneId == urne.Id).OrderBy(z => z.Id).Select(z => z.Id).ToListAsync(abbruch);
        var kreuze = (await wahlurne.Kreuze(urne.Id).AsNoTracking().ToListAsync(abbruch)).ToLookup(k => k.StimmzettelId, k => k.AbstimmungsoptionId!.Value);
        var inhalt = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            verfahren = "RSABSSA-SHA384-PSS-Deterministic (RFC 9474)",
            versammlung = g.Rahmen.Name, datum = g.Rahmen.Datum, abstimmung = a.Text, hoechstens = alle.Any(o => o.Art == Optionsart.Person && Waehlbar(a, alle, o)) ? a.Sitze : 1,
            schluessel = urne.OeffentlicherSchluessel, ausgegeben = await db.Q<Stimmvermerk>().CountAsync(v => v.StimmurneId == urne.Id, abbruch),
            antworten = alle.Where(o => Waehlbar(a, alle, o)).Select(o => new { id = o.Id, text = o.PersonId is { } p ? namen.GetValueOrDefault(p, "?") : o.Listenname ?? Anzeige.Text(o.Art), stimmen = o.Stimmen }),
            nachweise = nachweise.Select(n => new { nummer = n.Nummer, unterschrift = n.Unterschrift }), stimmzettel = zettel.Select(z => kreuze[z]),
        }, Dateiform);
        return ($"stimmzettel-{g.Rahmen.Datum:yyyy-MM-dd}-{a.Id.ToString("N")[^6..]}.json", inhalt);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Dateiform = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Löscht Stimmzettel, Nummern und Vermerke nach der Frist im Vereinsprofil; das Ergebnis bleibt.</summary>
    public async Task<int> AlteStimmzettelLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = (await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Stimmzettel;
        var grenze = zeit.GetUtcNow().AddDays(-frist);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var alte = await db.Q<Stimmurne>().Where(u => db.Q<Abstimmung>().Any(a => a.Id == u.AbstimmungId && a.GeschlossenDurch!.Zeitpunkt < grenze)).Select(u => u.Id).ToListAsync(abbruch);
        foreach (var urne in alte)
        {
            await wahlurne.LeerenAsync(urne, abbruch);
        }

        if (alte.Count > 0)
        {
            db.Add(Vorgang.Neu("Stimmzettel gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Ende", grund: alte.Count == 1 ? "1 Abstimmung" : $"{alte.Count} Abstimmungen"));
            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return alte.Count;
    }

    /// <summary>
    /// Beendet eine Abstimmung. Am Handy zählt das Programm, sonst trägt die Leitung die gezählten Stimmen ein. Kamen am Handy weniger als
    /// <see cref="Umfrageregeln.MindestensAnonym"/> Stimmen, gilt die Abstimmung nicht und niemand erfährt die Zahlen.
    /// </summary>
    public async Task<NaechsteSchritte> AbstimmungBeendenAsync(Guid abstimmungId, IReadOnlyDictionary<Guid, int> gezaehlt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(gezaehlt);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre(abstimmungId), abbruch);
        var (a, alle, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
        var g = await LaufendAsync(versammlung, abbruch);
        if (a.GeschlossenDurchId is not null)
        {
            throw new FachlicherFehler("ABSTIMMUNG_BEENDET", "Diese Abstimmung ist schon beendet.");
        }

        var saal = await SaalAsync(g, abbruch);
        var zahlen = gezaehlt;
        Vorgang NeuerVorgang() => db.NeuerVorgang(a.Sitze is null ? "Abstimmung beendet" : "Wahl beendet", ausfuehrung, zeit);
        Vorgang vorgang;
        if (a.Verfahren == Abstimmungsverfahren.Elektronisch)
        {
            var urne = await UrneAsync(abstimmungId, abbruch);
            var (ausgegeben, abgegeben) = await wahlurne.AnzahlAsync(urne, abbruch);
            var zuViele = abgegeben > ausgegeben;   // geht nur mit dem geheimen Schlüssel, also durch einen Eingriff am Server
            if (zuViele || abgegeben < Umfrageregeln.MindestensAnonym)
            {
                await wahlurne.LeerenAsync(urne, abbruch);
                a.BeendetVon(db.NeuerVorgang("Abstimmung verworfen", ausfuehrung, zeit, zuViele ? "mehr Stimmen als ausgegebene Stimmzettel" : $"weniger als {Umfrageregeln.MindestensAnonym} Stimmen am Handy"));
                await db.SaveChangesAsync(abbruch);
                await transaktion.CommitAsync(abbruch);
                ereignisse.Melden(versammlung);
                return NaechsteSchritte.Mit(zuViele ? "In der Urne liegen mehr Stimmen, als Stimmzettel ausgegeben wurden. Die Abstimmung gilt nicht. Bitte auf Papier wiederholen und den Server prüfen lassen."
                    : $"Es kamen weniger als {Umfrageregeln.MindestensAnonym} Stimmen. Die Zahlen bleiben geheim, die Abstimmung gilt nicht. Bitte mit Stimmzetteln aus Papier wiederholen.");
            }

            vorgang = NeuerVorgang();
            var stand = await wahlurne.AuszaehlenAsync(urne, vorgang, abbruch);
            zahlen = alle.Where(o => Waehlbar(a, alle, o)).ToDictionary(o => o.Id, o => stand.JeAntwort.GetValueOrDefault(o.Id));
        }
        else
        {
            ZahlenPruefen(a, alle, zahlen, saal.Stimmen(ohne: (await OhneStimmeAsync([a.Id], abbruch))[a.Id].ToList()));
            vorgang = NeuerVorgang();
        }

        Eintragen(alle, zahlen, vorgang);
        (a.GeschlossenDurch, a.GeschlossenDurchId) = (vorgang, vorgang.Id);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(versammlung);
        return NaechsteSchritte.Mit(Meldung(a, Auswerten(a, alle, saal.Regeln)));
    }

    /// <summary>Verzählt oder vertippt: 30 Minuten ohne Begründung, danach nur mit (FA-1206). Der alte Stand steht im Protokoll des Vorgangs.</summary>
    public async Task<NaechsteSchritte> ErgebnisBerichtigenAsync(Guid abstimmungId, IReadOnlyDictionary<Guid, int> gezaehlt, string? grund, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(gezaehlt);
        var (a, alle, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
        var g = await ZumLeitenAsync(versammlung, abbruch);
        if (a.GeschlossenDurch is not { } ende || a.Verfahren == Abstimmungsverfahren.Elektronisch || alle.Any(o => o.Angenommen is not null))
        {
            throw new FachlicherFehler("NICHT_BERICHTIGBAR", "Berichtigen lässt sich nur ein von Hand gezähltes Ergebnis, bei dem noch niemand die Wahl angenommen hat.");
        }

        if (await db.Q<Beschluss>().AnyAsync(b => b.AbstimmungId == abstimmungId, abbruch))
        {
            throw new FachlicherFehler("SCHON_BESCHLOSSEN", "Das Protokoll ist fertig und der Beschluss steht in der Sammlung. Ein Fehler darin braucht einen neuen Beschluss.", abhilfe: new("Beschlüsse", "beschluesse"));
        }

        if (zeit.GetUtcNow() - ende.Zeitpunkt > Abstimmungsregeln.KorrekturOhneGrund)
        {
            grund = VersammlungsDienst.Kurz(grund, "Das Ergebnis ist älter als 30 Minuten. Bitte sagen, warum Sie es berichtigen");
        }

        var saal = await SaalAsync(g, abbruch);
        ZahlenPruefen(a, alle, gezaehlt, saal.Stimmen(ende.Zeitpunkt, (await OhneStimmeAsync([a.Id], abbruch))[a.Id].ToList()));
        var vorher = string.Join(", ", alle.Where(o => o.Stimmen is not null).Select(o => $"{o.Reihenfolge}. {Anzeige.Text(o.Art)} {o.Stimmen}"));
        Eintragen(alle, gezaehlt, db.NeuerVorgang("Abstimmungsergebnis berichtigt", ausfuehrung, zeit, $"{VersammlungsDienst.Leer(grund) ?? "innerhalb von 30 Minuten"} (vorher: {vorher})"));
        await FertigAsync(versammlung, "", abbruch);
        return NaechsteSchritte.Mit($"Berichtigt. {Meldung(a, Auswerten(a, alle, saal.Regeln))}");
    }

    /// <summary>Verwirft eine Abstimmung, z. B. wegen eines Fehlers im Wortlaut; danach kann neu abgestimmt werden.</summary>
    public async Task<NaechsteSchritte> AbstimmungVerwerfenAsync(Guid abstimmungId, string? grund, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre(abstimmungId), abbruch);
        var (a, alle, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
        await LaufendAsync(versammlung, abbruch);
        if (alle.Any(o => o.Angenommen is not null))
        {
            throw new FachlicherFehler("SCHON_ANGENOMMEN", "Zu dieser Wahl ist schon eingetragen, wer sie annimmt.");
        }

        grund = VersammlungsDienst.Kurz(grund, "Bitte sagen, warum die Abstimmung nicht gilt");
        if (a.Verfahren == Abstimmungsverfahren.Elektronisch)
        {
            await wahlurne.LeerenAsync(await UrneAsync(abstimmungId, abbruch), abbruch);
        }

        a.BeendetVon(db.NeuerVorgang("Abstimmung verworfen", ausfuehrung, zeit, grund));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(versammlung);
        return NaechsteSchritte.Mit("Die Abstimmung gilt nicht. Sie können neu abstimmen lassen.");
    }

    /// <summary>Neue Wahl zwischen den Personen, um die es noch geht.</summary>
    public async Task<NaechsteSchritte> StichwahlAsync(Guid abstimmungId, CancellationToken abbruch = default)
    {
        var (a, alle, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
        var g = await LaufendAsync(versammlung, abbruch);
        var e = a.GeschlossenDurchId is null ? null : Auswerten(a, alle, (await SaalAsync(g, abbruch)).Regeln);
        return e is not { Stichwahl.Count: > 0 } ? throw new FachlicherFehler("KEINE_STICHWAHL", "Hier ist keine Stichwahl nötig.")
            : await AbstimmungEroeffnenAsync(a.TagesordnungspunktId, new(a.Text.StartsWith("Stichwahl: ", StringComparison.Ordinal) ? a.Text : $"Stichwahl: {a.Text}", a.Verfahren, a.Mehrheit, e.Offen,
                alle.Where(o => e.Stichwahl.Contains(o.Id)).Select(o => o.PersonId!.Value).ToList(), a.Rolle, a.EinheitId), abbruch);
    }

    public async Task<NaechsteSchritte> AnnahmeAsync(Guid optionId, bool angenommen, CancellationToken abbruch = default)
    {
        var abstimmung = await db.Q<Abstimmungsoption>().Where(o => o.Id == optionId).Select(o => (Guid?)o.AbstimmungId).FirstOrDefaultAsync(abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Bewerbung gibt es nicht.");
        var (a, alle, versammlung) = await AbstimmungAsync(abstimmung, abbruch);
        var g = await ZumLeitenAsync(versammlung, abbruch);
        if (a.GeschlossenDurchId is null || !Auswerten(a, alle, (await SaalAsync(g, abbruch)).Regeln).Gewaehlt.Contains(optionId))
        {
            throw new FachlicherFehler("NICHT_GEWAEHLT", "Diese Person ist nicht gewählt.");
        }

        var option = alle.Single(o => o.Id == optionId);
        option.Angenommen = angenommen;
        option.GeaendertVon(db.NeuerVorgang(angenommen ? "Wahl angenommen" : "Wahl abgelehnt", ausfuehrung, zeit));
        return await FertigAsync(versammlung, angenommen ? "Die Wahl ist angenommen." : "Die Wahl ist nicht angenommen. Der Platz bleibt frei, bis neu gewählt ist.", abbruch);
    }

    public async Task<IReadOnlyList<Amtsinhaber>> AmtsinhaberAsync(Guid abstimmungId, CancellationToken abbruch = default)
    {
        var (a, _, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
        await ZumLeitenAsync(versammlung, abbruch);
        var heute = await db.Gueltig<Funktion>(Heute).AsNoTracking().Where(f => f.Rolle == a.Rolle && f.EinheitId == a.EinheitId).ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, heute.Select(f => f.PersonId).ToList(), abbruch);
        return heute.Select(f => new Amtsinhaber(f.PersonId, namen.GetValueOrDefault(f.PersonId, "?"), f.GueltigVon)).ToList();
    }

    /// <summary>Trägt die Ämter der Gewählten ab einem Datum ein und beendet ausgewählte bisherige (UC-1205). Damit ändern sich auch Rechte im Programm.</summary>
    public async Task<NaechsteSchritte> AemterSetzenAsync(Guid abstimmungId, DateOnly ab, IReadOnlyCollection<Guid> ausscheidend, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(ausscheidend);
        var (a, alle, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
        var g = await LadenAsync(versammlung, abbruch);
        (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, g.Rahmen.EinheitId, abbruch)).Sicherstellen();
        var gewaehlt = alle.Where(o => o.Angenommen == true).Select(o => o.PersonId!.Value).ToList();
        if (a.Rolle is not { } rolle || a.EinheitId is not { } einheit || gewaehlt.Count == 0 || ab < g.Rahmen.Datum || ab > g.Rahmen.Datum.AddYears(1))
        {
            throw new FachlicherFehler("AMT_UNGUELTIG", "Ein Amt beginnt frühestens am Tag der Wahl und erst, wenn jemand die Wahl angenommen hat.");
        }

        var versionen = (await db.Q<Funktion>().Where(f => f.Rolle == rolle && f.EinheitId == einheit && f.ErsetztDurchId == null).ToListAsync(abbruch)).ToLookup(f => f.PersonId);
        var vorgang = db.NeuerVorgang("Amt nach Wahl eingetragen", ausfuehrung, zeit, $"{g.Rahmen.Name} am {g.Rahmen.Datum:dd.MM.yyyy}");
        foreach (var p in ausscheidend.Except(gewaehlt).Where(p => versionen[p].Any(f => f.GueltigBis is null || f.GueltigBis > ab)))
        {
            db.Anwenden(Zeitachse.Setzen(versionen[p], null, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        foreach (var p in gewaehlt.Where(p => !versionen[p].Any(f => f.GueltigVon <= ab && f.GueltigBis is null)))
        {
            db.Anwenden(Zeitachse.Setzen(versionen[p], new Funktion { PersonId = p, EinheitId = einheit, Rolle = rolle }, ab, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        return await FertigAsync(versammlung, $"Das Amt „{Anzeige.Text(rolle)}“ ist ab {ab:dd.MM.yyyy} eingetragen. Damit gelten auch die Rechte im Programm.", abbruch);
    }

    // ---- Hilfen ----

    private static bool Waehlbar(Abstimmung a, IReadOnlyCollection<Abstimmungsoption> alle, Abstimmungsoption o) =>
        o.Art != Optionsart.Person || (o.ListeId is null && !Abstimmungsregeln.Blockwahl(alle.Count(x => x.Art == Optionsart.Person), a.Sitze ?? 0));

    private static Abstimmungsergebnis Auswerten(Abstimmung a, IReadOnlyList<Abstimmungsoption> alle, Satzungsregeln regeln) =>
        Abstimmungsregeln.Auswerten(alle.Select(o => new Stimmenzahl(o.Id, o.Art, o.Stimmen ?? 0, o.ListeId)).ToList(), a.Mehrheit, a.Sitze, regeln.Ja(Satzungsregelart.RelativeMehrheitBeiWahlen));

    private static string Meldung(Abstimmung a, Abstimmungsergebnis e) =>
        a.Sitze is null ? e.Angenommen ? "Angenommen." : "Abgelehnt."
        : e.Stichwahl.Count > 0 ? "Die Wahl ist noch nicht entschieden, eine Stichwahl ist nötig."
        : e.Gewaehlt.Count > 0 ? "Die Wahl ist entschieden. Bitte fragen, ob die Gewählten annehmen." : "Niemand ist gewählt.";

    private static void ZahlenPruefen(Abstimmung a, List<Abstimmungsoption> alle, IReadOnlyDictionary<Guid, int> zahlen, int stimmen)
    {
        var waehlbar = alle.Where(o => Waehlbar(a, alle, o)).ToList();
        var jeStimme = waehlbar.Any(o => o.Art == Optionsart.Person) ? a.Sitze!.Value : 1;
        if (zahlen.Count != waehlbar.Count || waehlbar.Any(o => !zahlen.TryGetValue(o.Id, out var n) || n < 0 || n > stimmen) || zahlen.Values.Sum(n => (long)n) > (long)stimmen * jeStimme)
        {
            throw new FachlicherFehler("ZAEHLUNG_PASST_NICHT", $"Die Zahlen passen nicht: Im Saal sind {stimmen} Stimmen.", "Nachzählen oder Anwesende anmelden");
        }
    }

    private static void Eintragen(List<Abstimmungsoption> alle, IReadOnlyDictionary<Guid, int> zahlen, Vorgang vorgang)
    {
        foreach (var o in alle.Where(o => zahlen.ContainsKey(o.Id)))
        {
            o.Stimmen = zahlen[o.Id];
            o.GeaendertVon(vorgang);
        }
    }

    private async Task<(Abstimmung A, List<Abstimmungsoption> Optionen, Guid Versammlung)> AbstimmungAsync(Guid id, CancellationToken abbruch)
    {
        var a = await db.Q<Abstimmung>().Include(x => x.GeschlossenDurch).FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Abstimmung gibt es nicht mehr.");
        return (a, await db.Q<Abstimmungsoption>().Where(o => o.AbstimmungId == id).OrderBy(o => o.Reihenfolge).ToListAsync(abbruch),
            await db.Q<Tagesordnungspunkt>().Where(p => p.Id == a.TagesordnungspunktId).Select(p => p.VersammlungId).SingleAsync(abbruch));
    }
}
