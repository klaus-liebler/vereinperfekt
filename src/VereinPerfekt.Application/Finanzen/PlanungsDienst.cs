using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using CorePerfect.Planung;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>
/// Jahresplan mit Fassungen (UC-312, FA-319), Vormerkungen (FA-320) und Finanzcockpit (UC-313, FA-305). Kasse, Vorstand und Geschäftsführung sehen und planen
/// alles, eine Abteilungsleitung nur ihre Abteilung mit deren Gruppen. Der Plan warnt, er sperrt keine Buchung.
/// </summary>
public sealed class PlanungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, BeschlussDienst beschluesse, IEnumerable<IVormerkungsquelle> quellen)
{
    public const string Kategorie = "kategorie", Abteilung = "abteilung", Bereich = "bereich", Veranstaltung = "veranstaltung";

    private const string GanzerVerein = "ganzer Verein", WerFestlegt = "Kassenwart/in, Vorstand, Geschäftsführung";

    private const long Hoechstens = 100_000_000_00;

    private static readonly StringComparer Woerter = StringComparer.Create(new("de-DE"), true);

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Cockpit ----

    public async Task<Cockpitansicht> CockpitAsync(int jahr, CancellationToken abbruch = default)
    {
        var sicht = await SichtAsync(jahr, abbruch);
        var fakten = (await BewegungenAsync(sicht, jahr, abbruch)).Select(b => sicht.Fakt(Geldart.Ist, b.Einnahme, b.BetragCent, b.KategorieId, b.Quelle, b.EinheitId, b.VeranstaltungId)).ToList();
        fakten.AddRange((await VorgemerktAsync(sicht, jahr, abbruch)).Select(v => v.Fakt));
        var fassungen = await FassungenAsync(jahr, abbruch);
        var plan = fassungen.FirstOrDefault(f => f.FestgelegtDurchId != null) ?? fassungen.FirstOrDefault();
        if (plan is not null)
        {
            var geplant = (await PostenAsync(sicht, plan.Id, abbruch)).Select(p => sicht.Fakt(Geldart.Plan, p.BetragCent > 0, p.BetragCent, p.BuchungskategorieId, p.Quelle, p.EinheitId, p.VeranstaltungId)).ToList();
            var posten = geplant.Select(f => (f.Seite, Geldfakt.Schluessel(f.Merkmale))).ToHashSet();
            // Hat die Veranstaltung keinen eigenen Posten, zählt ihr Geld gegen den allgemeinen derselben Kategorie und Abteilung.
            fakten = [.. geplant, .. fakten.Select(f => f.Merkmale[Veranstaltung].Length == 0 || posten.Contains((f.Seite, Geldfakt.Schluessel(f.Merkmale))) ? f
                : f with { Posten = Geldfakt.Schluessel(new Dictionary<string, string>(f.Merkmale) { [Veranstaltung] = "" }) })];
        }

        var abteilungen = Merkmal(Abteilung, "Abteilung", w => w.Length == 0 ? GanzerVerein : sicht.Einheiten.Name(Guid.Parse(w)), w => (w.Length > 0, 0));
        var kategorien = Merkmal(Kategorie, "Kategorie", sicht.Kategoriename, w => (w.Length == 0, 0));
        var bereiche = Merkmal(Bereich, "Bereich", w => w.Length == 0 ? "noch offen" : Anzeige.Text(Enum.Parse<Sphaere>(w)), w => (w.Length == 0, w.Length == 0 ? 0 : (int)Enum.Parse<Sphaere>(w)));
        List<Planmerkmal> merkmale = abteilungen.Werte.Count > 1 ? [abteilungen, kategorien, bereiche] : [kategorien, abteilungen, bereiche];
        var veranstaltungen = Merkmal(Veranstaltung, "Veranstaltung", w => w.Length == 0 ? "ohne Veranstaltung" : sicht.Veranstaltungen[Guid.Parse(w)].Text, w => (w.Length == 0, w.Length == 0 ? 0 : sicht.Veranstaltungen[Guid.Parse(w)].Datum.DayNumber));
        if (veranstaltungen.Werte.Any(w => w.Schluessel.Length > 0))
        {
            merkmale.Add(veranstaltungen);
        }

        return new(jahr, jahr < Heute.Year, merkmale, fakten,
            plan is null ? null : (await ZeilenAsync([plan], abbruch))[0], sicht.NurAbteilungen);

        Planmerkmal Merkmal(string id, string titel, Func<string, string> name, Func<string, (bool, int)> folge) =>
            new(id, titel, [.. fakten.Select(f => f.Merkmale[id]).Distinct().Select(w => new Merkmalswert(w, name(w))).OrderBy(w => folge(w.Schluessel)).ThenBy(w => w.Name, Woerter)]);
    }

    /// <summary>
    /// Geplantes und Geflossenes einer Veranstaltung, auch aus den Jahren davor und danach: Fürs Karnevalsfest im Februar fließt schon im Herbst Geld. Leer, wenn die
    /// Person das Finanzcockpit nicht sieht oder es nichts gibt.
    /// </summary>
    public async Task<Veranstaltungsgeld?> VeranstaltungsgeldAsync(Guid id, CancellationToken abbruch = default)
    {
        if (await db.Q<Veranstaltung>().Where(v => v.Id == id).Select(v => (DateOnly?)v.ErsterTag).FirstOrDefaultAsync(abbruch) is not { } tag || await SichtOderNullAsync(tag.Year, abbruch) is null)
        {
            return null;
        }

        var filter = new Dictionary<string, string> { [Veranstaltung] = id.ToString() };
        var jahre = new List<int>();
        var fakten = new List<Geldfakt>();
        for (var jahr = tag.Year - 1; jahr <= tag.Year + 1; jahr++)
        {
            var gefunden = Planrechner.Filtern((await CockpitAsync(jahr, abbruch)).Fakten, filter).ToList();
            if (gefunden.Count > 0)
            {
                jahre.Add(jahr);
                fakten.AddRange(gefunden);
            }
        }

        var bild = Planrechner.Rechnen(fakten, new(Veranstaltung, "Veranstaltung", []), jahre.Count > 0 && jahre[^1] < Heute.Year);
        return jahre.Count == 0 ? null : new(jahre, bild.Einnahmen, bild.Ausgaben);
    }

