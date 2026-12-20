using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Inventar;

public sealed record Stueckangaben(string? Bezeichnung, Inventarkategorie Kategorie, int Teile, string? Modell, string? Seriennummer, string? Groesse, string? Text, Guid? RaumId, string? Lagerplatz, bool Ausleihbar,
    DateOnly? AngeschafftAm, int? AnschaffungCent, int? Nutzungsjahre);

/// <param name="Wer">An wen; den Namen einer Person sehen nur Gerätewart, sie selbst und ihre Eltern, eine Gruppe alle.</param>
public sealed record Ausleihzeile(Guid Id, Guid StueckId, int Nummer, string Bezeichnung, Guid? PersonId, string? Wer, DateOnly Seit, DateOnly? Bis, int? KautionCent, bool Ueberfaellig, DateOnly? Zurueck);

public sealed record Mangelzeile(Guid Id, Guid StueckId, int Nummer, string Bezeichnung, string Text, bool Gesperrt, DateOnly Seit);

/// <param name="Letzte">Tag und Ergebnis der letzten Prüfung.</param>
public sealed record Pruefzeile(Guid Id, Guid StueckId, int Nummer, string Bezeichnung, string Name, int Monate, DateOnly Faellig, (DateOnly Am, bool Bestanden, string? Grund)? Letzte);

public sealed record Stueckzeile(Inventarstueck Stueck, string Ort, string? Alternativtext, Ausleihzeile? Ausleihe, int Maengel, bool Gesperrt, DateOnly? NaechstePruefung)
{
    public string Nummer => Inventarregeln.Nummer(Stueck.Nummer);

    public string Stand => Gesperrt ? "gesperrt" : Ausleihe is { } a ? a.Ueberfaellig ? "überfällig" : "verliehen" : "da";
}

public sealed record Inventaransicht(Freigabe Pflegen, IReadOnlyList<Stueckzeile> Stuecke, IReadOnlyList<Mangelzeile> Maengel, IReadOnlyList<Pruefzeile> Pruefungen, IReadOnlyList<Ausleihzeile> Ueberfaellig);

/// <param name="Frueher">Zurückgegebene Ausleihen, nur für Gerätewart und Vorstand.</param>
public sealed record Stueckansicht(Freigabe Pflegen, Stueckzeile Zeile, IReadOnlyList<Mangelzeile> Maengel, IReadOnlyList<Pruefzeile> Pruefungen, IReadOnlyList<Ausleihzeile> Frueher, int? RestwertCent);

