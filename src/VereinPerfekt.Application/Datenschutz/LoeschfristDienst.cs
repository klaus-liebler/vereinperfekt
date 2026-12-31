using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Auswertungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Datenschutz;

/// <param name="Tage">Eingestellte Frist.</param>
/// <param name="Termin">Angekündigter Tag; leer = nichts angekündigt.</param>
/// <param name="Anzahl">Angekündigte Datensätze.</param>
/// <param name="ZurueckgestelltBis">Wiedervorlage, solange sie läuft.</param>
/// <param name="Grund">Warum zurückgestellt.</param>
/// <param name="ZuletztAm">Letzte Ausführung.</param>
public sealed record Loeschplan(Aufbewahrungsart Art, int Tage, DateOnly? Termin, int Anzahl, DateOnly? ZurueckgestelltBis, string? Grund, DateOnly? ZuletztAm, int ZuletztAnzahl);

/// <summary>
/// Löscht Personendaten, die nur noch wegen einer Frist da sind (FA-1803, FA-2107), nach derselben Regel wie beim Anonymisieren Ehemaliger (WK-1203): Die
/// Automatik kündigt der Leitung an, die Leitung kann mit Grund zurückstellen, erst am Termin wird gelöscht, und nie mehr als angekündigt.
/// </summary>
public sealed class LoeschfristDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, DatenschutzDienst datenschutz)
{
    public const int Vorlauf = DatenschutzDienst.Vorlauf;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfVerwaltenAsync(CancellationToken abbruch = default) => datenschutz.DarfVerwaltenAsync(abbruch);

    public async Task<IReadOnlyList<Loeschplan>> PlanAsync(CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var heute = Heute;
        var fristen = (await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).Fristen;
        var schritte = await SchritteAsync(abbruch);
        return [.. Aufbewahrungsfristen.MitAnkuendigung.Select(art =>
        {
            var letzter = schritte[art].FirstOrDefault();
            var angekuendigt = letzter is { Stand: Loeschstand.Angekuendigt } ? letzter : null;
            var zurueck = letzter is { Stand: Loeschstand.Zurueckgestellt } && letzter.Termin > heute ? letzter : null;
            var geloescht = schritte[art].FirstOrDefault(s => s.Stand == Loeschstand.Geloescht);
            return new Loeschplan(art, fristen.Tage(art), angekuendigt?.Termin, angekuendigt?.Anzahl ?? 0, zurueck?.Termin, zurueck?.Vorgang.Grund,
                geloescht is null ? null : DateOnly.FromDateTime(Vereinszeit.Lokal(geloescht.Vorgang.Zeitpunkt)), geloescht?.Anzahl ?? 0);
        })];
    }

    /// <summary>Lässt eine Datenart bis zur Wiedervorlage in Ruhe; danach kündigt die Automatik neu an.</summary>
    public async Task<NaechsteSchritte> ZurueckstellenAsync(Aufbewahrungsart art, DateOnly bis, string grund, CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (!Aufbewahrungsfristen.MitAnkuendigung.Contains(art))
        {
            throw new FachlicherFehler("OHNE_ANKUENDIGUNG", "Diese Daten löscht VereinPerfekt ohne Ankündigung; hier hilft nur eine längere Frist im Vereinsprofil.");
        }

        if (string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte einen Grund angeben, z. B. „Prüfung durch das Finanzamt läuft“.");
        }

        if (bis <= Heute)
        {
            throw new FachlicherFehler("DATUM_VORBEI", "Die Wiedervorlage muss in der Zukunft liegen.");
        }

        Festhalten(db.NeuerVorgang("Löschen zurückgestellt", ausfuehrung, zeit, grund.Trim()), new() { Art = art, Stand = Loeschstand.Zurueckgestellt, Termin = bis });
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{Anzeige.Text(art)}“ ist bis {bis:dd.MM.yyyy} zurückgestellt; danach kündigt die Automatik neu an.");
    }

