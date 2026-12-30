using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Was eine Vertretung jetzt darf: für diese Personen, bis zu diesem Zeitpunkt (Ortszeit).</summary>
internal sealed record Vertretungsrecht(HashSet<Guid> Personen, DateTime Bis);

/// <summary>Was Training, Anwesenheit und „Heute“ gemeinsam über Vertretungen wissen müssen.</summary>
internal static class Vertretungen
{
    /// <summary>Wer die Leitung an einem Termin vertritt; höchstens eine Person je Termin.</summary>
    public static Task<Guid?> AngenommenAsync(Datenbank db, Guid? gruppenterminId, CancellationToken abbruch) =>
        db.Q<Vertretungsanfrage>().Where(a => a.GruppenterminId == gruppenterminId && a.BeendetDurchId == null && a.Antwort == Antwort.Zusage)
            .Select(a => (Guid?)a.PersonId).FirstOrDefaultAsync(abbruch);

    /// <summary>Darf die Person an diesem Termin Rückmeldungen sehen und die Anwesenheit eintragen? Eine Vertretung nur für ihn und nicht auf Dauer.</summary>
    public static async Task<Freigabe> DarfBetreuenAsync(Datenbank db, TurnierDienst turniere, Guid ich, Terminvorkommen v, DateOnly heute, CancellationToken abbruch)
    {
        var f = await Terminplanlader.DarfLeitenAsync(turniere, v.EinheitId, abbruch);
        return !f.Erlaubt && v.Datum >= heute.AddDays(-AnwesenheitDienst.Nachtragstage) && await AngenommenAsync(db, v.Abweichung?.Id, abbruch) == ich ? Freigabe.Ja : f;
    }

    /// <summary>
    /// Gruppen, die die Person heute vertritt, mit den Personen, die zu diesen Terminen eingeladen sind. Geht ein Termin über Mitternacht, gilt das bis zu
    /// seinem Ende. Ausgefallene Termine zählen nicht.
    /// </summary>
    public static async Task<Dictionary<Guid, Vertretungsrecht>> HeuteAsync(Datenbank db, Guid ich, TimeProvider zeit, CancellationToken abbruch)
    {
        var (jetzt, heute) = (Vereinszeit.Lokal(zeit.GetUtcNow()), Vereinszeit.Heute(zeit));
        var termine = await db.Q<Vertretungsanfrage>().Where(a => a.PersonId == ich && a.BeendetDurchId == null && a.Antwort == Antwort.Zusage).Select(a => a.GruppenterminId).ToListAsync(abbruch);
        if (termine.Count == 0)
        {
            return [];
        }

        var vorkommen = (await Terminplanlader.LadenAsync(db, heute, heute.AddDays(-1), abbruch)).Vorkommen(heute.AddDays(-1), heute)
            .Where(v => (v.Datum == heute || v.EndetAm > jetzt) && v.Ausfall is null && v.Abweichung is { } a && termine.Contains(a.Id)).ToList();
        var eingeladen = await Probenplan.EingeladenAsync(db, vorkommen.Select(v => v.Abweichung!.Id).ToList(), abbruch);
        var einheiten = vorkommen.Select(v => v.EinheitId).ToHashSet();
        var aktiv = (await db.Gueltig<Mitgliedschaft>(heute).Where(m => einheiten.Contains(m.EinheitId) && m.Status == Mitgliedsstatus.Aktiv).ToListAsync(abbruch)).ToLookup(m => m.EinheitId, m => m.PersonId);
        return vorkommen.GroupBy(v => v.EinheitId).ToDictionary(g => g.Key,
            g => new Vertretungsrecht(g.SelectMany(v => eingeladen.GetValueOrDefault(v.Abweichung!.Id) is { } e ? aktiv[g.Key].Where(e.Contains) : aktiv[g.Key]).ToHashSet(),
                g.Max(v => v.Datum.AddDays(1).ToDateTime(TimeOnly.MinValue) is var tagesende && tagesende > v.EndetAm ? tagesende : v.EndetAm)));
    }

