using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Ein Termin auf der Antwortseite.</summary>
/// <param name="Rolle">Eigene Rolle oder Stimme.</param>
/// <param name="Antwort">Geltende Antwort; leer = offen.</param>
/// <param name="Zweifel">Es gab zwei gegensätzliche Klicks kurz nacheinander; die Seite fragt nach.</param>
/// <param name="Antworten">Ob noch geantwortet werden kann, sonst warum nicht.</param>
public sealed record Antworttermin(Guid EinladungId, Einladungsziel Ziel, string? Rolle, string? Text, DateOnly AntwortBis, Antwort? Antwort, bool Zweifel, string? Bemerkung, Freigabe Antworten);

/// <param name="Fuer">Vorname, wenn für jemand anderen geantwortet wird, sonst leer.</param>
/// <param name="Termin">Termin, zu dem der Link gehört.</param>
/// <param name="Weitere">Übrige Termine derselben Einladung.</param>
public sealed record Antwortseite(string? Fuer, Antworttermin Termin, IReadOnlyList<Antworttermin> Weitere);

/// <summary>
/// Beantwortet Einladungen zu Proben, Aufführungen, Turnieren und Spielen über den persönlichen Link, ohne Anmeldung (UC-711, UC-716, FA-713 bis FA-716). Der Link zeigt nur diese Person und die Termine ihrer Einladung.
/// Rechte werden bei jedem Aufruf neu geprüft. Angemeldet geht dasselbe über <see cref="AngemeldetAsync"/>, außer für Proben (<see cref="AnwesenheitDienst"/>).
/// </summary>
public sealed class AntwortDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AuswaertsDienst auswaerts, AnwesenheitDienst anwesenheit, TurnierDienst turniere, Postausgang postausgang)
{
    private const int HinweisHoechstens = 400;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private sealed record Zugriff(Zugangslink Link, Guid Person, Dictionary<Guid, (Einladung Einladung, Einladungsziel Ziel)> Termine);

    /// <summary>Was der Link zeigt. Liest nur, auch beim Abruf durch ein Mailprogramm.</summary>
    public async Task<Antwortseite> SeiteAsync(string? code, CancellationToken abbruch = default)
    {
        var z = await OeffnenAsync(code, abbruch);
        var letzte = await Rueckmeldungen.LetzteJeZielAsync(db, z.Termine.Values.Select(t => Ziel(t.Ziel)).ToList(), abbruch);
        var rollen = new Dictionary<Guid, string>();
        foreach (var einheit in z.Termine.Values.Select(t => t.Ziel.EinheitId).Distinct())
        {
            rollen[einheit] = string.Join(", ", (await Einladungsziele.RollenAsync(db, einheit, [z.Person], abbruch))[z.Person]);
        }

        var posten = z.Termine.Values.Select(t => t.Einladung.BesetzungspostenId).OfType<Guid>().ToList();
        var postennamen = await db.Q<Besetzungsposten>().Where(p => posten.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, abbruch);
        var alle = z.Termine.Values.OrderBy(t => t.Ziel.BeginntAm).Select(t =>
        {
            var r = letzte.GetValueOrDefault((Ziel(t.Ziel), z.Person));
            var rolle = t.Einladung.BesetzungspostenId is { } p ? postennamen.GetValueOrDefault(p) : rollen[t.Ziel.EinheitId];
            return new Antworttermin(t.Einladung.Id, t.Ziel, string.IsNullOrEmpty(rolle) ? null : rolle, t.Einladung.Text.Length > 0 ? t.Einladung.Text : null, t.Einladung.AntwortBis, r?.Antwort,
                r is { Antwort: null, DirektAusMail: true }, r?.Bemerkung, Moeglich(t.Ziel));
        }).ToList();
        var fuer = z.Link.PersonId == z.Person ? null
            : await db.Gueltig<Personenname>(Heute).Where(n => n.PersonId == z.Person).Select(n => n.Rufname ?? n.Vorname).FirstOrDefaultAsync(abbruch);
        return new(fuer, alle.First(t => t.EinladungId == z.Link.EinladungId), alle.Where(t => t.EinladungId != z.Link.EinladungId).ToList());
    }