    /// <summary>Beträge hinter einer Zahl des Cockpits. Zahlungen von Mitgliedern stehen je Monat zusammengefasst, ohne Namen.</summary>
    /// <param name="filter">Je Merkmal der gewünschte Wert; ein leerer Wert heißt „ohne Zuordnung“.</param>
    public async Task<IReadOnlyList<Bewegungszeile>> BewegungenAsync(int jahr, Geldart art, Geldseite? seite, IReadOnlyDictionary<string, string> filter, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var sicht = await SichtAsync(jahr, abbruch);
        bool Passt(Geldfakt f) => Planrechner.Filtern([f], filter, seite).Any();
        if (art == Geldart.Vorgemerkt)
        {
            return [.. (await VorgemerktAsync(sicht, jahr, abbruch)).Where(v => Passt(v.Fakt)).Select(v => v.Zeile).OrderBy(z => z.Tag).ThenBy(z => z.Text, Woerter)];
        }

        var liste = (await BewegungenAsync(sicht, jahr, abbruch)).Where(b => Passt(sicht.Fakt(Geldart.Ist, b.Einnahme, b.BetragCent, b.KategorieId, b.Quelle, b.EinheitId, b.VeranstaltungId))).ToList();
        var umsatzIds = sicht.Alles ? liste.Where(b => b.Buchung is { Text: null }).Select(b => b.Buchung!.KontoumsatzId).OfType<Guid>().Distinct().ToList() : [];
        var umsaetze = await db.Q<Kontoumsatz>().Where(u => umsatzIds.Contains(u.Id)).Select(u => new { u.Id, u.Gegenname, u.Verwendungszweck }).ToDictionaryAsync(u => u.Id, abbruch);
        var gebucht = liste.Where(b => b.Buchung is not null).Select(b =>
        {
            var u = b.Buchung!.KontoumsatzId is { } id ? umsaetze.GetValueOrDefault(id) : null;
            var text = b.Buchung.Text ?? string.Join(": ", new[] { u?.Gegenname, u?.Verwendungszweck }.Where(t => !string.IsNullOrWhiteSpace(t)));
            return new Bewegungszeile(b.Buchung.Id, b.Tag, b.BetragCent, sicht.Kategoriename(b.KategorieId, b.Quelle), sicht.Einheiten.Name(b.EinheitId), text,
                $"{(b.Buchung.StornierteBuchungId is null ? "Buchung" : "Storno")} B{b.Buchung.Nummer}", sicht.Alles ? Listenziel(jahr, b.Buchung.Nummer) : null, sicht.Veranstaltungsname(b.VeranstaltungId), null);
        });
        var gezahlt = liste.Where(b => b.Buchung is null).GroupBy(b => (b.Tag.Month, b.KategorieId, b.Quelle, Einheit: sicht.Einheiten.Abteilung(b.EinheitId), b.VeranstaltungId))
            .Select(g => new Bewegungszeile(null, g.Max(b => b.Tag), g.Sum(b => b.BetragCent), sicht.Kategoriename(g.Key.KategorieId, g.Key.Quelle), sicht.Einheiten.Name(g.Key.Einheit),
                g.Count() == 1 ? "1 Zahlung im Monat" : $"{g.Count()} Zahlungen im Monat", "Zahlungen", null, sicht.Veranstaltungsname(g.Key.VeranstaltungId), null));
        return [.. gebucht.Concat(gezahlt).OrderByDescending(z => z.Tag).ThenByDescending(z => z.Herkunft, StringComparer.Ordinal)];
    }

    private static string Listenziel(int jahr, int nummer) => $"finanzen/buchungen?jahr={jahr}&t.nr={nummer}";

    // ---- Plan ansehen ----

