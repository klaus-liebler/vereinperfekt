using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Was „Heute“, Kalender und Terminseite gemeinsam über Rückmeldungen wissen müssen.</summary>
internal static class Rueckmeldungen
{
    /// <summary>Muss in der Gruppe an diesem Tag zugesagt werden? Sonst gelten alle als dabei, bis sie sich abmelden.</summary>
    public static async Task<Func<Guid, DateOnly, bool>> ZusagepflichtAsync(Datenbank db, IReadOnlyCollection<Guid> einheiten, CancellationToken abbruch)
    {
        var regeln = (await db.Q<Gruppeneinstellung>().AsNoTracking().Where(g => einheiten.Contains(g.EinheitId) && g.ErsetztDurchId == null).ToListAsync(abbruch))
            .ToLookup(g => g.EinheitId);
        return (einheit, tag) => regeln[einheit].Any(g => g.GiltAm(tag) && g.Zusagepflicht);
    }

    /// <summary>Die letzte Rückmeldung je Termin und Person.</summary>
    public static Task<Dictionary<(Guid GruppenterminId, Guid PersonId), Rueckmeldung>> LetzteAsync(Datenbank db, IReadOnlyCollection<Guid> termine, CancellationToken abbruch) => LetzteJeZielAsync(db, termine, abbruch);

    /// <summary>
    /// Die letzte Rückmeldung je Ziel (alles außer Festen) und Person. Hat die Gruppe zu demselben Ziel noch einmal eingeladen, z. B. nach einer Verlegung, gelten ältere Antworten ihrer Mitglieder nicht mehr,
    /// außer aus einer Vorabanfrage wurde ein fester Termin.
    /// </summary>
    public static async Task<Dictionary<(Guid Ziel, Guid PersonId), Rueckmeldung>> LetzteJeZielAsync(Datenbank db, IReadOnlyCollection<Guid> ziele, CancellationToken abbruch)
    {
        var letzte = (await db.Q<Rueckmeldung>().AsNoTracking().Include(r => r.Vorgang).Zu(ziele).ToListAsync(abbruch))
            .GroupBy(r => (Ziel: r.ZielId(), r.PersonId)).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Vorgang.Zeitpunkt).ThenBy(r => r.Id).Last());
        if (letzte.Count == 0)
        {
            return letzte;
        }

        var neuGefragt = (await db.Q<Einladung>().AsNoTracking().Include(e => e.Vorgang).Zu(ziele).Where(e => e.EinheitId != null).ToListAsync(abbruch))
            .GroupBy(e => (Ziel: e.ZielId(), Einheit: e.EinheitId!.Value)).Select(g => (g.Key.Ziel, g.Key.Einheit, Seit: g.OrderBy(e => e.Vorgang.Zeitpunkt).ThenBy(e => e.Id).Skip(1).LastOrDefault(e => !e.AntwortenGelten)?.Vorgang.Zeitpunkt))
            .Where(g => g.Seit is not null).ToList();
        foreach (var (ziel, einheit, seit) in neuGefragt)
        {
            var alt = letzte.Where(l => l.Key.Ziel == ziel && l.Value.Vorgang.Zeitpunkt < seit).Select(l => l.Key.PersonId).ToList();
            foreach (var person in await db.Q<Mitgliedschaft>().Where(m => m.EinheitId == einheit && m.ErsetztDurchId == null && alt.Contains(m.PersonId)).Select(m => m.PersonId).Distinct().ToListAsync(abbruch))
            {
                letzte.Remove((ziel, person));
            }
        }

        return letzte;
    }

    public static bool Begonnen(Terminvorkommen v, TimeProvider zeit) => Vereinszeit.Lokal(zeit.GetUtcNow()) >= v.Datum.ToDateTime(v.Beginn);
}

/// <summary>Eigene, vertretene oder begleitete Person am Termin. <paramref name="Stand"/> ist die eingetragene Anwesenheit.</summary>
public sealed record Teilnahmeperson(Guid PersonId, string Name, bool Ich, Antwort? Antwort, string? Bemerkung, Anwesenheitsstand? Stand);

/// <param name="PersonId">Person.</param>
/// <param name="Name">Anzeigename.</param>
/// <param name="Rolle">Teilnehmend, Begleitung oder Leitung.</param>
/// <param name="Zusatz">Wen sie begleitet, oder „Vertretung“.</param>
/// <param name="Antwort">Letzte Rückmeldung vorab.</param>
/// <param name="Bemerkung">Hinweis aus der Rückmeldung.</param>
/// <param name="Gespeichert">Eingetragener Stand.</param>
/// <param name="Vorschlag">Vorbelegung, solange nichts eingetragen ist; leer = bitte selbst wählen.</param>
/// <param name="Minuten">Nur Leitung: eingetragene Minuten, sonst die Dauer des Termins.</param>
public sealed record Anwesenheitszeile(Guid PersonId, string Name, Anwesenheitsrolle Rolle, string? Zusatz, Antwort? Antwort, string? Bemerkung,
    Anwesenheitsstand? Gespeichert, Anwesenheitsstand? Vorschlag, int? Minuten);