    /// <param name="direktAusMail">Der Link aus der Mail hat sich beim Öffnen selbst abgesendet; dann gelten die Schutzregeln gegen Prüfprogramme (FA-714).</param>
    /// <returns>Was danach gilt; leer = offen.</returns>
    public async Task<Antwort?> AntwortenAsync(string? code, Guid einladungId, Antwort antwort, bool direktAusMail, CancellationToken abbruch = default)
    {
        Gueltig(antwort);
        return await UnterSperreAsync(async () =>
        {
            var z = await OeffnenAsync(code, abbruch);
            if (!z.Termine.TryGetValue(einladungId, out var t))
            {
                throw Ungueltig();
            }

            Moeglich(t.Ziel).Sicherstellen();
            var letzte = (await Rueckmeldungen.LetzteJeZielAsync(db, [Ziel(t.Ziel)], abbruch)).GetValueOrDefault((Ziel(t.Ziel), z.Person));
            if (direktAusMail && antwort == Antwort.Zusage && letzte?.Antwort != Antwort.Zusage && t.Ziel.Lage?.ZugesagtAm > t.Einladung.Vorgang.Zeitpunkt)
            {
                return letzte?.Antwort;   // „Ich könnte“ aus der alten Vorabanfrage ist keine Zusage zum festen Termin; die Seite fragt neu
            }

            // Von der Automatik wieder geöffnet (Spiel verlegt): wie noch nicht beantwortet
            var folge = Sofortantwort.Folge(antwort, letzte is null or { Antwort: null, DirektAusMail: false } ? null : new Antwortstand<Antwort>(letzte.Antwort, letzte.Vorgang.Zeitpunkt, letzte.DirektAusMail), direktAusMail, zeit.GetUtcNow());
            if (folge == Antwortfolge.Unveraendert)
            {
                return letzte?.Antwort;
            }

            Antwort? neu = folge == Antwortfolge.Zuruecknehmen ? null : antwort;
            await EintragenAsync(t.Ziel, t.Einladung.AntwortBis, z.Person, neu, letzte?.Bemerkung, direktAusMail, letzte, LinkVorgang(z.Link), z.Link.PersonId!.Value, null, abbruch);
            return neu;
        }, abbruch);
    }

    /// <summary>„Allen offenen zusagen“: beantwortet nur, wozu es noch keine Antwort gibt.</summary>
    public Task<int> AllenZusagenAsync(string? code, CancellationToken abbruch = default) => UnterSperreAsync(async () =>
    {
        var z = await OeffnenAsync(code, abbruch);
        var letzte = await Rueckmeldungen.LetzteJeZielAsync(db, z.Termine.Values.Select(t => Ziel(t.Ziel)).ToList(), abbruch);
        var offen = z.Termine.Values.Where(t => Moeglich(t.Ziel).Erlaubt && letzte.GetValueOrDefault((Ziel(t.Ziel), z.Person))?.Antwort is null).ToList();
        foreach (var t in offen)
        {
            await EintragenAsync(t.Ziel, t.Einladung.AntwortBis, z.Person, Antwort.Zusage, null, false, letzte.GetValueOrDefault((Ziel(t.Ziel), z.Person)), LinkVorgang(z.Link), z.Link.PersonId!.Value, null, abbruch);
        }

        return offen.Count;
    }, abbruch);

    /// <summary>Freiwilliger Hinweis an die Leitung zur geltenden Antwort.</summary>
    public Task<Antwort?> HinweisAsync(string? code, Guid einladungId, string? hinweis, CancellationToken abbruch = default) => UnterSperreAsync(async () =>
    {
        var z = await OeffnenAsync(code, abbruch);
        if (!z.Termine.TryGetValue(einladungId, out var t))
        {
            throw Ungueltig();
        }

        Moeglich(t.Ziel).Sicherstellen();
        var text = Hinweistext(hinweis);
        var letzte = (await Rueckmeldungen.LetzteJeZielAsync(db, [Ziel(t.Ziel)], abbruch)).GetValueOrDefault((Ziel(t.Ziel), z.Person));
        if (letzte?.Antwort is not { } antwort)
        {
            throw new FachlicherFehler("ANTWORT_FEHLT", "Bitte zuerst zu- oder absagen.");
        }

        if (letzte.Bemerkung != text)
        {
            await EintragenAsync(t.Ziel, t.Einladung.AntwortBis, z.Person, antwort, text, false, letzte, LinkVorgang(z.Link), z.Link.PersonId!.Value, null, abbruch);
        }

        return (Antwort?)antwort;
    }, abbruch);