    /// <param name="fassungId">Leer = der Entwurf, sonst die geltende Fassung.</param>
    public async Task<Planansicht> PlanAsync(int jahr, Guid? fassungId = null, CancellationToken abbruch = default)
    {
        var sicht = await SichtAsync(jahr, abbruch);
        var fassungen = await FassungenAsync(jahr, abbruch);
        var gezeigt = fassungen.FirstOrDefault(f => f.Id == fassungId) ?? fassungen.FirstOrDefault();
        var davor = gezeigt is null ? null : fassungen.FirstOrDefault(f => f.Nummer < gezeigt.Nummer && f.FestgelegtDurchId != null);
        var zeilen = await ZeilenAsync(fassungen, abbruch);
        var alt = davor is null ? [] : (await PostenAsync(sicht, davor.Id, abbruch)).ToDictionary(sicht.Schluessel);
        var neu = gezeigt is null ? [] : await PostenAsync(sicht, gezeigt.Id, abbruch);
        var folgen = await FolgenAsync(jahr, abbruch);
        var geplant = neu.Select(sicht.Schluessel).Concat(alt.Keys).ToHashSet();
        var vorjahr = (await BewegungenAsync(sicht, jahr - 1, abbruch)).GroupBy(b => sicht.Schluessel(b.Einnahme, b.KategorieId, b.Quelle, b.EinheitId, folgen.Folge(b.VeranstaltungId)) is var s && geplant.Contains(s) ? s : s with { VeranstaltungId = null })
            .ToDictionary(g => g.Key, g => Math.Abs(g.Sum(b => b.BetragCent)));
        var entwurf = gezeigt is { FestgelegtDurchId: null };
        var alle = sicht.Alles ? Freigabe.Ja : Freigabe.Nein("NICHT_FUER_VEREIN", "Den Plan des ganzen Vereins legen Kasse, Vorstand und Geschäftsführung an und fest.", WerFestlegt);
        var nurEntwurf = entwurf ? Freigabe.Ja : Freigabe.Nein("KEIN_ENTWURF", "Eine festgelegte Fassung ändert sich nicht mehr. Für Änderungen gibt es den Nachtrag.");
        Jahresposten Zeile(Planposten p, long? bisher, bool aenderbar)
        {
            var s = sicht.Schluessel(p);
            return new(p.Id, s, sicht.Kategoriename(p.BuchungskategorieId, p.Quelle), sicht.Sphaere(p.BuchungskategorieId, p.Quelle)!.Value, sicht.Einheiten.Name(p.EinheitId), Math.Abs(p.BetragCent), p.Text,
                vorjahr.GetValueOrDefault(s), bisher, aenderbar, sicht.Veranstaltungsname(p.VeranstaltungId));
        }

        var schluessel = neu.Select(sicht.Schluessel).ToHashSet();
        return new(jahr, zeilen, gezeigt is null ? null : zeilen.Single(z => z.Id == gezeigt.Id), davor is null ? null : zeilen.Single(z => z.Id == davor.Id).Name,
            Sortiert(neu.Select(p => Zeile(p, alt.TryGetValue(sicht.Schluessel(p), out var a) ? Math.Abs(a.BetragCent) : null, entwurf && jahr >= Heute.Year))),
            Sortiert(alt.Where(a => !schluessel.Contains(a.Key)).Select(a => Zeile(a.Value, Math.Abs(a.Value.BetragCent), false))),
            Freigabe.Alle(alle, Offen(jahr), fassungen.Any(f => f.FestgelegtDurchId == null) ? Freigabe.Nein("ENTWURF_VORHANDEN", "Es gibt schon einen Entwurf für dieses Jahr.") : Freigabe.Ja),
            Freigabe.Alle(alle, nurEntwurf), Freigabe.Alle(nurEntwurf, Offen(jahr)), sicht.NurAbteilungen);

        static List<Jahresposten> Sortiert(IEnumerable<Jahresposten> z) =>
            [.. z.OrderBy(p => p.Posten.Seite).ThenBy(p => p.Posten.EinheitId is not null).ThenBy(p => p.Abteilung, Woerter).ThenBy(p => p.Kategorie, Woerter).ThenBy(p => p.Veranstaltung, Woerter)];
    }

    /// <summary>Kategorien und Abteilungen, für die diese Person plant und vormerkt.</summary>
    public async Task<Planauswahl> AuswahlAsync(int jahr, CancellationToken abbruch = default)
    {
        var sicht = await SichtAsync(jahr, abbruch);
        return new([.. sicht.Kategorien.Values.Where(k => !k.Beendet).OrderBy(k => k.Sphaere).ThenBy(k => k.Name, Woerter).Select(k => new Kategoriezeile(k.Id, k.Name, k.Sphaere, false, k.FuerSpenden))],
            [.. sicht.Einheiten.Planbare.Where(sicht.Sieht).Select(e => new Kostenstelle(e, sicht.Einheiten.Name(e))).OrderBy(e => e.Name, Woerter)], sicht.Alles,
            [.. (await Veranstaltungsbezug.WaehlbareAsync(db, new(jahr - 1, 10, 1), new(jahr + 1, 6, 30), abbruch)).Where(v => sicht.Plant(v)).OrderBy(v => v.Datum.Year != jahr)]);
    }

    /// <summary>Geltende Beschlüsse der letzten zwei Jahre, mit denen sich eine Fassung festlegen lässt.</summary>
    public async Task<IReadOnlyList<Beschlusszeile>> BeschluesseAsync(CancellationToken abbruch = default)
    {
        await NurAllesAsync(Heute.Year, abbruch);
        return [.. (await beschluesse.LageAsync(nurGeltende: true, abbruch: abbruch)).Beschluesse.Where(b => b.Datum >= Heute.AddYears(-2))];
    }

    // ---- Plan aufstellen ----

    /// <summary>Neuer Entwurf. Gibt es für das Jahr schon einen festgelegten Plan, wird es ein Nachtrag mit dessen Posten.</summary>
    public async Task<NaechsteSchritte> EntwurfAnlegenAsync(int jahr, Planvorlage vorlage, CancellationToken abbruch = default)
    {
        var sicht = await NurAllesAsync(jahr, abbruch);
        Offen(jahr).Sicherstellen();
        await using var transaktion = await SperrenAsync(abbruch);
        var bisher = await FassungenAsync(jahr, abbruch);
        if (bisher.Any(f => f.FestgelegtDurchId == null))
        {
            throw new FachlicherFehler("ENTWURF_VORHANDEN", "Es gibt schon einen Entwurf für dieses Jahr.");
        }

        var geltend = bisher.FirstOrDefault();
        var folgen = await FolgenAsync(jahr, abbruch);
        var quelle = geltend ?? (vorlage == Planvorlage.PlanDesVorjahres ? (await FassungenAsync(jahr - 1, abbruch)).FirstOrDefault(f => f.FestgelegtDurchId != null)
            ?? throw new FachlicherFehler("KEIN_VORJAHRESPLAN", $"Für {jahr - 1} ist kein Plan festgelegt.") : null);
        IEnumerable<Planposten> posten = quelle is not null
            ? (await PostenAsync(sicht, quelle.Id, abbruch)).Select(p => new Planposten { BuchungskategorieId = p.BuchungskategorieId, Quelle = p.Quelle, EinheitId = p.EinheitId, VeranstaltungId = p.VeranstaltungId, BetragCent = p.BetragCent, Text = geltend is null ? null : p.Text })
            : vorlage == Planvorlage.ZahlenDesVorjahres
                ? (await BewegungenAsync(sicht, jahr - 1, abbruch)).GroupBy(b => sicht.Schluessel(b.Einnahme, b.KategorieId, b.Quelle, b.EinheitId, folgen.Folge(b.VeranstaltungId)))
                    .Select(g => new Planposten { BuchungskategorieId = g.Key.KategorieId, Quelle = g.Key.Quelle, EinheitId = g.Key.EinheitId, VeranstaltungId = g.Key.VeranstaltungId, BetragCent = (long)Math.Round(g.Sum(b => b.BetragCent) / 100m, MidpointRounding.AwayFromZero) * 100 })
                    .Where(p => p.BetragCent != 0 && (p.BetragCent > 0 || p.Quelle is null))
                : [];
        if (geltend is null && quelle is not null)
        {
            // Das Sommerfest des Vorjahres wird zu dem dieses Jahres; gibt es noch keins, zählt der Betrag allgemein.
            posten = posten.GroupBy(p => sicht.Schluessel(p) with { VeranstaltungId = folgen.Folge(p.VeranstaltungId) })
                .Select(g => new Planposten { BuchungskategorieId = g.Key.KategorieId, Quelle = g.Key.Quelle, EinheitId = g.Key.EinheitId, VeranstaltungId = g.Key.VeranstaltungId, BetragCent = g.Sum(p => p.BetragCent) });
        }

        if (geltend is null)
        {
            // Aus dem Vorjahr nur, was es noch gibt; ein Nachtrag übernimmt den Plan unverändert.
            posten = posten.Where(p => (p.BuchungskategorieId is not { } k || !sicht.Kategorien[k].Beendet) && (p.EinheitId is not { } e || sicht.Einheiten.Planbare.Contains(e)));
        }

        var vorgang = db.NeuerVorgang(geltend is null ? "Jahresplan entworfen" : "Nachtrag zum Jahresplan entworfen", ausfuehrung, zeit);
        var fassung = new Planfassung { Jahr = jahr, Nummer = await db.Q<Planfassung>().Where(f => f.Jahr == jahr).MaxAsync(f => (int?)f.Nummer, abbruch) + 1 ?? 1 };
        fassung.AngelegtVon(vorgang);
        db.Add(fassung);
        var liste = posten.ToList();
        foreach (var p in liste)
        {
            p.PlanfassungId = fassung.Id;
            p.AngelegtVon(vorgang);
            db.Add(p);
        }

        await FertigAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit($"Der Entwurf für {jahr} ist angelegt, mit {(liste.Count == 1 ? "einem Posten" : $"{liste.Count} Posten")}. Die Abteilungsleitungen können ihre Posten jetzt selbst eintragen.");
    }