/// <param name="Zusagepflicht">Ohne Antwort gilt niemand als dabei.</param>
/// <param name="Antworten">Ob Rückmeldungen jetzt möglich sind.</param>
/// <param name="Meine">Für wen die angemeldete Person antworten darf.</param>
/// <param name="Liste">Alle Personen; nur für die Leitung, sonst leer.</param>
/// <param name="Erfassen">Ob die Anwesenheit jetzt eingetragen werden kann.</param>
/// <param name="EinheitId">Gruppe.</param>
/// <param name="Mitnehmen">Ob die Liste für ohne Netz aufs Gerät darf (FA-729).</param>
/// <param name="Paket">Was dann aufs Gerät kommt; nur für die Leitung.</param>
public sealed record TeilnahmeAnsicht(bool Zusagepflicht, Freigabe Antworten, IReadOnlyList<Teilnahmeperson> Meine, IReadOnlyList<Anwesenheitszeile> Liste,
    Freigabe Erfassen, Guid EinheitId, Freigabe Mitnehmen, Anwesenheitspaket? Paket)
{
    public bool Erfasst => Liste.Any(z => z.Gespeichert is not null);

    private IEnumerable<Anwesenheitszeile> Gruppe => Liste.Where(z => z.Rolle == Anwesenheitsrolle.Teilnehmend);

    public int Dabei => Gruppe.Count(z => Zusagepflicht ? z.Antwort == Domain.Termine.Antwort.Zusage : z.Antwort != Domain.Termine.Antwort.Absage);

    public int Abgemeldet => Gruppe.Count(z => z.Antwort == Domain.Termine.Antwort.Absage);

    public int Offen => Zusagepflicht ? Gruppe.Count(z => z.Antwort is null) : 0;
}

/// <summary>Anwesenheitsliste eines Termins fürs Gerät, bis <paramref name="Bis"/> (FA-729).</summary>
public sealed record Anwesenheitspaket(Guid FuerPersonId, string Schluessel, string Titel, DateTime Beginn, DateTimeOffset Bis, IReadOnlyList<Mitnahmeperson> Personen);

public sealed record Mitnahmeperson(Guid Id, string Name, string? Zusatz, Anwesenheitsrolle Rolle, Anwesenheitsstand? Gespeichert, Anwesenheitsstand? Vorschlag, int? Minuten);

/// <param name="Bekannt">Was beim Mitnehmen schon eingetragen war; weicht der Stand auf dem Server davon ab, hat inzwischen jemand anderes eingetragen.</param>
public sealed record Nachtrag(Guid PersonId, Anwesenheitsstand? Stand, int? Minuten, Anwesenheitsstand? Bekannt);

public sealed record Anwesenheitseintrag(Guid PersonId, Anwesenheitsstand? Stand, int? Minuten = null);

/// <summary>Anwesenheit einer Person im Zeitraum. <paramref name="Da"/> bei Teilnehmenden ist die Zahl der besuchten Termine (Grundlage UC-311).</summary>
public sealed record Anwesenheitssumme(Guid PersonId, string Name, int Da, int Entschuldigt, int Fehlt, int Minuten)
{
    public int Prozent => (int)Math.Round(100.0 * Da / Math.Max(1, Da + Entschuldigt + Fehlt));
}

public sealed record Gruppenuebersicht(string Gruppe, string Bezeichnung, bool Zusagepflicht, DateOnly Von, DateOnly Bis, int Termine,
    IReadOnlyList<Anwesenheitssumme> Teilnehmende, IReadOnlyList<Anwesenheitssumme> Begleitung, IReadOnlyList<Anwesenheitssumme> Leitung,
    IReadOnlyList<(Terminschluessel Schluessel, DateOnly Datum, TimeOnly Beginn)> Offen);

/// <summary>
/// Rückmeldung und Anwesenheit bei Training und Proben (UC-703, FA-703, FA-707). Vorgabe: Alle sind dabei, bis sie sich abmelden; eine Gruppe
/// kann Zusagen verlangen. Listen und Quoten sieht nur die Leitung, alphabetisch und nie als Rangfolge.
/// </summary>
public sealed class AnwesenheitDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, AuswaertsDienst auswaerts, Postausgang postausgang)
{
    /// <summary>So lange erinnert das System an Termine ohne eingetragene Anwesenheit.</summary>
    public const int Nachtragstage = 28;

    /// <summary>Abmeldungen so kurz vor dem Beginn erfährt die Leitung als Mitteilung aufs Handy.</summary>
    public static readonly TimeSpan Kurzfristig = TimeSpan.FromHours(24);

    /// <summary>So lange vor und nach dem Termin darf die Liste auf dem Gerät liegen.</summary>
    public const int Mitnahmetage = 7;

    public const string InzwischenEingetragen = "INZWISCHEN_EINGETRAGEN";

    private const int MinutenHoechstens = 24 * 60;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private Task<Freigabe> DarfLeitenAsync(Guid einheit, CancellationToken abbruch) => Terminplanlader.DarfLeitenAsync(turniere, einheit, abbruch);

    private Task<Freigabe> DarfBetreuenAsync(Terminvorkommen v, CancellationToken abbruch) => Vertretungen.DarfBetreuenAsync(db, turniere, Angemeldet(), v, Heute, abbruch);

    // ---------- Rückmeldung ----------