    /// <summary>Kalenderdatei zu einem Termin, mit derselben Kennung wie im Kalender-Abo (FA-716).</summary>
    public async Task<string> KalenderAsync(string? code, Guid einladungId, CancellationToken abbruch = default)
    {
        var z = await OeffnenAsync(code, abbruch);
        if (!z.Termine.TryGetValue(einladungId, out var t))
        {
            throw Ungueltig();
        }

        Moeglich(t.Ziel).Sicherstellen();
        if (t.Ziel.Vorab)
        {
            throw new FachlicherFehler("NOCH_NICHT_FEST", "Der Termin steht noch nicht fest. Eine Kalenderdatei gibt es, sobald der Verein zugesagt hat.");
        }

        var beschreibung = string.Join("\n", new[] { t.Ziel.Treffpunkt is { } treff ? $"Treffpunkt: {treff}" : null, t.Ziel.Inhalt.Count > 0 ? $"Es geht um: {string.Join(", ", t.Ziel.Inhalt)}" : null, t.Ziel.Barrierefreiheit is { } b ? $"Barrierefreiheit: {b}" : null }.OfType<string>());
        return Kalenderdatei.Erzeugen(t.Ziel.Titel, [new(t.Ziel.Kennung, $"{t.Ziel.Titel} {t.Ziel.Gruppe}", t.Ziel.Datum, t.Ziel.Beginn, t.Ziel.Ort.Length > 0 ? t.Ziel.Ort : null, beschreibung.Length > 0 ? beschreibung : null, t.Ziel.Ende, t.Ziel.Lage is null ? null : true)],
            zeit.GetUtcNow());
    }

    // ---------- Angemeldet ----------

    /// <summary>
    /// Antwort zu einer Aufführung, einem Turnier oder Ligaspiel für sich, für Vertretene oder als Leitung für jemanden aus der Gruppe. Zu Auswärtsturnieren geht das auch, bevor die Leitung einlädt.
    /// </summary>
    /// <param name="zielId">Programmpunkt, Auswärtsteilnahme, eigene Turniermannschaft oder Ligaspiel.</param>
    public async Task<NaechsteSchritte> AngemeldetAsync(Guid zielId, Guid personId, Antwort antwort, string? bemerkung = null, CancellationToken abbruch = default, Guid? abwesenheit = null, Automatikauftrag? auftrag = null)
    {
        Gueltig(antwort);
        var ich = Automatikauftrag.Handelnd(ausfuehrung, auftrag);
        var ziel = await UnterSperreAsync(async () =>
        {
            var einladungen = await db.Q<Einladung>().AsNoTracking().Include(e => e.Vorgang).Zu([zielId]).OrderByDescending(e => e.Vorgang.Zeitpunkt).ToListAsync(abbruch);
            var ziele = await Einladungsziele.FuerAsync(db, Heute, einladungen, abbruch);
            var vertreten = (await auswaerts.AntwortendAsync(ich, abbruch)).Contains(personId);
            var moeglich = einladungen.Where(e => ziele.ContainsKey(e.Id)).Select(e => (Einladung: (Einladung?)e, Ziel: ziele[e.Id])).ToList();
            if (moeglich.Count == 0)
            {
                moeglich.AddRange((await Einladungsziele.SpieleAsync(db, Heute, [zielId], abbruch)).Where(z => z.Art == Zielart.Auswaertsturnier).Select(z => ((Einladung?)null, z)));
            }

            foreach (var (e, z) in moeglich)
            {
                var leitend = (await Terminplanlader.DarfLeitenAsync(turniere, z.EinheitId, abbruch)).Erlaubt;
                var gefragt = e?.PersonId is { } aushilfe ? aushilfe == personId : (await Einladungsziele.EingeladeneAsync(db, Heute, z, abbruch)).Contains(personId)
                    || (leitend && await db.Q<Domain.Turniere.Kadereintrag>().AnyAsync(k => k.AuswaertsteilnahmeId == zielId && k.PersonId == personId, abbruch));
                if (!gefragt || !(vertreten || (e?.PersonId is not null && personId == ich) || leitend))
                {
                    continue;
                }

                Moeglich(z).Sicherstellen();
                var letzte = (await Rueckmeldungen.LetzteJeZielAsync(db, [zielId], abbruch)).GetValueOrDefault((zielId, personId));
                var text = bemerkung is null ? letzte?.Bemerkung : Hinweistext(bemerkung);
                if (letzte?.Antwort != antwort || letzte.Bemerkung != text)
                {
                    await EintragenAsync(z, e?.AntwortBis ?? z.Datum, personId, antwort, text, false, letzte, Automatikauftrag.Vorgang(db, "Rückmeldung zu einem Termin", ausfuehrung, auftrag, zeit), ich, abwesenheit, abbruch);
                }

                return z;
            }

            throw new FachlicherFehler("NICHT_EINGELADEN", "Für diese Person gibt es hier keine Einladung, die Sie beantworten können.");
        }, abbruch);
        if (ziel.Vorab)
        {
            return NaechsteSchritte.Mit($"Notiert, {(antwort == Antwort.Zusage ? "es würde gehen" : "es geht nicht")}: {ziel.Titel}, {ziel.Kurz}. Der Verein sagt Bescheid, sobald er entschieden hat.", new Folgeschritt("Nächste Termine", "/", true));
        }

        return NaechsteSchritte.Mit($"{(antwort == Antwort.Zusage ? "Zugesagt" : "Abgesagt")}: {ziel.Titel}, {ziel.Kurz}.",
            ziel.Art == Zielart.Auswaertsturnier && antwort == Antwort.Zusage ? new Folgeschritt("Mitfahrgelegenheit anbieten oder suchen", $"{ziel.Link}#mitfahren", true) : new Folgeschritt("Nächste Termine", "/", true));
    }

