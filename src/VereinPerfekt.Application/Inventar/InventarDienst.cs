using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Instandhaltung;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Application.Inventar;

public sealed record Stueckangaben(string? Bezeichnung, Inventarkategorie Kategorie, int Teile, string? Modell, string? Seriennummer, string? Groesse, string? Text, Guid? RaumId, string? Lagerplatz, bool Ausleihbar,
    DateOnly? AngeschafftAm, int? AnschaffungCent, int? Nutzungsjahre);

/// <param name="Wer">An wen; den Namen einer Person sehen nur Gerätewart, sie selbst und ihre Eltern, eine Gruppe alle.</param>
/// <param name="TeilId">Nur ein Exemplar für diesen Teil eines Werks (FA-2705).</param>
public sealed record Ausleihzeile(Guid Id, Guid StueckId, int Nummer, string Bezeichnung, Guid? PersonId, string? Wer, DateOnly Seit, DateOnly? Bis, int? KautionCent, bool Ueberfaellig, DateOnly? Zurueck,
    Guid? TeilId = null, string? Teil = null);

/// <param name="Ausleihe">Der ganze Gegenstand ist verliehen.</param>
/// <param name="Teilausleihen">Einzelne Stimmen oder Textbücher sind verliehen, der Rest ist da.</param>
public sealed record Stueckzeile(Inventarstueck Stueck, string Ort, string? Alternativtext, Ausleihzeile? Ausleihe, IReadOnlyList<Ausleihzeile> Teilausleihen, int Maengel, bool Gesperrt, DateOnly? NaechstePruefung)
{
    public string Nummer => Inventarregeln.Nummer(Stueck.Nummer);

    public string Stand => Gesperrt ? "gesperrt" : Ausleihe is { Ueberfaellig: true } || Teilausleihen.Any(a => a.Ueberfaellig) ? "überfällig" : Ausleihe is not null ? "verliehen" : Teilausleihen.Count > 0 ? "teilweise verliehen" : "da";
}

/// <summary>Noch nicht zurück, für Hinweise und Erinnerungen.</summary>
/// <param name="Bezeichnung">Gegenstand, bei einer einzelnen Stimme samt dieser.</param>
internal sealed record OffeneAusleihe(Guid Id, Guid StueckId, string Bezeichnung, DateOnly? Bis);

public sealed record Inventaransicht(Freigabe Pflegen, IReadOnlyList<Stueckzeile> Stuecke, IReadOnlyList<Mangelzeile> Maengel, IReadOnlyList<Pruefzeile> Pruefungen, IReadOnlyList<Ausleihzeile> Ueberfaellig);

/// <param name="Frueher">Zurückgegebene Ausleihen, nur für Gerätewart und Vorstand.</param>
public sealed record Stueckansicht(Freigabe Pflegen, Stueckzeile Zeile, IReadOnlyList<Mangelzeile> Maengel, IReadOnlyList<Pruefzeile> Pruefungen, IReadOnlyList<Ausleihzeile> Frueher, int? RestwertCent);

