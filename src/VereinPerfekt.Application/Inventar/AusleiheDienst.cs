using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Instandhaltung;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Inventar;

/// <summary>Person, Gruppe oder Regeltermin im Auswahlfeld.</summary>
public sealed record Auswahl(Guid Id, string Name);

/// <param name="Wann">„jeden Dienstag 17:00 bis 18:30 Uhr“ oder der Zeitraum.</param>
/// <param name="Doppelt">Überschneidet sich mit einer anderen Reservierung, z. B. nach einer Verlegung.</param>
public sealed record Reservierungszeile(Guid Id, string Wer, string Wann, DateTime? Naechste, bool Doppelt, bool DarfAufheben);

/// <param name="Personen">Nur für Gerätewart: an wen ausgegeben werden kann.</param>
/// <param name="Regeltermine">Regeltermine der Gruppen, die man leitet.</param>
/// <param name="Gruppen">Gruppen, für die man reservieren darf.</param>
public sealed record Ausleihmoeglichkeiten(IReadOnlyList<Auswahl> Personen, IReadOnlyList<Auswahl> Einheiten, IReadOnlyList<Auswahl> Regeltermine, IReadOnlyList<Auswahl> Gruppen,
    IReadOnlyList<Reservierungszeile> Reservierungen);

/// <param name="Teil">Nur diese Stimme oder dieses Textbuch, nicht der ganze Satz.</param>
/// <param name="Vertretende">Bei Minderjährigen unterschreiben die Eltern.</param>
public sealed record Leihvertrag(string Verein, Inventarstueck Stueck, string? Teil, string Wer, Postanschrift? Anschrift, bool Minderjaehrig, IReadOnlyList<string> Vertretende, DateOnly Seit, DateOnly? Bis, int? KautionCent, string Rueckgabeort);