    /// <summary>Setzt den Betrag eines Postens im Entwurf; was es noch nicht gibt, kommt dazu.</summary>
    /// <param name="betragCent">Positiv, auch bei Ausgaben.</param>
    public async Task<NaechsteSchritte> PostenSetzenAsync(Guid fassungId, Postenschluessel posten, long betragCent, string? text, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(posten);
        await using var transaktion = await SperrenAsync(abbruch);
        var (fassung, sicht) = await EntwurfAsync(fassungId, abbruch);
        Betrag(betragCent);
        if ((posten.KategorieId is null) == (posten.Quelle is null) || (posten.Quelle is { } q && (posten.Seite != Geldseite.Einnahme || !Enum.IsDefined(q))))
        {
            throw new FachlicherFehler("KATEGORIE_FEHLT", "Bitte eine Kategorie wählen. Beiträge und Startgelder gibt es nur als Einnahme.");
        }

        var bisher = (await PostenAsync(sicht, fassung.Id, abbruch)).FirstOrDefault(p => sicht.Schluessel(p) == posten);
        ZuordnungPruefen(sicht, posten.KategorieId, posten.EinheitId, posten.VeranstaltungId, bisher is not null);
        var vorgang = db.NeuerVorgang("Posten im Jahresplan gesetzt", ausfuehrung, zeit);
        var p = bisher is null ? new() { PlanfassungId = fassung.Id, BuchungskategorieId = posten.KategorieId, Quelle = posten.Quelle, EinheitId = posten.EinheitId, VeranstaltungId = posten.VeranstaltungId } : await db.Q<Planposten>().SingleAsync(x => x.Id == bisher.Id, abbruch);
        (p.BetragCent, p.Text) = (posten.Seite == Geldseite.Einnahme ? betragCent : -betragCent, Kurz(text, 200));
        if (bisher is null)
        {
            p.AngelegtVon(vorgang);
            db.Add(p);
        }
        else
        {
            p.GeaendertVon(vorgang);
        }

        await FertigAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit($"{sicht.Kategoriename(p.BuchungskategorieId, p.Quelle)}, {sicht.Einheiten.Name(p.EinheitId)}{(sicht.Veranstaltungsname(p.VeranstaltungId) is { } v ? $", {v}" : "")}: {Geld.Text(betragCent)} sind geplant.");
    }