    /// <summary>Mail und Mitteilung aufs Handy, ohne zu speichern; auf dem gesperrten Bildschirm steht kein Name.</summary>
    public static async Task BenachrichtigenAsync(Postausgang post, Vorgang vorgang, IReadOnlyCollection<Guid> personen, string betreff, string text,
        string kurz, Terminschluessel termin, CancellationToken abbruch)
    {
        foreach (var (person, mail) in await post.MailadressenAsync(personen, abbruch))
        {
            post.Einstellen(vorgang, person, Zustellweg.Mail, mail, betreff, $"{text}\n\nZum Termin in VereinPerfekt: regeltermin/termin/{termin}", "Vertretung");
        }

        await post.PushEinstellenAsync(vorgang, personen, betreff, kurz, $"regeltermin/termin/{termin}", "Vertretung", abbruch);
    }
}

/// <param name="Termine">Eigene Termine zur selben Zeit; die Person kann trotzdem gefragt werden.</param>
public sealed record Vertretungskandidat(Guid PersonId, string Name, string Gruppen, IReadOnlyList<string> Termine);

public sealed record VertretungsanfrageZeile(Guid PersonId, string Name, Antwort? Antwort);

/// <param name="Antwort">Eigene Antwort; leer = noch offen.</param>
/// <param name="Erledigt">Zurückgezogen, oder jemand anderes hat zugesagt.</param>
public sealed record MeineVertretung(string Von, Antwort? Antwort, string? Bemerkung, bool Erledigt);

/// <param name="Anfragen">Ob die angemeldete Person jetzt Vertretungen anfragen darf.</param>
/// <param name="Gestellt">Laufende Anfragen; nur für die Leitung.</param>
/// <param name="Kandidaten">Wer gefragt werden kann; nur für die Leitung.</param>
/// <param name="Meine">Anfrage an die angemeldete Person.</param>
/// <param name="Antworten">Ob die eigene Antwort noch möglich ist.</param>
public sealed record VertretungAnsicht(Freigabe Anfragen, IReadOnlyList<VertretungsanfrageZeile> Gestellt, IReadOnlyList<Vertretungskandidat> Kandidaten,
    MeineVertretung? Meine, Freigabe Antworten)
{
    public bool Gefunden => Gestellt.Any(g => g.Antwort == Domain.Termine.Antwort.Zusage);
}

/// <summary>
/// Vertretung der Übungsleitung für einen Termin (UC-702): fragen, zusagen, ablehnen, zurückziehen. Wer zuerst zusagt, vertritt; die
/// übrigen offenen Anfragen erledigen sich. Gefragt werden nur Volljährige, die im Verein schon eine Gruppe oder Abteilung leiten.
/// </summary>
public sealed partial class VertretungDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, Postausgang postausgang)
{
    private static readonly Rolle[] Leitend = [Rolle.Uebungsleitung, Rolle.Jugendleitung, Rolle.Abteilungsleitung];

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public async Task<VertretungAnsicht> AnsichtAsync(Terminschluessel schluessel, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        var id = v.Abweichung?.Id;
        var alle = await db.Q<Vertretungsanfrage>().AsNoTracking().Include(a => a.AngelegtDurch).Where(a => a.GruppenterminId == id).ToListAsync(abbruch);
        var leiten = await Terminplanlader.DarfLeitenAsync(turniere, v.EinheitId, abbruch);
        var meine = alle.Where(a => a.PersonId == ich).OrderBy(a => a.Beendet).ThenByDescending(a => a.AngelegtDurch.Zeitpunkt).FirstOrDefault();
        var laufend = leiten.Erlaubt ? alle.Where(a => !a.Beendet).ToList() : [];
        var von = meine is null ? null : await FragtAsync(meine, abbruch);
        var namen = await NamenAsync(laufend.Select(a => a.PersonId).Append(von ?? ich).ToHashSet(), abbruch);
        var offen = Offen(v);
        return new(leiten.Erlaubt ? offen : leiten,
            laufend.Select(a => new VertretungsanfrageZeile(a.PersonId, namen.GetValueOrDefault(a.PersonId, "?"), a.Antwort)).OrderBy(z => z.Name, StringComparer.CurrentCulture).ToList(),
            leiten.Erlaubt && offen.Erlaubt ? await KandidatenAsync(v, laufend.Select(a => a.PersonId).Append(ich).ToHashSet(), abbruch) : [],
            meine is null ? null : new(namen.GetValueOrDefault(von ?? Guid.Empty, "Die Leitung"), meine.Antwort, meine.Bemerkung, meine.Beendet),
            meine is { Beendet: false } ? offen : Erledigt);
    }

