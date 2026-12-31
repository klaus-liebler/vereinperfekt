using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Versammlungen;

/// <summary>Meldet Änderungen an einer laufenden Versammlung an alle offenen Seiten (Check-in, Abstimmung, Ergebnis).</summary>
public sealed class Versammlungsereignisse : Aenderungsereignisse;

public sealed record Personenwahl(Guid PersonId, string Name);

public sealed record Anwesend(Guid TeilnahmeId, Guid PersonId, string Name, string? OhneStimmrecht, bool Online, string? VertretenDurch);

public sealed record Aufgabenzeit(Versammlungsaufgabe Aufgabe, Guid PersonId, string Name, DateTimeOffset Von, DateTimeOffset? Bis);

/// <param name="Listen">Listenwahl ist erlaubt.</param>
/// <param name="AnteilFrauen">Mindestens so viel Prozent der Sitze; 0 = keine Vorgabe.</param>
/// <param name="AnteilMaenner">Ebenso.</param>
public sealed record Wahlvorgaben(bool Listen, int AnteilFrauen, int AnteilMaenner);

/// <param name="Id">Punkt.</param>
/// <param name="Nummer">Laufende Nummer.</param>
/// <param name="Art">Art.</param>
/// <param name="Titel">Titel.</param>
/// <param name="Text">Erläuterung.</param>
/// <param name="Stand">Stand.</param>
/// <param name="Protokolltext">Nur für Leitung und Protokoll.</param>
/// <param name="ZuSpaet">Nicht rechtzeitig angekündigt, ein Beschluss ist anfechtbar.</param>
/// <param name="Abstimmungen">Abstimmungen und Wahlen.</param>
public sealed record Sitzungspunkt(Guid Id, int Nummer, Punktart Art, string Titel, string? Text, Punktstand Stand, string? Protokolltext, bool ZuSpaet, IReadOnlyList<Abstimmungsansicht> Abstimmungen);

/// <param name="Id">Versammlung.</param>
/// <param name="EinheitId">Wer tagt.</param>
/// <param name="Name">Name.</param>
/// <param name="Datum">Tag.</param>
/// <param name="Stand">Stand.</param>
/// <param name="Einlass">Der Einlass läuft oder lief.</param>
/// <param name="Einlasscode">Nur für die Leitung.</param>
/// <param name="OnlineMoeglich">Teilnahme über das Internet möglich.</param>
/// <param name="Onlinezugang">Adresse der Videokonferenz.</param>
/// <param name="Leitung">Versammlungsleitung.</param>
/// <param name="Protokoll">Protokollführung.</param>
/// <param name="Stimmberechtigte">Stimmberechtigte insgesamt.</param>
/// <param name="Stimmen">Anwesende und vertretene Stimmen.</param>
/// <param name="NoetigeStimmen">Nötig für die Beschlussfähigkeit.</param>
/// <param name="Vollmachten">So viele Vollmachten darf eine Person annehmen.</param>
/// <param name="Anwesende">Nur für die Leitung.</param>
/// <param name="Fehlende">Noch nicht angemeldete Mitglieder, nur für die Leitung.</param>
/// <param name="BinDa">Ich bin angemeldet.</param>
/// <param name="Punkte">Tagesordnung.</param>
/// <param name="Leiten">Darf leiten.</param>
/// <param name="EroeffnetAm">Beginn.</param>
/// <param name="GeschlossenAm">Ende.</param>
/// <param name="StimmenZuBeginn">Stimmen im Saal bei der Eröffnung.</param>
/// <param name="Aufgaben">Wer von wann bis wann geleitet oder Protokoll geführt hat.</param>
/// <param name="Wahl">Was die Satzung zu Wahlen vorgibt.</param>
public sealed record Sitzungsansicht(Guid Id, Guid EinheitId, string Name, DateOnly Datum, Versammlungsstand Stand, bool Einlass, string? Einlasscode, bool OnlineMoeglich, string? Onlinezugang, string? Leitung, string? Protokoll,
    int Stimmberechtigte, int Stimmen, int NoetigeStimmen, int Vollmachten, IReadOnlyList<Anwesend> Anwesende, IReadOnlyList<Personenwahl> Fehlende, bool BinDa, IReadOnlyList<Sitzungspunkt> Punkte, Freigabe Leiten,
    DateTimeOffset? EroeffnetAm, DateTimeOffset? GeschlossenAm, int StimmenZuBeginn, IReadOnlyList<Aufgabenzeit> Aufgaben, Wahlvorgaben Wahl)
{
    /// <summary>Wer gerade die Wahlen leitet; leer = die Versammlungsleitung.</summary>
    public Aufgabenzeit? Wahlleitung => Aufgaben.LastOrDefault(x => x is { Aufgabe: Versammlungsaufgabe.Wahlleitung, Bis: null });

    /// <summary>Wer gerade am Mikrofon ist: die Wahlleitung, sonst die Versammlungsleitung.</summary>
    public Aufgabenzeit? Amtierend => Wahlleitung ?? Aufgaben.LastOrDefault(x => x is { Aufgabe: Versammlungsaufgabe.Leitung, Bis: null });

    public bool Beschlussfaehig => Stimmen >= NoetigeStimmen;

    public Abstimmungsansicht? OffeneAbstimmung => Punkte.SelectMany(p => p.Abstimmungen).FirstOrDefault(a => a.Offen);
}

