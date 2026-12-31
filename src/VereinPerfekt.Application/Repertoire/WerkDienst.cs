using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Repertoire;

public sealed record Beitragsangabe(Beitragsart Art, string? Nachname, string? Vorname);

/// <param name="Verlag">Name; eine unbekannte Organisation wird angelegt.</param>
/// <param name="Beitraege">Vollständig: Was fehlt, wird entfernt.</param>
public sealed record Werkangaben(Werkart Art, string? Titel, string? Untertitel, int? DauerSekunden, int? Schwierigkeit, string? Verlag, string? Verlagsnummer, string? Standardnummer, int? Erscheinungsjahr,
    string? Iswc, string? GemaWerknummer, Werkschutz? Schutz, IReadOnlyList<Beitragsangabe> Beitraege, string? Katalogkennung = null);

public sealed record Teilangaben(string? Name, int Position, string? Gruppe, bool DarfFehlen);

public sealed record Beitragszeile(Beitragsart Art, string Nachname, string? Vorname)
{
    public string Name => Vorname is null ? Nachname : $"{Vorname} {Nachname}";
}

public sealed record Materialzeile(Guid Id, Guid StueckId, string Nummer, string Bezeichnung, Guid? TeilId, int Anzahl, Materialform Form, bool Notenmaterial);

/// <param name="Vorhanden">Exemplare für diesen Teil; <c>null</c> = nicht einzeln erfasst, z. B. nur der ganze Satz.</param>
/// <param name="Gebraucht">Höchste Zahl der Besetzten in einer Gruppe, die das Werk einstudiert hat.</param>
public sealed record Teilzeile(Guid Id, string Name, int Position, string? Gruppe, bool DarfFehlen, int? Vorhanden, int Gebraucht)
{
    public bool Fehlt => Vorhanden == 0;

    public bool ReichtNicht => Vorhanden is > 0 && Vorhanden < Gebraucht;
}

/// <param name="FehlendeAngaben">Was für eine Meldung noch fehlt, in Worten.</param>
/// <param name="SpielbarMit">Gruppen, die heute jeden nötigen Teil besetzen können (UC-2704).</param>
/// <param name="Formen">Zugängliches Material, das es gibt (FA-2717), z. B. Großdruck.</param>
public sealed record Werkzeile(Werk Werk, IReadOnlyList<Beitragszeile> Beitraege, string? Verlag, IReadOnlyList<Teilzeile> Teile, DateOnly? ZuletztAufgefuehrt, IReadOnlyList<string> FehlendeAngaben,
    IReadOnlyList<string> SpielbarMit, IReadOnlyList<Materialform> Formen, bool HatMaterial)
{
    public string Urheber => string.Join(", ", Beitraege.Select(b => b.Name).Distinct());

    /// <summary>Stand des Materials in einem Wort.</summary>
    public string Materialstand => !HatMaterial ? "nicht erfasst" : Teile.Any(t => t.Fehlt && !t.DarfFehlen) ? "es fehlt etwas" : Teile.Any(t => t.ReichtNicht) ? "reicht nicht" : "vorhanden";
}

public sealed record Werkkurz(Guid Id, Werkart Art, string Titel, string? Untertitel, string Urheber);

public sealed record Werkansicht(Freigabe Pflegen, Werkzeile Zeile, IReadOnlyList<Materialzeile> Material);