    // ---------- Gemeinsames ----------

    private static Guid Ziel(Einladungsziel z) => z.Id!.Value;

    private static void Gueltig(Antwort antwort)
    {
        if (!Enum.IsDefined(antwort))
        {
            throw new FachlicherFehler("ANTWORT_UNGUELTIG", "Bitte zu- oder absagen.");
        }
    }

    private static string? Hinweistext(string? hinweis) => string.IsNullOrWhiteSpace(hinweis) ? null : hinweis.Trim() is { Length: <= HinweisHoechstens } t ? t
        : throw new FachlicherFehler("HINWEIS_ZU_LANG", $"Der Hinweis hat höchstens {HinweisHoechstens} Zeichen.");

    private Freigabe Moeglich(Einladungsziel z) => Moeglich(z, zeit);

    internal static Freigabe Moeglich(Einladungsziel z, TimeProvider zeit) =>
        z.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", z.Abgelehnt ? "Wir nehmen nicht teil." : "Dieser Termin fällt aus.")
        : Vereinszeit.Lokal(zeit.GetUtcNow()) >= z.BeginntAm ? Freigabe.Nein("BEGONNEN", "Dieser Termin hat schon begonnen. Antworten sind nicht mehr möglich.") : Freigabe.Ja;

    /// <summary>Eine Antwort für alles, was nicht (mehr) gilt: Wer Codes rät, erfährt nichts.</summary>
    private static FachlicherFehler Ungueltig() => new("LINK_UNGUELTIG", "Dieser Link gilt nicht mehr. Bitte in VereinPerfekt anmelden oder die Leitung der Gruppe ansprechen.");

    private Vorgang LinkVorgang(Zugangslink link) => db.NeuerVorgang("Rückmeldung über den Link in der Einladung", ausfuehrung, zeit, zugangslink: link.Id);

    private async Task<Zugriff> OeffnenAsync(string? code, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 200)
        {
            throw Ungueltig();
        }

        var hash = Zugangslink.Hash(code);
        var link = await db.Q<Zugangslink>().AsNoTracking().FirstOrDefaultAsync(l => l.CodeHash == hash && l.Art == Zugangslinkart.Antwort && l.BeendetDurchId == null, abbruch) ?? throw Ungueltig();
        var (ich, person) = (link.PersonId!.Value, link.FuerPersonId!.Value);
        var vorgang = await db.Q<Einladung>().Where(e => e.Id == link.EinladungId).Select(e => e.VorgangId).FirstAsync(abbruch);
        var einladungen = await db.Q<Einladung>().AsNoTracking().Include(e => e.Vorgang).Where(e => e.VorgangId == vorgang && e.VeranstaltungId == null && (e.PersonId == null || e.PersonId == person)).ToListAsync(abbruch);
        // Aushilfen antworten für sich selbst; sonst gilt, was auch angemeldet gälte (Austritt, Ende der Befugnis, Sperre)
        var vertreten = (await auswaerts.AntwortendAsync(ich, abbruch)).Contains(person);
        var ziele = await Einladungsziele.FuerAsync(db, Heute, einladungen, abbruch);
        var termine = new Dictionary<Guid, (Einladung, Einladungsziel)>();
        foreach (var e in einladungen.Where(e => ziele.ContainsKey(e.Id)))
        {
            if (e.PersonId is { } aushilfe ? aushilfe == person && ich == person : vertreten && (await Einladungsziele.EingeladeneAsync(db, Heute, ziele[e.Id], abbruch)).Contains(person))
            {
                termine[e.Id] = (e, ziele[e.Id]);
            }
        }