    /// <summary>Täglich: erst löschen, was fällig ist, dann ankündigen, höchstens mit einer Mail im Monat. Liefert die Zahl der gelöschten Datensätze.</summary>
    public async Task<int> AutomatikAsync(CancellationToken abbruch = default)
    {
        var heute = Heute;
        var fristen = (await VereinsprofilDienst.ProfilAsync(db, heute, abbruch)).Fristen;
        var schritte = await SchritteAsync(abbruch);
        var geloescht = 0;
        foreach (var art in Aufbewahrungsfristen.MitAnkuendigung.Where(a => schritte[a].FirstOrDefault() is { Stand: Loeschstand.Angekuendigt } s && s.Termin <= heute))
        {
            var schritt = schritte[art].First();
            var nachFrist = heute.AddDays(-fristen.Tage(art));
            var grenze = schritt.Grenze is { } g && g < nachFrist ? g : nachFrist;
            await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
            db.NeuBeginnen();
            var vorgang = db.AutomatikVorgang($"Nach Frist gelöscht: {Anzeige.Text(art)}", $"{fristen.Tage(art)} Tage, angekündigt für {schritt.Termin:dd.MM.yyyy}", zeit);
            await db.SaveChangesAsync(abbruch);   // Beendet und geschwärzt wird mit Verweis auf diesen Vorgang
            var anzahl = await BearbeitenAsync(art, grenze, vorgang, abbruch);
            Festhalten(vorgang, new() { Art = art, Stand = Loeschstand.Geloescht, Grenze = grenze, Anzahl = anzahl });
            await db.SaveChangesAsync(abbruch);
            if (transaktion is not null)
            {
                await transaktion.CommitAsync(abbruch);
            }

            geloescht += anzahl;
        }

        await AnkuendigenAsync(fristen, heute, abbruch);
        return geloescht;
    }

    private async Task AnkuendigenAsync(Aufbewahrungsfristen fristen, DateOnly heute, CancellationToken abbruch)
    {
        db.NeuBeginnen();
        var schritte = await SchritteAsync(abbruch);
        var monatsanfang = new DateOnly(heute.Year, heute.Month, 1);
        if (schritte.SelectMany(g => g).Any(s => s.Stand == Loeschstand.Angekuendigt && DateOnly.FromDateTime(Vereinszeit.Lokal(s.Vorgang.Zeitpunkt)) >= monatsanfang))
        {
            return;
        }

        var termin = heute.AddDays(Vorlauf);
        var neu = new List<Loeschschritt>();
        foreach (var art in Aufbewahrungsfristen.MitAnkuendigung.Where(a => schritte[a].FirstOrDefault() is not { } s || s.Stand == Loeschstand.Geloescht || (s.Stand == Loeschstand.Zurueckgestellt && s.Termin <= heute)))
        {
            var grenze = termin.AddDays(-fristen.Tage(art));
            if (await BearbeitenAsync(art, grenze, null, abbruch) is > 0 and var anzahl)
            {
                neu.Add(new() { Art = art, Stand = Loeschstand.Angekuendigt, Termin = termin, Grenze = grenze, Anzahl = anzahl });
            }
        }

        if (neu.Count == 0)
        {
            return;
        }

        var vorgang = db.AutomatikVorgang("Löschen angekündigt", $"{Vorlauf} Tage vorher", zeit);
        neu.ForEach(s => Festhalten(vorgang, s));
        await datenschutz.LeitungBenachrichtigenAsync(vorgang, $"Datenschutz: Am {termin:dd.MM.yyyy} werden alte Daten gelöscht",
            $"Am {termin:dd.MM.yyyy} löscht VereinPerfekt Daten, deren Frist abgelaufen ist:\n\n"
            + string.Join("\n", neu.Select(s => $"- {Anzeige.Text(s.Art)}: {(s.Anzahl == 1 ? "1 Eintrag" : $"{s.Anzahl} Einträge")} (Frist {fristen.Tage(s.Art)} Tage)"))
            + "\n\nDas lässt sich danach nicht zurücknehmen. Was noch gebraucht wird (z. B. wegen einer Prüfung oder eines Streits), lässt sich unter Verwaltung → Datenschutz mit Grund zurückstellen.", abbruch);
        await db.SaveChangesAsync(abbruch);
    }