/// <summary>Werke mit Urhebern, Teilen und Material (UC-2701, UC-2703, FA-2701 bis FA-2704). Lesen dürfen alle Angemeldeten, pflegen Notenwart, Vorstand und Geschäftsführung.</summary>
public sealed partial class WerkDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    internal static readonly Rolle[] Pflegende = [Rolle.Geraetewart, Rolle.Vorstand, Rolle.Geschaeftsfuehrung];

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    internal static string Seite(Guid id) => $"/repertoire/{id}";

    public async Task<Freigabe> DarfPflegenAsync(CancellationToken abbruch = default) =>
        ausfuehrung.PersonId is not { } ich ? Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.")
        : await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == ich && Pflegende.Contains(f.Rolle), abbruch) ? Freigabe.Ja
        : Freigabe.Nein("KEIN_NOTENWART", "Das Repertoire pflegen Notenwart, Vorstand und Geschäftsführung.", "Gerätewart/Notenwart, Vorstand, Geschäftsführung");

    // ---- Lesen ----

    /// <summary>Alle nicht ausgemusterten Werke nach Titel.</summary>
    public async Task<IReadOnlyList<Werkzeile>> ListeAsync(CancellationToken abbruch = default)
    {
        Repertoirespeicher.Angemeldet(ausfuehrung);
        return await ZeilenAsync(await db.Q<Werk>().AsNoTracking().Where(w => w.BeendetDurchId == null).ToListAsync(abbruch), abbruch);
    }

    public async Task<Werkansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        Repertoirespeicher.Angemeldet(ausfuehrung);
        var w = await db.Q<Werk>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw Unbekannt();
        return new(await DarfPflegenAsync(abbruch), (await ZeilenAsync([w], abbruch))[0], (await MaterialAsync([id], abbruch))[id].ToList());
    }

    /// <summary>Titel und Urheber aller Werke, ohne Material und Besetzung zu rechnen: für die Suche und zur Auswahl.</summary>
    public async Task<IReadOnlyList<Werkkurz>> KurzlisteAsync(CancellationToken abbruch = default)
    {
        Repertoirespeicher.Angemeldet(ausfuehrung);
        var urheber = (await (from b in db.Q<Werkbeitrag>()
                              join u in db.Q<Urheber>() on b.UrheberId equals u.Id
                              where b.BeendetDurchId == null
                              orderby b.Art, u.Nachname
                              select new { b.WerkId, u.Nachname, u.Vorname }).ToListAsync(abbruch)).ToLookup(b => b.WerkId, b => b.Vorname is null ? b.Nachname : $"{b.Vorname} {b.Nachname}");
        return (await db.Q<Werk>().Where(w => w.BeendetDurchId == null).Select(w => new { w.Id, w.Art, w.Titel, w.Untertitel }).ToListAsync(abbruch))
            .Select(w => new Werkkurz(w.Id, w.Art, w.Titel, w.Untertitel, string.Join(", ", urheber[w.Id].Distinct()))).OrderBy(w => w.Titel, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Womit das Anlegen beginnt, nach der Art des Vereins (FA-2718).</summary>
    public async Task<Werkart> VorgabeAsync(CancellationToken abbruch = default) => Werkbegriffe.Vorgabe((await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Vorlage.Art);

    private async Task<List<Werkzeile>> ZeilenAsync(List<Werk> werke, CancellationToken abbruch)
    {
        var ids = werke.Select(w => w.Id).ToList();
        var beitraege = (await (from b in db.Q<Werkbeitrag>()
                                join u in db.Q<Urheber>() on b.UrheberId equals u.Id
                                where ids.Contains(b.WerkId) && b.BeendetDurchId == null
                                select new { b.WerkId, b.Art, u.Nachname, u.Vorname }).ToListAsync(abbruch)).ToLookup(b => b.WerkId, b => new Beitragszeile(b.Art, b.Nachname, b.Vorname));
        var verlage = werke.Select(w => w.OrganisationId).OfType<Guid>().Distinct().ToList();
        var verlagsnamen = await db.Q<Organisation>().Where(o => verlage.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Name, abbruch);
        var teile = (await db.Q<Werkteil>().AsNoTracking().Where(t => ids.Contains(t.WerkId) && t.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(t => t.WerkId);
        var material = await MaterialAsync(ids, abbruch);
        var gebraucht = await GebrauchtAsync(ids, abbruch);
        var spielbar = await SpielbarAsync(werke, teile, abbruch);
        var zuletzt = await (from f in db.Q<Programmfolge>()
                             join p in db.Q<Programmpunkt>() on f.ProgrammpunktId equals p.Id
                             join v in db.Q<Veranstaltung>() on p.VeranstaltungId equals v.Id
                             where f.WerkId != null && ids.Contains(f.WerkId.Value) && f.BestaetigtDurchId != null && f.BeendetDurchId == null
                             group v.ErsterTag.AddDays(p.Tagversatz) by f.WerkId!.Value into g
                             select new { g.Key, Tag = g.Max() }).ToDictionaryAsync(x => x.Key, x => x.Tag, abbruch);
        return werke.OrderBy(w => w.Titel, StringComparer.CurrentCulture).Select(w =>
        {
            var noten = material[w.Id].Where(m => m.Notenmaterial).ToList();
            var jeTeil = noten.Where(m => m.TeilId is not null).ToLookup(m => m.TeilId!.Value);
            // Ohne eine einzige Zuordnung zu einem Teil ist über einzelne Teile nichts bekannt, außer es gibt gar kein Material
            var einzeln = jeTeil.Count > 0 || noten.Count == 0;
            var b = beitraege[w.Id].OrderBy(x => x.Art).ThenBy(x => x.Nachname, StringComparer.CurrentCulture).ToList();
            return new Werkzeile(w, b, w.OrganisationId is { } o ? verlagsnamen.GetValueOrDefault(o) : null,
                teile[w.Id].OrderBy(t => t.Position).ThenBy(t => t.Name, StringComparer.CurrentCulture)
                    .Select(t => new Teilzeile(t.Id, t.Name, t.Position, t.Gruppe, t.DarfFehlen, einzeln ? jeTeil[t.Id].Sum(m => m.Anzahl) : null, gebraucht.GetValueOrDefault(t.Id))).ToList(),
                zuletzt.TryGetValue(w.Id, out var tag) ? tag : null, Fehlend(w, b), spielbar[w.Id].ToList(),
                material[w.Id].Select(m => m.Form).Where(f => f != Materialform.Normal).Distinct().Order().ToList(), noten.Count > 0);
        }).ToList();
    }

    /// <summary>
    /// Welche Gruppe jeden Teil, der nicht fehlen darf, heute aus Erst- und Zweitbesetzung besetzen kann. Hat sie das Werk einstudiert, zählt die Einteilung, sonst der Vorschlag über die Namen.
    /// </summary>
    private async Task<ILookup<Guid, string>> SpielbarAsync(List<Werk> werke, ILookup<Guid, Werkteil> teile, CancellationToken abbruch)
    {
        var tag = Heute;
        var posten = (await db.Q<Besetzungsposten>().Where(p => p.BeendetDurchId == null).Select(p => new { p.Id, p.EinheitId, p.Name }).ToListAsync(abbruch)).ToLookup(p => p.EinheitId);
        var leute = (await (from b in db.Q<Besetzung>()
                            join p in db.Q<Besetzungsposten>() on b.BesetzungspostenId equals p.Id
                            where b.BeendetDurchId == null && b.ProbenabschnittId == null && p.BeendetDurchId == null && (b.Art == Besetzungsart.Erstbesetzung || b.Art == Besetzungsart.Zweitbesetzung)
                                  && db.Gueltig<Mitgliedschaft>(tag).Any(m => m.EinheitId == p.EinheitId && m.PersonId == b.PersonId && m.Status == Mitgliedsstatus.Aktiv)
                            select new { p.Id, b.PersonId }).ToListAsync(abbruch)).ToLookup(x => x.Id, x => x.PersonId);
        var ids = werke.Select(w => w.Id).ToList();
        var eingeteilt = (await (from x in db.Q<Postenteil>()
                                 join t in db.Q<Werkteil>() on x.WerkteilId equals t.Id
                                 join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
                                 where ids.Contains(t.WerkId) && x.BeendetDurchId == null && t.BeendetDurchId == null && p.BeendetDurchId == null
                                 select new { t.WerkId, p.EinheitId, Teil = t.Id, Posten = p.Id }).ToListAsync(abbruch)).ToLookup(x => (x.WerkId, x.EinheitId), x => (TeilId: x.Teil, PostenId: x.Posten));
        var namen = await db.Gueltig<Einheitsangaben>(tag).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        return werke.SelectMany(w =>
        {
            var noetig = teile[w.Id].Where(t => !t.DarfFehlen).ToList();
            return posten.Where(g => noetig.Count > 0 && namen.ContainsKey(g.Key) && GehtAuf(w, noetig, g.Key)).Select(g => (w.Id, Name: namen[g.Key])).OrderBy(x => x.Name, StringComparer.CurrentCulture);
        }).ToLookup(x => x.Id, x => x.Name);

        bool GehtAuf(Werk w, List<Werkteil> noetig, Guid einheit)
        {
            var paare = (eingeteilt.Contains((w.Id, einheit)) ? eingeteilt[(w.Id, einheit)] : Teilzuordnung.Vorschlagen(noetig.Select(t => (t.Id, t.Name)), posten[einheit].Select(p => (p.Id, p.Name)))).ToLookup(p => p.TeilId, p => p.PostenId);
            return Teilzuordnung.GehtAuf(noetig.Select(t => (IReadOnlyCollection<Guid>)paare[t.Id].SelectMany(p => leute[p]).Distinct().ToList()).ToList(), w.Art == Werkart.Theater);
        }
    }

    private static List<string> Fehlend(Werk w, List<Beitragszeile> beitraege)
    {
        var fehlt = new List<string>();
        if (Repertoireregeln.Pflichtbeitrag(w.Art) is { } art && beitraege.All(b => b.Art != art))
        {
            fehlt.Add(Anzeige.Text(art));
        }

        if (w.DauerSekunden is null)
        {
            fehlt.Add("Dauer");
        }

        return fehlt;
    }

    private async Task<ILookup<Guid, Materialzeile>> MaterialAsync(List<Guid> werke, CancellationToken abbruch)
    {
        var zeilen = await (from m in db.Q<Werkmaterial>()
                            join s in db.Q<Inventarstueck>() on m.InventarstueckId equals s.Id
                            join t in db.Q<Werkteil>() on m.WerkteilId equals t.Id into teile
                            from t in teile.DefaultIfEmpty()
                            where m.BeendetDurchId == null && s.BeendetDurchId == null && (t == null || t.BeendetDurchId == null) && werke.Contains(m.WerkId ?? t.WerkId)
                            orderby s.Nummer
                            select new { Werk = m.WerkId ?? t.WerkId, m.Id, m.InventarstueckId, s.Nummer, s.Bezeichnung, s.Kategorie, m.WerkteilId, m.Anzahl, m.Form }).ToListAsync(abbruch);
        return zeilen.ToLookup(z => z.Werk, z => new Materialzeile(z.Id, z.InventarstueckId, Inventarregeln.Nummer(z.Nummer), z.Bezeichnung, z.WerkteilId, z.Anzahl, z.Form, z.Kategorie == Inventarkategorie.Noten));
    }

    /// <summary>Je Teil die höchste Zahl aktiver Mitglieder, die ihn in einer Gruppe als Erstbesetzung übernehmen.</summary>
    private async Task<Dictionary<Guid, int>> GebrauchtAsync(List<Guid> werke, CancellationToken abbruch)
    {
        var tag = Heute;
        var besetzt = await (from x in db.Q<Postenteil>()
                             join t in db.Q<Werkteil>() on x.WerkteilId equals t.Id
                             join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
                             join b in db.Q<Besetzung>() on p.Id equals b.BesetzungspostenId
                             where werke.Contains(t.WerkId) && x.BeendetDurchId == null && p.BeendetDurchId == null && b.BeendetDurchId == null && b.ProbenabschnittId == null && b.Art == Besetzungsart.Erstbesetzung
                                   && db.Gueltig<Mitgliedschaft>(tag).Any(m => m.EinheitId == p.EinheitId && m.PersonId == b.PersonId && m.Status == Mitgliedsstatus.Aktiv)
                             select new { Teil = t.Id, p.EinheitId, b.PersonId }).Distinct().ToListAsync(abbruch);
        return besetzt.GroupBy(x => x.Teil).ToDictionary(g => g.Key, g => g.GroupBy(x => x.EinheitId).Max(e => e.Count()));
    }

    // ---- Werk ----

    /// <summary>Anlegen (ohne Id) oder ändern.</summary>
    public async Task<Ergebnis<Guid>> SpeichernAsync(Guid? id, Werkangaben angaben, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var titel = VersammlungsDienst.Kurz(angaben.Titel, "Bitte den Titel angeben");
        if (!Enum.IsDefined(angaben.Art) || angaben.Schutz is { } s && !Enum.IsDefined(s) || angaben.DauerSekunden is < 1 or > 86_400 || angaben.Schwierigkeit is < 1 or > Repertoireregeln.SchwierigkeitHoechstens
            || angaben.Erscheinungsjahr is { } jahr && (jahr < 1000 || jahr > Heute.Year + 1))
        {
            throw new FachlicherFehler("ANGABEN_UNGUELTIG", $"Bitte Dauer (höchstens 24 Stunden), Schwierigkeit (1 bis {Repertoireregeln.SchwierigkeitHoechstens}) und Jahr prüfen.");
        }

        var beitraege = angaben.Beitraege.Where(b => !string.IsNullOrWhiteSpace(b.Nachname) || !string.IsNullOrWhiteSpace(b.Vorname))
            .Select(b => Enum.IsDefined(b.Art) ? (b.Art, Nachname: VersammlungsDienst.Kurz(b.Nachname, "Bitte zu jedem Urheber den Nachnamen angeben"), Vorname: Kurz(b.Vorname, 100)) : throw Repertoirespeicher.Unbekannt()).Distinct().ToList();
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, id is null ? "Werk angelegt" : "Werk geändert", async vorgang =>
        {
            var w = id is { } i ? await LadenAsync(i, abbruch) : new Werk();
            (w.Art, w.Titel, w.Untertitel, w.DauerSekunden, w.Schwierigkeit) = (angaben.Art, titel, Kurz(angaben.Untertitel, 200), angaben.DauerSekunden, angaben.Schwierigkeit);
            (w.Verlagsnummer, w.Standardnummer, w.Erscheinungsjahr, w.Iswc, w.GemaWerknummer) = (Kurz(angaben.Verlagsnummer, 60), Kurz(angaben.Standardnummer, 40), angaben.Erscheinungsjahr, Kurz(angaben.Iswc, 40), Kurz(angaben.GemaWerknummer, 40));
            (w.Schutz, w.Katalogkennung) = (angaben.Schutz, Kurz(angaben.Katalogkennung, 60) ?? w.Katalogkennung);
            w.OrganisationId = Kurz(angaben.Verlag, 200) is { } verlag ? (await OrganisationsDienst.FindenOderAnlegenAsync(db, verlag, vorgang.Value, abbruch)).Id : null;
            if (id is null)
            {
                Repertoirespeicher.Anlegen(db, w, vorgang.Value);
            }
            else
            {
                w.GeaendertVon(vorgang.Value);
            }

            var bisher = id is null ? [] : await db.Q<Werkbeitrag>().Where(b => b.WerkId == w.Id && b.BeendetDurchId == null).ToListAsync(abbruch);
            var behalten = new HashSet<Guid>();
            foreach (var (art, nachname, vorname) in beitraege)
            {
                var u = await UrheberAsync(nachname, vorname, vorgang.Value, abbruch);
                if (bisher.FirstOrDefault(b => b.UrheberId == u.Id && b.Art == art) is { } vorhanden)
                {
                    behalten.Add(vorhanden.Id);
                }
                else if (!db.ChangeTracker.Entries<Werkbeitrag>().Any(e => e.State == EntityState.Added && e.Entity.WerkId == w.Id && e.Entity.UrheberId == u.Id && e.Entity.Art == art))
                {
                    Repertoirespeicher.Anlegen(db, new Werkbeitrag { WerkId = w.Id, UrheberId = u.Id, Art = art }, vorgang.Value);
                }
            }

            bisher.Where(b => !behalten.Contains(b.Id)).ToList().ForEach(b => b.BeendetVon(vorgang.Value));
            var gleich = id is null && await db.Q<Werk>().AnyAsync(x => x.Titel == titel && x.BeendetDurchId == null, abbruch) ? " Es gibt schon ein Werk mit diesem Titel; eine andere Bearbeitung ist ein eigenes Werk." : "";
            return new Ergebnis<Guid>(w.Id, id is null
                ? NaechsteSchritte.Mit($"„{titel}“ ist im Repertoire.{gleich}", new Folgeschritt("Teile und Material ergänzen", Seite(w.Id), true))
                : Schritte(w, "Die Angaben sind gespeichert."));
        }, abbruch);
    }

    private async Task<Urheber> UrheberAsync(string nachname, string? vorname, Vorgang vorgang, CancellationToken abbruch)
    {
        var (n, v) = (nachname.ToLowerInvariant(), vorname?.ToLowerInvariant());
        return db.ChangeTracker.Entries<Urheber>().Select(e => e.Entity).FirstOrDefault(u => u.Nachname.ToLowerInvariant() == n && u.Vorname?.ToLowerInvariant() == v)
               ?? await db.Q<Urheber>().OrderBy(u => u.Id).FirstOrDefaultAsync(u => u.Nachname.ToLower() == n && (v == null ? u.Vorname == null : u.Vorname!.ToLower() == v), abbruch)
               ?? Repertoirespeicher.Anlegen(db, new Urheber { Nachname = nachname, Vorname = vorname }, vorgang);
    }

    /// <summary>Nicht mehr im Repertoire; in alten Programmen bleibt es stehen.</summary>
    public async Task<NaechsteSchritte> AusmusternAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        grund = VersammlungsDienst.Kurz(grund, "Bitte sagen, warum das Werk ausgemustert wird");
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Werk ausgemustert", async vorgang =>
        {
            var w = await LadenAsync(id, abbruch);
            w.BeendetVon(vorgang.Value);
            return NaechsteSchritte.Mit($"„{w.Titel}“ ist ausgemustert. Das Material bleibt im Inventar.", new Folgeschritt("Zum Repertoire", "/repertoire", true));
        }, abbruch, grund);
    }

    // ---- Teile ----

    /// <summary>Legt Teile an, je Zeile einen (<see cref="Teilliste"/>), am Ende der Reihenfolge; schon vorhandene Namen bleiben, wie sie sind.</summary>
    public async Task<NaechsteSchritte> TeileAnlegenAsync(Guid werkId, string? namen, string? gruppe, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var neu = Teilliste.Lesen(namen, Kurz(gruppe, 100));
        if (neu.Count is 0 or > 200 || neu.Any(n => n.Name.Length > 100 || n.Gruppe?.Length > 100 || n.Name.Any(char.IsControl)))
        {
            throw new FachlicherFehler("EINGABE_UNGUELTIG", "Bitte je Zeile einen Namen mit höchstens 100 Zeichen eintragen, höchstens 200 auf einmal.");
        }

        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Teile eines Werks geändert", async vorgang =>
        {
            var w = await LadenAsync(werkId, abbruch);
            var vorhanden = await db.Q<Werkteil>().Where(t => t.WerkId == werkId && t.BeendetDurchId == null).ToListAsync(abbruch);
            var fehlend = neu.Where(n => !vorhanden.Any(t => string.Equals(t.Name, n.Name, StringComparison.CurrentCultureIgnoreCase))).ToList();
            var position = vorhanden.Select(t => t.Position).DefaultIfEmpty(0).Max();
            fehlend.ForEach(n => Repertoirespeicher.Anlegen(db, new Werkteil { WerkId = werkId, Name = n.Name, Position = ++position, Gruppe = n.Gruppe, DarfFehlen = n.DarfFehlen }, vorgang.Value));
            return Schritte(w, fehlend.Count == 0 ? "Das gibt es schon; nichts geändert." : fehlend.Count > 8 ? $"{fehlend.Count} angelegt." : $"Angelegt: {string.Join(", ", fehlend.Select(n => n.Name))}.");
        }, abbruch);
    }

    /// <summary>Ändert einen Teil und reiht ihn an der gewünschten Stelle ein.</summary>
    public async Task<NaechsteSchritte> TeilAendernAsync(Guid teilId, Teilangaben angaben, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        var (name, gruppe) = (Kurz(angaben.Name, 100) ?? throw new FachlicherFehler("TEXT_FEHLT", "Bitte den Namen angeben."), Kurz(angaben.Gruppe, 100));
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Teile eines Werks geändert", async vorgang =>
        {
            var (t, w) = await TeilLadenAsync(teilId, abbruch);
            var alle = await db.Q<Werkteil>().Where(x => x.WerkId == w.Id && x.BeendetDurchId == null).OrderBy(x => x.Position).ToListAsync(abbruch);
            if (alle.Any(x => x.Id != teilId && string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                throw new FachlicherFehler("NAME_VERGEBEN", $"„{name}“ gibt es in diesem Werk schon.");
            }

            (t.Name, t.Gruppe, t.DarfFehlen) = (name, gruppe, angaben.DarfFehlen);
            t.GeaendertVon(vorgang.Value);
            alle.Remove(t);
            alle.Insert(Math.Clamp(angaben.Position - 1, 0, alle.Count), t);
            for (var i = 0; i < alle.Count; i++)
            {
                if (alle[i].Position != i + 1)
                {
                    alle[i].Position = i + 1;
                    alle[i].GeaendertVon(vorgang.Value);
                }
            }

            return Schritte(w, $"„{name}“ ist gespeichert.");
        }, abbruch);
    }

    /// <summary>Streicht einen Teil samt Einteilung und Zuordnung des Materials; das Inventar bleibt.</summary>
    public async Task<NaechsteSchritte> TeilStreichenAsync(Guid teilId, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Teile eines Werks geändert", async vorgang =>
        {
            var (t, w) = await TeilLadenAsync(teilId, abbruch);
            t.BeendetVon(vorgang.Value);
            (await db.Q<Postenteil>().Where(x => x.WerkteilId == teilId && x.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(x => x.BeendetVon(vorgang.Value));
            (await db.Q<Werkmaterial>().Where(x => x.WerkteilId == teilId && x.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(x => x.BeendetVon(vorgang.Value));
            return Schritte(w, $"„{t.Name}“ ist gestrichen.");
        }, abbruch);
    }

    // ---- Material ----

    /// <summary>Ordnet ein Inventarstück dem ganzen Werk (ohne Teil) oder einem Teil zu; dieselbe Zuordnung noch einmal ändert die Anzahl.</summary>
    public Task<NaechsteSchritte> MaterialZuordnenAsync(Guid werkId, Guid? teilId, Guid stueckId, int anzahl, Materialform form, CancellationToken abbruch = default) =>
        ZuordnenAsync(werkId, [teilId], stueckId, anzahl, form, abbruch);

    /// <summary>Ordnet das Inventarstück jedem Teil einzeln zu, je mit derselben Anzahl: der übliche Notensatz.</summary>
    public async Task<NaechsteSchritte> MaterialJeTeilAsync(Guid werkId, Guid stueckId, int anzahl, Materialform form, CancellationToken abbruch = default)
    {
        var teile = await db.Q<Werkteil>().Where(t => t.WerkId == werkId && t.BeendetDurchId == null).Select(t => (Guid?)t.Id).ToListAsync(abbruch);
        return teile.Count > 0 ? await ZuordnenAsync(werkId, teile, stueckId, anzahl, form, abbruch) : throw new FachlicherFehler("KEINE_TEILE", "Bitte zuerst die Stimmen oder Rollen anlegen.");
    }

    private async Task<NaechsteSchritte> ZuordnenAsync(Guid werkId, IReadOnlyList<Guid?> teile, Guid stueckId, int anzahl, Materialform form, CancellationToken abbruch)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        if (anzahl is < 1 or > 10_000 || !Enum.IsDefined(form))
        {
            throw new FachlicherFehler("ANZAHL", "Bitte die Anzahl der Exemplare angeben, mindestens 1.");
        }

        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Material eines Werks geändert", async vorgang =>
        {
            var w = await LadenAsync(werkId, abbruch);
            var vorhanden = await db.Q<Werkteil>().Where(t => t.WerkId == werkId && t.BeendetDurchId == null).Select(t => (Guid?)t.Id).ToListAsync(abbruch);
            if (teile.Any(t => t is not null && !vorhanden.Contains(t)))
            {
                throw Repertoirespeicher.Unbekannt();
            }

            var s = await db.Q<Inventarstueck>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == stueckId && x.BeendetDurchId == null, abbruch) ?? throw InventarDienst.Unbekannt();
            var bisher = await db.Q<Werkmaterial>().Where(m => m.InventarstueckId == stueckId && m.Form == form && m.BeendetDurchId == null).ToListAsync(abbruch);
            foreach (var teil in teile)
            {
                Guid? werk = teil is null ? werkId : null;
                if (bisher.FirstOrDefault(m => m.WerkId == werk && m.WerkteilId == teil) is not { } m)
                {
                    Repertoirespeicher.Anlegen(db, new Werkmaterial { InventarstueckId = stueckId, WerkId = werk, WerkteilId = teil, Anzahl = anzahl, Form = form }, vorgang.Value);
                }
                else if (m.Anzahl != anzahl)
                {
                    m.Anzahl = anzahl;
                    m.GeaendertVon(vorgang.Value);
                }
            }

            return Schritte(w, $"„{s.Bezeichnung}“ ist zugeordnet.");
        }, abbruch);
    }

    /// <summary>Löst eine Zuordnung oder alle desselben Gegenstands in derselben Form an diesem Werk; der Gegenstand bleibt im Inventar.</summary>
    public async Task<NaechsteSchritte> MaterialLoesenAsync(Guid materialId, bool ganz = false, CancellationToken abbruch = default)
    {
        (await DarfPflegenAsync(abbruch)).Sicherstellen();
        return await Repertoirespeicher.SpeichernAsync(db, ausfuehrung, zeit, "Material eines Werks geändert", async vorgang =>
        {
            var m = await db.Q<Werkmaterial>().FirstOrDefaultAsync(x => x.Id == materialId && x.BeendetDurchId == null, abbruch) ?? throw Repertoirespeicher.Unbekannt();
            var w = m.WerkId is { } i ? await LadenAsync(i, abbruch) : (await TeilLadenAsync(m.WerkteilId!.Value, abbruch)).Werk;
            var teile = await db.Q<Werkteil>().Where(t => t.WerkId == w.Id).Select(t => t.Id).ToListAsync(abbruch);
            var alle = ganz ? await db.Q<Werkmaterial>().Where(x => x.InventarstueckId == m.InventarstueckId && x.Form == m.Form && x.BeendetDurchId == null && (x.WerkId == w.Id || x.WerkteilId != null && teile.Contains(x.WerkteilId.Value))).ToListAsync(abbruch) : [m];
            alle.ForEach(x => x.BeendetVon(vorgang.Value));
            return Schritte(w, "Die Zuordnung ist gelöst; der Gegenstand bleibt im Inventar.");
        }, abbruch);
    }

    // ---- Helfer ----

    private async Task<Werk> LadenAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Werk>().FirstOrDefaultAsync(w => w.Id == id && w.BeendetDurchId == null, abbruch) ?? throw Unbekannt();

    private async Task<(Werkteil Teil, Werk Werk)> TeilLadenAsync(Guid id, CancellationToken abbruch)
    {
        var t = await db.Q<Werkteil>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Repertoirespeicher.Unbekannt();
        return (t, await LadenAsync(t.WerkId, abbruch));
    }

    internal static FachlicherFehler Unbekannt() => new("WERK_UNBEKANNT", "Dieses Werk gibt es nicht (mehr) im Repertoire.", abhilfe: new("Zum Repertoire", "repertoire"));

    private static NaechsteSchritte Schritte(Werk w, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt(w.Titel, Seite(w.Id), true), new Folgeschritt("Zum Repertoire", "/repertoire"));

    internal static string? Kurz(string? text, int hoechstens) => InventarDienst.Leer(text is null ? null : Umbrueche().Replace(text, " "), hoechstens);

    [GeneratedRegex(@"[\p{Cc}]+")]
    private static partial Regex Umbrueche();
}
