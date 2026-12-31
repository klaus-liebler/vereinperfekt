using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Veranstaltungen;

/// <summary>Eine eingeladene Person mit ihrer letzten Antwort.</summary>
/// <param name="Mitgebracht">Weitere Menschen ohne eigene Einladung, z. B. eine Begleitperson.</param>
public sealed record Gastzeile(Guid PersonId, string Name, Antwort? Antwort, int Mitgebracht, string? Bemerkung);

/// <param name="Antworten">Ob noch geantwortet werden kann.</param>
/// <param name="Meine">Ich selbst und wen ich vertrete, soweit eingeladen.</param>
/// <param name="Alle">Nur für die Leitung: alle Eingeladenen.</param>
/// <param name="Einladbar">Nur für die Leitung: Einheiten, die noch nicht eingeladen sind.</param>
public sealed record Einladungsansicht(string? Text, DateOnly? AntwortBis, Freigabe Antworten, IReadOnlyList<Gastzeile> Meine, IReadOnlyList<Gastzeile>? Alle, IReadOnlyList<Einheitsangaben> Einladbar)
{
    /// <summary>Erwartete Menschen: Zusagen und wen sie mitbringen.</summary>
    public int Erwartet => Alle?.Where(z => z.Antwort == Domain.Termine.Antwort.Zusage).Sum(z => 1 + z.Mitgebracht) ?? 0;
}