    public async Task<TeilnahmeAnsicht> TeilnahmeAsync(Terminschluessel schluessel, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        var mitglieder = await MitgliederAsync(v, abbruch);
        var meine = (await auswaerts.AntwortendAsync(ich, abbruch)).Where(mitglieder.Contains).ToList();
        var leitend = (await DarfBetreuenAsync(v, abbruch)).Erlaubt;
        var pflicht = (await Rueckmeldungen.ZusagepflichtAsync(db, [v.EinheitId], abbruch))(v.EinheitId, v.Datum);
        var liste = await ListeAsync(v, mitglieder, pflicht, ich, abbruch);
        var jePerson = liste.ToDictionary(z => z.PersonId);
        var mitnehmen = leitend ? MitnehmenMoeglich(v, await FristAsync(abbruch)) : Freigabe.Nein("KEINE_GRUPPENLEITUNG", "Anwesenheit trägt die Leitung der Gruppe ein.");
        var paket = !mitnehmen.Erlaubt ? null : new Anwesenheitspaket(ich, schluessel.ToString(), $"{await GruppeAsync(v.EinheitId, abbruch)}, {v.Datum:dd.MM.yyyy}, {v.Beginn:HH:mm} Uhr", v.BeginntAm,
            Vereinszeit.Zeitpunkt((v.Datum > Heute ? v.Datum : Heute).AddDays(Mitnahmetage + 1).ToDateTime(TimeOnly.MinValue)),
            liste.ConvertAll(z => new Mitnahmeperson(z.PersonId, z.Name, z.Zusatz, z.Rolle, z.Gespeichert, z.Vorschlag, z.Minuten)));
        return new(pflicht, AntwortenMoeglich(v), meine.Select(p => jePerson[p]).Select(z => new Teilnahmeperson(z.PersonId, z.Name, z.PersonId == ich, z.Antwort, z.Bemerkung, z.Gespeichert))
                .OrderByDescending(p => p.Ich).ThenBy(p => p.Name, StringComparer.CurrentCulture).ToList(),
            leitend ? liste : [], leitend ? ErfassenMoeglich(v, await FristAsync(abbruch)) : Freigabe.Nein("KEINE_GRUPPENLEITUNG", "Anwesenheit trägt die Leitung der Gruppe ein."), v.EinheitId, mitnehmen, paket);
    }

    /// <summary>Ab- oder Zusage für eine Person; die letzte Antwort gilt. Vor dem Beginn, danach trägt die Leitung die Anwesenheit ein.</summary>
    public async Task<NaechsteSchritte> AntwortenAsync(Terminschluessel schluessel, Guid personId, Antwort antwort, string? bemerkung, CancellationToken abbruch = default, Guid? abwesenheit = null, Automatikauftrag? auftrag = null)
    {
        var ich = Automatikauftrag.Handelnd(ausfuehrung, auftrag);
        var text = string.IsNullOrWhiteSpace(bemerkung) ? null : bemerkung.Trim();
        if (!Enum.IsDefined(antwort) || text?.Length > 400)
        {
            throw new FachlicherFehler("ANTWORT_UNGUELTIG", "Bitte eine Antwort wählen und höchstens 400 Zeichen dazu schreiben.");
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        var vertreten = (await auswaerts.AntwortendAsync(ich, abbruch)).Contains(personId);
        if (!(await MitgliederAsync(v, abbruch)).Contains(personId) || (!vertreten && !(await DarfBetreuenAsync(v, abbruch)).Erlaubt))
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Ab- und zusagen können Eltern mit Befugnis „An- und Abmeldung“, Begleitpersonen, volljährige Mitglieder selbst, Kinder, denen die Eltern es überlassen, und die Leitung.");
        }

        AntwortenMoeglich(v).Sicherstellen();
        var letzte = v.Abweichung is { } a ? (await Rueckmeldungen.LetzteAsync(db, [a.Id], abbruch)).GetValueOrDefault((a.Id, personId)) : null;
        var name = (await NamenAsync([personId], v.Datum, abbruch)).GetValueOrDefault(personId, "?");
        if (letzte is null || letzte.Antwort != antwort || letzte.Bemerkung != text)
        {
            var vorgang = Automatikauftrag.Vorgang(db, "Rückmeldung zu einem Termin", ausfuehrung, auftrag, zeit);
            var termin = (await Terminplanlader.GruppenterminAsync(db, schluessel, vorgang, abbruch)).Termin;
            var r = new Rueckmeldung { GruppenterminId = termin.Id, PersonId = personId, Antwort = antwort, Bemerkung = text, AbwesenheitId = abwesenheit };
            r.Durch(vorgang);
            db.Add(r);
            if (antwort == Antwort.Absage && letzte?.Antwort != Antwort.Absage)
            {
                await AbsagefolgenAsync(v, termin.Id, personId, ich, abbruch);
            }

            if (letzte?.Antwort != antwort)
            {
                await Selbstantworten.WechselMeldenAsync(db, postausgang, zeit, letzte, personId, ich, antwort, $"{await GruppeAsync(v.EinheitId, abbruch)}, {v.Datum:dd.MM.yyyy}, {v.Beginn:HH:mm} Uhr", $"regeltermin/termin/{schluessel}", abbruch);
            }

            await db.SaveChangesAsync(abbruch);
        }

        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit($"{name} ist für {v.Datum:dd.MM.yyyy} {(antwort == Antwort.Absage ? "abgemeldet" : "dabei")}.",
            new Folgeschritt("Zum Termin", $"regeltermin/termin/{schluessel}"), new Folgeschritt("Nächste Termine", "/", true));
    }