/// <summary>Gegenstände des Vereins (UC-1601); Mängel und Prüfungen trägt der <see cref="InstandhaltungsDienst"/> ein. Alle Mitglieder sehen den Bestand, Wert und Namen nur, wer ihn pflegt.</summary>
public sealed class InventarDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    internal const string Sperre = "Inventar";

    internal static readonly Rolle[] Pflegende = [Rolle.Geraetewart, Rolle.Objektbetreuung, Rolle.Vorstand, Rolle.Geschaeftsfuehrung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    internal static string Seite(Guid id) => $"/inventar/{id}";

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public async Task<Freigabe> DarfPflegenAsync(CancellationToken abbruch = default) =>
        ausfuehrung.PersonId is not { } ich ? Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.")
        : await PflegtAsync(db, ich, Heute, abbruch) ? Freigabe.Ja
        : Freigabe.Nein("KEIN_GERAETEWART", "Das Inventar pflegen Gerätewart, Objektbetreuung, Vorstand und Geschäftsführung.", "Gerätewart/Notenwart, Räume und Inventar, Vorstand");

    private static Task<bool> PflegtAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch) =>
        db.Gueltig<Funktion>(heute).AnyAsync(f => f.PersonId == ich && Pflegende.Contains(f.Rolle), abbruch);

    // ---- Lesen ----

    public async Task<Inventaransicht> AnsichtAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        var pflegen = await DarfPflegenAsync(abbruch);
        var stuecke = await ZeilenAsync(await db.Q<Inventarstueck>().AsNoTracking().Where(s => s.BeendetDurchId == null).OrderBy(s => s.Bezeichnung).ThenBy(s => s.Nummer).ToListAsync(abbruch), pflegen.Erlaubt, abbruch);
        return new(pflegen, stuecke, await MaengelAsync(stuecke, abbruch),
            pflegen.Erlaubt ? (await PruefungenAsync(stuecke, abbruch)).Where(InstandhaltungsDienst.Ansteht).ToList() : [],
            pflegen.Erlaubt ? stuecke.SelectMany(s => s.Teilausleihen.Append(s.Ausleihe)).OfType<Ausleihzeile>().Where(a => a.Ueberfaellig).OrderBy(a => a.Bis).ToList() : []);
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
        var ausleihen = (await AusleihzeilenAsync(offen, stuecke, pflegt, abbruch)).ToLookup(a => a.StueckId);
        var namen = Namen(stuecke);
        var maengel = (await InstandhaltungsDienst.MaengelAsync(db, namen, KeineRaeume, Angemeldet(), Heute, abbruch)).ToLookup(m => m.Ziel.StueckId!.Value);
        var fristen = (await InstandhaltungsDienst.PruefungenAsync(db, namen, KeineRaeume, Heute, abbruch)).ToLookup(f => f.Ziel.StueckId!.Value);
        return stuecke.Select(s => new Stueckzeile(s, string.Join(", ", new[] { s.RaumId is { } r ? raeume.GetValueOrDefault(r) : null, s.Lagerplatz }.OfType<string>()) is { Length: > 0 } ort ? ort : "kein Standort eingetragen",
            s.BildId is { } b ? texte[b] : null, ausleihen[s.Id].SingleOrDefault(a => a.TeilId is null),
            ausleihen[s.Id].Where(a => a.TeilId is not null).OrderBy(a => a.Teil, StringComparer.CurrentCulture).ThenBy(a => a.Wer, StringComparer.CurrentCulture).ToList(), maengel[s.Id].Count(), maengel[s.Id].Any(m => m.NichtBenutzen) || fristen[s.Id].Any(f => f.Zustand == Pruefzustand.NichtBestanden), fristen[s.Id].Select(f => (DateOnly?)f.Faellig).Min())).ToList();
    }

    internal async Task<List<Ausleihzeile>> AusleihzeilenAsync(List<Ausleihe> ausleihen, IReadOnlyList<Inventarstueck> stuecke, bool pflegt, CancellationToken abbruch)
    {
        var ich = Angemeldet();
        var meine = (await VertreteneAsync(ich, abbruch)).Append(ich).ToHashSet();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, ausleihen.Select(a => a.PersonId).OfType<Guid>().Where(p => pflegt || meine.Contains(p)).Distinct().ToList(), abbruch);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var jeId = stuecke.ToDictionary(s => s.Id);
        var teilIds = ausleihen.Select(a => a.WerkteilId).OfType<Guid>().Distinct().ToList();
        var teile = teilIds.Count == 0 ? [] : await db.Q<Werkteil>().Where(t => teilIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, abbruch);
        return ausleihen.Select(a => new Ausleihzeile(a.Id, a.InventarstueckId, jeId[a.InventarstueckId].Nummer, jeId[a.InventarstueckId].Bezeichnung, a.PersonId is { } p && namen.ContainsKey(p) ? p : null,
            a.PersonId is { } q ? namen.GetValueOrDefault(q) : gruppen.GetValueOrDefault(a.EinheitId!.Value, "Gruppe"), Tag(a.AngelegtDurch), a.RueckgabeBis, pflegt || a.PersonId is { } r && meine.Contains(r) ? a.KautionCent : null,
            a.BeendetDurchId is null && a.RueckgabeBis < Heute, a.BeendetDurch is { } z ? Tag(z) : null, a.WerkteilId, a.WerkteilId is { } w ? teile[w] : null)).ToList();
    }

    /// <summary>Was von den gewählten Ausleihen noch nicht zurück ist, nach Bezeichnung.</summary>
    internal static async Task<List<OffeneAusleihe>> OffeneAsync(Datenbank db, Expression<Func<Ausleihe, bool>> welche, CancellationToken abbruch) =>
        (await (from a in db.Q<Ausleihe>().Where(a => a.BeendetDurchId == null).Where(welche)
                join s in db.Q<Inventarstueck>() on a.InventarstueckId equals s.Id
                join t in db.Q<Werkteil>() on a.WerkteilId equals t.Id into teile
                from t in teile.DefaultIfEmpty()
                orderby s.Bezeichnung, t.Position
                select new { a.Id, StueckId = s.Id, s.Bezeichnung, Teil = t == null ? null : t.Name, a.RueckgabeBis }).ToListAsync(abbruch))
        .Select(x => new OffeneAusleihe(x.Id, x.StueckId, x.Teil is null ? x.Bezeichnung : $"{x.Bezeichnung}, {x.Teil}", x.RueckgabeBis)).ToList();

    private async Task<List<Guid>> VertreteneAsync(Guid ich, CancellationToken abbruch) =>
        (await Personen.Familienrechte.VertretungenAsync(db, Heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Zustellung)).Select(v => v.KindId).ToList();

    private static DateOnly Tag(Vorgang v) => DateOnly.FromDateTime(Vereinszeit.Lokal(v.Zeitpunkt));

    private static readonly Dictionary<Guid, string> KeineRaeume = [];

    private static Dictionary<Guid, string> Namen(IEnumerable<Inventarstueck> stuecke) => stuecke.ToDictionary(s => s.Id, s => s.Bezeichnung);

    private Task<List<Mangelzeile>> MaengelAsync(IReadOnlyList<Stueckzeile> stuecke, CancellationToken abbruch) =>
        InstandhaltungsDienst.MaengelAsync(db, Namen(stuecke.Select(s => s.Stueck)), KeineRaeume, Angemeldet(), Heute, abbruch);

    private Task<List<Pruefzeile>> PruefungenAsync(IReadOnlyList<Stueckzeile> stuecke, CancellationToken abbruch) =>
        InstandhaltungsDienst.PruefungenAsync(db, Namen(stuecke.Select(s => s.Stueck)), KeineRaeume, Heute, abbruch);

    /// <summary>Für „Heute“: eigene Rückgaben (auch der Kinder) und, wer das Inventar pflegt, Überfälliges.</summary>
    internal static async Task<List<ZuTun>> ZuTunAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var meine = (await Personen.Familienrechte.VertretungenAsync(db, heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Zustellung)).Select(v => v.KindId).Append(ich).ToList();
        var bis = heute.AddDays(Inventarregeln.RueckgabeVorlaufTage);
        var ergebnis = (await OffeneAsync(db, a => a.PersonId != null && meine.Contains(a.PersonId.Value) && a.RueckgabeBis <= bis, abbruch)).OrderBy(a => a.Bis)
            .Select(a => new ZuTun($"Zurückgeben: {a.Bezeichnung}, {(a.Bis < heute ? "überfällig seit" : "bis")} {a.Bis:dd.MM.}", Seite(a.StueckId).TrimStart('/'))).ToList();
        if (!await PflegtAsync(db, ich, heute, abbruch))
        {
            return ergebnis;
        }

        var ueberfaellig = await db.Q<Ausleihe>().CountAsync(a => a.BeendetDurchId == null && a.RueckgabeBis < heute, abbruch);
        if (ueberfaellig > 0)
        {
            ergebnis.Add(new(ueberfaellig == 1 ? "Inventar: 1 Ausleihe ist überfällig" : $"Inventar: {ueberfaellig} Ausleihen sind überfällig", $"inventar?t.stand={Uri.EscapeDataString("überfällig")}"));
        }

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

    internal static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diesen Gegenstand gibt es nicht (mehr).", abhilfe: new("Zum Inventar", "inventar"));

    internal static NaechsteSchritte Schritte(Inventarstueck s, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Zum Inventar", "/inventar", true), new Folgeschritt(s.Bezeichnung, Seite(s.Id)));

    internal static string? Leer(string? text, int hoechstens) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is { } t && t.Length <= hoechstens ? t
        : throw new FachlicherFehler("TEXT_ZU_LANG", $"Bitte kürzer fassen, höchstens {hoechstens} Zeichen.");
}