/// <summary>Einladung zu Festen und Feiern mit Zu- und Absage, auch für Kinder und Begleitpersonen (UC-1410, FA-1413).</summary>
public sealed class EinladungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen, AuswaertsDienst familie, Postausgang postausgang)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Einladungsansicht> AnsichtAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var v = await veranstaltungen.SehenAsync(veranstaltungId, abbruch);
        var leiten = (await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt;
        var einladungen = await db.Q<Einladung>().AsNoTracking().Include(e => e.Vorgang).Where(e => e.VeranstaltungId == veranstaltungId).ToListAsync(abbruch);
        var letzte = einladungen.OrderBy(e => e.Vorgang.Zeitpunkt).ThenBy(e => e.Id).LastOrDefault();
        var vertreten = await familie.AntwortendAsync(ich, abbruch);
        var eingeladen = await EingeladeneAsync(db, einladungen.Select(e => e.EinheitId!.Value).ToList(), leiten ? null : vertreten, Heute, abbruch);
        var antworten = await LetzteAsync(db, [veranstaltungId], eingeladen, abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, eingeladen, abbruch);
        var zeilen = eingeladen.Select(p =>
        {
            var r = antworten.GetValueOrDefault((veranstaltungId, p));
            return new Gastzeile(p, namen.GetValueOrDefault(p, "?"), r?.Antwort, r?.Mitgebracht ?? 0, r?.Bemerkung);
        }).OrderBy(z => z.Name, StringComparer.CurrentCulture).ToList();
        var schon = einladungen.Select(e => e.EinheitId).ToHashSet();
        return new(letzte?.Text, einladungen.Count == 0 ? null : einladungen.Max(e => e.AntwortBis), AntwortenDarf(v),
            zeilen.Where(z => vertreten.Contains(z.PersonId)).ToList(), leiten ? zeilen : null,
            leiten && !v.Beendet && v.LetzterTag >= Heute ? (await EinheitenUnterAsync(db, Heute, v.EinheitId, abbruch)).Where(e => !schon.Contains(e.EinheitId)).ToList() : []);
    }

    /// <summary>Lädt die Mitglieder einer Einheit ein; für Kinder bekommen die Eltern die Mail.</summary>
    public async Task<NaechsteSchritte> EinladenAsync(Guid veranstaltungId, Guid einheitId, string text, DateOnly antwortBis, CancellationToken abbruch = default)
    {
        var v = await veranstaltungen.ZumLeitenAsync(veranstaltungId, abbruch);
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2000)
        {
            throw new FachlicherFehler("TEXT_FEHLT", "Bitte ein paar Worte zur Einladung schreiben (höchstens 2.000 Zeichen).");
        }

        if (antwortBis < Heute || antwortBis > v.ErsterTag)
        {
            throw new FachlicherFehler("ANTWORTFRIST", "Um Antwort bitten können Sie ab heute bis zum Beginn der Veranstaltung.");
        }

        if ((await EinheitenUnterAsync(db, Heute, v.EinheitId, abbruch)).All(e => e.EinheitId != einheitId))
        {
            throw new FachlicherFehler("EINHEIT_UNGUELTIG", "Einladen können Sie die veranstaltende Einheit und ihre Gruppen.");
        }

        if ((await Termine.Terminstaende.LadenAsync(db, [veranstaltungId], abbruch)).GetValueOrDefault(veranstaltungId)?.Stand == Terminzusage.Angefragt)
        {
            throw new FachlicherFehler("VORABANFRAGE", "Dieser Termin ist noch eine Vorabanfrage. Bitte erst entscheiden, ob wir teilnehmen, dann einladen.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Einladung:{veranstaltungId}", abbruch);
        var schon = await db.Q<Einladung>().Where(e => e.VeranstaltungId == veranstaltungId).Select(e => e.EinheitId!.Value).ToListAsync(abbruch);
        if (schon.Contains(einheitId))
        {
            throw new FachlicherFehler("SCHON_EINGELADEN", "Diese Gruppe ist schon eingeladen.");
        }

        // Wer schon über eine andere Gruppe eingeladen ist, bekommt keine zweite Mail.
        var neu = await EingeladeneAsync(db, [einheitId], null, Heute, abbruch);
        neu.ExceptWith(await EingeladeneAsync(db, schon, null, Heute, abbruch));
        var vorgang = db.NeuerVorgang("Zur Veranstaltung eingeladen", ausfuehrung, zeit);
        var e = new Einladung { VeranstaltungId = veranstaltungId, EinheitId = einheitId, AntwortBis = antwortBis, Text = text.Trim() };
        e.Durch(vorgang);
        db.Add(e);
        var anzahl = await SchichtDienst.BenachrichtigenAsync(db, postausgang, vorgang, Heute, neu, v.Id, $"Einladung: {v.Name}",
            $"{e.Text}\n\nWann: {v.Zeitraum()}{(v.Beginn is { } um ? $", {um:HH:mm} Uhr" : "")}\nWo: {v.Ort}{(v.Barrierefreiheit is { } b ? $"\nBarrierefreiheit: {b}" : "")}\n\n" +
            $"Bitte sagen Sie bis zum {antwortBis:dd.MM.yyyy} in VereinPerfekt unter „Veranstaltungen“ zu oder ab, für jedes eingeladene Familienmitglied. " +
            "Eine Begleitperson ist willkommen, tragen Sie sie einfach mit ein.", abbruch, "Einladung");
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return VeranstaltungsDienst.Schritte(veranstaltungId, $"{neu.Count} {(neu.Count == 1 ? "Mitglied ist" : "Mitglieder sind")} eingeladen, {anzahl} {(anzahl == 1 ? "Person bekommt" : "Personen bekommen")} Post.");
    }

    /// <param name="mitgebracht">Weitere Menschen ohne eigene Einladung; <c>null</c> = wie bisher angegeben.</param>
    public async Task<NaechsteSchritte> AntwortenAsync(Guid veranstaltungId, Guid personId, Antwort antwort, int? mitgebracht = null, string? bemerkung = null, CancellationToken abbruch = default, Guid? abwesenheit = null, Automatikauftrag? auftrag = null)
    {
        var ich = Automatikauftrag.Handelnd(ausfuehrung, auftrag);
        var v = await veranstaltungen.LadenAsync(veranstaltungId, abbruch);
        var leiten = (await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt;
        if (!leiten && !(await familie.AntwortendAsync(ich, abbruch)).Contains(personId))
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Antworten können Sie für sich und für Menschen, die Sie vertreten.");
        }

        AntwortenDarf(v).Sicherstellen();
        var einheiten = await db.Q<Einladung>().Where(e => e.VeranstaltungId == veranstaltungId).Select(e => e.EinheitId!.Value).ToListAsync(abbruch);
        if (!(await EingeladeneAsync(db, einheiten, [personId], Heute, abbruch)).Contains(personId))
        {
            throw new FachlicherFehler("NICHT_EINGELADEN", "Für diese Person gibt es keine Einladung.");
        }

        var bisher = (await LetzteAsync(db, [veranstaltungId], [personId], abbruch)).GetValueOrDefault((veranstaltungId, personId));
        var mit = antwort == Antwort.Absage ? 0 : mitgebracht ?? bisher?.Mitgebracht ?? 0;
        var text = mitgebracht is null && bemerkung is null ? bisher?.Bemerkung : VersammlungsDienst.Leer(bemerkung);
        if (mit is < 0 or > Einladungsregeln.HoechstensMitgebracht || text?.Length > 300)
        {
            throw new FachlicherFehler("ANTWORT_UNGUELTIG", $"Mitbringen können Sie bis zu {Einladungsregeln.HoechstensMitgebracht} Menschen; die Bemerkung hat höchstens 300 Zeichen.");
        }

        var r = new Rueckmeldung { VeranstaltungId = veranstaltungId, PersonId = personId, Antwort = antwort, Mitgebracht = mit, Bemerkung = text, AbwesenheitId = abwesenheit };
        r.Durch(Automatikauftrag.Vorgang(db, antwort == Antwort.Zusage ? "Zusage Veranstaltung" : "Absage Veranstaltung", ausfuehrung, auftrag, zeit));
        db.Add(r);
        if (bisher?.Antwort != antwort)
        {
            await Personen.Selbstantworten.WechselMeldenAsync(db, postausgang, zeit, bisher, personId, ich, antwort, $"{v.Name}, {v.Zeitraum()}", $"veranstaltungen/{veranstaltungId}", abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        return VeranstaltungsDienst.Schritte(veranstaltungId, antwort == Antwort.Absage ? "Schade! Die Absage ist gespeichert." : mit > 0 ? $"Wir freuen uns auf {1 + mit} Menschen." : "Wir freuen uns. Die Zusage ist gespeichert.");
    }

    // ---- Auch für „Heute“ ----

    /// <summary>Mitglieder dieser Einheiten; mit <paramref name="nur"/> nur aus diesem Kreis.</summary>
    internal static async Task<HashSet<Guid>> EingeladeneAsync(Datenbank db, IReadOnlyCollection<Guid> einheiten, IReadOnlyCollection<Guid>? nur, DateOnly heute, CancellationToken abbruch) =>
        einheiten.Count == 0 ? [] : (await db.Gueltig<Mitgliedschaft>(heute).Where(m => einheiten.Contains(m.EinheitId) && (nur == null || nur.Contains(m.PersonId))).Select(m => m.PersonId).ToListAsync(abbruch)).ToHashSet();

    internal static async Task<Dictionary<(Guid Veranstaltung, Guid Person), Rueckmeldung>> LetzteAsync(Datenbank db, IReadOnlyCollection<Guid> veranstaltungen, IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        (await db.Q<Rueckmeldung>().AsNoTracking().Include(r => r.Vorgang).Where(r => r.VeranstaltungId != null && veranstaltungen.Contains(r.VeranstaltungId.Value) && personen.Contains(r.PersonId)).ToListAsync(abbruch))
        .GroupBy(r => (r.VeranstaltungId!.Value, r.PersonId)).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Vorgang.Zeitpunkt).ThenBy(r => r.Id).Last());

    /// <summary>Die Einheit und alles darunter, ohne Gremien.</summary>
    internal static async Task<IReadOnlyList<Einheitsangaben>> EinheitenUnterAsync(Datenbank db, DateOnly heute, Guid einheitId, CancellationToken abbruch)
    {
        var alle = await db.Gueltig<Einheitsangaben>(heute).AsNoTracking().ToListAsync(abbruch);
        var unter = new HashSet<Guid> { einheitId };
        while (alle.Where(e => e.UebergeordneteEinheitId is { } o && unter.Contains(o)).Select(e => e.EinheitId).Any(unter.Add))
        {
        }

        return alle.Where(e => unter.Contains(e.EinheitId) && e.Art != Einheitsart.Gremium).OrderBy(e => e.EinheitId != einheitId).ThenBy(e => e.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Die Frist ist eine Bitte: Wer später antwortet, hilft der Planung immer noch.</summary>
    private Freigabe AntwortenDarf(Veranstaltung v) => v.Beendet ? Freigabe.Nein("ABGESAGT", "Diese Veranstaltung ist abgesagt.")
        : v.LetzterTag < Heute ? Freigabe.Nein("VORBEI", "Die Veranstaltung ist vorbei.") : Freigabe.Ja;

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
}