    /// <summary>Was eine neue Absage auslöst, gleich auf welchem Weg sie kam: Zweitbesetzung fragen (FA-705), kurzfristig die Leitung benachrichtigen. Speichert nicht.</summary>
    internal async Task AbsagefolgenAsync(Terminvorkommen v, Guid terminId, Guid personId, Guid ich, CancellationToken abbruch)
    {
        await Probenplan.ZweitbesetzungHinweisenAsync(db, postausgang, zeit, v, terminId, personId, abbruch);
        if (v.BeginntAm - Vereinszeit.Lokal(zeit.GetUtcNow()) < Kurzfristig)
        {
            await KurzfristigMeldenAsync(v, ich, abbruch);
        }
    }

    /// <summary>Mitteilung an die Vertretung, sonst an die Leitung der Gruppe. Keine Mail und kein Name: Wer fehlt, steht am Termin.</summary>
    private async Task KurzfristigMeldenAsync(Terminvorkommen v, Guid ich, CancellationToken abbruch)
    {
        var an = await Vertretungen.AngenommenAsync(db, v.Abweichung?.Id, abbruch) is { } vertretung ? [vertretung]
            : await db.Gueltig<Funktion>(v.Datum).Where(f => f.EinheitId == v.EinheitId && f.Rolle == Rolle.Uebungsleitung).Select(f => f.PersonId).Distinct().ToListAsync(abbruch);
        an.Remove(ich);
        // Eigener Vorgang ohne Person: Der Vorgang der Rückmeldung wird nach der Frist gelöscht, der Postausgang bleibt
        var vorgang = Vorgang.Neu("Kurzfristige Abmeldung gemeldet", zeit.GetUtcNow(), Kanal.Automatik, regel: "Abmeldung weniger als 24 Stunden vor Beginn");
        db.Add(vorgang);
        await postausgang.PushEinstellenAsync(vorgang, an, "Kurzfristige Abmeldung", $"{await GruppeAsync(v.EinheitId, abbruch)}, {v.Datum:dd.MM.} {v.Beginn:HH:mm} Uhr: Jemand kommt nicht.",
            $"regeltermin/termin/{v.Schluessel}", "Abmeldung", abbruch);
    }

    private Freigabe AntwortenMoeglich(Terminvorkommen v) =>
        v.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", "Der Termin fällt aus.")
        : Rueckmeldungen.Begonnen(v, zeit) ? Freigabe.Nein("BEGONNEN", "Der Termin hat schon begonnen. Die Leitung trägt ein, wer da war.")
        : Freigabe.Ja;

    // ---------- Anwesenheit ----------

    /// <summary>Speichert die Anwesenheit. Beobachtung vor Ort geht vor: Vorherige Ab- und Zusagen bleiben unverändert daneben stehen.</summary>
    public async Task<NaechsteSchritte> ErfassenAsync(Terminschluessel schluessel, IReadOnlyCollection<Anwesenheitseintrag> eintraege, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(eintraege);
        var ich = Angemeldet();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        (await DarfBetreuenAsync(v, abbruch)).Sicherstellen();
        ErfassenMoeglich(v, await FristAsync(abbruch)).Sicherstellen();

        var liste = (await ListeAsync(v, await MitgliederAsync(v, abbruch), false, ich, abbruch)).ToDictionary(z => z.PersonId);
        if (eintraege.Any(e => !liste.ContainsKey(e.PersonId) || (e.Stand is { } s && !Enum.IsDefined(s)) || e.Minuten is < 1 or > MinutenHoechstens)
            || eintraege.DistinctBy(e => e.PersonId).Count() != eintraege.Count)
        {
            throw new FachlicherFehler("EINGABE_UNGUELTIG", "Bitte je Person einen Stand wählen; Minuten zwischen 1 und 1440.");
        }

        if (eintraege.Any(e => e.Stand is null && liste[e.PersonId].Gespeichert is not null))
        {
            throw new FachlicherFehler("STAND_FEHLT", "Wer schon eingetragen ist, braucht einen Stand. War jemand doch nicht da, bitte „fehlt“ wählen.");
        }

        var vorgang = new Lazy<Vorgang>(() => db.NeuerVorgang("Anwesenheit eingetragen", ausfuehrung, zeit));
        var gespeichert = v.Abweichung is { } a ? await db.Q<Anwesenheit>().Where(x => x.GruppenterminId == a.Id).ToDictionaryAsync(x => x.PersonId, abbruch) : [];
        foreach (var e in eintraege.Where(e => e.Stand is not null))
        {
            var rolle = liste[e.PersonId].Rolle;
            int? minuten = rolle == Anwesenheitsrolle.Leitung && e.Stand == Anwesenheitsstand.Anwesend ? e.Minuten ?? Dauer(v) : null;
            if (!gespeichert.TryGetValue(e.PersonId, out var x))
            {
                var termin = (await Terminplanlader.GruppenterminAsync(db, schluessel, vorgang.Value, abbruch)).Termin;
                x = new Anwesenheit { GruppenterminId = termin.Id, PersonId = e.PersonId, Rolle = rolle, Stand = e.Stand!.Value, Minuten = minuten };
                x.AngelegtVon(vorgang.Value);
                db.Add(x);
            }
            else if (x.Stand != e.Stand || x.Minuten != minuten)
            {
                (x.Stand, x.Minuten) = (e.Stand!.Value, minuten);
                x.GeaendertVon(vorgang.Value);
            }
        }

        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        var da = eintraege.Count(e => e.Stand == Anwesenheitsstand.Anwesend && liste[e.PersonId].Rolle == Anwesenheitsrolle.Teilnehmend);
        var abgerechnet = vorgang.IsValueCreated && await Finanzen.Terminabrechnung.AbgerechnetAsync(db, v.EinheitId, v.Datum, abbruch)
            ? $" Achtung: Das {Finanzen.Terminabrechnung.Quartal(v.Datum).Text} ist für diese Gruppe schon abgerechnet. Soll sich ein Beitrag ändern, bitte die Kasse informieren." : string.Empty;
        return NaechsteSchritte.Mit(vorgang.IsValueCreated ? $"Anwesenheit gespeichert: {da} aus der Gruppe waren da.{abgerechnet}" : "Die Anwesenheit war schon so eingetragen; nichts geändert.",
            new Folgeschritt("Übersicht der Gruppe", $"regeltermin/gruppe/{v.EinheitId}", true), new Folgeschritt("Nächste Termine", "regeltermin"));
    }