    public async Task<NaechsteSchritte> PostenStreichenAsync(Guid postenId, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var p = await db.Q<Planposten>().FirstOrDefaultAsync(x => x.Id == postenId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("POSTEN_UNBEKANNT", "Diesen Posten gibt es nicht (mehr).");
        var (_, sicht) = await EntwurfAsync(p.PlanfassungId, abbruch);
        Zustaendig(sicht, p.EinheitId);
        p.BeendetVon(db.NeuerVorgang("Posten im Jahresplan gestrichen", ausfuehrung, zeit));
        await FertigAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit($"{sicht.Kategoriename(p.BuchungskategorieId, p.Quelle)} ist aus dem Entwurf gestrichen.");
    }

    /// <summary>Legt den Entwurf mit einem Beschluss fest; er gilt sofort und ändert sich nicht mehr.</summary>
    public async Task<NaechsteSchritte> FestlegenAsync(Guid fassungId, Guid beschlussId, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var (fassung, sicht) = await EntwurfAsync(fassungId, abbruch);
        sicht = await NurAllesAsync(fassung.Jahr, abbruch);
        if ((await PostenAsync(sicht, fassung.Id, abbruch)).Count == 0)
        {
            throw new FachlicherFehler("PLAN_LEER", "Der Entwurf hat noch keinen Posten.");
        }

        if ((await BeschluesseAsync(abbruch)).All(b => b.Id != beschlussId))
        {
            throw new FachlicherFehler("BESCHLUSS_FEHLT", "Bitte den Beschluss wählen, der den Plan festlegt.", abhilfe: new("Beschluss nachtragen", "beschluesse"));
        }

        var vorgang = db.NeuerVorgang("Jahresplan festgelegt", ausfuehrung, zeit);
        (fassung.FestgelegtDurch, fassung.FestgelegtDurchId, fassung.BeschlussId) = (vorgang, vorgang.Id, beschlussId);
        await FertigAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit($"Der Plan für {fassung.Jahr} ist festgelegt.", new Folgeschritt("Zum Finanzcockpit", $"finanzen/cockpit?jahr={fassung.Jahr}", true));
    }

    public async Task<NaechsteSchritte> VerwerfenAsync(Guid fassungId, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var (fassung, _) = await EntwurfAsync(fassungId, abbruch);
        await NurAllesAsync(fassung.Jahr, abbruch);
        fassung.BeendetVon(db.NeuerVorgang("Entwurf des Jahresplans verworfen", ausfuehrung, zeit));
        await FertigAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit("Der Entwurf ist verworfen.");
    }

    // ---- Vormerkungen ----

    /// <param name="id">Leer = neu.</param>
    public async Task<NaechsteSchritte> VormerkenAsync(Guid? id, Vormerkungsangabe angabe, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angabe);
        await using var transaktion = await SperrenAsync(abbruch);
        var sicht = await SichtAsync(angabe.Faellig.Year, abbruch);
        Betrag(angabe.BetragCent);
        var name = Kurz(angabe.Bezeichnung, 200) ?? throw new FachlicherFehler("ANGABE_FEHLT", "Bitte kurz angeben, wofür.");
        Offen(angabe.Faellig.Year).Sicherstellen();
        var v = id is { } vorhanden ? await OffeneVormerkungAsync(sicht, vorhanden, abbruch) : new();
        ZuordnungPruefen(sicht, angabe.KategorieId, angabe.EinheitId, angabe.VeranstaltungId, id is not null && v.BuchungskategorieId == angabe.KategorieId && v.EinheitId == angabe.EinheitId && v.VeranstaltungId == angabe.VeranstaltungId);
        (v.Bezeichnung, v.BetragCent, v.Faellig) = (name, angabe.Seite == Geldseite.Einnahme ? angabe.BetragCent : -angabe.BetragCent, angabe.Faellig);
        (v.BuchungskategorieId, v.EinheitId, v.VeranstaltungId) = (angabe.KategorieId, angabe.EinheitId, angabe.VeranstaltungId);
        var vorgang = db.NeuerVorgang(id is null ? "Betrag vorgemerkt" : "Vormerkung geändert", ausfuehrung, zeit);
        if (id is null)
        {
            v.AngelegtVon(vorgang);
            db.Add(v);
        }
        else
        {
            v.GeaendertVon(vorgang);
        }

        await FertigAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit($"„{name}“ ist mit {Geld.Text(angabe.BetragCent)} vorgemerkt.");
    }

    public async Task<NaechsteSchritte> VormerkungEntfaelltAsync(Guid id, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var v = await OffeneVormerkungAsync(await SichtAsync(Heute.Year, abbruch), id, abbruch);
        v.BeendetVon(db.NeuerVorgang("Vormerkung entfallen", ausfuehrung, zeit));
        await FertigAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit($"„{v.Bezeichnung}“ ist nicht mehr vorgemerkt.");
    }

    /// <summary>Buchungen, mit denen diese Vormerkung erledigt sein kann: gleiche Kategorie und Seite, noch keiner Vormerkung zugeordnet; die mit dem nächsten Betrag zuerst.</summary>
    public async Task<IReadOnlyList<(Guid Id, string Text)>> PassendeBuchungenAsync(Guid id, CancellationToken abbruch = default)
    {
        var sicht = await SichtAsync(Heute.Year, abbruch);
        var v = await OffeneVormerkungAsync(sicht, id, abbruch);
        var ab = v.Faellig.AddYears(-1);
        return [.. (await Passende(v).Where(b => b.Tag >= ab).AsNoTracking().ToListAsync(abbruch)).Where(b => sicht.Sieht(sicht.Einheiten.Abteilung(b.EinheitId)))
            .OrderBy(b => Math.Abs(b.BetragCent - v.BetragCent)).ThenByDescending(b => b.Tag).Take(50)
            .Select(b => (b.Id, $"B{b.Nummer}, {b.Tag:dd.MM.yyyy}, {Geld.Text(Math.Abs(b.BetragCent))}{(b.Text is null ? "" : $", {b.Text}")}"))];
    }

    public async Task<NaechsteSchritte> VormerkungGebuchtAsync(Guid id, Guid buchungId, CancellationToken abbruch = default)
    {
        await using var transaktion = await SperrenAsync(abbruch);
        var sicht = await SichtAsync(Heute.Year, abbruch);
        var v = await OffeneVormerkungAsync(sicht, id, abbruch);
        var b = await Passende(v).AsNoTracking().FirstOrDefaultAsync(x => x.Id == buchungId, abbruch);
        if (b is null || !sicht.Sieht(sicht.Einheiten.Abteilung(b.EinheitId)))
        {
            throw new FachlicherFehler("BUCHUNG_PASST_NICHT", "Diese Buchung passt nicht zur Vormerkung oder gehört schon zu einer anderen.");
        }

        v.BuchungId = b.Id;
        v.GeaendertVon(db.NeuerVorgang("Vormerkung gebucht", ausfuehrung, zeit));
        await FertigAsync(transaktion, abbruch);
        return NaechsteSchritte.Mit($"„{v.Bezeichnung}“ ist mit B{b.Nummer} erledigt.");
    }

    private IQueryable<Buchung> Passende(Vormerkung v) => db.Q<Buchung>().Where(b => b.BuchungskategorieId == v.BuchungskategorieId && b.BetragCent > 0 == v.BetragCent > 0 && b.StornierteBuchungId == null
        && !db.Q<Buchung>().Any(s => s.StornierteBuchungId == b.Id) && !db.Q<Vormerkung>().Any(x => x.BuchungId == b.Id && x.BeendetDurchId == null));