/// <summary>Gegenstände, Mängel und Prüffristen (UC-1601, UC-1603, UC-1604). Alle Mitglieder sehen den Bestand, Wert und Namen nur, wer ihn pflegt.</summary>
public sealed class InventarDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    internal const string Sperre = "Inventar";

    private static readonly Rolle[] Pflegende = [Rolle.Geraetewart, Rolle.Vorstand, Rolle.Geschaeftsfuehrung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    internal static string Seite(Guid id) => $"/inventar/{id}";

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public async Task<Freigabe> DarfPflegenAsync(CancellationToken abbruch = default) =>
        ausfuehrung.PersonId is not { } ich ? Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.")
        : await PflegtAsync(db, ich, Heute, abbruch) ? Freigabe.Ja
        : Freigabe.Nein("KEIN_GERAETEWART", "Das Inventar pflegen Gerätewart, Vorstand und Geschäftsführung.", "Gerätewart/Notenwart, Vorstand");

    private static Task<bool> PflegtAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch) =>
        db.Gueltig<Funktion>(heute).AnyAsync(f => f.PersonId == ich && Pflegende.Contains(f.Rolle), abbruch);

    // ---- Lesen ----

    public async Task<Inventaransicht> AnsichtAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        var pflegen = await DarfPflegenAsync(abbruch);
        var stuecke = await ZeilenAsync(await db.Q<Inventarstueck>().AsNoTracking().Where(s => s.BeendetDurchId == null).OrderBy(s => s.Bezeichnung).ThenBy(s => s.Nummer).ToListAsync(abbruch), pflegen.Erlaubt, abbruch);
        return new(pflegen, stuecke, await MaengelAsync(stuecke, abbruch),
            pflegen.Erlaubt ? (await PruefungenAsync(stuecke, abbruch)).Where(p => p.Faellig <= Heute.AddDays(Inventarregeln.PruefungVorlaufTage)).ToList() : [],
            pflegen.Erlaubt ? stuecke.Select(s => s.Ausleihe).OfType<Ausleihzeile>().Where(a => a.Ueberfaellig).OrderBy(a => a.Bis).ToList() : []);
    }

    /// <summary>Nach der Nummer auf dem Etikett.</summary>
    public async Task<Guid?> FindenAsync(int nummer, CancellationToken abbruch = default)
    {
        Angemeldet();
        return await db.Q<Inventarstueck>().Where(s => s.Nummer == nummer).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(abbruch);
    }

    public async Task<Stueckansicht> StueckAsync(Guid id, CancellationToken abbruch = default)
    {
        Angemeldet();
        var pflegen = await DarfPflegenAsync(abbruch);
        var s = await db.Q<Inventarstueck>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw Unbekannt();
        var zeilen = await ZeilenAsync([s], pflegen.Erlaubt, abbruch);
        var frueher = pflegen.Erlaubt
            ? await AusleihzeilenAsync(await db.Q<Ausleihe>().AsNoTracking().Include(a => a.AngelegtDurch).Include(a => a.BeendetDurch).Where(a => a.InventarstueckId == id && a.BeendetDurchId != null).ToListAsync(abbruch), zeilen.Select(z => z.Stueck).ToList(), true, abbruch)
            : [];
        return new(pflegen, zeilen[0], await MaengelAsync(zeilen, abbruch), await PruefungenAsync(zeilen, abbruch), frueher.OrderByDescending(a => a.Zurueck).ToList(), pflegen.Erlaubt ? Inventarregeln.RestwertCent(s, Heute) : null);
    }

    public async Task<(Dateiformat Format, byte[] Inhalt)?> BildAsync(Guid bildId, CancellationToken abbruch = default)
    {
        Angemeldet();
        return await db.Q<Inventarstueck>().AnyAsync(s => s.BildId == bildId, abbruch) ? await Bilder.LadenAsync(db, bildId, abbruch) : null;
    }

    private async Task<List<Stueckzeile>> ZeilenAsync(List<Inventarstueck> stuecke, bool pflegt, CancellationToken abbruch)
    {
        var ids = stuecke.Select(s => s.Id).ToList();
        var raeume = (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).ToDictionary(r => r.Id, r => r.Pfad);
        var texte = await Bilder.TexteAsync(db, stuecke.Select(s => s.BildId), abbruch);
        var offen = await db.Q<Ausleihe>().AsNoTracking().Include(a => a.AngelegtDurch).Where(a => ids.Contains(a.InventarstueckId) && a.BeendetDurchId == null).ToListAsync(abbruch);
        var ausleihen = (await AusleihzeilenAsync(offen, stuecke, pflegt, abbruch)).ToDictionary(a => a.StueckId);
        var maengel = (await db.Q<Mangel>().AsNoTracking().Where(m => ids.Contains(m.InventarstueckId) && m.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(m => m.InventarstueckId);
        var fristen = (await FristenAsync(db, ids, abbruch)).ToLookup(f => f.Frist.InventarstueckId, f => f.Faellig);
        return stuecke.Select(s => new Stueckzeile(s, string.Join(", ", new[] { s.RaumId is { } r ? raeume.GetValueOrDefault(r) : null, s.Lagerplatz }.OfType<string>()) is { Length: > 0 } ort ? ort : "kein Standort eingetragen",
            s.BildId is { } b ? texte[b] : null, ausleihen.GetValueOrDefault(s.Id), maengel[s.Id].Count(), maengel[s.Id].Any(m => m.Gesperrt), fristen[s.Id].Select(f => (DateOnly?)f).Min())).ToList();
    }

    internal async Task<List<Ausleihzeile>> AusleihzeilenAsync(List<Ausleihe> ausleihen, IReadOnlyList<Inventarstueck> stuecke, bool pflegt, CancellationToken abbruch)
    {
        var ich = Angemeldet();
        var meine = (await VertreteneAsync(ich, abbruch)).Append(ich).ToHashSet();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, ausleihen.Select(a => a.PersonId).OfType<Guid>().Where(p => pflegt || meine.Contains(p)).Distinct().ToList(), abbruch);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var jeId = stuecke.ToDictionary(s => s.Id);
        return ausleihen.Select(a => new Ausleihzeile(a.Id, a.InventarstueckId, jeId[a.InventarstueckId].Nummer, jeId[a.InventarstueckId].Bezeichnung, a.PersonId is { } p && namen.ContainsKey(p) ? p : null,
            a.PersonId is { } q ? namen.GetValueOrDefault(q) : gruppen.GetValueOrDefault(a.EinheitId!.Value, "Gruppe"), Tag(a.AngelegtDurch), a.RueckgabeBis, pflegt || a.PersonId is { } r && meine.Contains(r) ? a.KautionCent : null,
            a.BeendetDurchId is null && a.RueckgabeBis < Heute, a.BeendetDurch is { } z ? Tag(z) : null)).ToList();
    }

    private async Task<List<Guid>> VertreteneAsync(Guid ich, CancellationToken abbruch) =>
        (await Personen.Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Domain.Personen.Befugnis.Zustellung)).Select(v => v.KindId).ToList();

    private static DateOnly Tag(Vorgang v) => DateOnly.FromDateTime(Vereinszeit.Lokal(v.Zeitpunkt));

    private async Task<List<Mangelzeile>> MaengelAsync(IReadOnlyList<Stueckzeile> stuecke, CancellationToken abbruch)
    {
        var jeId = stuecke.Select(s => s.Stueck).ToDictionary(s => s.Id);
        var ids = jeId.Keys.ToList();
        return (await db.Q<Mangel>().AsNoTracking().Include(m => m.AngelegtDurch).Where(m => ids.Contains(m.InventarstueckId) && m.BeendetDurchId == null).ToListAsync(abbruch))
            .OrderByDescending(m => m.Gesperrt).ThenBy(m => m.AngelegtDurch.Zeitpunkt).Select(m => new Mangelzeile(m.Id, m.InventarstueckId, jeId[m.InventarstueckId].Nummer, jeId[m.InventarstueckId].Bezeichnung, m.Text, m.Gesperrt, Tag(m.AngelegtDurch))).ToList();
    }

    private async Task<List<Pruefzeile>> PruefungenAsync(IReadOnlyList<Stueckzeile> stuecke, CancellationToken abbruch)
    {
        var jeId = stuecke.Select(s => s.Stueck).ToDictionary(s => s.Id);
        return (await FristenAsync(db, jeId.Keys.ToList(), abbruch)).OrderBy(f => f.Faellig).Select(f => new Pruefzeile(f.Frist.Id, f.Frist.InventarstueckId, jeId[f.Frist.InventarstueckId].Nummer, jeId[f.Frist.InventarstueckId].Bezeichnung,
            f.Frist.Name, f.Frist.Monate, f.Faellig, f.Letzte is { } l ? (l.GeprueftAm, l.Bestanden, l.Vorgang.Grund) : null)).ToList();
    }

    private static async Task<List<(Prueffrist Frist, DateOnly Faellig, Inventarpruefung? Letzte)>> FristenAsync(Datenbank db, IReadOnlyCollection<Guid> stuecke, CancellationToken abbruch)
    {
        var fristen = await db.Q<Prueffrist>().AsNoTracking().Where(f => stuecke.Contains(f.InventarstueckId) && f.BeendetDurchId == null).ToListAsync(abbruch);
        var ids = fristen.Select(f => f.Id).ToList();
        var pruefungen = (await db.Q<Inventarpruefung>().AsNoTracking().Include(p => p.Vorgang).Where(p => ids.Contains(p.PrueffristId)).ToListAsync(abbruch)).ToLookup(p => p.PrueffristId);
        return fristen.Select(f => (f, Inventarregeln.Faellig(f, pruefungen[f.Id]), pruefungen[f.Id].OrderBy(p => p.GeprueftAm).ThenBy(p => p.Vorgang.Zeitpunkt).LastOrDefault())).ToList();
    }

    /// <summary>Für „Heute“: eigene Rückgaben (auch der Kinder) und, wer das Inventar pflegt, Mängel, Prüfungen und Überfälliges.</summary>
    internal static async Task<List<ZuTun>> ZuTunAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var meine = (await Personen.Familienrechte.VertretungenAsync(db, heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Domain.Personen.Befugnis.Zustellung)).Select(v => v.KindId).Append(ich).ToList();
        var bis = heute.AddDays(Inventarregeln.RueckgabeVorlaufTage);
        var ergebnis = (await (from a in db.Q<Ausleihe>()
                               join s in db.Q<Inventarstueck>() on a.InventarstueckId equals s.Id
                               where a.BeendetDurchId == null && a.PersonId != null && meine.Contains(a.PersonId.Value) && a.RueckgabeBis <= bis
                               orderby a.RueckgabeBis
                               select new { s.Id, s.Bezeichnung, a.RueckgabeBis }).ToListAsync(abbruch))
            .Select(a => new ZuTun($"Zurückgeben: {a.Bezeichnung}, {(a.RueckgabeBis < heute ? "überfällig seit" : "bis")} {a.RueckgabeBis:dd.MM.}", Seite(a.Id).TrimStart('/'))).ToList();
        if (!await PflegtAsync(db, ich, heute, abbruch))
        {
            return ergebnis;
        }

        var aktiv = db.Q<Inventarstueck>().Where(s => s.BeendetDurchId == null).Select(s => s.Id);
        void Melden(int n, string eins, string viele, string anker)
        {
            if (n > 0)
            {
                ergebnis.Add(new(n == 1 ? $"Inventar: 1 {eins}" : $"Inventar: {n} {viele}", $"inventar#{anker}"));
            }
        }

        Melden(await db.Q<Mangel>().CountAsync(m => m.BeendetDurchId == null && aktiv.Contains(m.InventarstueckId), abbruch), "Mangel ist offen", "Mängel sind offen", "maengel");
        Melden((await FristenAsync(db, await aktiv.ToListAsync(abbruch), abbruch)).Count(f => f.Faellig <= heute.AddDays(Inventarregeln.PruefungVorlaufTage)), "Prüfung steht an", "Prüfungen stehen an", "pruefungen");
        Melden(await db.Q<Ausleihe>().CountAsync(a => a.BeendetDurchId == null && a.RueckgabeBis < heute, abbruch), "Ausleihe ist überfällig", "Ausleihen sind überfällig", "ueberfaellig");
        return ergebnis;
    }

    // ---- Pflegen ----

    /// <summary>Anlegen (ohne Id) oder ändern.</summary>
    public async Task<Ergebnis<Guid>> SpeichernAsync(Guid? id, Stueckangaben angaben, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        if (angaben.Teile is < 1 or > 10_000 || angaben.AnschaffungCent < 0 || angaben.Nutzungsjahre is < 1 or > 100 || !Enum.IsDefined(angaben.Kategorie))
        {
            throw new FachlicherFehler("ANGABEN_UNGUELTIG", "Bitte Anzahl der Teile (mindestens 1), Wert und Nutzungsdauer (1 bis 100 Jahre) prüfen.");
        }

        if (angaben.RaumId is { } raum && (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).All(r => r.Id != raum))
        {
            throw new FachlicherFehler("RAUM_UNBEKANNT", "Diesen Raum gibt es nicht (mehr).");
        }

        db.NeuBeginnen();
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(Sperre, abbruch);
        var s = id is { } i ? await LadenAsync(i, abbruch) : new Inventarstueck { Nummer = (await db.Q<Inventarstueck>().MaxAsync(x => (int?)x.Nummer, abbruch) ?? 0) + 1 };
        (s.Bezeichnung, s.Kategorie, s.Teile) = (VersammlungsDienst.Kurz(angaben.Bezeichnung, "Bitte sagen, was es ist"), angaben.Kategorie, angaben.Teile);
        (s.Modell, s.Seriennummer, s.Groesse, s.Text, s.Lagerplatz) = (Leer(angaben.Modell, 200), Leer(angaben.Seriennummer, 100), Leer(angaben.Groesse, 100), Leer(angaben.Text, 2000), Leer(angaben.Lagerplatz, 200));
        (s.RaumId, s.Ausleihbar, s.AngeschafftAm, s.AnschaffungCent, s.Nutzungsjahre) = (angaben.RaumId, angaben.Ausleihbar, angaben.AngeschafftAm, angaben.AnschaffungCent, angaben.Nutzungsjahre);
        var vorgang = db.NeuerVorgang(id is null ? "Gegenstand ins Inventar aufgenommen" : "Gegenstand im Inventar geändert", ausfuehrung, zeit);
        if (id is null)
        {
            s.AngelegtVon(vorgang);
            db.Add(s);
        }
        else
        {
            s.GeaendertVon(vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return new(s.Id, id is null
            ? NaechsteSchritte.Mit($"„{s.Bezeichnung}“ hat die Nummer {Inventarregeln.Nummer(s.Nummer)}.", new Folgeschritt("Etikett drucken", $"/inventar/etiketten?nummern={s.Nummer}", true), new Folgeschritt("Noch einen Gegenstand", "/inventar/neu"))
            : Schritte(s, "Die Angaben sind gespeichert."));
    }

    public async Task<NaechsteSchritte> BildSetzenAsync(Guid id, byte[]? inhalt, string? alternativtext, CancellationToken abbruch = default)
    {
        var s = await LadenAsync(id, abbruch);
        var vorgang = db.NeuerVorgang("Foto im Inventar geändert", ausfuehrung, zeit);
        var alt = s.BildId;
        s.BildId = Bilder.Neu(db, vorgang, inhalt, alternativtext);
        s.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await Bilder.LoeschenAsync(db, alt, abbruch);
        return Schritte(s, inhalt is null ? "Das Foto ist entfernt." : "Das Foto ist gespeichert.");
    }

    /// <summary>Verkauft, entsorgt oder verloren; die Nummer bleibt vergeben.</summary>
    public async Task<NaechsteSchritte> AusmusternAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        var s = await LadenAsync(id, abbruch);
        if (await db.Q<Ausleihe>().AnyAsync(a => a.InventarstueckId == id && a.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("VERLIEHEN", "Der Gegenstand ist noch verliehen. Bitte erst die Rückgabe eintragen, auch wenn er verloren ist.");
        }

        s.BeendetVon(db.NeuerVorgang("Gegenstand ausgemustert", ausfuehrung, zeit, VersammlungsDienst.Kurz(grund, "Bitte sagen, was mit dem Gegenstand passiert ist")));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{Inventarregeln.Nummer(s.Nummer)} „{s.Bezeichnung}“ ist ausgemustert.", new Folgeschritt("Zum Inventar", "/inventar", true));
    }

    // ---- Mängel ----

    /// <summary>Alle Angemeldeten dürfen melden (UC-1603).</summary>
    public async Task<NaechsteSchritte> MeldenAsync(Guid id, string? text, bool gesperrt, CancellationToken abbruch = default)
    {
        Angemeldet();
        var s = await db.Q<Inventarstueck>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var m = new Mangel { InventarstueckId = id, Text = VersammlungsDienst.Kurz(text, "Bitte kurz beschreiben, was kaputt ist oder fehlt"), Gesperrt = gesperrt };
        m.AngelegtVon(db.NeuerVorgang("Mangel gemeldet", ausfuehrung, zeit));
        db.Add(m);
        await db.SaveChangesAsync(abbruch);
        return Schritte(s, gesperrt ? "Danke! Der Gegenstand ist gesperrt, bis der Mangel behoben ist." : "Danke! Der Gerätewart sieht den Mangel auf der Startseite.");
    }

    public async Task<NaechsteSchritte> BehobenAsync(Guid mangelId, string? wie, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var m = await db.Q<Mangel>().FirstOrDefaultAsync(x => x.Id == mangelId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("SCHON_BEHOBEN", "Dieser Mangel ist schon erledigt.");
        m.BeendetVon(db.NeuerVorgang("Mangel behoben", ausfuehrung, zeit, Leer(wie, 400)));
        await db.SaveChangesAsync(abbruch);
        return Schritte(await LadenAsync(m.InventarstueckId, abbruch), "Der Mangel ist erledigt.");
    }

    // ---- Prüffristen ----

    public async Task<NaechsteSchritte> PrueffristAsync(Guid id, string? name, int monate, DateOnly erstesMal, CancellationToken abbruch = default)
    {
        var s = await LadenAsync(id, abbruch);
        if (monate is < 1 or > 240)
        {
            throw new FachlicherFehler("MONATE", "Bitte einen Abstand zwischen 1 und 240 Monaten angeben.");
        }

        var f = new Prueffrist { InventarstueckId = id, Name = VersammlungsDienst.Kurz(name, "Bitte sagen, was geprüft wird"), Monate = monate, ErstesMal = erstesMal };
        f.AngelegtVon(db.NeuerVorgang("Prüffrist eingetragen", ausfuehrung, zeit));
        db.Add(f);
        await db.SaveChangesAsync(abbruch);
        return Schritte(s, $"„{f.Name}“ steht {Inventarregeln.PruefungVorlaufTage} Tage vorher unter „Zu tun“.");
    }

    public async Task<NaechsteSchritte> PrueffristBeendenAsync(Guid fristId, CancellationToken abbruch = default)
    {
        var f = await FristLadenAsync(fristId, abbruch);
        f.BeendetVon(db.NeuerVorgang("Prüffrist beendet", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(await LadenAsync(f.InventarstueckId, abbruch), $"„{f.Name}“ wird nicht mehr geprüft.");
    }

    /// <summary>Trägt eine Prüfung ein. Nicht bestanden sperrt den Gegenstand mit einem Mangel.</summary>
    public async Task<NaechsteSchritte> GeprueftAsync(Guid fristId, DateOnly am, bool bestanden, string? werUndWas, CancellationToken abbruch = default)
    {
        var f = await FristLadenAsync(fristId, abbruch);
        if (am > Heute)
        {
            throw new FachlicherFehler("DATUM", "Die Prüfung kann nicht in der Zukunft liegen.");
        }

        var grund = VersammlungsDienst.Kurz(werUndWas, "Bitte eintragen, wer geprüft hat und was auffiel");
        var vorgang = db.NeuerVorgang("Gegenstand geprüft", ausfuehrung, zeit, grund);
        var p = new Inventarpruefung { PrueffristId = fristId, GeprueftAm = am, Bestanden = bestanden };
        p.Durch(vorgang);
        db.Add(p);
        if (!bestanden)
        {
            var m = new Mangel { InventarstueckId = f.InventarstueckId, Text = $"{f.Name} nicht bestanden: {grund}", Gesperrt = true };
            m.AngelegtVon(vorgang);
            db.Add(m);
        }

        await db.SaveChangesAsync(abbruch);
        return Schritte(await LadenAsync(f.InventarstueckId, abbruch), bestanden ? $"Eingetragen. Die nächste Prüfung ist am {am.AddMonths(f.Monate):dd.MM.yyyy} fällig." : "Eingetragen. Der Gegenstand ist bis zur Reparatur gesperrt.");
    }

    /// <summary>Bestandsliste mit Werten für Versicherung und Jahresabschluss; auch die Kasse darf sie laden.</summary>
    public async Task<byte[]> ListeAsync(CancellationToken abbruch = default)
    {
        if (!(await DarfPflegenAsync(abbruch)).Erlaubt)
        {
            (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        }

        var zeilen = await ZeilenAsync(await db.Q<Inventarstueck>().AsNoTracking().Where(s => s.BeendetDurchId == null).OrderBy(s => s.Nummer).ToListAsync(abbruch), false, abbruch);
        var sb = new StringBuilder("Nummer;Bezeichnung;Kategorie;Teile;Modell;Seriennummer;Standort;Angeschafft;Anschaffungswert;Restwert\r\n");
        foreach (var z in zeilen)
        {
            var s = z.Stueck;
            sb.AppendJoin(';', new[] { z.Nummer, s.Bezeichnung, Anzeige.Text(s.Kategorie), s.Teile.ToString(CultureInfo.InvariantCulture), s.Modell, s.Seriennummer, z.Ort, s.AngeschafftAm?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                Betrag(s.AnschaffungCent), Betrag(Inventarregeln.RestwertCent(s, Heute)) }.Select(Csv.Feld)).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string? Betrag(int? cent) => cent is { } c ? (c / 100m).ToString("0.00", CultureInfo.GetCultureInfo("de-DE")) : null;

    private async Task<Inventarstueck> LadenAsync(Guid id, CancellationToken abbruch)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        return await db.Q<Inventarstueck>().FirstOrDefaultAsync(s => s.Id == id && s.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
    }

    private async Task<Prueffrist> FristLadenAsync(Guid id, CancellationToken abbruch)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        return await db.Q<Prueffrist>().FirstOrDefaultAsync(f => f.Id == id && f.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("FRIST_UNBEKANNT", "Diese Prüffrist gibt es nicht mehr.");
    }

    internal static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diesen Gegenstand gibt es nicht (mehr).", abhilfe: new("Zum Inventar", "inventar"));

    internal static NaechsteSchritte Schritte(Inventarstueck s, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Zum Inventar", "/inventar", true), new Folgeschritt(s.Bezeichnung, Seite(s.Id)));

    internal static string? Leer(string? text, int hoechstens) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is { } t && t.Length <= hoechstens ? t
        : throw new FachlicherFehler("TEXT_ZU_LANG", $"Bitte kürzer fassen, höchstens {hoechstens} Zeichen.");
}