    /// <summary>Die Liste eines Termins fürs Gerät, schon in der Woche davor.</summary>
    public async Task<Anwesenheitspaket> MitnehmenAsync(Terminschluessel schluessel, CancellationToken abbruch = default)
    {
        var ansicht = await TeilnahmeAsync(schluessel, abbruch);
        ansicht.Mitnehmen.Sicherstellen();
        return ansicht.Paket!;
    }

    /// <summary>
    /// Ohne Netz Erfasstes nachtragen. Hat inzwischen jemand anderes etwas Abweichendes eingetragen, wird nichts still überschrieben (WK-1109): Fehler
    /// <see cref="InzwischenEingetragen"/>, außer <paramref name="trotzdem"/>.
    /// </summary>
    public async Task<NaechsteSchritte> NachtragenAsync(Terminschluessel schluessel, IReadOnlyCollection<Nachtrag> eintraege, bool trotzdem, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(eintraege);
        var liste = (await TeilnahmeAsync(schluessel, abbruch)).Liste.ToDictionary(z => z.PersonId);
        var anders = eintraege.Where(e => liste.GetValueOrDefault(e.PersonId)?.Gespeichert is { } jetzt && jetzt != e.Bekannt && jetzt != e.Stand).ToList();
        if (anders.Count > 0 && !trotzdem)
        {
            throw new FachlicherFehler(InzwischenEingetragen, $"Inzwischen hat jemand anderes eingetragen: {string.Join(", ", anders.Select(e => $"{liste[e.PersonId].Name} {Wort(liste[e.PersonId].Gespeichert)} (bei Ihnen: {Wort(e.Stand)})"))}.");
        }

        // Nicht eingetragen lassen, wer es auf dem Gerät war; Eingetragenes bleibt dann stehen
        return await ErfassenAsync(schluessel, eintraege.Where(e => e.Stand is not null).Select(e => new Anwesenheitseintrag(e.PersonId, e.Stand, e.Minuten)).ToList(), abbruch);
    }

    private static string Wort(Anwesenheitsstand? s) => s switch { Anwesenheitsstand.Anwesend => "da", Anwesenheitsstand.Entschuldigt => "entschuldigt", Anwesenheitsstand.Fehlt => "fehlt", _ => "nicht eingetragen" };

    private Freigabe MitnehmenMoeglich(Terminvorkommen v, int frist) => v.Datum > Heute && v.Datum <= Heute.AddDays(Mitnahmetage) && v.Ausfall is null ? Freigabe.Ja
        : v.Datum > Heute ? Freigabe.Nein("NOCH_NICHT", $"Die Liste lässt sich ab {Mitnahmetage} Tagen vor dem Termin mitnehmen.") : ErfassenMoeglich(v, frist);

    private Freigabe ErfassenMoeglich(Terminvorkommen v, int frist) =>
        v.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", "Der Termin fällt aus.")
        : v.Datum > Heute ? Freigabe.Nein("NOCH_NICHT", "Anwesenheit lässt sich ab dem Tag des Termins eintragen.")
        : v.Datum < Heute.AddDays(-frist) ? Freigabe.Nein("FRIST_VORBEI", $"Anwesenheit wird nach {frist} Tagen gelöscht und lässt sich danach nicht mehr eintragen.")
        : Freigabe.Ja;

    private static int Dauer(Terminvorkommen v) => (int)(v.Ende - v.Beginn).TotalMinutes;