    /// <summary>Weder entfallen noch durch eine gültige Buchung erledigt.</summary>
    private IQueryable<Vormerkung> OffeneVormerkungen() =>
        db.Q<Vormerkung>().Where(v => v.BeendetDurchId == null && (v.BuchungId == null || db.Q<Buchung>().Any(s => s.StornierteBuchungId == v.BuchungId)));

    private async Task<Vormerkung> OffeneVormerkungAsync(Sicht sicht, Guid id, CancellationToken abbruch)
    {
        var v = await OffeneVormerkungen().FirstOrDefaultAsync(x => x.Id == id, abbruch);
        return v is not null && sicht.Sieht(v.EinheitId) ? v : throw new FachlicherFehler("VORMERKUNG_UNBEKANNT", "Diese Vormerkung gibt es nicht (mehr).");
    }

    // ---- Laden ----

    private async Task<List<Geldbewegung>> BewegungenAsync(Sicht sicht, int jahr, CancellationToken abbruch) =>
        (await Geldfluss.LadenAsync(db, new(jahr, 1, 1), new(jahr + 1, 1, 1), abbruch)).Where(b => sicht.Sieht(sicht.Einheiten.Abteilung(b.EinheitId))).ToList();

    private async Task<List<(Geldfakt Fakt, Bewegungszeile Zeile)>> VorgemerktAsync(Sicht sicht, int jahr, CancellationToken abbruch)
    {
        var (von, bis) = (new DateOnly(jahr, 1, 1), new DateOnly(jahr + 1, 1, 1));
        var ab = jahr < Heute.Year ? bis : jahr == Heute.Year ? DateOnly.MinValue : von;   // Überfälliges steht noch aus und belastet deshalb das laufende Jahr
        var ergebnis = (await OffeneVormerkungen().AsNoTracking().Where(v => v.Faellig >= ab && v.Faellig < bis).ToListAsync(abbruch)).Where(v => sicht.Sieht(v.EinheitId))
            .Select(v => (sicht.Fakt(Geldart.Vorgemerkt, v.BetragCent > 0, v.BetragCent, v.BuchungskategorieId, null, v.EinheitId, v.VeranstaltungId),
                new Bewegungszeile(v.Id, v.Faellig, v.BetragCent, sicht.Kategoriename(v.BuchungskategorieId, null), sicht.Einheiten.Name(v.EinheitId), v.Bezeichnung, "Vormerkung", null, sicht.Veranstaltungsname(v.VeranstaltungId),
                    new(v.Bezeichnung, v.BetragCent > 0 ? Geldseite.Einnahme : Geldseite.Ausgabe, Math.Abs(v.BetragCent), v.Faellig, v.BuchungskategorieId, v.EinheitId, v.VeranstaltungId)))).ToList();
        foreach (var quelle in quellen)
        {
            foreach (var o in await quelle.OffeneBetraegeAsync(von, bis, abbruch))
            {
                Guid? Wert(string merkmal) => Guid.TryParse(o.Merkmale.GetValueOrDefault(merkmal), out var g) ? g : null;
                var (kategorie, einheit, veranstaltung, cent) = (Wert(Kategorie), sicht.Einheiten.Abteilung(Wert(Abteilung)), Wert(Veranstaltung), o.Seite == Geldseite.Einnahme ? o.BetragCent : -o.BetragCent);
                if (sicht.Sieht(einheit))
                {
                    ergebnis.Add((sicht.Fakt(Geldart.Vorgemerkt, cent > 0, cent, kategorie, null, einheit, veranstaltung),
                        new(null, o.Tag, cent, sicht.Kategoriename(kategorie, null), sicht.Einheiten.Name(einheit), o.Text, o.Herkunft, o.Adresse, sicht.Veranstaltungsname(veranstaltung), null)));
                }
            }
        }

        return ergebnis;
    }

    /// <summary>Fassungen eines Jahres ohne verworfene, die neueste zuerst.</summary>
    private Task<List<Planfassung>> FassungenAsync(int jahr, CancellationToken abbruch) =>
        db.Q<Planfassung>().AsNoTracking().Include(f => f.FestgelegtDurch).Where(f => f.Jahr == jahr && f.BeendetDurchId == null).OrderByDescending(f => f.Nummer).ToListAsync(abbruch);

    private async Task<List<Fassungszeile>> ZeilenAsync(List<Planfassung> fassungen, CancellationToken abbruch)
    {
        var sichtbar = fassungen.Any(f => f.BeschlussId != null) ? (await beschluesse.LageAsync(abbruch: abbruch)).Beschluesse.ToDictionary(b => b.Id) : [];
        var ergebnis = new List<Fassungszeile>();
        foreach (var f in fassungen)
        {
            // Verworfene Entwürfe zählen im Namen nicht mit
            var davor = await db.Q<Planfassung>().CountAsync(x => x.Jahr == f.Jahr && x.Nummer < f.Nummer && x.FestgelegtDurchId != null, abbruch);
            var gilt = f.FestgelegtDurchId is not null && !await db.Q<Planfassung>().AnyAsync(x => x.Jahr == f.Jahr && x.Nummer > f.Nummer && x.FestgelegtDurchId != null, abbruch);
            ergebnis.Add(new(f.Id, davor == 0 ? "Jahresplan" : $"{davor}. Nachtrag", f.FestgelegtDurch is { } v ? DateOnly.FromDateTime(Vereinszeit.Lokal(v.Zeitpunkt)) : null,
                f.BeschlussId is { } b ? sichtbar.TryGetValue(b, out var z) ? $"{z.Einheit}, {z.Datum:dd.MM.yyyy}: {z.Text}" : "Beschluss, den Sie nicht einsehen können" : null, gilt));
        }

        return ergebnis;
    }

    private async Task<List<Planposten>> PostenAsync(Sicht sicht, Guid fassungId, CancellationToken abbruch) =>
        (await db.Q<Planposten>().AsNoTracking().Where(p => p.PlanfassungId == fassungId && p.BeendetDurchId == null).ToListAsync(abbruch)).Where(p => sicht.Sieht(p.EinheitId)).ToList();