        return termine.ContainsKey(link.EinladungId!.Value) ? new(link, person, termine) : throw Ungueltig();
    }

    /// <summary>Speichert die Antwort und löst aus, was daran hängt; <paramref name="antwort"/> leer = Frage wieder offen.</summary>
    private async Task EintragenAsync(Einladungsziel ziel, DateOnly antwortBis, Guid person, Antwort? antwort, string? bemerkung, bool direkt, Rueckmeldung? letzte, Vorgang vorgang, Guid ich, Guid? abwesenheit, CancellationToken abbruch)
    {
        var r = new Rueckmeldung { PersonId = person, Antwort = antwort, Bemerkung = bemerkung, DirektAusMail = direkt, AbwesenheitId = abwesenheit }.Zu(ziel);
        r.Durch(vorgang);
        db.Add(r);
        var geaendert = letzte?.Antwort != antwort;
        if (geaendert && antwort == Antwort.Absage && ziel.Schluessel is { } s)
        {
            await anwesenheit.AbsagefolgenAsync(await Terminplanlader.FindenAsync(db, Heute, s, abbruch), ziel.GruppenterminId!.Value, person, ich, abbruch);
        }

        if (geaendert && antwort == Antwort.Absage && ziel.Art == Zielart.Auswaertsturnier)
        {
            await auswaerts.GesucheBeendenAsync(ziel.Id!.Value, person, abbruch);
        }

        if (geaendert && antwort is { } neu)
        {
            await Selbstantworten.WechselMeldenAsync(db, postausgang, zeit, letzte, person, ich, neu, $"{ziel.Titel}, {ziel.Kurz}", ziel.Link, abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        var nachFrist = Heute > antwortBis && antwort is not null;
        // Bei der Vorabanfrage zählt eine Absage nur mit; entschieden wird erst (FA-725)
        if (geaendert && !ziel.Vorab && (nachFrist || (!ziel.Probe && letzte?.Antwort == Antwort.Zusage && antwort != Antwort.Zusage)))
        {
            var kader = await Besetzungspruefung.KaderAsync(db, Heute, ziel, abbruch);
            await LeitungMeldenAsync(db, postausgang, zeit, ziel.EinheitId, ich, "Antwort geändert",
                $"{ziel.Gruppe}, {ziel.Titel}, {ziel.Kurz}: {(antwort switch { Antwort.Zusage => "Jemand sagt noch zu.", Antwort.Absage => "Jemand sagt ab.", _ => "Eine Zusage ist wieder offen." })}{(kader is null ? "" : $" Kader: {kader.Text(false)}.")}",
                "Wer es ist und ob die Besetzung noch passt, steht in VereinPerfekt", Seite(ziel), "Antwort nach der Frist oder Absage nach einer Zusage (FA-715)", abbruch);
            await db.SaveChangesAsync(abbruch);
        }
    }

    /// <summary>Mitteilung an die Leitung einer Gruppe, ohne Gerät eine Mail. Ohne Namen; wer es ist, steht am Termin. Speichert nicht selbst.</summary>
    /// <param name="ausser">Wer es selbst ausgelöst hat, weiß es schon.</param>
    internal static async Task LeitungMeldenAsync(Datenbank db, Postausgang postausgang, TimeProvider zeit, Guid einheitId, Guid? ausser, string titel, string text, string wohin, string link, string regel, CancellationToken abbruch)
    {
        var leitung = await db.Gueltig<Funktion>(Vereinszeit.Heute(zeit)).Where(f => f.EinheitId == einheitId && f.Rolle == Rolle.Uebungsleitung && f.PersonId != ausser).Select(f => f.PersonId).Distinct().ToListAsync(abbruch);
        if (leitung.Count == 0)
        {
            return;
        }

        // Eigener Vorgang ohne Person: Der Vorgang der Rückmeldung wird nach der Frist gelöscht, der Postausgang bleibt
        var vorgang = Vorgang.Neu("Leitung benachrichtigt", zeit.GetUtcNow(), Kanal.Automatik, regel: regel);
        db.Add(vorgang);
        var mitGeraet = await postausgang.PushEinstellenAsync(vorgang, leitung, titel, text, link, "Rückmeldung", abbruch);
        foreach (var (person, mail) in await postausgang.MailadressenAsync(leitung.Where(p => !mitGeraet.Contains(p)).ToList(), abbruch))
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, titel, $"{text}\n\n{wohin}: {link}", "Rückmeldung");
        }
    }

    /// <summary>Seite der Leitung mit Antworten und Besetzung.</summary>
    internal static string Seite(Einladungsziel ziel) => $"regeltermin/zusagen/{ziel.EinheitId}/{ziel.Schluesseltext}";

    private async Task<T> UnterSperreAsync<T>(Func<Task<T>> aktion, CancellationToken abbruch)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var ergebnis = await aktion();
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return ergebnis;
    }
}