    /// <summary>Wer für den Termin infrage kommt, mit Rückmeldung, Eintrag und Vorbelegung: Gruppe, Begleitpersonen, Leitung; alphabetisch.</summary>
    private async Task<List<Anwesenheitszeile>> ListeAsync(Terminvorkommen v, HashSet<Guid> mitglieder, bool pflicht, Guid ich, CancellationToken abbruch)
    {
        var terminId = v.Abweichung?.Id ?? Guid.Empty;
        var eintraege = await db.Q<Anwesenheit>().AsNoTracking().Where(a => a.GruppenterminId == terminId).ToDictionaryAsync(a => a.PersonId, abbruch);
        var antworten = await Rueckmeldungen.LetzteAsync(db, [terminId], abbruch);
        var begleitet = (await db.Gueltig<Bezugsperson>(v.Datum).Where(b => b.Funktion == Bezugsfunktion.Begleitperson && mitglieder.Contains(b.KindId)).ToListAsync(abbruch))
            .ToLookup(b => b.PersonId, b => b.KindId);
        var leitung = (await db.Gueltig<Funktion>(v.Datum).Where(f => f.EinheitId == v.EinheitId && f.Rolle == Rolle.Uebungsleitung).Select(f => f.PersonId).ToListAsync(abbruch)).ToHashSet();

        var vertritt = await Vertretungen.AngenommenAsync(db, terminId, abbruch);

        // Je Person eine Rolle: was eingetragen ist, sonst Leitung vor Mitglied vor Begleitung. Wer sonst einträgt, kann sich als Vertretung nennen.
        var personen = mitglieder.Concat(leitung).Concat(begleitet.Select(b => b.Key)).Concat(eintraege.Keys).Append(ich).Append(vertritt ?? ich).ToHashSet();
        var namen = await NamenAsync(personen, v.Datum, abbruch);
        return personen.Select(p =>
            {
                var e = eintraege.GetValueOrDefault(p);
                var r = antworten.GetValueOrDefault((terminId, p));
                var rolle = e?.Rolle ?? (leitung.Contains(p) || p == vertritt ? Anwesenheitsrolle.Leitung : mitglieder.Contains(p) ? Anwesenheitsrolle.Teilnehmend
                    : begleitet.Contains(p) ? Anwesenheitsrolle.Begleitung : Anwesenheitsrolle.Leitung);
                var vertretung = rolle == Anwesenheitsrolle.Leitung && !leitung.Contains(p);
                // Gibt es eine zugesagte Vertretung, ist sie vorbelegt und die eigentliche Leitung nicht
                Anwesenheitsstand? vorschlag = rolle == Anwesenheitsrolle.Begleitung || (rolle == Anwesenheitsrolle.Leitung && p != vertritt && (vertretung || vertritt is not null)) ? null
                    : r?.Antwort == Antwort.Absage ? Anwesenheitsstand.Entschuldigt
                    : pflicht && r?.Antwort is null && rolle == Anwesenheitsrolle.Teilnehmend ? Anwesenheitsstand.Fehlt : Anwesenheitsstand.Anwesend;
                return new Anwesenheitszeile(p, namen.GetValueOrDefault(p, "?"), rolle,
                    vertretung ? "Vertretung" : rolle == Anwesenheitsrolle.Begleitung && begleitet.Contains(p)
                        ? $"begleitet {string.Join(", ", begleitet[p].Distinct().Select(k => namen.GetValueOrDefault(k, "?")))}" : null,
                    r?.Antwort, r?.Bemerkung, e?.Stand, vorschlag, rolle == Anwesenheitsrolle.Leitung ? e?.Minuten ?? Dauer(v) : null);
            })
            .OrderBy(z => z.Rolle).ThenBy(z => z.Zusatz == "Vertretung").ThenBy(z => z.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Wer aus der Gruppe eingeladen ist: alle, oder nach Probenplan nur die gebrauchten Personen (FA-704).</summary>
    private async Task<HashSet<Guid>> MitgliederAsync(Terminvorkommen v, CancellationToken abbruch)
    {
        var alle = (await db.Gueltig<Mitgliedschaft>(v.Datum).Where(m => m.EinheitId == v.EinheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(abbruch)).ToHashSet();
        if (v.Abweichung is { } a && (await Probenplan.EingeladenAsync(db, [a.Id], abbruch)).GetValueOrDefault(a.Id) is { } eingeladen)
        {
            alle.IntersectWith(eingeladen);
        }

        return alle;
    }

    private Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> ids, DateOnly tag, CancellationToken abbruch) =>
        Personenverbleib.NamenAsync(db, tag, ids, abbruch);

    // ---------- Gruppe ----------

    /// <summary>Anwesenheit einer Gruppe im Zeitraum, nur für die Leitung (FA-707).</summary>
    public async Task<Gruppenuebersicht> UebersichtAsync(Guid einheitId, DateOnly? von = null, DateOnly? bis = null, CancellationToken abbruch = default)
    {
        Angemeldet();
        (await DarfLeitenAsync(einheitId, abbruch)).Sicherstellen();
        var gruppe = await GruppeAsync(einheitId, abbruch);
        var ende = bis is { } b && b < Heute ? b : Heute;
        var beginn = von ?? ende.AddDays(-90);
        if (beginn > ende)
        {
            throw new FachlicherFehler("ZEITRAUM_UNGUELTIG", "Der Zeitraum muss vor dem heutigen Tag beginnen und darf nicht vor seinem Beginn enden.");
        }

        var eintraege = await (from a in db.Q<Anwesenheit>().AsNoTracking()
                               join g in db.Q<Gruppentermin>().AsNoTracking() on a.GruppenterminId equals g.Id
                               where g.BeendetDurchId == null && (g.NeuesDatum ?? g.Datum) >= beginn && (g.NeuesDatum ?? g.Datum) <= ende
                                     && (g.EinheitId == einheitId || db.Q<Regeltermin>().Any(r => r.Id == g.RegelterminId && r.EinheitId == einheitId))
                               select a).ToListAsync(abbruch);
        var namen = await NamenAsync(eintraege.Select(a => a.PersonId).ToHashSet(), Heute, abbruch);
        List<Anwesenheitssumme> Summen(Anwesenheitsrolle rolle) => eintraege.Where(a => a.Rolle == rolle).GroupBy(a => a.PersonId)
            .Select(g => new Anwesenheitssumme(g.Key, namen.GetValueOrDefault(g.Key, "(ausgetreten)"), g.Count(a => a.Stand == Anwesenheitsstand.Anwesend),
                g.Count(a => a.Stand == Anwesenheitsstand.Entschuldigt), g.Count(a => a.Stand == Anwesenheitsstand.Fehlt), g.Sum(a => a.Minuten ?? 0)))
            .OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList();

        var offen = await OhneAnwesenheitAsync(db, Heute, zeit, [einheitId], Nachtragstage, abbruch);
        return new(gruppe, (await VereinsprofilDienst.TerminAsync(db, einheitId, Heute, abbruch)).Einzahl, (await Rueckmeldungen.ZusagepflichtAsync(db, [einheitId], abbruch))(einheitId, Heute), beginn, ende,
            eintraege.Select(a => a.GruppenterminId).Distinct().Count(), Summen(Anwesenheitsrolle.Teilnehmend), Summen(Anwesenheitsrolle.Begleitung),
            Summen(Anwesenheitsrolle.Leitung), offen.OrderByDescending(v => v.Datum).Select(v => (v.Schluessel, v.Datum, v.Beginn)).ToList());
    }

    /// <summary>Stattgefundene oder laufende Termine der letzten Tage, für die noch niemand die Anwesenheit eingetragen hat.</summary>
    internal static async Task<List<Terminvorkommen>> OhneAnwesenheitAsync(Datenbank db, DateOnly heute, TimeProvider zeit, HashSet<Guid> einheiten, int tage, CancellationToken abbruch)
    {
        var von = heute.AddDays(-tage);
        var termine = (await Terminplanlader.LadenAsync(db, heute, von, abbruch)).Vorkommen(von, heute, einheiten)
            .Where(v => v.Ausfall is null && Rueckmeldungen.Begonnen(v, zeit)).ToList();
        var ids = termine.Select(v => v.Abweichung?.Id).OfType<Guid>().ToList();
        var erfasst = (await db.Q<Anwesenheit>().Where(a => ids.Contains(a.GruppenterminId)).Select(a => a.GruppenterminId).Distinct().ToListAsync(abbruch)).ToHashSet();
        return termine.Where(v => v.Abweichung is null || !erfasst.Contains(v.Abweichung.Id)).ToList();
    }

    /// <summary>Stellt die Gruppe ab heute auf Abmelden oder Zusagen um.</summary>
    public async Task<NaechsteSchritte> ZusagepflichtSetzenAsync(Guid einheitId, bool zusagepflicht, CancellationToken abbruch = default)
    {
        Angemeldet();
        (await DarfLeitenAsync(einheitId, abbruch)).Sicherstellen();
        var gruppe = await GruppeAsync(einheitId, abbruch);
        var versionen = await db.Q<Gruppeneinstellung>().Where(g => g.EinheitId == einheitId && g.ErsetztDurchId == null).ToListAsync(abbruch);
        var bisher = versionen.FirstOrDefault(g => g.GiltAm(Heute));
        if ((bisher?.Zusagepflicht ?? false) == zusagepflicht)
        {
            return NaechsteSchritte.Mit($"{gruppe}: Das gilt schon so; nichts geändert.");
        }

        db.Anwenden(Zeitachse.Setzen(versionen, new Gruppeneinstellung { EinheitId = einheitId, Zusagepflicht = zusagepflicht, EinladenTageVorher = bisher?.EinladenTageVorher, Mindestzahl = bisher?.Mindestzahl, Wunschzahl = bisher?.Wunschzahl }, Heute, null,
            db.NeuerVorgang("Rückmeldung der Gruppe umgestellt", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{gruppe}: {(zusagepflicht ? "Ab heute muss zusagen, wer kommt." : "Ab heute sind alle dabei, bis sie sich abmelden.")}",
            new Folgeschritt("Gruppe informieren", "nachrichten", true));
    }

    private async Task<string> GruppeAsync(Guid einheitId, CancellationToken abbruch) =>
        await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheitId && e.Art != Einheitsart.Verein).Select(e => e.Name).FirstOrDefaultAsync(abbruch)
        ?? throw new FachlicherFehler("GRUPPE_UNBEKANNT", "Diese Gruppe gibt es nicht.");

    // ---------- Löschfrist ----------

    private async Task<int> FristAsync(CancellationToken abbruch) => (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Anwesenheit;

    /// <summary>
    /// Löscht Anwesenheit, Rückmeldungen und Vertretungsanfragen nach der Frist im Vereinsprofil (Automatik, täglich). Vorgänge der Rückmeldungen verschwinden mit,
    /// weil sie zeigen, wer wann geantwortet hat, außer ein Termin braucht sie noch.
    /// </summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = await FristAsync(abbruch);
        var grenze = Heute.AddDays(-frist);
        var termine = db.Q<Gruppentermin>().Where(g => (g.NeuesDatum ?? g.Datum) < grenze).Select(g => g.Id);
        var anwesenheit = await db.Q<Anwesenheit>().Where(a => termine.Contains(a.GruppenterminId)).ToListAsync(abbruch);
        var feste = db.Q<Domain.Veranstaltungen.Veranstaltung>().Where(v => v.LetzterTag < grenze).Select(v => v.Id);
        var punkte = db.Q<Domain.Veranstaltungen.Programmpunkt>().Where(p => db.Q<Domain.Veranstaltungen.Veranstaltung>().Any(v => v.Id == p.VeranstaltungId && v.ErsterTag.AddDays(p.Tagversatz) < grenze)).Select(p => p.Id);
        var spiele = await (from m in db.Q<Domain.Turniere.Turniermannschaft>() join t in db.Q<Domain.Turniere.Turnier>() on m.TurnierId equals t.Id where db.Q<Domain.Veranstaltungen.Veranstaltung>().Any(v => v.Id == t.VeranstaltungId && v.ErsterTag.AddDays(t.Tagversatz) < grenze) select m.Id)
            .Union(db.Q<Domain.Fremdergebnisse.Fremdspiel>().Where(s => s.Tag < grenze).Select(s => s.Id)).ToListAsync(abbruch);
        var rueckmeldungen = await db.Q<Rueckmeldung>().Include(r => r.Vorgang)
            .Where(r => (r.GruppenterminId != null && termine.Contains(r.GruppenterminId.Value)) || (r.VeranstaltungId != null && feste.Contains(r.VeranstaltungId.Value))
                || (r.ProgrammpunktId != null && punkte.Contains(r.ProgrammpunktId.Value))
                || (r.TurniermannschaftId != null && spiele.Contains(r.TurniermannschaftId.Value)) || (r.FremdspielId != null && spiele.Contains(r.FremdspielId.Value))).ToListAsync(abbruch);
        // Einladungen hängen an Antwort-Links, dem Postausgang und den Vorgängen der Antworten; erst die Verweise lösen, dann löschen
        var einladungen = await db.Q<Einladung>().Where(e => (e.GruppenterminId != null && termine.Contains(e.GruppenterminId.Value)) || (e.ProgrammpunktId != null && punkte.Contains(e.ProgrammpunktId.Value))
            || (e.TurniermannschaftId != null && spiele.Contains(e.TurniermannschaftId.Value)) || (e.FremdspielId != null && spiele.Contains(e.FremdspielId.Value))).ToListAsync(abbruch);
        var einladungsIds = einladungen.ConvertAll(e => e.Id);
        var links = await db.Q<Domain.Identitaet.Zugangslink>().Where(l => l.EinladungId != null && einladungsIds.Contains(l.EinladungId.Value)).ToListAsync(abbruch);
        var anfragen = await db.Q<Vertretungsanfrage>().Where(a => termine.Contains(a.GruppenterminId)).ToListAsync(abbruch);
        if (anwesenheit.Count + rueckmeldungen.Count + anfragen.Count + einladungen.Count == 0)
        {
            return await AbwesenheitenLoeschenAsync(grenze, frist, abbruch);
        }

        var vorgaenge = rueckmeldungen.Select(r => r.VorgangId).ToList();
        var gebraucht = (await db.Q<Gruppentermin>().Where(g => vorgaenge.Contains(g.AngelegtDurchId)).Select(g => g.AngelegtDurchId).ToListAsync(abbruch)).ToHashSet();
        // Der Link kann mehrere Termine einer Mail beantwortet haben; Vorgänge späterer Antworten verlieren nur den Verweis
        var linkIds = links.ConvertAll(l => l.Id);
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.Q<Vorgang>().Where(x => x.ZugangslinkId != null && linkIds.Contains(x.ZugangslinkId.Value)).ExecuteUpdateAsync(s => s.SetProperty(x => x.ZugangslinkId, (Guid?)null), abbruch);
        await db.Q<Domain.Kommunikation.Postausgangseintrag>().Where(p => p.EinladungId != null && einladungsIds.Contains(p.EinladungId.Value)).ExecuteUpdateAsync(s => s.SetProperty(p => p.EinladungId, (Guid?)null), abbruch);
        db.RemoveRange(links);
        db.RemoveRange(einladungen);
        db.RemoveRange(anwesenheit);
        db.RemoveRange(anfragen);
        db.RemoveRange(rueckmeldungen);
        db.RemoveRange(rueckmeldungen.Select(r => r.Vorgang).Where(x => !gebraucht.Contains(x.Id)).Distinct());
        db.Add(Vorgang.Neu("Anwesenheit gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Termin",
            grund: $"{anwesenheit.Count} Anwesenheiten, {rueckmeldungen.Count} Rückmeldungen, {anfragen.Count} Vertretungsanfragen, {einladungen.Count} Einladungen"));
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return anwesenheit.Count + rueckmeldungen.Count + anfragen.Count + einladungen.Count + await AbwesenheitenLoeschenAsync(grenze, frist, abbruch);
    }

    /// <summary>Gemeldete Abwesenheiten gehen nach derselben Frist, sobald keine Rückmeldung mehr daran hängt.</summary>
    private async Task<int> AbwesenheitenLoeschenAsync(DateOnly grenze, int frist, CancellationToken abbruch)
    {
        var alte = await db.Q<Abwesenheit>().Where(a => a.Bis < grenze && !db.Q<Rueckmeldung>().Any(r => r.AbwesenheitId == a.Id) && !db.Q<Vertretungsanfrage>().Any(v => v.AbwesenheitId == a.Id)).ToListAsync(abbruch);
        if (alte.Count > 0)
        {
            var ids = alte.ConvertAll(a => a.Id);
            db.RemoveRange(await db.Q<Abwesenheitsreihe>().Where(r => ids.Contains(r.AbwesenheitId)).ToListAsync(abbruch));
            db.RemoveRange(alte);
            db.Add(Vorgang.Neu("Abwesenheiten gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem letzten Tag", grund: $"{alte.Count} Abwesenheiten"));
            await db.SaveChangesAsync(abbruch);
        }

        return alte.Count;
    }
}