    private async Task<ILookup<Aufbewahrungsart, Loeschschritt>> SchritteAsync(CancellationToken abbruch) =>
        (await db.Q<Loeschschritt>().AsNoTracking().Include(s => s.Vorgang).ToListAsync(abbruch)).OrderByDescending(s => s.Vorgang.Zeitpunkt).ThenByDescending(s => s.Id).ToLookup(s => s.Art);

    private void Festhalten(Vorgang vorgang, Loeschschritt schritt)
    {
        schritt.Durch(vorgang);
        db.Add(schritt);
    }

    // ---- Datenarten ----

    /// <summary>Zählt, was vor der Grenze liegt; mit <paramref name="vorgang"/> löscht oder schwärzt es dasselbe.</summary>
    private Task<int> BearbeitenAsync(Aufbewahrungsart art, DateOnly grenze, Vorgang? vorgang, CancellationToken abbruch) => art switch
    {
        Aufbewahrungsart.SepaMandate => MandateAsync(grenze, vorgang, abbruch),
        Aufbewahrungsart.Spenderdaten => SpenderAsync(new(grenze.Year, 1, 1), vorgang, abbruch),
        Aufbewahrungsart.Einzelturniere => EinzelturniereAsync(grenze, vorgang, abbruch),
        Aufbewahrungsart.Besetzungen => BesetzungenAsync(grenze, vorgang, abbruch),
        Aufbewahrungsart.Arbeitseinsaetze => ArbeitseinsaetzeAsync(new(grenze.Year, 1, 1), vorgang, abbruch),
        Aufbewahrungsart.Auswertungen => AuswertungenAsync(grenze, vorgang, abbruch),
        _ => throw new ArgumentOutOfRangeException(nameof(art)),
    };

    /// <summary>Die Lastschriften bleiben mit Betrag und Mandatsreferenz, sie gehören zur Buchführung.</summary>
    private async Task<int> MandateAsync(DateOnly grenze, Vorgang? vorgang, CancellationToken abbruch)
    {
        var mandate = await db.Q<SepaMandat>().AsNoTracking().Include(m => m.BeendetDurch).Where(m => m.Iban != "").ToListAsync(abbruch);
        var genutzt = await (from l in db.Q<Lastschrift>()
                             join e in db.Q<Lastschriftlauf>() on l.LastschriftlaufId equals e.Id
                             where e.BeendetDurchId == null
                             group e.Ausfuehrung by l.SepaMandatId into g
                             select new { g.Key, Zuletzt = g.Max() }).ToDictionaryAsync(g => g.Key, g => g.Zuletzt, abbruch);
        var ids = mandate.Where(m =>
        {
            var zuletzt = genutzt.TryGetValue(m.Id, out var z) && z > m.GenutztVorher ? z : m.GenutztVorher;
            var ende = m.BeendetDurch is { } b ? DateOnly.FromDateTime(Vereinszeit.Lokal(b.Zeitpunkt)) : zuletzt.AddMonths(SepaMandat.VerfallMonate);
            return (ende > zuletzt ? ende : zuletzt) < grenze;
        }).Select(m => m.Id).ToList();
        if (vorgang is not null && ids.Count > 0)
        {
            await db.Q<SepaMandat>().Where(m => ids.Contains(m.Id) && m.BeendetDurchId == null).ExecuteUpdateAsync(m => m.SetProperty(x => x.BeendetDurchId, vorgang.Id), abbruch);
            await db.Q<SepaMandat>().Where(m => ids.Contains(m.Id))
                .ExecuteUpdateAsync(m => m.SetProperty(x => x.Kontoinhaber, "").SetProperty(x => x.Iban, "").SetProperty(x => x.Bic, (string?)null), abbruch);
        }

        return ids.Count;
    }