    /// <summary>Veranstaltungen des Jahres, die aus einer früheren dupliziert wurden, nach dieser.</summary>
    private async Task<Folgeveranstaltungen> FolgenAsync(int jahr, CancellationToken abbruch) =>
        new((await db.Q<Veranstaltung>().Where(v => v.VorbildveranstaltungId != null && v.BeendetDurchId == null && v.ErsterTag.Year == jahr).OrderBy(v => v.ErsterTag).ThenBy(v => v.Id)
            .Select(v => new { Vorbild = v.VorbildveranstaltungId!.Value, v.Id }).ToListAsync(abbruch)).GroupBy(v => v.Vorbild).ToDictionary(g => g.Key, g => g.First().Id));

    // ---- Rechte und Prüfungen ----

    /// <summary>Was die Person sieht und plant; wirft, wenn es nichts ist.</summary>
    private async Task<Sicht> SichtAsync(int jahr, CancellationToken abbruch) => await SichtOderNullAsync(jahr, abbruch)
        ?? throw new FachlicherFehler("KEINE_PLANUNG", "Das Finanzcockpit sehen Kasse, Vorstand und Geschäftsführung, die Abteilungsleitung für ihre Abteilung.", "Kassenwart/in, Vorstand, Abteilungsleitung");

    private async Task<Sicht?> SichtOderNullAsync(int jahr, CancellationToken abbruch)
    {
        if (jahr is < 2000 or > 2200)
        {
            throw new FachlicherFehler("JAHR_UNGUELTIG", "Dieses Jahr gibt es hier nicht.");
        }

        var alles = (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Erlaubt;
        var einheiten = await Kostenstellenbaum.LadenAsync(db, jahr == Heute.Year ? Heute : new(jahr, 12, 31), abbruch);
        var ich = ausfuehrung.PersonId;
        var geleitet = alles ? [] : (await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich && f.Rolle == Rolle.Abteilungsleitung).Select(f => f.EinheitId).ToListAsync(abbruch))
            .Where(e => einheiten.Abteilung(e) == e).ToHashSet();
        return !alles && geleitet.Count == 0 ? null
            : new(alles, geleitet, einheiten, await db.Q<Buchungskategorie>().AsNoTracking().ToDictionaryAsync(k => k.Id, abbruch),
                (await Veranstaltungsbezug.LadenAsync(db, db.Q<Veranstaltung>(), abbruch)).ToDictionary(v => v.Id));
    }

    private async Task<Sicht> NurAllesAsync(int jahr, CancellationToken abbruch) => await SichtAsync(jahr, abbruch) is { Alles: true } sicht ? sicht
        : throw new FachlicherFehler("NICHT_FUER_VEREIN", "Den Plan des ganzen Vereins legen Kasse, Vorstand und Geschäftsführung an und fest.", WerFestlegt);

    private async Task<(Planfassung Fassung, Sicht Sicht)> EntwurfAsync(Guid id, CancellationToken abbruch)
    {
        var f = await db.Q<Planfassung>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("FASSUNG_UNBEKANNT", "Diese Fassung gibt es nicht (mehr).");
        var sicht = await SichtAsync(f.Jahr, abbruch);
        Offen(f.Jahr).Sicherstellen();
        return f.FestgelegtDurchId is null ? (f, sicht) : throw new FachlicherFehler("KEIN_ENTWURF", "Eine festgelegte Fassung ändert sich nicht mehr. Für Änderungen gibt es den Nachtrag.");
    }

    private Freigabe Offen(int jahr) => jahr < Heute.Year ? Freigabe.Nein("JAHR_VORBEI", "Dieses Jahr ist vorbei.")
        : jahr > Heute.Year + 5 ? Freigabe.Nein("JAHR_ZU_WEIT", "Planen geht höchstens fünf Jahre voraus.") : Freigabe.Ja;

    private static void Zustaendig(Sicht sicht, Guid? einheit)
    {
        if (!sicht.Sieht(einheit))
        {
            throw new FachlicherFehler("NICHT_ZUSTAENDIG", "Das geht nur für Ihre eigene Abteilung.", WerFestlegt);
        }
    }

    private static void ZuordnungPruefen(Sicht sicht, Guid? kategorie, Guid? einheit, Guid? veranstaltung, bool unveraendert)
    {
        Zustaendig(sicht, einheit);
        if (!unveraendert && kategorie is { } k && (!sicht.Kategorien.TryGetValue(k, out var gefunden) || gefunden.Beendet))
        {
            throw new FachlicherFehler("KATEGORIE_UNBEKANNT", "Diese Kategorie gibt es nicht (mehr).", abhilfe: new("Kategorien", "finanzen/kategorien"));
        }

        if (!unveraendert && einheit is { } e && !sicht.Einheiten.Planbare.Contains(e))
        {
            throw new FachlicherFehler("KOSTENSTELLE_UNBEKANNT", "Geplant wird für Abteilungen, nicht für einzelne Gruppen. Diese Abteilung gibt es in dem Jahr nicht.");
        }

        if (!unveraendert && veranstaltung is { } v && !(sicht.Veranstaltungen.TryGetValue(v, out var wahl) && sicht.Plant(wahl)))
        {
            throw new FachlicherFehler("VERANSTALTUNG_UNBEKANNT", "Diese Veranstaltung gibt es nicht, oder sie gehört zu einer anderen Abteilung.");
        }
    }

