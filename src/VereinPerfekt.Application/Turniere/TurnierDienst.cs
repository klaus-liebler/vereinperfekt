using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using Auslosung = VereinPerfekt.Domain.Turniere.Auslosung;

namespace VereinPerfekt.Application.Turniere;

/// <summary>
/// Turniere (Modul 8): anlegen, Mannschaften melden, auslosen mit Protokoll, Ergebnisse eintragen und korrigieren, Endrunde bestätigen.
/// Tabellen und K.o.-Besetzungen rechnet der Turnierkern zur Laufzeit. Lesen ist öffentlich (Spielplan und Tabellen enthalten nur
/// Mannschaftsnamen, im Einzelturnier Namen nur mit Einwilligung); schreiben darf die Turnierleitung: Vorstand, Geschäftsführung, Systemverwaltung sowie Abteilungs-, Jugend- und
/// Übungsleitung der ausrichtenden Einheit oder einer übergeordneten.
/// </summary>
public sealed class TurnierDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Turnierereignisse ereignisse, IFeldschutz schutz)
{
    public const string Losverfahren = "Lostöpfe nach Setzliste, Vereine getrennt, System.Random(Startwert) mit Fisher-Yates";

    public const string Gleichstandsverfahren = "Gleichstehende nach Id sortiert, System.Random(Startwert) mit Fisher-Yates";