    /// <summary>Betrag, Tag und Kampagne bleiben, damit Buchführung und Statistik stimmen. Wer später eine Bestätigung bekommen hat, zählt ab deren Jahr. Firmen und andere Organisationen bleiben genannt.</summary>
    private async Task<int> SpenderAsync(DateOnly jahresanfang, Vorgang? vorgang, CancellationToken abbruch)
    {
        var bestaetigungen = db.Q<Zuwendungsbestaetigung>();
        var positionen = db.Q<Bestaetigungsposition>().Where(p => bestaetigungen.Any(z => z.Id == p.ZuwendungsbestaetigungId && z.Tag >= jahresanfang));
        var spenden = db.Q<Spende>().Where(s => s.SpenderPersonId != null && !positionen.Any(p => p.SpendeId == s.Id) && db.Q<Buchung>().Any(b => b.Id == s.BuchungId && b.Tag < jahresanfang));
        var sachspenden = db.Q<Sachspende>().Where(s => s.SpenderPersonId != null && !positionen.Any(p => p.SachspendeId == s.Id) && s.Tag < jahresanfang);
        var doppel = bestaetigungen.Where(z => z.Tag < jahresanfang && z.Inhalt.Length > 0);
        if (vorgang is null)
        {
            return await spenden.CountAsync(abbruch) + await sachspenden.CountAsync(abbruch) + await doppel.CountAsync(abbruch);
        }

        await db.Q<Buchungsbeleg>().Where(b => sachspenden.Any(s => s.Id == b.SachspendeId)).ExecuteDeleteAsync(abbruch);
        return await spenden.ExecuteUpdateAsync(s => s.SetProperty(x => x.SpenderPersonId, (Guid?)null).SetProperty(x => x.SpenderGeloeschtDurchId, vorgang.Id)
                   .SetProperty(x => x.Zweck, (string?)null).SetProperty(x => x.NennungErlaubt, false), abbruch)
               + await sachspenden.ExecuteUpdateAsync(s => s.SetProperty(x => x.SpenderPersonId, (Guid?)null).SetProperty(x => x.SpenderGeloeschtDurchId, vorgang.Id)
                   .SetProperty(x => x.Zweck, (string?)null).SetProperty(x => x.NennungErlaubt, false), abbruch)
               + await doppel.ExecuteUpdateAsync(z => z.SetProperty(x => x.Inhalt, Array.Empty<byte>()), abbruch);
    }

    /// <summary>Namen mit geltender Einwilligung bleiben in der Ergebnisliste (Q-25), Hinweise zur Begleitung nie.</summary>
    private async Task<int> EinzelturniereAsync(DateOnly grenze, Vorgang? vorgang, CancellationToken abbruch)
    {
        var starts = await (from m in db.Q<Turniermannschaft>()
                            join t in db.Q<Turnier>() on m.TurnierId equals t.Id
                            join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id
                            where t.Einzelturnier && v.ErsterTag.AddDays(t.Tagversatz) < grenze
                            select new { m.Id, m.Name, m.Setzplatz, m.PersonId, m.Bemerkung }).ToListAsync(abbruch);
        var freigaben = await Turniere.TurnierDienst.NamensfreigabenAsync(db, starts.ConvertAll(m => m.Id), abbruch);
        var ohneNamen = starts.Where(m => freigaben.GetValueOrDefault(m.Id) is null && (m.PersonId is not null || (m.Name.Length > 0 && m.Name != Namensregeln.Startnummer(m.Setzplatz)))).Select(m => m.Id).ToList();
        var mitHinweis = starts.Where(m => m.Bemerkung is not null).Select(m => m.Id).ToList();
        if (vorgang is not null)
        {
            await db.Q<Turniermannschaft>().Where(m => ohneNamen.Contains(m.Id)).ExecuteUpdateAsync(m => m.SetProperty(x => x.Name, "").SetProperty(x => x.PersonId, (Guid?)null), abbruch);
            await db.Q<Turniermannschaft>().Where(m => mitHinweis.Contains(m.Id)).ExecuteUpdateAsync(m => m.SetProperty(x => x.Bemerkung, (string?)null), abbruch);
        }

        return ohneNamen.Union(mitHinweis).Count();
    }

