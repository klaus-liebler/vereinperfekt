using Umfrageregeln = CorePerfect.Abstimmungen.Umfrageregeln;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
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
public sealed record Abstimmungsentwurf(string Text, Abstimmungsverfahren Verfahren, Mehrheit Mehrheit, int? Sitze, IReadOnlyList<Guid> Bewerbungen, Rolle? Rolle, Guid? EinheitId);

/// <param name="Id">Antwort.</param>
/// <param name="Art">Art.</param>
/// <param name="Name">„Ja“, „Nein“, „Enthaltung“ oder der Name.</param>
/// <param name="Waehlbar">Steht auf dem Stimmzettel; Personen einer Blockwahl nicht.</param>
/// <param name="Stimmen">Nach dem Ende.</param>
/// <param name="Gewaehlt">Gewählt.</param>
/// <param name="Angenommen">Wahl angenommen.</param>
public sealed record Optionszeile(Guid Id, Optionsart Art, string Name, bool Waehlbar, int? Stimmen, bool Gewaehlt, bool? Angenommen);

/// <param name="Id">Abstimmung.</param>
/// <param name="Text">Wortlaut.</param>
/// <param name="Verfahren">Verfahren.</param>
/// <param name="Mehrheit">Nötige Mehrheit.</param>
/// <param name="Sitze">Nur bei Wahlen.</param>
/// <param name="Rolle">Amt.</param>
/// <param name="EinheitId">Einheit des Amts.</param>
/// <param name="Offen">Läuft noch.</param>
/// <param name="Stimmen">Stimmen im Saal, nach dem Ende die zu diesem Zeitpunkt.</param>
/// <param name="Abgegeben">Am Handy abgegebene Stimmen.</param>
/// <param name="Optionen">Antworten.</param>
/// <param name="Ergebnis">Nach dem Ende.</param>
/// <param name="BeendetAm">Ende.</param>
/// <param name="MeineStimmen">Für wen die angemeldete Person jetzt noch abstimmen kann, selbst und mit Vollmacht.</param>
public sealed record Abstimmungsansicht(Guid Id, string Text, Abstimmungsverfahren Verfahren, Mehrheit Mehrheit, int? Sitze, Rolle? Rolle, Guid? EinheitId, bool Offen, int Stimmen, int Abgegeben,
    IReadOnlyList<Optionszeile> Optionen, Abstimmungsergebnis? Ergebnis, DateTimeOffset? BeendetAm, IReadOnlyList<Personenwahl> MeineStimmen)
{
    /// <summary>Mehrere Bewerbungen um weniger Sitze: Auf dem Stimmzettel stehen Namen statt Ja und Nein.</summary>
    public bool Auswahl => Sitze is { } s && !Abstimmungsregeln.Blockwahl(Optionen.Count(o => o.Art == Optionsart.Person), s);
}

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
        var vermerke = (await db.Q<Stimmvermerk>().AsNoTracking().Where(v => v.AbstimmungId != null && ids.Contains(v.AbstimmungId.Value)).ToListAsync(abbruch)).ToLookup(v => v.AbstimmungId!.Value, v => v.PersonId);
        var meine = da.Where(t => (t.BevollmaechtigtePersonId ?? t.PersonId) == ich && saal.Stimmrecht(t.PersonId)).Select(t => t.PersonId).ToList();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, optionen.SelectMany(o => o).Select(o => o.PersonId).OfType<Guid>().Concat(meine).Distinct().ToList(), abbruch);
        return alle.ToLookup(a => a.TagesordnungspunktId, a =>
        {
            var o = optionen[a.Id].ToList();
            var ergebnis = a.GeschlossenDurchId is null ? null : Auswerten(a, o, saal.Regeln);
            return new Abstimmungsansicht(a.Id, a.Text, a.Verfahren, a.Mehrheit, a.Sitze, a.Rolle, a.EinheitId, ergebnis is null, saal.Stimmen(a.GeschlossenDurch?.Zeitpunkt), vermerke[a.Id].Count(),
                o.Select(x => new Optionszeile(x.Id, x.Art, x.PersonId is { } p ? namen.GetValueOrDefault(p, "?") : Anzeige.Text(x.Art), Waehlbar(a, o, x), x.Stimmen, ergebnis?.Gewaehlt.Contains(x.Id) ?? false, x.Angenommen)).ToList(),
                ergebnis, a.GeschlossenDurch?.Zeitpunkt,
                ergebnis is not null || a.Verfahren != Abstimmungsverfahren.Elektronisch || g.V.GeschlossenDurchId is not null ? []
                    : meine.Except(vermerke[a.Id]).Select(p => new Personenwahl(p, namen.GetValueOrDefault(p, "?"))).ToList());
        });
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

        if (e.Verfahren == Abstimmungsverfahren.Elektronisch && saal.Stimmen() < Umfrageregeln.MindestensAnonym)
        {
            throw new FachlicherFehler("ZU_WENIGE_STIMMEN", $"Geheim am Handy geht erst ab {Umfrageregeln.MindestensAnonym} Stimmen, jetzt sind {saal.Stimmen()} da. Sonst verrät schon das Ergebnis, wer wie gestimmt hat.", "Mit Stimmzetteln aus Papier abstimmen");
        }

        if (await (from a in db.Q<Abstimmung>()
                   join p in db.Q<Tagesordnungspunkt>() on a.TagesordnungspunktId equals p.Id
                   where p.VersammlungId == versammlung && a.BeendetDurchId == null && a.GeschlossenDurchId == null
                   select a).AnyAsync(abbruch))
        {
            throw new FachlicherFehler("ABSTIMMUNG_LAEUFT", "Es läuft schon eine Abstimmung. Bitte zuerst beenden.");
        }

        await EntwurfPruefenAsync(e, g, abbruch);
        var vorgang = db.NeuerVorgang(e.Sitze is null ? "Abstimmung eröffnet" : "Wahl eröffnet", ausfuehrung, zeit);
        var neu = new Abstimmung { TagesordnungspunktId = punktId, Text = e.Text.Trim(), Verfahren = e.Verfahren, Mehrheit = e.Mehrheit, Sitze = e.Sitze, Rolle = e.Rolle, EinheitId = e.EinheitId };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        var jaNein = e.Sitze is not { } s || Abstimmungsregeln.Blockwahl(e.Bewerbungen.Count, s);
        var optionen = e.Bewerbungen.Select(p => new Abstimmungsoption { Art = Optionsart.Person, PersonId = p })
            .Concat((jaNein ? [Optionsart.Ja, Optionsart.Nein, Optionsart.Enthaltung] : new[] { Optionsart.Enthaltung }).Select(a => new Abstimmungsoption { Art = a })).ToList();
        foreach (var (o, i) in optionen.Select((o, i) => (o, i)))
        {
            (o.AbstimmungId, o.Reihenfolge) = (neu.Id, i + 1);
            o.AngelegtVon(vorgang);
            db.Add(o);
        }

        var schritte = await FertigAsync(versammlung, e.Verfahren == Abstimmungsverfahren.Elektronisch ? "Die Abstimmung läuft auf den Handys der Anwesenden." : "Die Abstimmung läuft. Bitte zählen und das Ergebnis eintragen.", abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(versammlung);
        return schritte;
    }

    private async Task EntwurfPruefenAsync(Abstimmungsentwurf e, Geladen g, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(e.Text) || e.Text.Length > 4000 || !Enum.IsDefined(e.Verfahren) || !Enum.IsDefined(e.Mehrheit))
        {
            throw new FachlicherFehler("WORTLAUT_FEHLT", "Bitte den Wortlaut angeben, über den abgestimmt wird (höchstens 4000 Zeichen).");
        }

        if (e.Sitze is null)
        {
            if (e.Bewerbungen.Count > 0 || e.Rolle is not null || e.EinheitId is not null)
            {
                throw new FachlicherFehler("KEINE_WAHL", "Personen und Ämter gehören nur zu einer Wahl.");
            }

            return;
        }

        if (e.Sitze is < 1 or > 50 || e.Bewerbungen.Count is 0 or > 100 || e.Bewerbungen.Distinct().Count() != e.Bewerbungen.Count
            || await db.Gueltig<Mitgliedschaft>(g.Rahmen.Datum).Where(m => e.Bewerbungen.Contains(m.PersonId)).Select(m => m.PersonId).Distinct().CountAsync(abbruch) != e.Bewerbungen.Count)
        {
            throw new FachlicherFehler("BEWERBUNG_FEHLT", "Bitte die Zahl der Sitze und mindestens ein Mitglied angeben, das sich bewirbt.");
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
    /// Geheime Stimme (FA-1202). Gespeichert werden getrennt: dass die Person abgestimmt hat, und was jemand gestimmt hat. Kein Vorgang, kein Zeitpunkt.
    /// </summary>
    /// <param name="abstimmungId">Abstimmung.</param>
    /// <param name="fuerPersonId">Die eigene Person oder ein Mitglied, das eine Vollmacht gegeben hat.</param>
    /// <param name="optionen">Angekreuzte Antworten.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> AbstimmenAsync(Guid abstimmungId, Guid fuerPersonId, IReadOnlyCollection<Guid> optionen, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(optionen);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre(abstimmungId), abbruch);
        var (a, alle, versammlung) = await AbstimmungAsync(abstimmungId, abbruch);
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

        if (await db.Q<Stimmvermerk>().AnyAsync(v => v.AbstimmungId == abstimmungId && v.PersonId == fuerPersonId, abbruch))
        {
            throw new FachlicherFehler("SCHON_ABGESTIMMT", "Diese Stimme ist schon abgegeben.");
        }

        var gewaehlt = alle.Where(o => optionen.Contains(o.Id)).ToList();
        var personen = gewaehlt.Count(o => o.Art == Optionsart.Person);
        if (gewaehlt.Count != optionen.Count || gewaehlt.Count == 0 || gewaehlt.Any(o => !Waehlbar(a, alle, o)) || (personen > 0 ? personen != gewaehlt.Count || personen > a.Sitze : gewaehlt.Count != 1))
        {
            throw new FachlicherFehler("STIMMZETTEL_UNGUELTIG", a.Sitze > 1 && alle.Any(o => o.Art == Optionsart.Person) ? $"Bitte höchstens {a.Sitze} Personen ankreuzen oder sich enthalten." : "Bitte genau eine Antwort ankreuzen.");
        }

        db.Add(new Stimmvermerk { AbstimmungId = abstimmungId, PersonId = fuerPersonId });
        db.AddRange(gewaehlt.Select(o => new Stimmzettel { AbstimmungsoptionId = o.Id }));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);

        // Kein Ereignis: Wie viele abgestimmt haben, fragt nur die Seite der Leitung nach.
        return NaechsteSchritte.Mit("Ihre Stimme ist gezählt. Sie ist ohne Ihren Namen gespeichert.");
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
        if (a.Verfahren == Abstimmungsverfahren.Elektronisch)
        {
            var ids = alle.Select(o => o.Id).ToList();
            var zettel = await db.Q<Stimmzettel>().Where(z => z.AbstimmungsoptionId != null && ids.Contains(z.AbstimmungsoptionId.Value)).ToListAsync(abbruch);
            zahlen = alle.Where(o => Waehlbar(a, alle, o)).ToDictionary(o => o.Id, o => zettel.Count(z => z.AbstimmungsoptionId == o.Id));
            db.RemoveRange(zettel);
            if (await db.Q<Stimmvermerk>().CountAsync(v => v.AbstimmungId == abstimmungId, abbruch) < Umfrageregeln.MindestensAnonym)
            {
                a.BeendetVon(db.NeuerVorgang("Abstimmung verworfen", ausfuehrung, zeit, $"weniger als {Umfrageregeln.MindestensAnonym} Stimmen am Handy"));
                await db.SaveChangesAsync(abbruch);
                await transaktion.CommitAsync(abbruch);
                ereignisse.Melden(versammlung);
                return NaechsteSchritte.Mit($"Es kamen weniger als {Umfrageregeln.MindestensAnonym} Stimmen. Die Zahlen bleiben geheim, die Abstimmung gilt nicht. Bitte mit Stimmzetteln aus Papier wiederholen.");
            }
        }
        else
        {
            ZahlenPruefen(a, alle, zahlen, saal.Stimmen());
        }

        var vorgang = db.NeuerVorgang(a.Sitze is null ? "Abstimmung beendet" : "Wahl beendet", ausfuehrung, zeit);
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
        ZahlenPruefen(a, alle, gezaehlt, saal.Stimmen(ende.Zeitpunkt));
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
        var ids = alle.Select(o => o.Id).ToList();
        db.RemoveRange(await db.Q<Stimmzettel>().Where(z => z.AbstimmungsoptionId != null && ids.Contains(z.AbstimmungsoptionId.Value)).ToListAsync(abbruch));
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
        o.Art != Optionsart.Person || !Abstimmungsregeln.Blockwahl(alle.Count(x => x.Art == Optionsart.Person), a.Sitze ?? 0);

    private static Abstimmungsergebnis Auswerten(Abstimmung a, IReadOnlyList<Abstimmungsoption> alle, Satzungsregeln regeln) =>
        Abstimmungsregeln.Auswerten(alle.Select(o => new Stimmenzahl(o.Id, o.Art, o.Stimmen ?? 0)).ToList(), a.Mehrheit, a.Sitze, regeln.Ja(Satzungsregelart.RelativeMehrheitBeiWahlen));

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