    private static readonly Rolle[] Verwaltend = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Systemverwaltung];

    private static readonly Rolle[] Leitend = [Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---------- Rechte ----------

    /// <summary>Darf die angemeldete Person dieses Turnier leiten?</summary>
    public async Task<Freigabe> DarfLeitenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var einheit = await (from t in db.Q<Turnier>() join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id
                             where t.Id == turnierId select (Guid?)v.EinheitId).FirstOrDefaultAsync(abbruch)
                      ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Turnier gibt es nicht.");
        return await DarfEinheitLeitenAsync(einheit, abbruch);
    }

    /// <summary>Darf die angemeldete Person für irgendeine Einheit Turniere anlegen?</summary>
    public async Task<Freigabe> DarfAnlegenAsync(CancellationToken abbruch = default) =>
        (await EinheitenZumLeitenAsync(abbruch)).Count > 0
            ? Freigabe.Ja
            : Freigabe.Nein("KEINE_TURNIERLEITUNG", "Turniere legen Vorstand, Geschäftsführung, Abteilungs-, Jugend- oder Übungsleitung an.",
                "Vorstand, Geschäftsführung, Abteilungs-, Jugend- und Übungsleitung");

    /// <summary>Einheiten, für die die angemeldete Person Turniere anlegen und leiten darf.</summary>
    public async Task<IReadOnlyList<Einheitsangaben>> EinheitenZumLeitenAsync(CancellationToken abbruch = default)
    {
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToListAsync(abbruch);
        var erlaubt = new List<Einheitsangaben>();
        foreach (var e in einheiten)
        {
            if ((await DarfEinheitLeitenAsync(e.EinheitId, abbruch)).Erlaubt)
            {
                erlaubt.Add(e);
            }
        }

        return erlaubt.OrderBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Darf die angemeldete Person für diese Einheit Turniere leiten bzw. Einladungen verwalten (auch Modul 10)?</summary>
    public async Task<Freigabe> DarfEinheitLeitenAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        var funktionen = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == person).ToListAsync(abbruch);
        if (funktionen.Any(f => Verwaltend.Contains(f.Rolle)))
        {
            return Freigabe.Ja;
        }

        var leitend = funktionen.Where(f => Leitend.Contains(f.Rolle)).Select(f => f.EinheitId).ToHashSet();
        if (leitend.Count > 0)
        {
            var eltern = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch);
            for (Guid? e = einheitId; e is { } id; e = eltern.GetValueOrDefault(id))
            {
                if (leitend.Contains(id))
                {
                    return Freigabe.Ja;
                }
            }
        }

        return Freigabe.Nein("KEINE_TURNIERLEITUNG", "Dieses Turnier leitet die Abteilungs-, Jugend- oder Übungsleitung der ausrichtenden Mannschaft bzw. Abteilung.",
            "Turnierleitung der Abteilung, Vorstand, Geschäftsführung");
    }

    // ---------- Lesen (öffentlich) ----------

    public async Task<IReadOnlyList<TurnierZeile>> ListeAsync(CancellationToken abbruch = default)
    {
        var turniere = await (from t in db.Q<Turnier>() join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id
                              orderby v.ErsterTag.AddDays(t.Tagversatz) descending select t.Id).ToListAsync(abbruch);
        var zeilen = new List<TurnierZeile>(turniere.Count);
        foreach (var id in turniere)
        {
            var a = await AnsichtAsync(id, abbruch);
            zeilen.Add(new TurnierZeile(id, a.Name, a.Datum, a.Ort, a.Ausrichter, a.Phase, a.Mannschaften.Count, a.Monitorcode));
        }

        return zeilen;
    }

    /// <summary>Anzeigename eines Turniers: Name der Veranstaltung, bei mehreren Turnieren mit Zusatz.</summary>
    public static string Turniername(Veranstaltung v, Turnier t)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(t);
        return t.Bezeichnung is { Length: > 0 } b ? $"{v.Name} ({b})" : v.Name;
    }

    /// <summary>Turnier mit seiner Veranstaltung.</summary>
    public async Task<(Turnier Turnier, Veranstaltung Veranstaltung)> LadenAsync(Guid turnierId, bool verfolgen = false, CancellationToken abbruch = default)
    {
        var turniere = verfolgen ? db.Q<Turnier>() : db.Q<Turnier>().AsNoTracking();
        var t = await turniere.FirstOrDefaultAsync(x => x.Id == turnierId, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Turnier gibt es nicht.");
        var v = await (verfolgen ? db.Q<Veranstaltung>() : db.Q<Veranstaltung>().AsNoTracking()).FirstAsync(x => x.Id == t.VeranstaltungId, abbruch);
        return (t, v);
    }

    /// <summary>Vereinsnamen der Mannschaften: fremde Organisation, eigener Verein oder leer (Einzelspieler).</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> VereineAsync(IEnumerable<Turniermannschaft> mannschaften, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(mannschaften);
        var liste = mannschaften.ToList();
        var orgIds = liste.Where(m => m.OrganisationId is not null).Select(m => m.OrganisationId!.Value).Distinct().ToList();
        var orgs = await db.Q<Organisation>().AsNoTracking().Where(o => orgIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Name, abbruch);
        var eigener = liste.Any(m => m.EinheitId is not null) ? await Verein.VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch) : string.Empty;
        return liste.ToDictionary(m => m.Id, m => m.OrganisationId is { } o ? orgs.GetValueOrDefault(o, "?") : m.EinheitId is not null ? eigener : string.Empty);
    }

    /// <summary>Öffentliche Ansicht (Live-Seite, Monitor, Feld-Links): ohne Bemerkungen, im Einzelturnier ohne Einwilligung nur die Startnummer (FA-912).</summary>
    public Task<Turnieransicht> AnsichtAsync(Guid turnierId, CancellationToken abbruch = default) => RechnenAsync(turnierId, false, abbruch);

    /// <summary>Ansicht für die angemeldete Person: mit allen Namen nur für die Turnierleitung, sonst die öffentliche.</summary>
    public async Task<Turnieransicht> EigeneAnsichtAsync(Guid turnierId, CancellationToken abbruch = default) =>
        await RechnenAsync(turnierId, (await DarfLeitenAsync(turnierId, abbruch)).Erlaubt, abbruch);

    /// <param name="intern">Mit allen Namen und Bemerkungen; nur nach geprüftem Recht.</param>
    private async Task<Turnieransicht> RechnenAsync(Guid turnierId, bool intern, CancellationToken abbruch)
    {
        var (t, v) = await LadenAsync(turnierId, abbruch: abbruch);
        var ausrichter = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == v.EinheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "?";
        var spiele = await db.Q<Spiel>().AsNoTracking().Where(s => s.TurnierId == turnierId).OrderBy(s => s.Nummer).ToListAsync(abbruch);
        // Wer nach Beginn der Endrunde zurückzieht, bleibt in der Gruppentabelle; vorher zählen seine Gruppenspiele nicht (FA-820).
        var alle = await db.Q<Turniermannschaft>().AsNoTracking().Where(m => m.TurnierId == turnierId).OrderBy(m => m.Setzplatz).ToListAsync(abbruch);
        var inEndrunde = spiele.Where(s => s.Stufe == Spielstufe.Endrunde).SelectMany(s => new[] { s.HeimMannschaftId, s.GastMannschaftId }).OfType<Guid>().ToHashSet();
        var zurueckgezogen = alle.Where(m => m.Beendet).Select(m => m.Id).ToHashSet();
        var mannschaften = alle.Where(m => !m.Beendet || inEndrunde.Contains(m.Id)).ToList();
        var vereine = await VereineAsync(mannschaften, abbruch);
        var zeichen = await Verein.ZeichenDienst.JeMannschaftAsync(db, mannschaften, vereine, Heute, abbruch);
        var freigegeben = t.Einzelturnier
            ? (await NamensfreigabenAsync(db, mannschaften.Select(m => m.Id).ToList(), abbruch)).Where(f => f.Value is not null).Select(f => f.Key).ToHashSet()
            : alle.Select(m => m.Id).ToHashSet();   // auch Zurückgezogene, ihre entfallenen Spiele stehen mit Namen da
        bool Sichtbar(Turniermannschaft m) => intern || freigegeben.Contains(m.Id);
        var protokolle = await db.Q<Losprotokoll>().AsNoTracking().Include(l => l.Vorgang).Where(l => l.TurnierId == turnierId)
            .OrderBy(l => l.Vorgang.Zeitpunkt).ToListAsync(abbruch);
        var los = protokolle.FirstOrDefault(l => l.Zweck == Loszweck.Gruppeneinteilung);
        var gruppeVon = los is null
            ? []
            : await db.Q<Gruppeneinteilung>().AsNoTracking().Where(g => g.LosprotokollId == los.Id).ToDictionaryAsync(g => g.TurniermannschaftId, g => g.Gruppe, abbruch);
        var ids = spiele.Select(s => s.Id).ToList();
        var meldungen = await db.Q<Ergebnismeldung>().AsNoTracking().Include(m => m.Vorgang).Where(m => ids.Contains(m.SpielId)).ToListAsync(abbruch);
        var verlauf = (await db.Q<Spielablauf>().AsNoTracking().Include(x => x.Vorgang).Where(x => ids.Contains(x.SpielId)).ToListAsync(abbruch)).GroupBy(x => x.SpielId)
            .ToDictionary(g => g.Key, g => Spielverlauf.Berechnen(g.OrderBy(x => x.Geschehen).ThenBy(x => x.Vorgang.Zeitpunkt).ThenBy(x => x.Id).Select(x => (x.Art, x.Geschehen))));
        var zwischen = meldungen.Where(m => m.Art == Meldungsart.Zwischenstand).GroupBy(m => m.SpielId)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.Vorgang.Zeitpunkt).ThenBy(m => m.Id).Last());
        var abweichungen = meldungen.Where(m => m.Art == Meldungsart.Abweichung).ToLookup(m => m.SpielId);
        meldungen = meldungen.Where(m => m.Art == Meldungsart.Endstand).OrderBy(m => m.Vorgang.Zeitpunkt).ThenBy(m => m.Id).ToList();
        var geltend = meldungen.GroupBy(m => m.SpielId)
            .ToDictionary(g => g.Key, g => g.Last());
        int Fassungen(Guid spielId)
        {
            var staende = meldungen.Where(m => m.SpielId == spielId).Select(m => (m.ToreHeim, m.ToreGast)).ToList();
            return staende.Where((x, i) => i == 0 || x != staende[i - 1]).Count();
        }

        var ergebnisse = geltend.ToDictionary(x => x.Key, x => (x.Value.ToreHeim, x.Value.ToreGast));

        var besetzung = Turnierplanung.Besetzungen(
            spiele.Select(s => new Spielverweis(s.Id, s.HeimMannschaftId, s.GastMannschaftId, s.HeimVorspielId, s.HeimVorspielSieger,
                s.GastVorspielId, s.GastVorspielSieger)).ToList(),
            ergebnisse, zurueckgezogen);
        bool Entfaellt(Spiel s) => s.Stufe == Spielstufe.Gruppenphase ? new[] { s.HeimMannschaftId, s.GastMannschaftId }.Any(m => zurueckgezogen.Contains(m!.Value) && !inEndrunde.Contains(m.Value))
            : !ergebnisse.ContainsKey(s.Id) && besetzung[s.Id] is { Vollstaendig: true } b && (zurueckgezogen.Contains(b.Heim!.Value) || zurueckgezogen.Contains(b.Gast!.Value));
        var entfallen = spiele.Where(Entfaellt).Select(s => s.Id).ToHashSet();
        var namen = alle.ToDictionary(m => m.Id, m => Sichtbar(m) ? m.Anzeigename : Namensregeln.Startnummer(m.Setzplatz));
        var nummer = spiele.ToDictionary(s => s.Id, s => s.Nummer);

        string Text(Guid? mannschaft, Guid? vorspiel, bool sieger) =>
            mannschaft is { } m ? namen.GetValueOrDefault(m, "?")
            : vorspiel is { } v ? $"{(sieger ? "Sieger" : "Verlierer")} Spiel {nummer.GetValueOrDefault(v)}"
            : "offen";

        var verzug = spiele.Where(s => !entfallen.Contains(s.Id)).GroupBy(s => s.Feld).SelectMany(g => Spielverzug.Berechnen(g.Select(s => new Feldspiel(s.Id, s.Beginn, geltend.ContainsKey(s.Id), verlauf.GetValueOrDefault(s.Id, Spielverlauf.Leer))),
            TimeSpan.FromMinutes(t.SpieldauerMinuten), TimeSpan.FromMinutes(t.WechselzeitMinuten), zeit.GetUtcNow())).ToDictionary();
        var spielansichten = spiele.Select(s =>
        {
            var b = besetzung[s.Id];
            var e = geltend.GetValueOrDefault(s.Id);
            var ablauf = verlauf.GetValueOrDefault(s.Id, Spielverlauf.Leer);
            var stand = ablauf.Angepfiffen is null ? null : zwischen.GetValueOrDefault(s.Id) ?? new Ergebnismeldung();   // angepfiffen heißt: es steht mindestens 0:0
            var strittig = e is null ? null : abweichungen[s.Id].Where(m => Juenger(m, e)).OrderBy(m => m.Vorgang.Zeitpunkt).ThenBy(m => m.Id).LastOrDefault();
            return new SpielAnsicht(s.Id, s.Nummer, s.Stufe, s.Gruppe, s.Bezeichnung, s.Feld, s.Beginn, b.Heim, b.Gast,
                Text(b.Heim, s.HeimVorspielId, s.HeimVorspielSieger), Text(b.Gast, s.GastVorspielId, s.GastVorspielSieger),
                e?.ToreHeim, e?.ToreGast, Fassungen(s.Id),
                stand?.ToreHeim, stand?.ToreGast, strittig?.ToreHeim, strittig?.ToreGast)
            { Verlauf = ablauf, Voraussichtlich = verzug.TryGetValue(s.Id, out var spaeter) ? spaeter : null };
        }).ToList();

        var regeln = await RegelnAsync(t, abbruch);
        var lose = protokolle.Where(l => l.Zweck == Loszweck.Gleichstand).ToList();
        var losIds = lose.Select(l => l.Id).ToList();
        var losplaetze = await db.Q<Losentscheidplatz>().AsNoTracking().Where(p => losIds.Contains(p.LosprotokollId)).ToListAsync(abbruch);
        IReadOnlyList<Guid> Reihenfolge(Losprotokoll l) => losplaetze.Where(p => p.LosprotokollId == l.Id).OrderBy(p => p.Rang).Select(p => p.TurniermannschaftId).ToList();
        var tabellen = gruppeVon.Where(g => !zurueckgezogen.Contains(g.Key) || inEndrunde.Contains(g.Key)).GroupBy(g => g.Value).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(
            g => g.Key,
            g => Tabelle.Berechnen(g.Select(x => x.Key).ToList(),
                spiele.Where(s => s.Stufe == Spielstufe.Gruppenphase && s.Gruppe == g.Key && ergebnisse.ContainsKey(s.Id) && !entfallen.Contains(s.Id))
                    .Select(s => new Spielergebnis(s.HeimMannschaftId!.Value, s.GastMannschaftId!.Value, ergebnisse[s.Id].ToreHeim, ergebnisse[s.Id].ToreGast))
                    .ToList(),
                regeln))
            .ToDictionary(x => x.Key, x => Tabelle.LosAnwenden(x.Value, lose.Where(l => l.Gruppe == x.Key).Select(Reihenfolge)));

        var endrunde = spiele.Where(s => s.Stufe == Spielstufe.Endrunde).ToList();
        var phase = los is null ? Turnierphase.Planung
            : endrunde.Count == 0 ? Turnierphase.Gruppenphase
            : endrunde.All(s => ergebnisse.ContainsKey(s.Id) || entfallen.Contains(s.Id)) ? Turnierphase.Beendet
            : Turnierphase.Endrunde;

        Guid? Sieger(Spiel? s) => s is null || besetzung[s.Id] is not { Vollstaendig: true } b ? null
            : ergebnisse.TryGetValue(s.Id, out var e) ? e.ToreHeim > e.ToreGast ? b.Heim : b.Gast
            : entfallen.Contains(s.Id) ? zurueckgezogen.Contains(b.Heim!.Value) ? b.Gast : b.Heim : null;

        IReadOnlyList<(string, string, string)> vorschau = [];
        if (phase == Turnierphase.Gruppenphase && EndrundeMoeglich(tabellen.Count) && tabellen.Values.All(z => z.Count >= 2))
        {
            vorschau = Turnierplanung.Endrunde(tabellen.Values.Select(z => (IReadOnlyList<Guid>)z.Select(x => x.Teilnehmer).ToList()).ToList(), t.SpielUmPlatzDrei)
                .Where(k => k.Runde == 1)
                .Select(k => (k.Bezeichnung, namen[k.Heim.Mannschaft!.Value], namen[k.Gast.Mannschaft!.Value]))
                .ToList();
        }

        return new Turnieransicht(t.Id, v.Id, Turniername(v, t), v.OrtVon(t), v.Tag(t), t.Beginn, ausrichter, t.Regelwerk, t.Felder, t.Gruppen, phase,
            mannschaften.Select(m => new MannschaftAnsicht(m.Id, namen[m.Id], Sichtbar(m) ? vereine[m.Id] : string.Empty, m.Setzplatz,
                gruppeVon.GetValueOrDefault(m.Id), intern ? m.Bemerkung : null) { NameOeffentlich = freigegeben.Contains(m.Id), Zeichen = Sichtbar(m) ? zeichen.GetValueOrDefault(m.Id) : null }).ToList(),
            los?.Startwert, los?.Verfahren, los?.Vorgang.Zeitpunkt, tabellen, spielansichten.Where(s => !entfallen.Contains(s.Id)).ToList(), vorschau, regeln.Reihenfolge,
            lose.Select(l => new LosAnsicht(l.Gruppe!, l.Startwert, l.Vorgang.Zeitpunkt, Reihenfolge(l).Select(m => namen.GetValueOrDefault(m, "?")).ToList())).ToList())
        {
            Entfallen = spielansichten.Where(s => entfallen.Contains(s.Id)).ToList(), Zurueckgezogen = zurueckgezogen, Turniersieger = Sieger(endrunde.LastOrDefault(s => s.Bezeichnung == "Finale")),
            Einzelturnier = t.Einzelturnier, RanglisteOeffentlich = t.RanglisteOeffentlich, LiveTaktSekunden = t.LiveTaktSekunden, Monitorcode = t.Monitorcode, SpieldauerMinuten = t.SpieldauerMinuten, StartgeldCent = t.StartgeldCent,
        };
    }

    /// <summary>Geltende Namensfreigaben (jüngster Eintrag je Teilnehmer/in; leer = widerrufen). Wer fehlt, hat nie eingewilligt.</summary>
    internal static async Task<IReadOnlyDictionary<Guid, Einwilligende?>> NamensfreigabenAsync(Datenbank db, IReadOnlyCollection<Guid> mannschaften, CancellationToken abbruch) =>
        (await db.Q<Namensfreigabe>().AsNoTracking().Include(f => f.Vorgang).Where(f => f.TurniermannschaftId != null && mannschaften.Contains(f.TurniermannschaftId.Value)).ToListAsync(abbruch))
            .GroupBy(f => f.TurniermannschaftId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(f => f.Vorgang.Zeitpunkt).ThenBy(f => f.Id).Last().Einwilligung);

    /// <summary>Trägt eine Einwilligung oder (leer) ihren Widerruf ein; gespeichert wird beim Aufrufer.</summary>
    internal static void Namensfreigeben(Datenbank db, Turnier t, int jahr, Guid mannschaftId, Einwilligende? einwilligung, Vorgang vorgang)
    {
        if (!t.Einzelturnier)
        {
            throw new FachlicherFehler("KEIN_EINZELTURNIER", "Mannschaftsnamen sind immer öffentlich; eine Einwilligung gibt es nur bei Einzelturnieren.");
        }

        if (einwilligung == Einwilligende.Selbst && Namensregeln.NurVertretung(t.JahrgangAb, jahr))
        {
            throw new FachlicherFehler("NUR_ELTERN", "Bei diesem Turnier sind alle Teilnehmenden minderjährig; einwilligen können nur die Erziehungsberechtigten.");
        }

        var freigabe = new Namensfreigabe { TurniermannschaftId = mannschaftId, Einwilligung = einwilligung, Fassung = einwilligung is null ? null : Namensregeln.Fassung };
        freigabe.Durch(vorgang);
        db.Add(freigabe);
    }

    internal static string Freigabetext(Turniermannschaft m, Einwilligende? einwilligung) => einwilligung is null
        ? $"Öffentlich steht jetzt nur „{Namensregeln.Startnummer(m.Setzplatz)}“ statt „{m.Name}“."
        : $"„{m.Name}“ ist öffentlich mit Namen zu sehen. Das lässt sich jederzeit widerrufen.";

    /// <summary>Turnierleitung trägt Einwilligung oder Widerruf ein, auch nach Auslosung und Turnierende (FA-912).</summary>
    public async Task<NaechsteSchritte> NamensfreigabeAsync(Guid mannschaftId, Einwilligende? einwilligung, CancellationToken abbruch = default)
    {
        var m = await db.Q<Turniermannschaft>().FirstOrDefaultAsync(x => x.Id == mannschaftId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diese Meldung gibt es nicht.");
        (await DarfLeitenAsync(m.TurnierId, abbruch)).Sicherstellen();
        var (t, v) = await LadenAsync(m.TurnierId, abbruch: abbruch);
        Namensfreigeben(db, t, v.Tag(t).Year, m.Id, einwilligung,
            db.NeuerVorgang(einwilligung is null ? "Namensfreigabe widerrufen" : "Namensfreigabe erteilt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(m.TurnierId);
        return NaechsteSchritte.Mit(Freigabetext(m, einwilligung));
    }

    /// <summary>Regelwerk der Sportart, mit abweichender Kriterienreihenfolge des Turniers (FA-802).</summary>
    private async Task<Tabellenregeln> RegelnAsync(Turnier t, CancellationToken abbruch)
    {
        var regeln = Regelwerke.Regeln(t.Regelwerk);
        var eigene = await db.Q<Turnierkriterium>().AsNoTracking().Where(k => k.TurnierId == t.Id).OrderBy(k => k.Position).Select(k => k.Kriterium).ToListAsync(abbruch);
        return eigene.Count == 0 ? regeln : regeln with { Reihenfolge = eigene };
    }

    private static bool Juenger(Ergebnismeldung a, Ergebnismeldung b) => (a.Vorgang.Zeitpunkt, a.Id).CompareTo((b.Vorgang.Zeitpunkt, b.Id)) > 0;

    private static bool EndrundeMoeglich(int gruppen) => gruppen >= 1 && (gruppen & (gruppen - 1)) == 0;

    // ---------- Anlegen und melden ----------

    /// <summary>
    /// Legt ein Turnier an (UC-801), mit eigener Veranstaltung oder in einer bestehenden; dann gilt deren Einheit, bei nur einem Tag auch dieser. Folgeschritt:
    /// Mannschaften melden.
    /// </summary>
    public async Task<Ergebnis<Guid>> AnlegenAsync(TurnierEntwurf entwurf, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(entwurf);
        var veranstaltung = entwurf.VeranstaltungId is { } rahmen
            ? await db.Q<Veranstaltung>().FirstOrDefaultAsync(v => v.Id == rahmen && v.OrganisationId == null && v.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Veranstaltung gibt es nicht oder sie ist abgesagt.")
            : null;
        entwurf = veranstaltung is null ? entwurf : entwurf with { EinheitId = veranstaltung.EinheitId, Datum = veranstaltung.Mehrtaegig ? entwurf.Datum : veranstaltung.ErsterTag };
        var (versatz, ort) = veranstaltung is null ? (0, null) : Veranstaltungen.VeranstaltungsDienst.TagUndOrt(veranstaltung, entwurf.Datum.DayNumber - veranstaltung.ErsterTag.DayNumber, entwurf.Ort);
        (await DarfEinheitLeitenAsync(entwurf.EinheitId, abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(entwurf.Name))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte einen Namen für das Turnier angeben.");
        }

        if (entwurf.Felder is < 1 or > 20 || entwurf.SpieldauerMinuten is < 1 or > 240 || entwurf.WechselzeitMinuten is < 0 or > 120)
        {
            throw new FachlicherFehler("ZEITEN_UNGUELTIG", "Felder (1–20), Spieldauer (1–240 Minuten) und Wechselzeit (0–120 Minuten) prüfen.");
        }

        if (!EndrundeMoeglich(entwurf.Gruppen) || entwurf.Gruppen > 8)
        {
            throw new FachlicherFehler("GRUPPEN_UNGUELTIG", "Für die Endrunde über Kreuz braucht es 1, 2, 4 oder 8 Gruppen.");
        }

        var vorgang = db.NeuerVorgang("Turnier angelegt", ausfuehrung, zeit);
        if (veranstaltung is null)
        {
            veranstaltung = new Veranstaltung { EinheitId = entwurf.EinheitId, Name = entwurf.Name.Trim(), Ort = entwurf.Ort.Trim(), ErsterTag = entwurf.Datum, Beginn = entwurf.Beginn };
            veranstaltung.AngelegtVon(vorgang);
            db.Add(veranstaltung);
        }

        var turnier = new Turnier
        {
            VeranstaltungId = veranstaltung.Id, Tagversatz = versatz, Ort = ort, Beginn = entwurf.Beginn, Bezeichnung = veranstaltung.Name == entwurf.Name.Trim() ? null : entwurf.Name.Trim(),
            Regelwerk = entwurf.Regelwerk, Einzelturnier = entwurf.Einzelturnier, Felder = entwurf.Felder, SpieldauerMinuten = entwurf.SpieldauerMinuten,
            WechselzeitMinuten = entwurf.WechselzeitMinuten, Gruppen = entwurf.Gruppen, SpielUmPlatzDrei = entwurf.SpielUmPlatzDrei,
            Meldeschluss = entwurf.Meldeschluss,
        };
        turnier.AngelegtVon(vorgang);
        if (entwurf.Ausschreibung is { } ausschreibung)
        {
            MeldeDienst.Pruefen(ausschreibung);
            MeldeDienst.Uebernehmen(turnier, ausschreibung);
            turnier.RanglisteOeffentlich = Liveregeln.RanglisteVorgabe(turnier.JahrgangAb, entwurf.Datum.Year);
        }

        db.Add(turnier);
        await Turniercodes.ErgaenzenAsync(db, schutz, turnier, vorgang, abbruch);
        if (entwurf.Kriterien is { Count: > 0 } kriterien && !kriterien.SequenceEqual(Regelwerke.Regeln(entwurf.Regelwerk).Reihenfolge))
        {
            if (kriterien[0] != Kriterium.Punkte || kriterien.Distinct().Count() != kriterien.Count)
            {
                throw new FachlicherFehler("KRITERIEN_UNGUELTIG", "Die Reihenfolge beginnt mit den Punkten und nennt jedes Kriterium höchstens einmal.");
            }

            foreach (var (k, i) in kriterien.Select((k, i) => (k, i)))
            {
                var kriterium = new Turnierkriterium { TurnierId = turnier.Id, Position = i + 1, Kriterium = k };
                kriterium.AngelegtVon(vorgang);
                db.Add(kriterium);
            }
        }

        await db.SaveChangesAsync(abbruch);
        return new(turnier.Id, NaechsteSchritte.Mit($"„{veranstaltung.Name}“ ist angelegt.",
            new Folgeschritt("Mannschaften melden", $"turniere/{turnier.Id}", true)));
    }

    /// <summary>
    /// Ändert Modus, Felder und Zeiten nach dem Anlegen (FA-818). Den Modus (Regelwerk, Einzel, Gruppen, Spiel um Platz 3) nur vor der Auslosung;
    /// Felder und Zeiten auch danach, solange noch kein Spiel angepfiffen oder gemeldet ist: Dann werden die Gruppenspiele mit derselben
    /// Einteilung neu angesetzt.
    /// </summary>
    public async Task<Turnierplan> PlanAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var (t, v) = await LadenAsync(turnierId, abbruch: abbruch);
        return new(t.Regelwerk, t.Einzelturnier, t.Gruppen, t.SpielUmPlatzDrei, t.Felder, t.Beginn, t.SpieldauerMinuten, t.WechselzeitMinuten, t.Tagversatz, t.Ort) { Rahmen = Veranstaltungen.Tagesrahmen.Aus(v) };
    }

    public async Task<NaechsteSchritte> PlanAendernAsync(Guid turnierId, Turnierplan plan, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        (await DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (plan.Felder is < 1 or > 20 || plan.SpieldauerMinuten is < 1 or > 240 || plan.WechselzeitMinuten is < 0 or > 120)
        {
            throw new FachlicherFehler("ZEITEN_UNGUELTIG", "Felder (1–20), Spieldauer (1–240 Minuten) und Wechselzeit (0–120 Minuten) prüfen.");
        }

        if (!EndrundeMoeglich(plan.Gruppen) || plan.Gruppen > 8 || !Enum.IsDefined(plan.Regelwerk))
        {
            throw new FachlicherFehler("GRUPPEN_UNGUELTIG", "Für die Endrunde über Kreuz braucht es 1, 2, 4 oder 8 Gruppen.");
        }

        var (t, v) = await LadenAsync(turnierId, verfolgen: true, abbruch: abbruch);
        var spiele = await db.Q<Spiel>().Where(s => s.TurnierId == turnierId).ToListAsync(abbruch);
        var modusNeu = (plan.Regelwerk, plan.Einzelturnier, plan.Gruppen, plan.SpielUmPlatzDrei) != (t.Regelwerk, t.Einzelturnier, t.Gruppen, t.SpielUmPlatzDrei);
        var (versatz, ort) = Veranstaltungen.VeranstaltungsDienst.TagUndOrt(v, plan.Tagversatz, plan.Ort);
        var zeitNeu = (plan.Felder, plan.Beginn, plan.SpieldauerMinuten, plan.WechselzeitMinuten, versatz) != (t.Felder, t.Beginn, t.SpieldauerMinuten, t.WechselzeitMinuten, t.Tagversatz);
        if (!modusNeu && !zeitNeu && ort == t.Ort)
        {
            return NaechsteSchritte.Mit("Es hat sich nichts geändert.");
        }

        if (modusNeu && spiele.Count > 0)
        {
            throw new FachlicherFehler("SCHON_AUSGELOST", "Der Modus lässt sich nur vor der Auslosung ändern. Felder und Zeiten gehen noch, solange kein Spiel begonnen hat.");
        }

        var ids = spiele.Select(s => s.Id).ToList();
        if (spiele.Count > 0 && (spiele.Any(s => s.Stufe != Spielstufe.Gruppenphase)
            || await db.Q<Ergebnismeldung>().AnyAsync(m => ids.Contains(m.SpielId), abbruch) || await db.Q<Spielablauf>().AnyAsync(a => ids.Contains(a.SpielId), abbruch)))
        {
            throw new FachlicherFehler("SCHON_BEGONNEN", "Es wurde schon gespielt; ab jetzt richtet sich der Ablauf nach den Feldern (Verzug zeigt die Live-Kontrolle).");
        }

        (t.Regelwerk, t.Einzelturnier, t.Gruppen, t.SpielUmPlatzDrei) = (plan.Regelwerk, plan.Einzelturnier, plan.Gruppen, plan.SpielUmPlatzDrei);
        (t.Felder, t.Beginn, t.SpieldauerMinuten, t.WechselzeitMinuten) = (plan.Felder, plan.Beginn, plan.SpieldauerMinuten, plan.WechselzeitMinuten);
        (t.Tagversatz, t.Ort) = (versatz, ort);
        var vorgang = db.NeuerVorgang("Turnierplan geändert", ausfuehrung, zeit);
        t.GeaendertVon(vorgang);
        if (spiele.Count > 0)
        {
            var los = await db.Q<Losprotokoll>().Where(l => l.TurnierId == turnierId && l.Zweck == Loszweck.Gruppeneinteilung).Select(l => l.Id).SingleAsync(abbruch);
            var gruppen = (await db.Q<Gruppeneinteilung>().Where(g => g.LosprotokollId == los).ToListAsync(abbruch))
                .GroupBy(g => g.Gruppe).OrderBy(g => g.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<Guid>)[.. g.OrderBy(x => spiele.Min(s => s.HeimMannschaftId == x.TurniermannschaftId || s.GastMannschaftId == x.TurniermannschaftId ? s.Nummer : int.MaxValue)).Select(x => x.TurniermannschaftId)]);
            var neu = Turnierplanung.Gruppenspiele(gruppen, t.Felder, Anpfiff(v.Tag(t), t), Takt(t));
            // Die Spielnummern bleiben: Monitore, Aushänge und Feldgeräte kennen die Spiele schon darunter
            foreach (var s in spiele)
            {
                var a = neu.FirstOrDefault(a => (a.Heim, a.Gast) == (s.HeimMannschaftId, s.GastMannschaftId) || (a.Gast, a.Heim) == (s.HeimMannschaftId, s.GastMannschaftId))
                        ?? throw new InvalidOperationException("Neuer Spielplan passt nicht zur Auslosung.");
                (s.Runde, s.Feld, s.Beginn) = (a.Runde, a.Feld, a.Beginn);
                s.GeaendertVon(vorgang);
            }
        }

        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit(spiele.Count > 0 ? $"Gespeichert; {spiele.Count} Gruppenspiele sind neu angesetzt." : "Gespeichert.",
            new Folgeschritt("Zum Turnier", $"turniere/{turnierId}", true));
    }

    /// <summary>Meldet eine Mannschaft oder im Einzelturnier eine Person (durch die Turnierleitung). Nur vor der Auslosung.</summary>
    public async Task<NaechsteSchritte> MannschaftMeldenAsync(Guid turnierId, string name, string verein, string? bemerkung = null,
        Einwilligende? nameOeffentlich = null, CancellationToken abbruch = default)
    {
        (await DarfMeldenAsync(turnierId, abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte den Namen der Mannschaft angeben.");
        }

        var vorhandene = await db.Q<Turniermannschaft>().Where(m => m.TurnierId == turnierId).ToListAsync(abbruch);
        if (vorhandene.Any(m => !m.Beendet && string.Equals(m.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new FachlicherFehler("DOPPELT", $"„{name.Trim()}“ ist schon gemeldet.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var vorgang = db.NeuerVorgang("Mannschaft gemeldet", ausfuehrung, zeit);
        var (t, v) = await LadenAsync(turnierId, abbruch: abbruch);
        var mannschaft = new Turniermannschaft
        {
            TurnierId = turnierId, Name = name.Trim(), Setzplatz = NaechsterSetzplatz(vorhandene), Bemerkung = string.IsNullOrWhiteSpace(bemerkung) ? null : bemerkung.Trim(),
        };
        if (!string.IsNullOrWhiteSpace(verein))
        {
            if (Suchtext.Normalisieren(verein) == Suchtext.Normalisieren(await Verein.VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch)))
            {
                mannschaft.EinheitId = v.EinheitId;   // eigene Mannschaft: Verein ist der Ausrichter
            }
            else
            {
                mannschaft.OrganisationId = (await Verein.OrganisationsDienst.FindenOderAnlegenAsync(db, verein, vorgang, abbruch)).Id;
            }
        }

        mannschaft.AngelegtVon(vorgang);
        db.Add(mannschaft);
        if (nameOeffentlich is not null)
        {
            Namensfreigeben(db, t, v.Tag(t).Year, mannschaft.Id, nameOeffentlich, vorgang);
        }

        var startgeld = await Turnierstartgeld.FordernAsync(db, vorgang, t, v.Tag(t), Heute, [mannschaft], abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"„{name.Trim()}“ ist gemeldet (Setzplatz {mannschaft.Setzplatz})." + OhneFreigabe(t, mannschaft, nameOeffentlich)
            + (startgeld > 0 ? $" Startgeld {Domain.Finanzen.Geld.Text(startgeld)} ist gefordert." : string.Empty));
    }

    /// <summary>Höchster plus eins, Zurückgezogene mitgezählt: Keine Startnummer darf doppelt vorkommen.</summary>
    internal static int NaechsterSetzplatz(IEnumerable<Turniermannschaft> vorhandene) => vorhandene.Select(m => m.Setzplatz).DefaultIfEmpty().Max() + 1;

    internal static string OhneFreigabe(Turnier t, Turniermannschaft m, Einwilligende? einwilligung) =>
        t.Einzelturnier && einwilligung is null ? $" Öffentlich steht nur „{Namensregeln.Startnummer(m.Setzplatz)}“." : string.Empty;

    public async Task<Freigabe> DarfMeldenAsync(Guid turnierId, CancellationToken abbruch = default) =>
        Freigabe.Alle(
            await DarfLeitenAsync(turnierId, abbruch),
            await db.Q<Losprotokoll>().AnyAsync(l => l.TurnierId == turnierId && l.Zweck == Loszweck.Gruppeneinteilung, abbruch)
                ? Freigabe.Nein("AUSGELOST", "Nach der Auslosung kann niemand mehr nachgemeldet werden.")
                : Freigabe.Ja);

    // ---------- Auslosung ----------

    public async Task<Freigabe> DarfAuslosenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var leiten = await DarfLeitenAsync(turnierId, abbruch);
        if (!leiten.Erlaubt)
        {
            return leiten;
        }

        if (await db.Q<Losprotokoll>().AnyAsync(l => l.TurnierId == turnierId && l.Zweck == Loszweck.Gruppeneinteilung, abbruch))
        {
            return Freigabe.Nein("AUSGELOST", "Das Turnier ist schon ausgelost; das Los steht im Protokoll.");
        }

        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        var anzahl = await db.Q<Turniermannschaft>().CountAsync(m => m.TurnierId == turnierId && m.BeendetDurchId == null, abbruch);
        return anzahl < t.Gruppen * 2
            ? Freigabe.Nein("ZU_WENIGE", $"Für {t.Gruppen} Gruppen braucht es mindestens {t.Gruppen * 2} {(t.Einzelturnier ? "Meldungen" : "Mannschaften")}; bisher sind es {anzahl}.")
            : Freigabe.Ja;
    }

    /// <summary>
    /// Lost die Gruppen aus und setzt die Gruppenspiele an (UC-803, UC-804). Ohne Startwert zieht das System einen; er steht im Protokoll,
    /// sodass jede/r das Los nachrechnen kann (FA-806).
    /// </summary>
    public async Task<NaechsteSchritte> AuslosenAsync(Guid turnierId, int? startwert = null, CancellationToken abbruch = default)
    {
        (await DarfAuslosenAsync(turnierId, abbruch)).Sicherstellen();
        var (t, v) = await LadenAsync(turnierId, abbruch: abbruch);
        var mannschaften = await db.Q<Turniermannschaft>().Where(m => m.TurnierId == turnierId && m.BeendetDurchId == null).OrderBy(m => m.Setzplatz).ToListAsync(abbruch);
        var vereine = await VereineAsync(mannschaften, abbruch);
        var wert = startwert ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, 1_000_000);
        var (los, einteilung, spiele) = LosUndSpielplan(t, v.Tag(t), mannschaften, vereine, wert, db.NeuerVorgang("Gruppen ausgelost", ausfuehrung, zeit));
        db.Add(los);
        db.AddRange(einteilung);
        db.AddRange(spiele);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Ausgelost mit Startwert {wert}; {spiele.Count} Gruppenspiele sind angesetzt.",
            new Folgeschritt("Monitor öffnen", AdressenDienst.Monitorpfad(t.Monitorcode ?? ""), true),
            new Folgeschritt("Öffentliche Ansicht", $"turniere/{turnierId}/live"));
    }

    /// <summary>Los und Gruppenspielplan als Entitäten (auch für Demodaten).</summary>
    public static (Losprotokoll Los, IReadOnlyList<Gruppeneinteilung> Einteilung, IReadOnlyList<Spiel> Spiele) LosUndSpielplan(
        Turnier turnier, DateOnly datum, IReadOnlyList<Turniermannschaft> mannschaften, IReadOnlyDictionary<Guid, string> vereine, int startwert, Vorgang vorgang)
    {
        ArgumentNullException.ThrowIfNull(turnier);
        ArgumentNullException.ThrowIfNull(mannschaften);
        ArgumentNullException.ThrowIfNull(vereine);
        // Ohne Verein (Einzelspieler) zählt jede Mannschaft für sich.
        var setzliste = mannschaften.OrderBy(m => m.Setzplatz)
            .Select(m => new Teilnehmer(m.Id, m.Name, vereine.GetValueOrDefault(m.Id) is { Length: > 0 } verein ? verein : m.Id.ToString())).ToList();
        var gruppen = Auslosung.InGruppen(setzliste, turnier.Gruppen, startwert)
            .Select((g, i) => (Name: Auslosung.Gruppenname(i), Ids: (IReadOnlyList<Guid>)g.Select(x => x.Id).ToList()))
            .ToDictionary(x => x.Name, x => x.Ids);
        var los = new Losprotokoll { TurnierId = turnier.Id, Zweck = Loszweck.Gruppeneinteilung, Startwert = startwert, Verfahren = Losverfahren };
        los.Durch(vorgang);
        var einteilung = gruppen.SelectMany(g => g.Value.Select(id => new Gruppeneinteilung { LosprotokollId = los.Id, TurniermannschaftId = id, Gruppe = g.Key }))
            .ToList();
        var ansetzungen = Turnierplanung.Gruppenspiele(gruppen, turnier.Felder, Anpfiff(datum, turnier), Takt(turnier));
        var spiele = ansetzungen.Select(a =>
        {
            var spiel = new Spiel
            {
                TurnierId = turnier.Id, Nummer = a.Nummer, Stufe = Spielstufe.Gruppenphase, Gruppe = a.Gruppe, Runde = a.Runde, Feld = a.Feld,
                Beginn = a.Beginn, HeimMannschaftId = a.Heim, GastMannschaftId = a.Gast,
            };
            spiel.AngelegtVon(vorgang);
            return spiel;
        }).ToList();
        return (los, einteilung, spiele);
    }

    private static DateTimeOffset Anpfiff(DateOnly datum, Turnier t)
    {
        var lokal = datum.ToDateTime(t.Beginn);
        return new DateTimeOffset(lokal, Vereinszeit.Zone.GetUtcOffset(lokal));
    }

    private static TimeSpan Takt(Turnier t) => TimeSpan.FromMinutes(t.SpieldauerMinuten + t.WechselzeitMinuten);

    // ---------- Ergebnisse ----------

    /// <summary>
    /// Turnierleitung trägt einen Endstand ein, live oder im Nachgang (UC-805, FA-812), oder korrigiert ihn nachträglich (UC-807, Grund
    /// Pflicht). Liegt eine abweichende Meldung vom Feld vor, bestätigt derselbe Endstand das Ergebnis (FA-804). Im K.o.-Spiel braucht es
    /// einen Sieger. Die Meldung sagt, welche Folgespiele sich durch eine Korrektur ändern.
    /// </summary>
    public async Task<NaechsteSchritte> EintragenAsync(Guid spielId, int toreHeim, int toreGast, string? grund = null, CancellationToken abbruch = default)
    {
        var spiel = await LeitungsspielAsync(spielId, abbruch);
        return await AmSpielAsync(spiel, () => EintragenAsync(spiel, toreHeim, toreGast, grund, null, null, abbruch), abbruch);
    }

    /// <summary>
    /// Endstand per Feld-Link ohne Konto (FA-804): nur für Spiele dieses Felds. Steht schon ein Endstand fest, ändert dieselbe Meldung
    /// (Doppelerfassung von zwei Geräten) nichts; eine abweichende zählt nicht, sondern geht der Turnierleitung zur Prüfung, denn
    /// korrigieren darf nur sie mit Grund (Klaus, 19.12.2026).
    /// </summary>
    /// <param name="code">Code des Feld-Links.</param>
    /// <param name="spielId">Spiel auf diesem Feld.</param>
    /// <param name="toreHeim">Tore der erstgenannten Mannschaft.</param>
    /// <param name="toreGast">Tore der zweitgenannten Mannschaft.</param>
    /// <param name="sendung">Kennung und Alter vom Gerät; macht das Nachsenden nach einem Funkloch gefahrlos wiederholbar.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> EintragenPerFeldAsync(string code, Guid spielId, int toreHeim, int toreGast, Geraetesendung? sendung = null,
        CancellationToken abbruch = default)
    {
        var (spiel, link) = await FeldspielAsync(code, spielId, abbruch);
        return await AmSpielAsync(spiel, async () =>
        {
            var frueher = await SchonDaAsync(sendung, spielId, abbruch);
            if (frueher is { Art: not Meldungsart.Abweichung })
            {
                return (NaechsteSchritte.Mit($"Spiel {spiel.Nummer}: Meldung {frueher.ToreHeim}:{frueher.ToreGast} ist schon angekommen."), false);
            }

            var bisher = await GeltenderEndstandAsync(spielId, abbruch);
            if (bisher is null || (bisher.ToreHeim, bisher.ToreGast) == (toreHeim, toreGast))
            {
                return await EintragenAsync(spiel, toreHeim, toreGast, null, link, sendung, abbruch);
            }

            PruefeTore(toreHeim, toreGast);
            var antwort = NaechsteSchritte.Mit($"Für Spiel {spiel.Nummer} steht schon {bisher.ToreHeim}:{bisher.ToreGast} fest. " +
                $"Ihre Meldung {toreHeim}:{toreGast} liegt der Turnierleitung zur Prüfung vor.");
            var offen = ImPlan(await AnsichtAsync(spiel.TurnierId, abbruch), spielId);
            if (frueher is not null || (offen.AbweichendHeim, offen.AbweichendGast) == (toreHeim, toreGast))
            {
                return (antwort, false);
            }

            await SpeichernAsync(Meldungsart.Abweichung, "Abweichendes Ergebnis gemeldet", spielId, toreHeim, toreGast, link, null, sendung, abbruch);
            return (antwort, true);
        }, abbruch);
    }

    /// <summary>
    /// Laufender Zwischenstand vom Feld (UC-805, FA-811): erscheint sofort in Live-Ansicht und Monitor, zählt aber nicht für die Tabelle.
    /// Nach dem Endstand nicht mehr möglich.
    /// </summary>
    public async Task ZwischenstandPerFeldAsync(string code, Guid spielId, int toreHeim, int toreGast, Geraetesendung? sendung = null, CancellationToken abbruch = default)
    {
        var (spiel, link) = await FeldspielAsync(code, spielId, abbruch);
        await ZwischenstandAsync(spiel, link, toreHeim, toreGast, sendung, abbruch);
    }

    /// <summary>Zwischenstand durch die Turnierleitung.</summary>
    public async Task ZwischenstandAsync(Guid spielId, int toreHeim, int toreGast, CancellationToken abbruch = default) =>
        await ZwischenstandAsync(await LeitungsspielAsync(spielId, abbruch), null, toreHeim, toreGast, null, abbruch);

    /// <summary>Turnierleitung pfeift an, unterbricht, setzt fort oder nimmt einen versehentlichen Anpfiff zurück (UC-812). Beendet wird mit dem Endstand.</summary>
    public async Task<NaechsteSchritte> AblaufAsync(Guid spielId, Ablaufart art, CancellationToken abbruch = default) =>
        await AblaufAsync(await LeitungsspielAsync(spielId, abbruch), null, art, null, abbruch);

    /// <summary>Dasselbe per Feld-Link, z. B. durch die Schiedsrichterin; ohne Netz zählt der Zeitpunkt am Gerät. Zurücknehmen kann nur die Turnierleitung.</summary>
    public async Task<NaechsteSchritte> AblaufPerFeldAsync(string code, Guid spielId, Ablaufart art, Geraetesendung? sendung = null, CancellationToken abbruch = default)
    {
        var (spiel, link) = await FeldspielAsync(code, spielId, abbruch);
        if (art == Ablaufart.Ruecknahme)
        {
            throw new FachlicherFehler("NUR_LEITUNG", "Einen Anpfiff nimmt nur die Turnierleitung zurück.");
        }

        return await AblaufAsync(spiel, link, art, sendung, abbruch);
    }

    private async Task<Spiel> LeitungsspielAsync(Guid spielId, CancellationToken abbruch)
    {
        var spiel = await db.Q<Spiel>().FirstOrDefaultAsync(s => s.Id == spielId, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Spiel gibt es nicht.");
        (await DarfLeitenAsync(spiel.TurnierId, abbruch)).Sicherstellen();
        return spiel;
    }

    private Task<NaechsteSchritte> AblaufAsync(Spiel spiel, Guid? link, Ablaufart art, Geraetesendung? sendung, CancellationToken abbruch) => AmSpielAsync(spiel, async () =>
    {
        if (sendung is not null && await db.Q<Spielablauf>().AnyAsync(x => x.Id == sendung.Kennung && x.SpielId == spiel.Id, abbruch))
        {
            return (NaechsteSchritte.Mit($"Spiel {spiel.Nummer}: schon angekommen."), false);
        }

        var a = await RechnenAsync(spiel.TurnierId, link is null, abbruch);
        var s = ImPlan(a, spiel.Id);
        if (s.Gespielt)
        {
            throw new FachlicherFehler("SCHON_BEENDET", $"Spiel {s.Nummer} ist schon beendet.");
        }

        // Zwei Geräte tippen dasselbe: Das zweite ändert nichts.
        if (art switch { Ablaufart.Anpfiff => s.Laeuft, Ablaufart.Unterbrechung => s.Unterbrochen, Ablaufart.Fortsetzung => s.Laeuft && !s.Unterbrochen, Ablaufart.Ruecknahme => !s.Laeuft, _ => false })
        {
            return (NaechsteSchritte.Mit($"Spiel {s.Nummer}: nichts geändert."), false);
        }

        switch (art)
        {
            case Ablaufart.Abpfiff:
                throw new FachlicherFehler("ENDSTAND_FEHLT", "Ein Spiel endet mit seinem Endstand.");
            case Ablaufart.Anpfiff when !s.Besetzt:
                throw new FachlicherFehler("NICHT_BESETZT", $"Die Paarung von Spiel {s.Nummer} steht noch nicht fest.");
            case Ablaufart.Anpfiff when a.Spiele.FirstOrDefault(x => x.Feld == s.Feld && x.Laeuft) is { } anderes:
                throw new FachlicherFehler("FELD_BELEGT", $"Auf Feld {s.Feld} läuft noch Spiel {anderes.Nummer}. Bitte erst beenden.");
            case Ablaufart.Unterbrechung or Ablaufart.Fortsetzung when !s.Laeuft:
                throw new FachlicherFehler("NICHT_ANGEPFIFFEN", $"Spiel {s.Nummer} ist noch nicht angepfiffen.");
            case Ablaufart.Ruecknahme when (s.LaufendHeim, s.LaufendGast) != (0, 0):
                throw new FachlicherFehler("TORE_GEFALLEN", $"In Spiel {s.Nummer} steht es schon {s.LaufendHeim}:{s.LaufendGast}. Bitte erst auf 0:0 stellen.");
        }

        var (vorgang, text) = art switch
        {
            Ablaufart.Anpfiff => ("Spiel angepfiffen", $"Spiel {s.Nummer} läuft."),
            Ablaufart.Unterbrechung => ("Spiel unterbrochen", $"Spiel {s.Nummer} ist unterbrochen, die Uhr steht."),
            Ablaufart.Fortsetzung => ("Spiel fortgesetzt", $"Spiel {s.Nummer} läuft weiter."),
            _ => ("Anpfiff zurückgenommen", $"Spiel {s.Nummer} gilt wieder als nicht begonnen."),
        };
        await GeschehenAsync(spiel.Id, art, db.NeuerVorgang(vorgang, ausfuehrung, zeit, sendung?.Hinweis, link), sendung, abbruch);
        await db.SaveChangesAsync(abbruch);
        return (NaechsteSchritte.Mit(text), true);
    }, abbruch);

    /// <summary>Nie vor dem letzten Ereignis des Spiels, auch wenn zwei Geräte verschieden lange ohne Netz waren.</summary>
    private async Task GeschehenAsync(Guid spielId, Ablaufart art, Vorgang vorgang, Geraetesendung? sendung, CancellationToken abbruch)
    {
        var zuletzt = await db.Q<Spielablauf>().Where(x => x.SpielId == spielId).MaxAsync(x => (DateTimeOffset?)x.Geschehen, abbruch);
        var am = zeit.GetUtcNow() - (sendung?.Alter ?? TimeSpan.Zero);
        var ereignis = new Spielablauf { SpielId = spielId, Art = art, Geschehen = zuletzt > am ? zuletzt.Value : am };
        if (sendung is not null && art != Ablaufart.Abpfiff)
        {
            ereignis.Id = sendung.Kennung;   // beim Abpfiff trägt sie der Endstand
        }

        ereignis.Durch(vorgang);
        db.Add(ereignis);
    }

    private async Task ZwischenstandAsync(Spiel spiel, Guid? link, int toreHeim, int toreGast, Geraetesendung? sendung, CancellationToken abbruch)
    {
        var spielId = spiel.Id;
        await AmSpielAsync(spiel, async () =>
        {
            PruefeTore(toreHeim, toreGast);
            if (await SchonDaAsync(sendung, spielId, abbruch) is not null)
            {
                return (true, false);
            }

            if (await GeltenderEndstandAsync(spielId, abbruch) is not null)
            {
                throw new FachlicherFehler("SCHON_BEENDET", $"Spiel {spiel.Nummer} hat schon einen Endstand.");
            }

            if (!ImPlan(await AnsichtAsync(spiel.TurnierId, abbruch), spielId).Laeuft)
            {
                throw new FachlicherFehler("NICHT_ANGEPFIFFEN", $"Spiel {spiel.Nummer} ist noch nicht angepfiffen.");
            }

            await SpeichernAsync(Meldungsart.Zwischenstand, "Zwischenstand gemeldet", spielId, toreHeim, toreGast, link, null, sendung, abbruch);
            return (true, true);
        }, abbruch);
    }

    /// <summary>
    /// Meldungen zu einem Spiel laufen nacheinander (Zeilensperre): Senden zwei Geräte nach einem Funkloch gleichzeitig, sieht die zweite
    /// Meldung den Endstand der ersten. Offene Ansichten erfahren die Änderung erst, wenn sie gespeichert ist.
    /// </summary>
    private async Task<T> AmSpielAsync<T>(Spiel spiel, Func<Task<(T Antwort, bool Geaendert)>> arbeit, CancellationToken abbruch)
    {
        await using var eigene = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Spiel\" WHERE \"Id\" = {spiel.Id} FOR UPDATE", abbruch);
        var (antwort, geaendert) = await arbeit();
        if (eigene is not null)
        {
            await eigene.CommitAsync(abbruch);
        }

        if (geaendert)
        {
            ereignisse.Melden(spiel.TurnierId);
        }

        return antwort;
    }

    /// <summary>Dieselbe Meldung des Geräts, falls sie schon angekommen ist.</summary>
    private async Task<Ergebnismeldung?> SchonDaAsync(Geraetesendung? sendung, Guid spielId, CancellationToken abbruch)
    {
        if (sendung is null)
        {
            return null;
        }

        var da = await db.Q<Ergebnismeldung>().AsNoTracking().FirstOrDefaultAsync(m => m.Id == sendung.Kennung, abbruch);
        return da is null || da.SpielId == spielId ? da : throw new FachlicherFehler("KENNUNG_UNGUELTIG", "Diese Meldung gehört zu einem anderen Spiel.");
    }

    private async Task SpeichernAsync(Meldungsart art, string vorgang, Guid spielId, int toreHeim, int toreGast, Guid? link, string? grund, Geraetesendung? sendung,
        CancellationToken abbruch, bool abpfiff = false)
    {
        var meldung = new Ergebnismeldung { Id = sendung?.Kennung ?? Ids.Neu(), SpielId = spielId, ToreHeim = toreHeim, ToreGast = toreGast, Art = art };
        var v = db.NeuerVorgang(vorgang, ausfuehrung, zeit, grund ?? sendung?.Hinweis, link);
        meldung.Durch(v);
        db.Add(meldung);
        if (abpfiff)
        {
            await GeschehenAsync(spielId, Ablaufart.Abpfiff, v, sendung, abbruch);
        }

        await db.SaveChangesAsync(abbruch);
    }

    private static SpielAnsicht ImPlan(Turnieransicht a, Guid spielId) => a.Spiele.FirstOrDefault(s => s.Id == spielId)
        ?? throw new FachlicherFehler("ENTFAELLT", $"{a.Entfallen.Single(s => s.Id == spielId).Kurztext} entfällt, weil eine Mannschaft zurückgezogen hat.");

    private static void PruefeTore(int toreHeim, int toreGast)
    {
        if (toreHeim is < 0 or > 999 || toreGast is < 0 or > 999)
        {
            throw new FachlicherFehler("ERGEBNIS_UNGUELTIG", "Bitte ein Ergebnis zwischen 0 und 999 eintragen.");
        }
    }

    private async Task<(Spiel Spiel, Guid Link)> FeldspielAsync(string code, Guid spielId, CancellationToken abbruch)
    {
        var zugang = await GeraetAsync(code, Zugangslinkart.Feld, abbruch)
                     ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Feld-Link gilt nicht mehr. Bitte bei der Turnierleitung einen neuen holen.");
        var spiel = await db.Q<Spiel>().FirstOrDefaultAsync(s => s.Id == spielId, abbruch);
        if (spiel is null || spiel.TurnierId != zugang.TurnierId || spiel.Feld != zugang.Feld)
        {
            throw new FachlicherFehler("ANDERES_FELD", $"Über diesen Link werden nur Spiele auf Feld {zugang.Feld} eingetragen.");
        }

        return (spiel, zugang.Id);
    }

    private Task<Ergebnismeldung?> GeltenderEndstandAsync(Guid spielId, CancellationToken abbruch) =>
        db.Q<Ergebnismeldung>().AsNoTracking().Where(m => m.SpielId == spielId && m.Art == Meldungsart.Endstand)
            .OrderByDescending(m => m.Vorgang.Zeitpunkt).ThenByDescending(m => m.Id).FirstOrDefaultAsync(abbruch);

    /// <param name="link">Feld-Link, über den gemeldet wurde; leer bei der Turnierleitung.</param>
    private async Task<(NaechsteSchritte Antwort, bool Geaendert)> EintragenAsync(Spiel spiel, int toreHeim, int toreGast, string? grund, Guid? link,
        Geraetesendung? sendung, CancellationToken abbruch)
    {
        var spielId = spiel.Id;
        PruefeTore(toreHeim, toreGast);
        var vorher = await RechnenAsync(spiel.TurnierId, link is null, abbruch);   // ohne Link hat die Turnierleitung eingetragen
        var s = ImPlan(vorher, spielId);
        if (!s.Besetzt)
        {
            throw new FachlicherFehler("NICHT_BESETZT", $"Spiel {s.Nummer} steht noch nicht fest: {s.HeimText} – {s.GastText}.");
        }

        if (spiel.Stufe == Spielstufe.Endrunde && toreHeim == toreGast)
        {
            throw new FachlicherFehler("KEIN_SIEGER", "Im K.o.-Spiel braucht es einen Sieger. Bitte das Ergebnis nach Verlängerung bzw. Elfmeterschießen eintragen.");
        }

        if (s.ToreHeim == toreHeim && s.ToreGast == toreGast)
        {
            if (s.Strittig && link is null)
            {
                await SpeichernAsync(Meldungsart.Endstand, "Ergebnis bestätigt", spielId, toreHeim, toreGast, null,
                    string.IsNullOrWhiteSpace(grund) ? $"Abweichende Meldung {s.AbweichendHeim}:{s.AbweichendGast} vom Feld geprüft" : grund, null, abbruch);
                return (NaechsteSchritte.Mit($"Spiel {s.Nummer} bleibt bei {toreHeim}:{toreGast}."), true);
            }

            return (NaechsteSchritte.Mit($"Spiel {s.Nummer} steht schon {toreHeim}:{toreGast}; nichts geändert."), false);
        }

        var korrektur = s.Gespielt;
        if (korrektur && string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", $"Spiel {s.Nummer} hat schon ein Ergebnis ({s.ToreHeim}:{s.ToreGast}). Für die Korrektur bitte einen Grund angeben.");
        }

        await SpeichernAsync(Meldungsart.Endstand, korrektur ? "Ergebnis korrigiert" : "Ergebnis eingetragen", spielId, toreHeim, toreGast, link,
            korrektur ? grund : null, sendung, abbruch, abpfiff: s.Laeuft);

        var meldung = korrektur
            ? $"Spiel {s.Nummer} korrigiert: {s.ToreHeim}:{s.ToreGast} → {toreHeim}:{toreGast}."
            : $"Spiel {s.Nummer}: {s.HeimText} – {s.GastText} {toreHeim}:{toreGast} eingetragen.";
        if (korrektur)
        {
            var nachher = await RechnenAsync(spiel.TurnierId, link is null, abbruch);
            var geaendert = nachher.Spiele.Where(n => vorher.Spiele.Concat(vorher.Entfallen).Single(v => v.Id == n.Id) is var v && (v.Heim != n.Heim || v.Gast != n.Gast)).ToList();
            if (geaendert.Count > 0)
            {
                meldung += $" Geänderte Paarungen: {string.Join(", ", geaendert.Select(g => $"Spiel {g.Nummer} ({g.HeimText} – {g.GastText})"))}.";
                if (geaendert.Any(g => g.Gespielt))
                {
                    meldung += " Achtung: Davon hat schon ein Spiel ein Ergebnis; bitte prüfen.";
                }
            }

            if (spiel.Stufe == Spielstufe.Gruppenphase && vorher.Phase is Turnierphase.Endrunde or Turnierphase.Beendet)
            {
                meldung += " Die Endrunde war schon bestätigt; ihre Paarungen bleiben, die Gruppentabelle ändert sich.";
            }
        }

        return (NaechsteSchritte.Mit(meldung), true);
    }

    // ---------- Losentscheid ----------

    /// <summary>Losentscheid ist möglich, wenn eine Gruppe fertig gespielt ist und nach allen Kriterien Gleichstand bleibt.</summary>
    public async Task<Freigabe> DarfLosentscheidAsync(Guid turnierId, string gruppe, CancellationToken abbruch = default)
    {
        var leiten = await DarfLeitenAsync(turnierId, abbruch);
        if (!leiten.Erlaubt)
        {
            return leiten;
        }

        var a = await RechnenAsync(turnierId, true, abbruch);
        if (a.Phase != Turnierphase.Gruppenphase || !a.Tabellen.TryGetValue(gruppe, out var zeilen))
        {
            return Freigabe.Nein("PHASE", "Losentscheide gibt es nur in der laufenden Gruppenphase.");
        }

        var offen = a.Spiele.Count(s => s.Stufe == Spielstufe.Gruppenphase && s.Gruppe == gruppe && !s.Gespielt);
        if (offen > 0)
        {
            return Freigabe.Nein("GRUPPE_OFFEN", $"In Gruppe {gruppe} fehlen noch {offen} Ergebnisse; gelost wird erst, wenn alle Spiele gespielt sind.");
        }

        return Tabelle.Gleichstaende(zeilen).Count == 0
            ? Freigabe.Nein("KEIN_GLEICHSTAND", $"In Gruppe {gruppe} sind alle Plätze nach den Regeln entschieden.")
            : Freigabe.Ja;
    }

    /// <summary>
    /// Lost alle Gleichstände einer Gruppe aus (FA-806). Ohne Startwert zieht das System einen; er steht mit der gezogenen Reihenfolge im
    /// Protokoll und macht das Los nachprüfbar.
    /// </summary>
    public async Task<NaechsteSchritte> LosentscheidAsync(Guid turnierId, string gruppe, int? startwert = null, CancellationToken abbruch = default)
    {
        (await DarfLosentscheidAsync(turnierId, gruppe, abbruch)).Sicherstellen();
        var a = await RechnenAsync(turnierId, true, abbruch);
        var wert = startwert ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, 1_000_000);
        var texte = new List<string>();
        var vorgang = db.NeuerVorgang($"Losentscheid Gruppe {gruppe}", ausfuehrung, zeit);
        foreach (var gleich in Tabelle.Gleichstaende(a.Tabellen[gruppe]))
        {
            var platz = a.Tabellen[gruppe].First(z => z.Teilnehmer == gleich[0]).Platz;
            var reihenfolge = Losziehung.Ziehen(gleich, wert);
            var los = new Losprotokoll { TurnierId = turnierId, Zweck = Loszweck.Gleichstand, Gruppe = gruppe, Startwert = wert, Verfahren = Gleichstandsverfahren };
            los.Durch(vorgang);
            db.Add(los);
            db.AddRange(reihenfolge.Select((m, i) => new Losentscheidplatz { LosprotokollId = los.Id, TurniermannschaftId = m, Rang = i + 1 }));
            texte.Add(string.Join(", ", reihenfolge.Select((m, i) => $"{platz + i}. {a.Mannschaftsname(m)}")));
        }

        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Gruppe {gruppe} per Los entschieden (Startwert {wert}): {string.Join("; ", texte)}.");
    }

    // ---------- Endrunde ----------

    public async Task<Freigabe> DarfEndrundeBestaetigenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var leiten = await DarfLeitenAsync(turnierId, abbruch);
        if (!leiten.Erlaubt)
        {
            return leiten;
        }

        var a = await RechnenAsync(turnierId, true, abbruch);
        if (a.Phase != Turnierphase.Gruppenphase)
        {
            return Freigabe.Nein("PHASE", a.Phase == Turnierphase.Planung ? "Zuerst auslosen." : "Die Endrunde ist schon bestätigt.");
        }

        var offen = a.Spiele.Count(s => s.Stufe == Spielstufe.Gruppenphase && !s.Gespielt);
        if (offen > 0)
        {
            return Freigabe.Nein("GRUPPENPHASE_OFFEN", $"Es fehlen noch {offen} Ergebnisse der Gruppenphase.");
        }

        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        foreach (var (gruppe, zeilen) in a.Tabellen)
        {
            if (zeilen.Where(z => z.Platz <= t.WeiterJeGruppe).Any(z => z.Gleichstand))
            {
                return Freigabe.Nein("GLEICHSTAND", $"In Gruppe {gruppe} ist ein Platz für die Endrunde punktgleich und nach den Regeln nicht entschieden. Bitte per Losentscheid klären.");
            }
        }

        return Freigabe.Ja;
    }

    /// <summary>
    /// Bestätigt den Übergang in die Endrunde (UC-806): Gruppenplätze kommen über Kreuz in die erste K.o.-Runde, die weiteren Runden
    /// verweisen auf ihre Vorspiele. Die Spiele schließen zeitlich an die Gruppenphase an.
    /// </summary>
    public async Task<NaechsteSchritte> EndrundeBestaetigenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await DarfEndrundeBestaetigenAsync(turnierId, abbruch)).Sicherstellen();
        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        var a = await RechnenAsync(turnierId, true, abbruch);
        var vorgang = db.NeuerVorgang("Endrunde bestätigt", ausfuehrung, zeit);
        var ko = Turnierplanung.Endrunde(a.Tabellen.Values.Select(z => (IReadOnlyList<Guid>)z.Select(x => x.Teilnehmer).ToList()).ToList(), t.SpielUmPlatzDrei);
        var gruppenspiele = a.Spiele.Concat(a.Entfallen).ToList();
        var letztes = gruppenspiele.Max(s => s.Beginn);
        var nummer = gruppenspiele.Max(s => s.Nummer);
        var takt = Takt(t);
        var neu = new List<Spiel>(ko.Count);
        var zeitpunkt = letztes;
        foreach (var runde in ko.GroupBy(k => k.Runde).OrderBy(g => g.Key))
        {
            var feld = 0;
            foreach (var k in runde)
            {
                if (feld % t.Felder == 0)
                {
                    zeitpunkt += takt;
                }

                feld++;
                neu.Add(new Spiel
                {
                    AngelegtDurchId = vorgang.Id, AngelegtDurch = vorgang,
                    TurnierId = turnierId, Nummer = ++nummer, Stufe = Spielstufe.Endrunde, Runde = k.Runde, Bezeichnung = k.Bezeichnung,
                    Feld = (feld - 1) % t.Felder + 1, Beginn = zeitpunkt,
                    HeimMannschaftId = k.Heim.Mannschaft, GastMannschaftId = k.Gast.Mannschaft,
                    HeimVorspielId = k.Heim.Vorspiel is { } hv ? neu[hv].Id : null, HeimVorspielSieger = k.Heim.Sieger,
                    GastVorspielId = k.Gast.Vorspiel is { } gv ? neu[gv].Id : null, GastVorspielSieger = k.Gast.Sieger,
                });
            }
        }

        db.AddRange(neu);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Endrunde bestätigt: {neu.Count} Spiele angesetzt, Beginn {Vereinszeit.Lokal(neu[0].Beginn):HH:mm} Uhr.",
            new Folgeschritt("Monitor öffnen", AdressenDienst.Monitorpfad(t.Monitorcode ?? ""), true));
    }

    /// <summary>Live-Seite einstellen (FA-908, FA-912): Takt der Datenpakete und ob Tabellen öffentlich sind, dazu Einzel- oder Mannschaftsturnier.</summary>
    public async Task<NaechsteSchritte> LiveEinstellenAsync(Guid turnierId, int taktSekunden, bool ranglisteOeffentlich, bool? einzelturnier = null,
        CancellationToken abbruch = default)
    {
        (await DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (taktSekunden is < Liveregeln.TaktMindestens or > Liveregeln.TaktHoechstens)
        {
            throw new FachlicherFehler("TAKT_UNGUELTIG", $"Bitte einen Takt von {Liveregeln.TaktMindestens} bis {Liveregeln.TaktHoechstens} Sekunden wählen.");
        }

        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        if (t.Einzelturnier && einzelturnier == false && await db.Q<Turniermannschaft>().AnyAsync(m => m.TurnierId == turnierId && m.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("EINZEL_HAT_MELDUNGEN", "Es sind schon Personen gemeldet. Ein Mannschaftsturnier würde alle Namen öffentlich zeigen.");
        }

        t.Einzelturnier = einzelturnier ?? t.Einzelturnier;
        (t.LiveTaktSekunden, t.RanglisteOeffentlich) = (taktSekunden, ranglisteOeffentlich);
        t.GeaendertVon(db.NeuerVorgang("Live-Seite eingestellt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit(ranglisteOeffentlich ? "Gespeichert. Tabellen sind öffentlich zu sehen." : "Gespeichert. Tabellen sieht jetzt nur die Turnierleitung.");
    }

    // ---------- Geräte ohne Konto ----------

    /// <summary>Gültiger Turnier-Link zum Code, sonst null.</summary>
    public async Task<Zugangslink?> GeraetAsync(string code, Zugangslinkart art, CancellationToken abbruch = default)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return null;
        }

        var hash = Zugangslink.Hash(code);
        return await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(g => g.CodeHash == hash && g.Art == art && g.BeendetDurchId == null, abbruch);
    }
}