    private Task<int> BesetzungenAsync(DateOnly grenze, Vorgang? vorgang, CancellationToken abbruch)
    {
        var vor = Vereinszeit.Zeitpunkt(grenze.ToDateTime(TimeOnly.MinValue)).ToUniversalTime();
        var mitglied = db.Q<Mitgliedschaft>().Where(m => m.ErsetztDurchId == null);
        return ErledigenAsync(db.Q<Domain.Termine.Besetzung>().Where(b => (b.BeendetDurchId != null && b.BeendetDurch!.Zeitpunkt < vor)
            || (mitglied.Any(m => m.PersonId == b.PersonId) && !mitglied.Any(m => m.PersonId == b.PersonId && (m.GueltigBis == null || m.GueltigBis > grenze)))), vorgang, abbruch);
    }

    /// <summary>Ganze Kalenderjahre, damit kein Stundenkonto halb stehen bleibt.</summary>
    private async Task<int> ArbeitseinsaetzeAsync(DateOnly jahresanfang, Vorgang? vorgang, CancellationToken abbruch)
    {
        var vor = Vereinszeit.Zeitpunkt(jahresanfang.ToDateTime(TimeOnly.MinValue)).ToUniversalTime();
        return await ErledigenAsync(db.Q<Schichtzusage>().Where(z => db.Q<Schicht>().Any(s => s.Id == z.SchichtId && db.Q<Veranstaltung>().Any(v => v.Id == s.VeranstaltungId && v.ErsterTag.AddDays(s.Tagversatz) < jahresanfang))), vorgang, abbruch)
               + await ErledigenAsync(db.Q<Stundengutschrift>().Where(g => g.Datum < jahresanfang), vorgang, abbruch)
               + await ErledigenAsync(db.Q<Befreiung>().Where(b => b.GueltigBis <= jahresanfang || (b.ErsetztDurchId != null && b.ErsetztDurch!.Zeitpunkt < vor)), vorgang, abbruch)
               + await ErledigenAsync(db.Q<Qualifikationsnachweis>().Where(q => q.GueltigBis <= jahresanfang || (q.ErsetztDurchId != null && q.ErsetztDurch!.Zeitpunkt < vor)), vorgang, abbruch);
    }

    private async Task<int> AuswertungenAsync(DateOnly grenze, Vorgang? vorgang, CancellationToken abbruch)
    {
        var vor = Vereinszeit.Zeitpunkt(grenze.ToDateTime(TimeOnly.MinValue)).ToUniversalTime();
        var anzahl = await ErledigenAsync(db.Q<Auswertungslauf>().Where(l => l.Vorgang.Zeitpunkt < vor), vorgang, abbruch);
        if (vorgang is not null)
        {
            // Fragen, die niemand mehr gestellt hat und die in keiner Vorlage stehen
            var fragen = db.Q<Auswertungsfrage>().Where(f => f.Vorgang.Zeitpunkt < vor && !db.Q<Auswertungslauf>().Any(l => l.AuswertungsfrageId == f.Id) && !db.Q<Auswertungsvorlage>().Any(v => v.AuswertungsfrageId == f.Id));
            await db.Q<Frageaufteilung>().Where(a => fragen.Any(f => f.Id == a.AuswertungsfrageId)).ExecuteDeleteAsync(abbruch);
            await db.Q<Fragefilter>().Where(a => fragen.Any(f => f.Id == a.AuswertungsfrageId)).ExecuteDeleteAsync(abbruch);
            await fragen.ExecuteDeleteAsync(abbruch);
        }

        return anzahl;
    }

    private static Task<int> ErledigenAsync<T>(IQueryable<T> welche, Vorgang? vorgang, CancellationToken abbruch) where T : class =>
        vorgang is null ? welche.CountAsync(abbruch) : welche.ExecuteDeleteAsync(abbruch);
}