/// <summary>Ausgabe, Rückgabe, Erinnerung und Reservierung (UC-1602, FA-1602).</summary>
public sealed class AusleiheDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, InventarDienst inventar, TurnierDienst turniere, Postausgang postausgang)
{
    /// <summary>So weit werden Überschneidungen mit wiederkehrenden Terminen geprüft.</summary>
    private const int PruefTage = 180;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Ausleihmoeglichkeiten> MoeglichkeitenAsync(Guid stueckId, CancellationToken abbruch = default)
    {
        var pflegt = (await inventar.DarfPflegenAsync(abbruch)).Erlaubt;
        var gruppen = (await turniere.EinheitenZumLeitenAsync(abbruch)).Where(e => e.Art is Einheitsart.Gruppe or Einheitsart.Abteilung or Einheitsart.Ensemble).OrderBy(e => e.Name, StringComparer.CurrentCulture).ToList();
        var geleitet = gruppen.Select(g => g.EinheitId).ToHashSet();
        var plan = await Terminplanlader.LadenAsync(db, Heute, Heute, abbruch);
        var namen = await EinheitenAsync(abbruch);
        var regel = plan.Regeltermine.Where(r => geleitet.Contains(r.EinheitId)).Select(r => (r, Text: Regeltext(plan, r.Id)))
            .Where(x => x.Text is not null).Select(x => new Auswahl(x.r.Id, $"{namen.GetValueOrDefault(x.r.EinheitId)}: {x.Text}")).OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList();
        var personen = pflegt ? await db.Gueltig<Mitgliedschaft>(Heute).Select(m => m.PersonId).Distinct().ToListAsync(abbruch) : [];
        return new((await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch)).Select(n => new Auswahl(n.Key, n.Value)).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList(),
            pflegt ? namen.Select(n => new Auswahl(n.Key, n.Value)).OrderBy(n => n.Name, StringComparer.CurrentCulture).ToList() : [], regel, gruppen.Select(g => new Auswahl(g.EinheitId, g.Name)).ToList(),
            await ReservierungenAsync(stueckId, plan, namen, pflegt, geleitet, abbruch));
    }

    private async Task<Dictionary<Guid, string>> EinheitenAsync(CancellationToken abbruch) => await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);

    private static string? Regeltext(Terminplan plan, Guid regeltermin) =>
        plan.Angaben.Where(a => a.RegelterminId == regeltermin).OrderBy(a => a.GueltigVon).LastOrDefault() is { } a ? $"{a.Wochentag} {a.Beginn:HH:mm} bis {a.Ende:HH:mm} Uhr" : null;

    /// <summary>Zeiträume, in denen die Reservierung den Gegenstand braucht.</summary>
    private static List<(DateTime Von, DateTime Bis)> Zeiten(Terminplan plan, ILookup<Guid, Terminvorkommen> termine, Inventarreservierung r) =>
        r.RegelterminId is { } t ? termine[t].Select(v => (v.BeginntAm, v.EndetAm)).ToList() : [(Vereinszeit.Lokal(r.Beginn!.Value), Vereinszeit.Lokal(r.Ende!.Value))];

    private ILookup<Guid, Terminvorkommen> Termine(Terminplan plan) => plan.Vorkommen(Heute, Heute.AddDays(PruefTage)).Where(v => v.Ausfall is null && v.Schluessel.Plantag is not null).ToLookup(v => v.Schluessel.Id);

    private async Task<List<Inventarreservierung>> LaufendeAsync(Guid stueckId, CancellationToken abbruch)
    {
        var jetzt = zeit.GetUtcNow();
        return await db.Q<Inventarreservierung>().AsNoTracking().Where(r => r.InventarstueckId == stueckId && r.BeendetDurchId == null && (r.Ende == null || r.Ende > jetzt)).ToListAsync(abbruch);
    }

    private async Task<List<Reservierungszeile>> ReservierungenAsync(Guid stueckId, Terminplan plan, Dictionary<Guid, string> namen, bool pflegt, HashSet<Guid> geleitet, CancellationToken abbruch)
    {
        var termine = Termine(plan);
        var gruppe = plan.Regeltermine.ToDictionary(r => r.Id, r => r.EinheitId);
        var alle = (await LaufendeAsync(stueckId, abbruch)).Select(r => (R: r, Zeiten: Zeiten(plan, termine, r), Einheit: r.EinheitId ?? gruppe[r.RegelterminId!.Value])).ToList();
        return alle.Select(x => new Reservierungszeile(x.R.Id, namen.GetValueOrDefault(x.Einheit, "Gruppe"),
                x.R.RegelterminId is { } t ? $"jeden {Regeltext(plan, t)}" : Zeitraum(x.Zeiten[0]), x.Zeiten.Select(z => (DateTime?)z.Von).Min(),
                alle.Any(y => y.R.Id != x.R.Id && Inventarregeln.Ueberschneidung(x.Zeiten, y.Zeiten) is not null), pflegt || geleitet.Contains(x.Einheit)))
            .OrderBy(z => z.Naechste ?? DateTime.MaxValue).ToList();
    }

    private static string Zeitraum((DateTime Von, DateTime Bis) z) => z.Von.Date == z.Bis.Date ? $"{z.Von:dd.MM.yyyy HH:mm} bis {z.Bis:HH:mm} Uhr" : $"{z.Von:dd.MM.yyyy HH:mm} bis {z.Bis:dd.MM.yyyy HH:mm} Uhr";

    /// <summary>Ausgabe an eine Person oder eine Gruppe.</summary>
    public Task<NaechsteSchritte> AusgebenAsync(Guid stueckId, Guid? person, Guid? einheit, DateOnly? bis, int? kautionCent, CancellationToken abbruch = default) =>
        AusgebenAsync(stueckId, null, person, einheit, bis, kautionCent, abbruch);

    /// <summary>Ein Exemplar für einen Teil eines Werks: eine Stimme aus dem Notensatz, ein Textbuch für eine Rolle (FA-2705). Nie mehr, als am Werk zugeordnet ist.</summary>
    public Task<NaechsteSchritte> TeilAusgebenAsync(Guid stueckId, Guid teilId, Guid? person, Guid? einheit, DateOnly? bis, CancellationToken abbruch = default) =>
        AusgebenAsync(stueckId, teilId, person, einheit, bis, null, abbruch);

    private async Task<NaechsteSchritte> AusgebenAsync(Guid stueckId, Guid? teilId, Guid? person, Guid? einheit, DateOnly? bis, int? kautionCent, CancellationToken abbruch)
    {
        if (person is null == einheit is null)
        {
            throw new FachlicherFehler("WER", "Bitte eine Person oder eine Gruppe wählen.");
        }

        if (bis < Heute || kautionCent is <= 0)
        {
            throw new FachlicherFehler("ANGABEN_UNGUELTIG", "Die Rückgabe muss heute oder später sein, eine Kaution größer als 0.");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(InventarDienst.Sperre, abbruch);
        var ansicht = await inventar.StueckAsync(stueckId, abbruch);
        ansicht.Pflegen.Sicherstellen();
        var s = ansicht.Zeile.Stueck;
        if (s.Beendet || ansicht.Zeile.Gesperrt || ansicht.Zeile.Ausleihe is not null)
        {
            throw new FachlicherFehler("NICHT_DA", s.Beendet ? "Der Gegenstand ist ausgemustert." : ansicht.Zeile.Gesperrt ? "Der Gegenstand ist gesperrt; warum, steht bei Mängeln und Prüfungen." : "Der Gegenstand ist schon verliehen. Bitte erst die Rückgabe eintragen.");
        }

        if (teilId is null && ansicht.Zeile.Teilausleihen.Count > 0)
        {
            throw new FachlicherFehler("TEILE_VERLIEHEN", $"Daraus ist noch etwas verliehen: {string.Join(", ", ansicht.Zeile.Teilausleihen.Select(x => x.Teil).Distinct())}. Bitte erst die Rückgabe eintragen.");
        }

        var teil = teilId is { } t ? await TeilPruefenAsync(s, t, person, ansicht.Zeile.Teilausleihen, abbruch) : null;
        if (!s.Ausleihbar && person is not null)
        {
            throw new FachlicherFehler("NICHT_AUSLEIHBAR", "Dieser Gegenstand wird nicht an Personen verliehen. Das steht bei den Angaben.");
        }

        var moeglich = await MoeglichkeitenAsync(stueckId, abbruch);
        var wer = (person is null ? moeglich.Einheiten : moeglich.Personen).FirstOrDefault(p => p.Id == (person ?? einheit))?.Name
            ?? throw new FachlicherFehler("WER", "Verliehen wird nur an Mitglieder und an Gruppen des Vereins.");
        var a = new Ausleihe { InventarstueckId = stueckId, WerkteilId = teilId, PersonId = person, EinheitId = einheit, RueckgabeBis = bis, KautionCent = kautionCent };
        a.AngelegtVon(db.NeuerVorgang("Gegenstand ausgegeben", ausfuehrung, zeit));
        db.Add(a);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var reserviert = moeglich.Reservierungen.Where(r => r.Naechste is { } n && (bis is null || DateOnly.FromDateTime(n) <= bis)).ToList();
        return NaechsteSchritte.Mit($"„{Name(s, teil)}“ ist an {wer} ausgegeben{(bis is { } b ? $" bis {b:dd.MM.yyyy}" : "")}.{(reserviert.Count > 0 ? $" Achtung, in dieser Zeit reserviert: {string.Join("; ", reserviert.Select(r => $"{r.Wer}, {r.Wann}"))}." : "")}",
            person is null ? new Folgeschritt("Zum Inventar", "/inventar", true) : new Folgeschritt("Leihvertrag drucken", $"/inventar/leihvertrag/{a.Id}", true));
    }

    /// <summary>
    /// So viele Exemplare liegen für den Teil bereit: was dem Teil selbst zugeordnet ist. Ist der Gegenstand nur dem ganzen Werk zugeordnet (Textbücher), teilen sich alle Teile dessen Anzahl.
    /// </summary>
    private async Task<Werkteil> TeilPruefenAsync(Inventarstueck s, Guid teilId, Guid? person, IReadOnlyList<Ausleihzeile> verliehen, CancellationToken abbruch)
    {
        var teil = await db.Q<Werkteil>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == teilId && t.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("EINTRAG_UNBEKANNT", "Diesen Eintrag gibt es nicht mehr. Bitte die Seite neu laden.");
        var material = await db.Q<Werkmaterial>().AsNoTracking().Where(m => m.InventarstueckId == s.Id && m.BeendetDurchId == null).ToListAsync(abbruch);
        var eigen = material.Where(m => m.WerkteilId == teilId).Sum(m => m.Anzahl);
        var einzeln = material.Select(m => m.WerkteilId).OfType<Guid>().ToHashSet();
        var (vorhanden, weg) = eigen > 0 ? (eigen, verliehen.Count(a => a.TeilId == teilId))
            : (material.Where(m => m.WerkId == teil.WerkId).Sum(m => m.Anzahl), verliehen.Count(a => !einzeln.Contains(a.TeilId!.Value)));
        if (vorhanden == 0)
        {
            throw new FachlicherFehler("KEIN_MATERIAL", $"„{s.Bezeichnung}“ ist im Repertoire nicht zu „{teil.Name}“ zugeordnet.");
        }

        if (person is not null && verliehen.Any(a => a.TeilId == teilId && a.PersonId == person))
        {
            throw new FachlicherFehler("SCHON_GELIEHEN", $"„{teil.Name}“ hat diese Person schon.");
        }

        return weg < vorhanden ? teil : throw new FachlicherFehler("NICHTS_MEHR_DA", $"Von „{Name(s, teil)}“ {(vorhanden == 1 ? "ist das einzige Exemplar" : $"sind alle {vorhanden} Exemplare")} verliehen.");
    }

    private static string Name(Inventarstueck s, Werkteil? teil) => teil is null ? s.Bezeichnung : $"{s.Bezeichnung}, {teil.Name}";

    /// <summary>Laufende Ausleihen einzelner Teile eines Werks und seines Materials; Namen wie im Inventar nur für Berechtigte.</summary>
    public async Task<IReadOnlyList<Ausleihzeile>> JeWerkAsync(Guid werkId, CancellationToken abbruch = default)
    {
        var pflegt = (await inventar.DarfPflegenAsync(abbruch)).Erlaubt;
        var teile = db.Q<Werkteil>().Where(t => t.WerkId == werkId).Select(t => t.Id);
        var material = db.Q<Werkmaterial>().Where(m => m.BeendetDurchId == null && (m.WerkId == werkId || m.WerkteilId != null && teile.Contains(m.WerkteilId.Value))).Select(m => m.InventarstueckId);
        var offen = await db.Q<Ausleihe>().AsNoTracking().Include(a => a.AngelegtDurch)
            .Where(a => a.BeendetDurchId == null && (a.WerkteilId == null ? material.Contains(a.InventarstueckId) : teile.Contains(a.WerkteilId.Value))).ToListAsync(abbruch);
        var ids = offen.Select(a => a.InventarstueckId).Distinct().ToList();
        return await inventar.AusleihzeilenAsync(offen, await db.Q<Inventarstueck>().AsNoTracking().Where(s => ids.Contains(s.Id)).ToListAsync(abbruch), pflegt, abbruch);
    }

    /// <summary>Zurück; ein Schaden wird gleich als Mangel gemeldet.</summary>
    public async Task<NaechsteSchritte> ZurueckAsync(Guid ausleiheId, string? mangel, bool gesperrt, CancellationToken abbruch = default)
    {
        var (a, s) = await LadenAsync(ausleiheId, abbruch);
        var vorgang = db.NeuerVorgang("Gegenstand zurückgegeben", ausfuehrung, zeit);
        a.BeendetVon(vorgang);
        if (InventarDienst.Leer(mangel, 200) is { } text)
        {
            var m = new Mangel { InventarstueckId = s.Id, Text = text, NichtBenutzen = gesperrt };
            m.AngelegtVon(vorgang);
            db.Add(m);
        }

        await db.SaveChangesAsync(abbruch);
        var teil = a.WerkteilId is { } t ? await db.Q<Werkteil>().AsNoTracking().FirstAsync(x => x.Id == t, abbruch) : null;
        return InventarDienst.Schritte(s, $"„{Name(s, teil)}“ ist zurück.{(a.KautionCent is { } k ? $" Bitte die Kaution von {Domain.Finanzen.Geld.Text(k)} klären." : "")}");
    }

    public async Task<NaechsteSchritte> VerlaengernAsync(Guid ausleiheId, DateOnly? bis, CancellationToken abbruch = default)
    {
        var (a, s) = await LadenAsync(ausleiheId, abbruch);
        if (bis < Heute)
        {
            throw new FachlicherFehler("DATUM", "Die Rückgabe muss heute oder später sein.");
        }

        (a.RueckgabeBis, a.ErinnertDurch, a.ErinnertDurchId) = (bis, null, null);
        a.GeaendertVon(db.NeuerVorgang("Ausleihe verlängert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return InventarDienst.Schritte(s, bis is { } b ? $"Die Rückgabe ist jetzt bis {b:dd.MM.yyyy} vorgesehen." : "Die Ausleihe läuft jetzt bis auf Weiteres.");
    }

    /// <summary>Für alle Termine eines Regeltermins oder für eine Gruppe in einem Zeitraum.</summary>
    public async Task<NaechsteSchritte> ReservierenAsync(Guid stueckId, Guid? regeltermin, Guid? einheit, DateTime? von, DateTime? bis, CancellationToken abbruch = default)
    {
        if (regeltermin is null && (einheit is null || von is null || bis is null || von >= bis || bis <= Vereinszeit.Lokal(zeit.GetUtcNow()) || bis - von > TimeSpan.FromDays(60)))
        {
            throw new FachlicherFehler("ZEITRAUM", "Bitte einen Regeltermin wählen oder Gruppe, Beginn und Ende angeben (höchstens 60 Tage, nicht in der Vergangenheit).");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(InventarDienst.Sperre, abbruch);
        var s = await db.Q<Inventarstueck>().FirstOrDefaultAsync(x => x.Id == stueckId && x.BeendetDurchId == null, abbruch) ?? throw InventarDienst.Unbekannt();
        var plan = await Terminplanlader.LadenAsync(db, Heute, Heute, abbruch);
        var gruppe = regeltermin is { } t ? plan.Regeltermine.FirstOrDefault(r => r.Id == t)?.EinheitId ?? throw Terminplanlader.NichtGefunden() : einheit!.Value;
        await DarfFuerAsync(gruppe, abbruch);
        if (await Instandhaltung.InstandhaltungsDienst.StuecksperreAsync(db, stueckId, Heute, abbruch) is { } grund)
        {
            throw new FachlicherFehler("GESPERRT", $"„{s.Bezeichnung}“ ist {grund}.", abhilfe: new("Gegenstand ansehen", Seitenpfad(stueckId)));
        }

        var neu = new Inventarreservierung { InventarstueckId = stueckId, RegelterminId = regeltermin };
        if (regeltermin is null)
        {
            (neu.EinheitId, neu.Beginn, neu.Ende) = (einheit, Zeitpunkt(von!.Value), Zeitpunkt(bis!.Value));
        }

        var termine = Termine(plan);
        var zeiten = Zeiten(plan, termine, neu);
        foreach (var andere in await LaufendeAsync(stueckId, abbruch))
        {
            if (andere.RegelterminId is { } r && r == regeltermin || Inventarregeln.Ueberschneidung(zeiten, Zeiten(plan, termine, andere)) is not null)
            {
                var ab = Inventarregeln.Ueberschneidung(zeiten, Zeiten(plan, termine, andere));
                var wer = (await EinheitenAsync(abbruch)).GetValueOrDefault(andere.EinheitId ?? plan.Regeltermine.First(x => x.Id == andere.RegelterminId).EinheitId, "eine andere Gruppe");
                throw new FachlicherFehler("SCHON_RESERVIERT", $"„{s.Bezeichnung}“ ist {(ab is { } d ? $"am {d:dd.MM.yyyy} um {d:HH:mm} Uhr " : "")}schon reserviert: {wer}.", wer);
            }
        }

        neu.AngelegtVon(db.NeuerVorgang("Gegenstand reserviert", ausfuehrung, zeit));
        db.Add(neu);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var verliehen = await db.Q<Ausleihe>().Where(a => a.InventarstueckId == stueckId && a.WerkteilId == null && a.BeendetDurchId == null).Select(a => new { a.RueckgabeBis }).FirstOrDefaultAsync(abbruch);
        return InventarDienst.Schritte(s, $"„{s.Bezeichnung}“ ist reserviert.{(verliehen is null ? "" : $" Im Moment ist es verliehen{(verliehen.RueckgabeBis is { } z ? $" bis {z:dd.MM.yyyy}" : "")}.")}");
    }

    public async Task<NaechsteSchritte> AufhebenAsync(Guid reservierungId, CancellationToken abbruch = default)
    {
        var r = await db.Q<Inventarreservierung>().FirstOrDefaultAsync(x => x.Id == reservierungId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Reservierung gibt es nicht mehr.");
        await DarfFuerAsync(r.EinheitId ?? await db.Q<Regeltermin>().Where(t => t.Id == r.RegelterminId).Select(t => t.EinheitId).FirstAsync(abbruch), abbruch);
        r.BeendetVon(db.NeuerVorgang("Reservierung aufgehoben", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return InventarDienst.Schritte(await db.Q<Inventarstueck>().AsNoTracking().FirstAsync(s => s.Id == r.InventarstueckId, abbruch), "Die Reservierung ist aufgehoben.");
    }

    public async Task<Leihvertrag> VertragAsync(Guid ausleiheId, CancellationToken abbruch = default)
    {
        (await inventar.DarfPflegenAsync(abbruch)).Sicherstellen();
        var a = await db.Q<Ausleihe>().AsNoTracking().Include(x => x.AngelegtDurch).FirstOrDefaultAsync(x => x.Id == ausleiheId, abbruch) ?? throw KeineAusleihe();
        var z = (await inventar.StueckAsync(a.InventarstueckId, abbruch)).Zeile;
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "";
        var seit = DateOnly.FromDateTime(Vereinszeit.Lokal(a.AngelegtDurch.Zeitpunkt));
        var teil = await db.Q<Werkteil>().Where(t => t.Id == a.WerkteilId).Select(t => t.Name).FirstOrDefaultAsync(abbruch);
        if (a.PersonId is not { } p)
        {
            return new(verein, z.Stueck, teil, (await EinheitenAsync(abbruch)).GetValueOrDefault(a.EinheitId!.Value, "Gruppe"), null, false, [], seit, a.RueckgabeBis, a.KautionCent, z.Ort);
        }

        var minderjaehrig = !(await Familienrechte.VolljaehrigeAsync(db, Heute, [p], abbruch)).Contains(p);
        var eltern = minderjaehrig ? (await Familienrechte.ZustellberechtigteAsync(db, Heute, [p], abbruch))[p].Distinct().ToList() : [];
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, [p, .. eltern], abbruch);
        return new(verein, z.Stueck, teil, namen.GetValueOrDefault(p, "?"), (await Briefe.AnschriftenAsync(db, Heute, [p], abbruch)).GetValueOrDefault(p), minderjaehrig,
            eltern.Select(e => namen.GetValueOrDefault(e)).OfType<string>().Order(StringComparer.CurrentCulture).ToList(), seit, a.RueckgabeBis, a.KautionCent, z.Ort);
    }

    /// <summary>Erinnert einmal kurz vor der Rückgabe, tagsüber; bei einer Gruppe ihre Leitung. Von der Automatik gerufen.</summary>
    public async Task<int> ErinnernAsync(CancellationToken abbruch = default)
    {
        if (Vereinszeit.Lokal(zeit.GetUtcNow()).Hour is < 9 or >= 20)
        {
            return 0;
        }

        var bis = Heute.AddDays(Inventarregeln.RueckgabeVorlaufTage);
        var offen = await db.Q<Ausleihe>().Where(a => a.BeendetDurchId == null && a.ErinnertDurchId == null && a.RueckgabeBis <= bis).ToListAsync(abbruch);
        if (offen.Count == 0)
        {
            return 0;
        }

        var ids = offen.Select(a => a.Id).ToList();
        var namen = (await InventarDienst.OffeneAsync(db, a => ids.Contains(a.Id), abbruch)).ToDictionary(a => a.Id, a => a.Bezeichnung);
        var vorgang = db.AutomatikVorgang("An Rückgabe erinnert", "Erinnerung vor der Rückgabe", zeit);
        foreach (var a in offen)
        {
            var an = a.PersonId is { } p ? [p] : await db.Gueltig<Funktion>(Heute).Where(f => f.EinheitId == a.EinheitId && (f.Rolle == Rolle.Uebungsleitung || f.Rolle == Rolle.Abteilungsleitung)).Select(f => f.PersonId).Distinct().ToListAsync(abbruch);
            await Familienpost.AnAsync(db, postausgang, vorgang, Heute, an, InventarDienst.Seite(a.InventarstueckId).TrimStart('/'), $"Bitte zurückgeben: {namen[a.Id]}",
                $"bitte geben Sie „{namen[a.Id]}“ bis {a.RueckgabeBis:dd.MM.yyyy} zurück. Wenn Sie es länger brauchen, sagen Sie bitte dem Gerätewart Bescheid.", "Ausleihe", abbruch);
            (a.ErinnertDurch, a.ErinnertDurchId) = (vorgang, vorgang.Id);
        }

        await db.SaveChangesAsync(abbruch);
        return offen.Count;
    }

    /// <summary>Zurückgegebene Ausleihen nach der Aufbewahrungsfrist.</summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = Aufbewahrungsfristen.Aus(await db.Gueltig<Aufbewahrungsfrist>(Heute).ToListAsync(abbruch)).Ausleihen;
        var grenze = zeit.GetUtcNow().AddDays(-frist);
        var alte = await db.Q<Ausleihe>().Where(a => a.BeendetDurch!.Zeitpunkt < grenze).ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        db.RemoveRange(alte);
        db.Add(Vorgang.Neu("Ausleihen gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach der Rückgabe", grund: $"{alte.Count} Ausleihen"));
        await db.SaveChangesAsync(abbruch);
        return alte.Count;
    }

    private async Task DarfFuerAsync(Guid gruppe, CancellationToken abbruch)
    {
        if (!(await inventar.DarfPflegenAsync(abbruch)).Erlaubt && !(await turniere.DarfEinheitLeitenAsync(gruppe, abbruch)).Erlaubt)
        {
            Freigabe.Nein("KEINE_GRUPPENLEITUNG", "Reservieren können die Leitung der Gruppe, Gerätewart und Vorstand.", "Leitung der Gruppe, Gerätewart/Notenwart").Sicherstellen();
        }
    }

    private async Task<(Ausleihe, Inventarstueck)> LadenAsync(Guid id, CancellationToken abbruch)
    {
        (await inventar.DarfPflegenAsync(abbruch)).Sicherstellen();
        var a = await db.Q<Ausleihe>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw KeineAusleihe();
        return (a, await db.Q<Inventarstueck>().AsNoTracking().FirstAsync(s => s.Id == a.InventarstueckId, abbruch));
    }

    private static string Seitenpfad(Guid stueck) => InventarDienst.Seite(stueck).TrimStart('/');

    private static DateTimeOffset Zeitpunkt(DateTime lokal) => new(lokal, Vereinszeit.Zone.GetUtcOffset(lokal));

    private static FachlicherFehler KeineAusleihe() => new("UNBEKANNT", "Diese Ausleihe gibt es nicht mehr.", abhilfe: new("Zum Inventar", "inventar"));
}