/// <summary>Versammlung durchführen: Check-in, Beschlussfähigkeit, Tagesordnung, Abstimmungen und Wahlen (UC-1203 bis UC-1205).</summary>
public sealed partial class SitzungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Versammlungsereignisse ereignisse, Wahlurne wahlurne)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private sealed record Geladen(Versammlung V, Veranstaltung Rahmen, Freigabe Leiten, List<Versammlungsfunktion> Aufgaben)
    {
        public DateOnly Tag => Rahmen.Tag(V);

        public string Name => V.Bezeichnung ?? Rahmen.Name;

        public Guid? Person(Versammlungsaufgabe a) => Aufgaben.LastOrDefault(f => f.Aufgabe == a && !f.Beendet)?.PersonId;
    }

    /// <summary>Anwesenheit samt Stimmrecht am Tag der Versammlung.</summary>
    private sealed record Saal(Dictionary<Guid, Teilnahmeberechtigt> Mitglieder, List<Versammlungsteilnahme> Teilnahmen, Satzungsregeln Regeln)
    {
        public int Stimmberechtigte => Mitglieder.Values.Count(m => m.Stimmrecht);

        public bool Stimmrecht(Guid person) => Mitglieder.GetValueOrDefault(person) is { Stimmrecht: true };

        /// <summary>Anwesende und vertretene Stimmen zu einem Zeitpunkt; ohne Zeitpunkt jetzt.</summary>
        /// <param name="am">Zeitpunkt.</param>
        /// <param name="ohne">Wer wegen § 34 BGB nicht mitstimmt, auch nicht für andere.</param>
        public int Stimmen(DateTimeOffset? am = null, IReadOnlyCollection<Guid>? ohne = null) => Teilnahmen.Where(t => Stimmrecht(t.PersonId) && (ohne is null || Stimmt(t, ohne))
            && (am is { } z ? t.AngelegtDurch.Zeitpunkt <= z && (t.BeendetDurch is null || t.BeendetDurch.Zeitpunkt > z) : t.BeendetDurchId is null)).Select(t => t.PersonId).Distinct().Count();

        public static bool Stimmt(Versammlungsteilnahme t, IReadOnlyCollection<Guid> ohne) => !ohne.Contains(t.PersonId) && !(t.BevollmaechtigtePersonId is { } b && ohne.Contains(b));
    }

    // ---- Ansicht ----

    public async Task<Sitzungsansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var g = await LadenAsync(id, abbruch, nurLesen: true);
        var ich = ausfuehrung.PersonId!.Value;
        var saal = await SaalAsync(g, abbruch, nurLesen: true);
        var leiten = g.Leiten.Erlaubt;
        var da = saal.Teilnahmen.Where(t => t.BeendetDurchId is null).ToList();
        var punkte = await db.Q<Tagesordnungspunkt>().AsNoTracking().Include(p => p.AngelegtDurch).Where(p => p.VersammlungId == id && p.BeendetDurchId == null).OrderBy(p => p.Reihenfolge).ToListAsync(abbruch);
        var abstimmungen = await AbstimmungenAsync(punkte.Select(p => p.Id).ToList(), g, saal, da, ich, abbruch);
        var letzter = saal.Regeln.LetzterEinladungstag(g.Tag);
        var einladungen = await db.Q<Versammlungseinladung>().Where(e => e.VersammlungId == id).Select(e => e.Vorgang.Zeitpunkt).ToListAsync(abbruch);
        var personen = saal.Mitglieder.Keys.Concat(da.Select(t => t.PersonId)).Concat(g.Aufgaben.Select(f => f.PersonId)).Distinct().ToList();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch);
        string Name(Guid p) => namen.GetValueOrDefault(p, "?");
        return new(id, g.Rahmen.EinheitId, g.Name, g.Tag, VersammlungsDienst.Stand(g.V, einladungen.Count > 0), g.V.EinlassDurchId is not null, leiten && g.V.GeschlossenDurchId is null ? g.V.Einlasscode : null,
            g.V.Form != Versammlungsform.Praesenz, g.V.Onlinezugang,
            g.Person(Versammlungsaufgabe.Leitung) is { } l ? Name(l) : null, g.Person(Versammlungsaufgabe.Protokoll) is { } s ? Name(s) : null, saal.Stimmberechtigte, saal.Stimmen(), saal.Regeln.NoetigeStimmen(saal.Stimmberechtigte),
            saal.Regeln[Satzungsregelart.Vollmachten].Wert,
            !leiten ? [] : da.Select(t => new Anwesend(t.Id, t.PersonId, Name(t.PersonId), saal.Mitglieder.GetValueOrDefault(t.PersonId) is { } m ? m.Hindernis : "kein Mitglied", t.Online, t.BevollmaechtigtePersonId is { } b ? Name(b) : null))
                .OrderBy(a => a.Name, StringComparer.CurrentCulture).ToList(),
            !leiten ? [] : saal.Mitglieder.Keys.Where(m => da.All(t => t.PersonId != m)).Select(m => new Personenwahl(m, Name(m))).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList(),
            da.Any(t => t.PersonId == ich && t.BevollmaechtigtePersonId is null),
            punkte.Select((p, i) => new Sitzungspunkt(p.Id, i + 1, p.Art, p.Titel, p.Text, p.Stand, leiten ? p.Protokolltext : null,
                !einladungen.Any(e => e >= p.AngelegtDurch.Zeitpunkt && DateOnly.FromDateTime(Vereinszeit.Lokal(e)) <= letzter), abstimmungen[p.Id].ToList())).ToList(), g.Leiten,
            g.V.EroeffnetDurch?.Zeitpunkt, g.V.GeschlossenDurch?.Zeitpunkt, g.V.EroeffnetDurch is { } beginn ? saal.Stimmen(beginn.Zeitpunkt) : 0,
            g.Aufgaben.Select(f => new Aufgabenzeit(f.Aufgabe, f.PersonId, Name(f.PersonId), f.AngelegtDurch.Zeitpunkt, f.BeendetDurch?.Zeitpunkt)).ToList(),
            new(saal.Regeln.Ja(Satzungsregelart.Listenwahl), saal.Regeln[Satzungsregelart.MindestanteilFrauen].Wert, saal.Regeln[Satzungsregelart.MindestanteilMaenner].Wert));
    }

    // ---- Einlass und Anwesenheit ----

    /// <summary>Öffnet den Einlass am Tag der Versammlung; der Code hängt im Raum als QR-Code aus.</summary>
    public async Task<NaechsteSchritte> EinlassOeffnenAsync(Guid id, CancellationToken abbruch = default)
    {
        var g = await ZumLeitenAsync(id, abbruch);
        if (g.Tag != Heute)
        {
            throw new FachlicherFehler("NICHT_HEUTE", $"Der Einlass öffnet am Tag der Versammlung, dem {g.Tag:dd.MM.yyyy}.");
        }

        if (!await db.Q<Versammlungseinladung>().AnyAsync(e => e.VersammlungId == id, abbruch))
        {
            throw new FachlicherFehler("NICHT_EINGELADEN", "Zu dieser Versammlung ist noch niemand eingeladen.", abhilfe: new("Einladen", $"versammlungen/{id}"));
        }

        if (g.V.EinlassDurchId is null)
        {
            var vorgang = db.NeuerVorgang("Einlass zur Versammlung geöffnet", ausfuehrung, zeit);
            (g.V.Einlasscode, g.V.EinlassDurch, g.V.EinlassDurchId) = (Turniercodes.Neu(8), vorgang, vorgang.Id);
        }

        return await FertigAsync(id, "Der Einlass ist offen. Mitglieder scannen den QR-Code oder melden sich bei der Leitung.", abbruch);
    }

    /// <summary>Check-in am eigenen Handy (UC-1203): vor Ort mit dem Code aus dem Raum, online ohne.</summary>
    public async Task<NaechsteSchritte> AnmeldenAsync(Guid id, string? code, bool online, CancellationToken abbruch = default)
    {
        var g = await LadenAsync(id, abbruch);
        EinlassPruefen(g.V);
        if (online ? g.V.Form == Versammlungsform.Praesenz : !string.Equals(code?.Trim(), g.V.Einlasscode, StringComparison.OrdinalIgnoreCase) && g.V.Form != Versammlungsform.Virtuell)
        {
            throw new FachlicherFehler("CODE_FALSCH", online ? "Diese Versammlung findet nur vor Ort statt." : "Der Code stimmt nicht. Er steht am Eingang und auf der Leinwand.", "Versammlungsleitung meldet Sie auch an");
        }

        await EintragenAsync(g, ausfuehrung.PersonId!.Value, null, online || g.V.Form == Versammlungsform.Virtuell, abbruch);
        return await FertigAsync(id, "Sie sind angemeldet. Abstimmungen erscheinen hier von selbst.", abbruch);
    }

    /// <summary>Anmeldung durch die Leitung, auch mit Vollmacht, wenn die Satzung sie erlaubt.</summary>
    public async Task<NaechsteSchritte> EintragenAsync(Guid id, Guid personId, Guid? bevollmaechtigt, bool online, CancellationToken abbruch = default)
    {
        var g = await ZumLeitenAsync(id, abbruch);
        EinlassPruefen(g.V);
        if (online && g.V.Form == Versammlungsform.Praesenz)
        {
            throw new FachlicherFehler("FORM_PASST_NICHT", "Diese Versammlung findet nur vor Ort statt.");
        }

        await EintragenAsync(g, personId, bevollmaechtigt, online, abbruch);
        return await FertigAsync(id, bevollmaechtigt is null ? "Angemeldet." : "Die Vollmacht ist eingetragen.", abbruch);
    }

    /// <summary>Jemand geht; Vollmachten, die diese Person angenommen hat, enden mit.</summary>
    public async Task<NaechsteSchritte> GegangenAsync(Guid id, Guid teilnahmeId, CancellationToken abbruch = default)
    {
        var g = await ZumLeitenAsync(id, abbruch);
        EinlassPruefen(g.V);
        var t = await db.Q<Versammlungsteilnahme>().FirstOrDefaultAsync(x => x.Id == teilnahmeId && x.VersammlungId == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Anmeldung gibt es nicht mehr.");
        var vorgang = db.NeuerVorgang("Versammlung verlassen", ausfuehrung, zeit);
        t.BeendetVon(vorgang);
        if (t.BevollmaechtigtePersonId is null)
        {
            foreach (var v in await db.Q<Versammlungsteilnahme>().Where(x => x.VersammlungId == id && x.BevollmaechtigtePersonId == t.PersonId && x.BeendetDurchId == null).ToListAsync(abbruch))
            {
                v.BeendetVon(vorgang);
            }
        }

        return await FertigAsync(id, "Abgemeldet.", abbruch);
    }

    private async Task EintragenAsync(Geladen g, Guid person, Guid? bevollmaechtigt, bool online, CancellationToken abbruch)
    {
        var saal = await SaalAsync(g, abbruch);
        if (!saal.Mitglieder.ContainsKey(person))
        {
            throw new FachlicherFehler("KEIN_MITGLIED", "Anmelden können sich nur Mitglieder, die zu dieser Versammlung gehören. Gäste stehen nur im Protokoll.");
        }

        var da = saal.Teilnahmen.Where(t => t.BeendetDurchId is null).ToList();
        var bisher = da.FirstOrDefault(t => t.PersonId == person);
        if (bisher is not null && (bisher.BevollmaechtigtePersonId is null || bevollmaechtigt is not null))
        {
            throw new FachlicherFehler("SCHON_DA", "Diese Person ist schon angemeldet.");
        }

        if (bevollmaechtigt is { } b)
        {
            var hoechstens = saal.Regeln[Satzungsregelart.Vollmachten].Wert;
            if (hoechstens == 0)
            {
                throw new FachlicherFehler("KEINE_VOLLMACHT", "Vollmachten braucht eine Regel in der Satzung.", "Vorstand trägt die Regel ein", new("Regeln aus der Satzung", "verwaltung/satzungsregeln"));
            }

            if (!saal.Stimmrecht(person) || b == person || !da.Any(t => t.PersonId == b && t.BevollmaechtigtePersonId is null) || da.Count(t => t.BevollmaechtigtePersonId == b) >= hoechstens)
            {
                throw new FachlicherFehler("VOLLMACHT_UNGUELTIG", $"Eine Vollmacht geben nur Stimmberechtigte, und zwar an eine Person, die da ist und noch keine {hoechstens} Vollmachten hat.");
            }
        }

        var vorgang = db.NeuerVorgang(bevollmaechtigt is null ? "Zur Versammlung angemeldet" : "Vollmacht eingetragen", ausfuehrung, zeit);
        if (bisher is not null)
        {
            // Wer selbst kommt, stimmt selbst; erst beenden, dann neu anlegen (eindeutiger Index)
            bisher.BeendetVon(vorgang);
            await db.SaveChangesAsync(abbruch);
        }

        var neu = new Versammlungsteilnahme { VersammlungId = g.V.Id, PersonId = person, BevollmaechtigtePersonId = bevollmaechtigt, Online = online && bevollmaechtigt is null };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
    }

    private static void EinlassPruefen(Versammlung v)
    {
        if (v.EinlassDurchId is null || v.GeschlossenDurchId is not null)
        {
            throw new FachlicherFehler("KEIN_EINLASS", v.EinlassDurchId is null ? "Der Einlass ist noch nicht offen." : "Die Versammlung ist zu Ende.", "Versammlungsleitung");
        }
    }

    // ---- Ablauf ----

    public async Task<NaechsteSchritte> EroeffnenAsync(Guid id, Guid leitung, Guid protokoll, CancellationToken abbruch = default)
    {
        var g = await ZumLeitenAsync(id, abbruch);
        EinlassPruefen(g.V);
        var saal = await SaalAsync(g, abbruch);
        if (g.V.EroeffnetDurchId is not null)
        {
            throw new FachlicherFehler("SCHON_EROEFFNET", "Die Versammlung ist schon eröffnet.");
        }

        if (!saal.Mitglieder.ContainsKey(leitung) || !saal.Mitglieder.ContainsKey(protokoll))
        {
            throw new FachlicherFehler("LEITUNG_FEHLT", "Bitte angeben, wer die Versammlung leitet und wer das Protokoll führt.");
        }

        var vorgang = db.NeuerVorgang("Versammlung eröffnet", ausfuehrung, zeit);
        (g.V.EroeffnetDurch, g.V.EroeffnetDurchId) = (vorgang, vorgang.Id);
        Uebertragen(id, Versammlungsaufgabe.Leitung, leitung, vorgang);
        Uebertragen(id, Versammlungsaufgabe.Protokoll, protokoll, vorgang);
        var noetig = saal.Regeln.NoetigeStimmen(saal.Stimmberechtigte);
        return await FertigAsync(id, saal.Stimmen() >= noetig ? "Die Versammlung ist eröffnet und beschlussfähig."
            : $"Die Versammlung ist eröffnet, aber noch nicht beschlussfähig: {saal.Stimmen()} von {noetig} nötigen Stimmen.", abbruch);
    }

    private void Uebertragen(Guid versammlung, Versammlungsaufgabe aufgabe, Guid person, Vorgang vorgang)
    {
        var neu = new Versammlungsfunktion { VersammlungId = versammlung, Aufgabe = aufgabe, PersonId = person };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
    }

    /// <summary>
    /// Leitung oder Protokoll während der Versammlung abgeben, oder eine Wahlleitung einsetzen, z. B. weil sich die Versammlungsleitung selbst bewirbt. Wer eine Aufgabe hat, darf
    /// die Versammlung im Programm führen; mit dem Abgeben endet das, außer für Vorstand und Geschäftsführung.
    /// </summary>
    /// <param name="id">Versammlung.</param>
    /// <param name="aufgabe">Aufgabe.</param>
    /// <param name="person">Neue Person; leer nur bei der Wahlleitung: Die Versammlungsleitung übernimmt wieder.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> AufgabeUebertragenAsync(Guid id, Versammlungsaufgabe aufgabe, Guid? person, CancellationToken abbruch = default)
    {
        var g = await LaufendAsync(id, abbruch);
        if (!Enum.IsDefined(aufgabe) || (person is null && aufgabe != Versammlungsaufgabe.Wahlleitung) || (person is { } p && !(await SaalAsync(g, abbruch)).Mitglieder.ContainsKey(p)))
        {
            throw new FachlicherFehler("PERSON_FEHLT", "Bitte ein Mitglied auswählen, das diese Aufgabe übernimmt.");
        }

        var bisher = g.Aufgaben.LastOrDefault(f => f.Aufgabe == aufgabe && !f.Beendet);
        if (bisher?.PersonId == person)
        {
            throw new FachlicherFehler("SCHON_SO", person is null ? "Es gibt gerade keine Wahlleitung." : "Diese Person hat die Aufgabe schon.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var vorgang = db.NeuerVorgang($"{Anzeige.Text(aufgabe)} {(person is null ? "beendet" : "übertragen")}", ausfuehrung, zeit);
        if (bisher is not null)
        {
            bisher.BeendetVon(vorgang);
            await db.SaveChangesAsync(abbruch);   // erst beenden, dann neu anlegen (eindeutiger Index)
        }

        if (person is { } neu)
        {
            Uebertragen(id, aufgabe, neu, vorgang);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(id);
        return NaechsteSchritte.Mit(person is null ? "Die Versammlungsleitung übernimmt wieder." : "Übertragen. Der Wechsel steht mit Uhrzeit im Protokoll.");
    }

    /// <summary>Dringlicher Punkt während der Versammlung; er gilt als nicht rechtzeitig angekündigt.</summary>
    public async Task<NaechsteSchritte> PunktErgaenzenAsync(Guid id, Punktart art, string titel, CancellationToken abbruch = default)
    {
        await LaufendAsync(id, abbruch);
        if (art == Punktart.Satzungsaenderung || !Enum.IsDefined(art))
        {
            throw new FachlicherFehler("NICHT_ANGEKUENDIGT", "Die Satzung lässt sich nur ändern, wenn die Änderung in der Einladung stand.");
        }

        await VersammlungsDienst.EinreihenAsync(db, new() { VersammlungId = id, Art = art, Titel = VersammlungsDienst.Kurz(titel, "Bitte einen Titel für den Punkt angeben") },
            db.NeuerVorgang("Tagesordnung in der Versammlung ergänzt", ausfuehrung, zeit), abbruch);
        return await FertigAsync(id, "Der Punkt steht auf der Tagesordnung. Beschlüsse dazu sind anfechtbar, weil er nicht in der Einladung stand.", abbruch);
    }

    /// <summary>Mitschrift und Stand eines Punktes (UC-1206); den Text auch noch nach dem Ende.</summary>
    public async Task<NaechsteSchritte> PunktFuehrenAsync(Guid punktId, Punktstand stand, string? protokolltext, CancellationToken abbruch = default)
    {
        var p = await db.Q<Tagesordnungspunkt>().FirstOrDefaultAsync(x => x.Id == punktId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Punkt gibt es nicht.");
        var g = await ZumLeitenAsync(p.VersammlungId, abbruch);
        if (g.V.EroeffnetDurchId is null || (g.V.GeschlossenDurchId is not null && stand != p.Stand))
        {
            throw new FachlicherFehler("LAEUFT_NICHT", g.V.EroeffnetDurchId is null ? "Die Versammlung ist noch nicht eröffnet." : "Nach dem Ende lässt sich nur noch der Text des Protokolls ergänzen.");
        }

        if (!Enum.IsDefined(stand) || protokolltext?.Length > 20_000)
        {
            throw new FachlicherFehler("TEXT_ZU_LANG", "Die Mitschrift zu einem Punkt darf höchstens 20.000 Zeichen haben.");
        }

        if (stand == Punktstand.Vertagt && await db.Q<Abstimmung>().AnyAsync(a => a.TagesordnungspunktId == punktId && a.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_ABGESTIMMT", "Zu diesem Punkt gibt es schon eine Abstimmung, er lässt sich nicht mehr vertagen.");
        }

        (p.Stand, p.Protokolltext) = (stand, VersammlungsDienst.Leer(protokolltext));
        p.GeaendertVon(db.NeuerVorgang("Protokoll mitgeschrieben", ausfuehrung, zeit));
        return await FertigAsync(p.VersammlungId, stand == Punktstand.Vertagt ? "Vertagt: Der Punkt kommt auf die nächste Tagesordnung." : "Gespeichert.", abbruch);
    }

    /// <param name="id">Versammlung.</param>
    /// <param name="offeneVertagen">Noch offene Punkte auf die nächste Versammlung verschieben.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> SchliessenAsync(Guid id, bool offeneVertagen, CancellationToken abbruch = default)
    {
        var g = await LaufendAsync(id, abbruch);
        var punkte = await VersammlungsDienst.PunkteAsync(db, id, abbruch);
        var ids = punkte.Select(p => p.Id).ToList();
        if (await db.Q<Abstimmung>().AnyAsync(a => ids.Contains(a.TagesordnungspunktId) && a.BeendetDurchId == null && a.GeschlossenDurchId == null, abbruch))
        {
            throw new FachlicherFehler("ABSTIMMUNG_LAEUFT", "Bitte zuerst die laufende Abstimmung beenden.");
        }

        var abgestimmt = await db.Q<Abstimmung>().Where(a => ids.Contains(a.TagesordnungspunktId) && a.BeendetDurchId == null).Select(a => a.TagesordnungspunktId).Distinct().ToListAsync(abbruch);
        var offen = punkte.Where(p => p.Stand == Punktstand.Offen).ToList();
        bool Behandelt(Tagesordnungspunkt p) => p.Art is Punktart.Formalie or Punktart.Verschiedenes || abgestimmt.Contains(p.Id);   // gehören zu jeder Versammlung, nie vertagen
        if (offen.Any(p => !Behandelt(p)) && !offeneVertagen)
        {
            throw new FachlicherFehler("OFFENE_PUNKTE", $"Noch offen: {string.Join(", ", offen.Where(p => !Behandelt(p)).Select(p => $"„{p.Titel}“"))}. Bitte als behandelt eintragen oder vertagen.");
        }

        var vorgang = db.NeuerVorgang("Versammlung geschlossen", ausfuehrung, zeit);
        foreach (var p in offen)
        {
            p.Stand = Behandelt(p) ? Punktstand.Behandelt : Punktstand.Vertagt;
            p.GeaendertVon(vorgang);
        }

        g.Aufgaben.LastOrDefault(f => f.Aufgabe == Versammlungsaufgabe.Wahlleitung && !f.Beendet)?.BeendetVon(vorgang);
        (g.V.GeschlossenDurch, g.V.GeschlossenDurchId) = (vorgang, vorgang.Id);
        return await FertigAsync(id, "Die Versammlung ist geschlossen.", abbruch);
    }

    // ---- Hilfen ----

    /// <summary>Lädt die Versammlung für jemanden, der sie sehen darf; leiten dürfen auch die eingetragene Leitung und das Protokoll.</summary>
    private async Task<Geladen> LadenAsync(Guid id, CancellationToken abbruch, bool nurLesen = false)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        var v = await db.Q<Versammlung>().AsTracking(nurLesen ? QueryTrackingBehavior.NoTracking : QueryTrackingBehavior.TrackAll).Include(x => x.EroeffnetDurch).Include(x => x.GeschlossenDurch).FirstOrDefaultAsync(x => x.Id == id, abbruch)
                ?? throw new FachlicherFehler("VERSAMMLUNG_UNBEKANNT", "Diese Versammlung gibt es nicht.", abhilfe: new("Versammlungen", "veranstaltungen?t.enthaelt=Versammlung"));
        var r = await db.Q<Veranstaltung>().AsNoTracking().SingleAsync(x => x.Id == v.VeranstaltungId, abbruch);
        var leiten = await Versammlungsrechte.SehenAsync(db, ausfuehrung, Heute, id, r.EinheitId, abbruch);
        var aufgaben = await db.Q<Versammlungsfunktion>().AsTracking(nurLesen ? QueryTrackingBehavior.NoTracking : QueryTrackingBehavior.TrackAll).Include(f => f.AngelegtDurch).Include(f => f.BeendetDurch)
            .Where(f => f.VersammlungId == id).OrderBy(f => f.Id).ToListAsync(abbruch);
        aufgaben = aufgaben.GroupBy(f => f.AngelegtDurchId).SelectMany(g => g.OrderBy(f => f.Aufgabe)).ToList();   // gleichzeitig vergebene: erst die Leitung
        return v.Beendet ? throw new FachlicherFehler("ABGESAGT", "Die Versammlung ist abgesagt.")
            : new(v, r, aufgaben.Any(f => f.PersonId == ich && !f.Beendet) ? Freigabe.Ja : leiten, aufgaben);
    }

    private async Task<Geladen> ZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var g = await LadenAsync(id, abbruch);
        g.Leiten.Sicherstellen();
        return g;
    }

    private async Task<Geladen> LaufendAsync(Guid id, CancellationToken abbruch)
    {
        var g = await ZumLeitenAsync(id, abbruch);
        return g.V.EroeffnetDurchId is null || g.V.GeschlossenDurchId is not null
            ? throw new FachlicherFehler("LAEUFT_NICHT", g.V.EroeffnetDurchId is null ? "Die Versammlung ist noch nicht eröffnet." : "Die Versammlung ist geschlossen.")
            : g;
    }

    private async Task<Saal> SaalAsync(Geladen g, CancellationToken abbruch, bool nurLesen = false) =>
        new((await Versammlungsrechte.MitgliederAsync(db, g.Rahmen.EinheitId, g.Tag, abbruch)).ToDictionary(m => m.PersonId),
            await db.Q<Versammlungsteilnahme>().AsTracking(nurLesen ? QueryTrackingBehavior.NoTracking : QueryTrackingBehavior.TrackAll).Include(t => t.AngelegtDurch).Include(t => t.BeendetDurch).Where(t => t.VersammlungId == g.V.Id).ToListAsync(abbruch),
            await Versammlungsrechte.RegelnAsync(db, g.Rahmen.EinheitId, g.Tag, abbruch));

    private async Task<NaechsteSchritte> FertigAsync(Guid id, string meldung, CancellationToken abbruch)
    {
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(id);
        return NaechsteSchritte.Mit(meldung);
    }
}