    private static readonly Freigabe Erledigt = Freigabe.Nein("ERLEDIGT", "Diese Anfrage hat sich erledigt: Sie ist zurückgezogen, oder jemand anderes hat zugesagt.");

    private Freigabe Offen(Terminvorkommen v) =>
        v.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", "Der Termin fällt aus.")
        : Rueckmeldungen.Begonnen(v, zeit) ? Freigabe.Nein("BEGONNEN", "Der Termin hat schon begonnen.") : Freigabe.Ja;

    private async Task<List<Vertretungskandidat>> KandidatenAsync(Terminvorkommen v, HashSet<Guid> ohne, CancellationToken abbruch, Terminplan? plan = null)
    {
        var funktionen = await db.Gueltig<Funktion>(v.Datum).Where(f => Leitend.Contains(f.Rolle)).ToListAsync(abbruch);
        // Wer die Gruppe selbst leitet, vertritt sie nicht, sondern leitet sie; wer sich abgemeldet hat, wird nicht gefragt
        ohne = [.. ohne, .. await db.Q<Abwesenheit>().Where(a => a.EinheitId == null && a.BeendetDurchId == null && a.Von <= v.Datum && a.Bis >= v.Datum).Select(a => a.PersonId).ToListAsync(abbruch),
            .. funktionen.Where(f => f.EinheitId == v.EinheitId && f.Rolle == Rolle.Uebungsleitung).Select(f => f.PersonId)];
        var personen = funktionen.Select(f => f.PersonId).Where(p => !ohne.Contains(p)).ToHashSet();
        var erwachsene = await Familienrechte.VolljaehrigeAsync(db, v.Datum, personen, abbruch);
        var namen = await NamenAsync(erwachsene, abbruch);
        var gruppen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var gleichzeitig = (plan ?? await Terminplanlader.LadenAsync(db, Heute, v.Datum.AddDays(-1), abbruch)).Vorkommen(v.Datum.AddDays(-1), v.Datum.AddDays(1))
            .Where(x => x.Schluessel != v.Schluessel && x.Ausfall is null && x.BeginntAm < v.EndetAm && v.BeginntAm < x.EndetAm).ToList();
        return erwachsene.Select(p =>
        {
            var eigene = funktionen.Where(f => f.PersonId == p).ToList();
            return new Vertretungskandidat(p, namen.GetValueOrDefault(p, "?"),
                string.Join(", ", eigene.Select(f => gruppen.GetValueOrDefault(f.EinheitId, "?")).Distinct().Order(StringComparer.CurrentCulture)),
                gleichzeitig.Where(x => eigene.Any(f => f.EinheitId == x.EinheitId && f.Rolle == Rolle.Uebungsleitung))
                    .Select(x => $"{gruppen.GetValueOrDefault(x.EinheitId, "?")} {x.Beginn:HH:mm}–{x.Ende:HH:mm} Uhr").ToList());
        }).OrderBy(k => k.Termine.Count > 0).ThenBy(k => k.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Fragt eine oder mehrere Personen; sie bekommen Mail und Mitteilung und finden die Anfrage auf „Heute“.</summary>
    public Task<NaechsteSchritte> AnfragenAsync(Terminschluessel schluessel, IReadOnlyCollection<Guid> personen, string? bemerkung, CancellationToken abbruch = default) =>
        AendernAsync(schluessel, true, async (v, laufend) =>
        {
            var text = string.IsNullOrWhiteSpace(bemerkung) ? null : bemerkung.Trim();
            var alle = personen.ToHashSet();
            if (alle.Count == 0 || text?.Length > 400)
            {
                throw new FachlicherFehler("ANFRAGE_UNVOLLSTAENDIG", "Bitte mindestens eine Person wählen und höchstens 400 Zeichen dazu schreiben.");
            }

            if (laufend.Any(a => a.Antwort == Antwort.Zusage))
            {
                throw new FachlicherFehler("VERTRETUNG_GEFUNDEN", "Für diesen Termin gibt es schon eine Vertretung. Für eine andere bitte zuerst deren Anfrage zurückziehen.");
            }

            var moeglich = (await KandidatenAsync(v, [.. laufend.Select(a => a.PersonId), Angemeldet()], abbruch)).Select(k => k.PersonId).ToHashSet();
            if (!alle.IsSubsetOf(moeglich))
            {
                throw new FachlicherFehler("NICHT_FRAGBAR", "Fragen lassen sich Volljährige, die im Verein eine Gruppe oder Abteilung leiten und für diesen Termin noch nicht gefragt sind.");
            }

            var vorgang = db.NeuerVorgang("Vertretung angefragt", ausfuehrung, zeit);
            var termin = (await Terminplanlader.GruppenterminAsync(db, schluessel, vorgang, abbruch)).Termin;
            foreach (var p in alle)
            {
                var a = new Vertretungsanfrage { GruppenterminId = termin.Id, PersonId = p, Bemerkung = text };
                a.AngelegtVon(vorgang);
                db.Add(a);
            }

            var wann = await WannAsync(v, abbruch);
            await Vertretungen.BenachrichtigenAsync(postausgang, vorgang, alle, "Vertretung gesucht",
                $"{await NameAsync(Angemeldet(), abbruch)} sucht eine Vertretung für {wann}.{(text is null ? "" : $"\n\n{text}")}\n\nBitte zusagen oder ablehnen. Wer zuerst zusagt, vertritt.",
                $"{wann}. Bitte zusagen oder ablehnen.", schluessel, abbruch);
            return NaechsteSchritte.Mit(alle.Count == 1 ? "Die Anfrage ist verschickt." : $"{alle.Count} Anfragen sind verschickt. Wer zuerst zusagt, vertritt.");
        }, abbruch);

    /// <summary>Antwort der gefragten Person. Auch eine Zusage lässt sich bis zum Beginn noch zurücknehmen; die Leitung erfährt jede Antwort.</summary>
    public Task<NaechsteSchritte> AntwortenAsync(Terminschluessel schluessel, Antwort antwort, CancellationToken abbruch = default) =>
        AendernAsync(schluessel, false, async (v, laufend) =>
        {
            var ich = Angemeldet();
            var meine = laufend.FirstOrDefault(a => a.PersonId == ich) ?? throw new FachlicherFehler(Erledigt.Grundcode, Erledigt.Text);
            if (!Enum.IsDefined(antwort))
            {
                throw new FachlicherFehler("ANTWORT_UNGUELTIG", "Bitte zusagen oder ablehnen.");
            }

            var zugesagt = antwort == Antwort.Zusage;
            if (zugesagt && laufend.Any(a => a != meine && a.Antwort == Antwort.Zusage))
            {
                throw new FachlicherFehler("VERTRETUNG_GEFUNDEN", "Danke, jemand anderes hat schon zugesagt.");
            }

            if (meine.Antwort == antwort)
            {
                return NaechsteSchritte.Mit("Das haben Sie schon geantwortet; nichts geändert.");
            }

            var vorgang = db.NeuerVorgang("Vertretung beantwortet", ausfuehrung, zeit);
            meine.Antwort = antwort;
            meine.GeaendertVon(vorgang);
            foreach (var a in laufend.Where(a => zugesagt && a != meine && a.Antwort is null))
            {
                a.BeendetVon(vorgang);
            }

            var wann = await WannAsync(v, abbruch);
            if (await FragtAsync(meine, abbruch) is { } leitung)
            {
                var name = await NameAsync(ich, abbruch);
                await Vertretungen.BenachrichtigenAsync(postausgang, vorgang, [leitung], zugesagt ? "Vertretung gefunden" : "Vertretung abgelehnt",
                    zugesagt ? $"{name} übernimmt die Vertretung für {wann}." : $"{name} kann die Vertretung für {wann} nicht übernehmen.", wann, schluessel, abbruch);
            }

            if (!zugesagt && meine.AbwesenheitId is { } abwesenheit)
            {
                await db.SaveChangesAsync(abbruch);
                await SuchenAsync(await db.Q<Abwesenheit>().FirstAsync(a => a.Id == abwesenheit, abbruch), abbruch);
            }

            return zugesagt
                ? NaechsteSchritte.Mit($"Danke! Sie vertreten {wann}. Am Termin können Sie dann die Anwesenheit eintragen.", new Folgeschritt("Nächste Termine", "/", true))
                : NaechsteSchritte.Mit("Danke für die Antwort. Die Leitung weiß Bescheid.", new Folgeschritt("Nächste Termine", "/", true));
        }, abbruch);

    public Task<NaechsteSchritte> ZurueckziehenAsync(Terminschluessel schluessel, Guid personId, CancellationToken abbruch = default) =>
        AendernAsync(schluessel, true, async (v, laufend) =>
        {
            var a = laufend.FirstOrDefault(x => x.PersonId == personId) ?? throw new FachlicherFehler(Erledigt.Grundcode, Erledigt.Text);
            var vorgang = db.NeuerVorgang("Vertretungsanfrage zurückgezogen", ausfuehrung, zeit);
            a.BeendetVon(vorgang);
            if (a.Antwort == Antwort.Zusage)
            {
                var wann = await WannAsync(v, abbruch);
                await Vertretungen.BenachrichtigenAsync(postausgang, vorgang, [personId], "Vertretung nicht mehr nötig",
                    $"Die Vertretung für {wann} ist nicht mehr nötig. Danke für die Zusage!", wann, schluessel, abbruch);
            }

            return NaechsteSchritte.Mit("Die Anfrage ist zurückgezogen.");
        }, abbruch);

    /// <summary>Änderungen laufen nacheinander, damit nicht zwei Personen gleichzeitig zusagen; gespeichert wird am Ende alles zusammen.</summary>
    private async Task<NaechsteSchritte> AendernAsync(Terminschluessel schluessel, bool nurLeitung, Func<Terminvorkommen, List<Vertretungsanfrage>, Task<NaechsteSchritte>> aktion,
        CancellationToken abbruch)
    {
        Angemeldet();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        if (nurLeitung)
        {
            (await Terminplanlader.DarfLeitenAsync(turniere, v.EinheitId, abbruch)).Sicherstellen();
        }

        Offen(v).Sicherstellen();
        var id = v.Abweichung?.Id;
        var ergebnis = await aktion(v, await db.Q<Vertretungsanfrage>().Include(a => a.AngelegtDurch).Where(a => a.GruppenterminId == id && a.BeendetDurchId == null).ToListAsync(abbruch));
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return ergebnis;
    }

    /// <summary>Für wen gefragt wird: die abwesende Leitung, sonst wer die Anfrage gestellt hat.</summary>
    private async Task<Guid?> FragtAsync(Vertretungsanfrage a, CancellationToken abbruch) =>
        a.AbwesenheitId is { } id ? await db.Q<Abwesenheit>().Where(x => x.Id == id).Select(x => (Guid?)x.PersonId).FirstOrDefaultAsync(abbruch) : a.AngelegtDurch.HandelndePersonId;

    private async Task<string> WannAsync(Terminvorkommen v, CancellationToken abbruch)
    {
        var gruppe = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == v.EinheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
        return $"{gruppe} am {v.Datum.ToString("ddd dd.MM.", De)}, {v.Beginn:HH:mm}–{v.Ende:HH:mm} Uhr";
    }

    private async Task<string> NameAsync(Guid person, CancellationToken abbruch) => (await NamenAsync([person], abbruch)).GetValueOrDefault(person, "?");

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch) =>
        (await db.Gueltig<Personenname>(Heute).Where(n => ids.Contains(n.PersonId)).ToListAsync(abbruch)).GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First().Anzeigename);
}