    private static void Betrag(long cent)
    {
        if (cent is <= 0 or > Hoechstens)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Bitte einen Betrag über 0 € angeben.");
        }
    }

    private static string? Kurz(string? text, int laenge) => string.IsNullOrWhiteSpace(text) ? null
        : text.Trim() is var t && t.Length <= laenge ? t : throw new FachlicherFehler("ZU_LANG", $"Der Text ist zu lang (höchstens {laenge} Zeichen).");

    /// <summary>Dieselbe Sperre wie Zahlungen und Buchungen.</summary>
    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction?> SperrenAsync(CancellationToken abbruch)
    {
        db.NeuBeginnen();
        var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        return transaktion;
    }

    private async Task FertigAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaktion, CancellationToken abbruch)
    {
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }
    }

    /// <param name="Nach">Vorbild und die daraus duplizierte Veranstaltung.</param>
    private sealed record Folgeveranstaltungen(IReadOnlyDictionary<Guid, Guid> Nach)
    {
        public Guid? Folge(Guid? vorjahr) => vorjahr is { } v && Nach.TryGetValue(v, out var neu) ? neu : null;
    }

    /// <summary>Was eine Person sieht, mit den Namen dazu.</summary>
    /// <param name="Alles">Ganzer Verein; sonst nur <paramref name="Geleitet"/>.</param>
    private sealed record Sicht(bool Alles, IReadOnlySet<Guid> Geleitet, Kostenstellenbaum Einheiten, IReadOnlyDictionary<Guid, Buchungskategorie> Kategorien, IReadOnlyDictionary<Guid, Veranstaltungswahl> Veranstaltungen)
    {
        /// <summary>Eine Abteilungsleitung plant für Veranstaltungen ihrer Abteilung und des ganzen Vereins.</summary>
        public bool Plant(Veranstaltungswahl v) => Einheiten.Abteilung(v.EinheitId) is not { } a || Sieht(a);

        public string? Veranstaltungsname(Guid? id) => id is { } v ? Veranstaltungen[v].Text : null;

        public string? NurAbteilungen => Alles ? null : string.Join(", ", Geleitet.Select(e => Einheiten.Name(e)).Order(Woerter));

        /// <param name="abteilung">Abteilung direkt unter dem Verein; leer = ganzer Verein.</param>
        public bool Sieht(Guid? abteilung) => Alles || (abteilung is { } a && Geleitet.Contains(a));

        public bool Sieht(Guid abteilung) => Sieht((Guid?)abteilung);

        public Sphaere? Sphaere(Guid? kategorie, Zahlungsquelle? quelle) => quelle is { } q ? q.Bereich() : kategorie is { } k ? Kategorien[k].Sphaere : null;

        public string Kategoriename(Guid? kategorie, Zahlungsquelle? quelle) => quelle is { } q ? Anzeige.Text(q) : kategorie is { } k ? Kategorien[k].Name : "noch ohne Kategorie";

        public string Kategoriename(string schluessel) => Guid.TryParse(schluessel, out var k) ? Kategoriename(k, null) : Enum.TryParse<Zahlungsquelle>(schluessel, out var q) ? Kategoriename(null, q) : Kategoriename(null, null);

        public Postenschluessel Schluessel(bool einnahme, Guid? kategorie, Zahlungsquelle? quelle, Guid? einheit, Guid? veranstaltung) =>
            new(einnahme ? Geldseite.Einnahme : Geldseite.Ausgabe, kategorie, quelle, Einheiten.Abteilung(einheit), veranstaltung);

        public Postenschluessel Schluessel(Planposten p) => new(p.BetragCent > 0 ? Geldseite.Einnahme : Geldseite.Ausgabe, p.BuchungskategorieId, p.Quelle, p.EinheitId, p.VeranstaltungId);

        public Geldfakt Fakt(Geldart art, bool einnahme, long cent, Guid? kategorie, Zahlungsquelle? quelle, Guid? einheit, Guid? veranstaltung) =>
            new(art, einnahme ? Geldseite.Einnahme : Geldseite.Ausgabe, einnahme ? cent : -cent, new Dictionary<string, string>
            {
                [Abteilung] = Einheiten.Abteilung(einheit)?.ToString() ?? "", [Kategorie] = kategorie?.ToString() ?? quelle?.ToString() ?? "", [Bereich] = Sphaere(kategorie, quelle)?.ToString() ?? "",
                [Veranstaltung] = veranstaltung?.ToString() ?? "",
            });
    }
}

/// <summary>Ordnet jede Kostenstelle der Abteilung direkt unter dem Verein zu: Geplant wird dort, gebucht auch auf einzelne Gruppen.</summary>
internal sealed class Kostenstellenbaum
{
    private readonly Dictionary<Guid, Einheitsangaben> angaben;

    private Kostenstellenbaum(Dictionary<Guid, Einheitsangaben> angaben, IReadOnlySet<Guid> planbare) => (this.angaben, Planbare) = (angaben, planbare);

    /// <summary>Abteilungen, die es am Stichtag gibt.</summary>
    public IReadOnlySet<Guid> Planbare { get; }

    public static async Task<Kostenstellenbaum> LadenAsync(Datenbank db, DateOnly tag, CancellationToken abbruch)
    {
        // Aufgelöste Abteilungen haben noch Buchungen; für sie gilt ihre letzte Fassung.
        var alle = (await db.Q<Einheitsangaben>().AsNoTracking().Where(e => e.ErsetztDurchId == null).ToListAsync(abbruch)).GroupBy(e => e.EinheitId)
            .ToDictionary(g => g.Key, g => g.FirstOrDefault(e => e.GiltAm(tag)) ?? g.MaxBy(e => e.GueltigVon)!);
        var baum = new Kostenstellenbaum(alle, new HashSet<Guid>());
        return new(alle, alle.Values.Where(e => e.GiltAm(tag) && baum.Abteilung(e.EinheitId) == e.EinheitId).Select(e => e.EinheitId).ToHashSet());
    }

    public Guid? Abteilung(Guid? einheit)
    {
        for (var tiefe = 0; einheit is { } id && tiefe < 20; tiefe++)
        {
            var e = angaben[id];
            if (e.Art == Einheitsart.Verein)
            {
                return null;
            }

            if (e.UebergeordneteEinheitId is not { } oben || angaben[oben].Art == Einheitsart.Verein)
            {
                return id;
            }

            einheit = oben;
        }

        return null;
    }

    public string Name(Guid? einheit) => einheit is { } id && angaben[id].Art != Einheitsart.Verein ? angaben[id].Name : "ganzer Verein";
}
