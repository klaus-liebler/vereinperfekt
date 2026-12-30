using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Application.Termine;

/// <summary>Lädt, was der <see cref="Terminplan"/> zum Rechnen braucht; eine Stelle für Training, Belegung, „Heute“ und Kalender.</summary>
internal static class Terminplanlader
{
    /// <summary>Änderungen an der Belegung laufen nacheinander, damit zwei gleichzeitige Eingaben sich gegenseitig sehen.</summary>
    public const string Sperre = "raumbelegung";

    public static async Task<Terminplan> LadenAsync(Datenbank db, DateOnly heute, DateOnly von, CancellationToken abbruch) => new(
        await db.Q<Regeltermin>().AsNoTracking().ToListAsync(abbruch),
        await db.Q<Regelterminangaben>().AsNoTracking().Where(a => a.ErsetztDurchId == null).ToListAsync(abbruch),
        await db.Q<Gruppentermin>().AsNoTracking().Include(g => g.BeendetDurch).Where(g => g.Datum >= von || g.NeuesDatum >= von).ToListAsync(abbruch),
        await db.Q<Ferienzeit>().AsNoTracking().Where(s => s.BeendetDurchId == null && s.Bis >= von).ToListAsync(abbruch),
        await db.Q<Raumsperre>().AsNoTracking().Where(s => s.BeendetDurchId == null && s.Bis >= von).ToListAsync(abbruch),
        await ReservierungenAsync(db, von, abbruch),
        await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch),
        new(await db.Gueltig<Raumangaben>(heute).ToDictionaryAsync(r => r.RaumId, r => r.UebergeordneterRaumId, abbruch)));

    private static Task<List<Raumreservierung>> ReservierungenAsync(Datenbank db, DateOnly von, CancellationToken abbruch)
    {
        var ab = von == DateOnly.MinValue ? DateTimeOffset.MinValue : new DateTimeOffset(von.AddDays(-1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return db.Q<Raumreservierung>().AsNoTracking().Where(r => r.BeendetDurchId == null && r.Ende >= ab).ToListAsync(abbruch);
    }

    public static async Task<Terminvorkommen> FindenAsync(Datenbank db, DateOnly heute, Terminschluessel s, CancellationToken abbruch) =>
        (await LadenAsync(db, heute, Frueheste(s, heute), abbruch)).Finden(s) ?? throw NichtGefunden();

    /// <summary>Ab wann der Plan geladen werden muss: Ein Termin kann auch vorverlegt sein; Zusatztermine kennen ihren Tag erst aus der Datenbank.</summary>
    private static DateOnly Frueheste(Terminschluessel s, DateOnly heute) => s.Plantag is not { } p ? DateOnly.MinValue : p < heute ? p : heute;

    public static FachlicherFehler NichtGefunden() => new("TERMIN_UNBEKANNT", "Diesen Termin gibt es nicht (mehr).");

    /// <summary>Die gespeicherte Zeile zum Termin; bei einem Regeltermin entsteht sie, sobald es zu dem Tag etwas zu speichern gibt.</summary>
    public static async Task<(Gruppentermin Termin, bool Neu)> GruppenterminAsync(Datenbank db, Terminschluessel s, Vorgang vorgang, CancellationToken abbruch)
    {
        if (s.Plantag is not { } tag)
        {
            return (await db.Q<Gruppentermin>().FirstAsync(x => x.Id == s.Id, abbruch), false);
        }

        if ((db.Set<Gruppentermin>().Local.FirstOrDefault(x => x.RegelterminId == s.Id && x.Datum == tag)
             ?? await db.Q<Gruppentermin>().FirstOrDefaultAsync(x => x.RegelterminId == s.Id && x.Datum == tag, abbruch)) is { } g)
        {
            return (g, false);
        }

        g = new Gruppentermin { RegelterminId = s.Id, Datum = tag };
        g.AngelegtVon(vorgang);
        db.Add(g);
        return (g, true);
    }

    /// <summary>Prüft Anlass und Zeitraum einer neuen Ausfallzeit; liefert den bereinigten Anlass.</summary>
    public static string AnlassPruefen(string? anlass, DateOnly von, DateOnly bis, DateOnly heute) =>
        anlass?.Trim() is { Length: > 0 and <= 100 } text && bis >= von && bis >= heute && bis <= von.AddDays(730) ? text
        : throw new FachlicherFehler("ZEITRAUM_UNGUELTIG", "Bitte Anlass und Zeitraum (nicht vorbei, höchstens zwei Jahre) angeben.");

    /// <summary>Speichert eine neue Ausfallzeit und sagt, welche Termine dadurch ausfallen.</summary>
    public static async Task<NaechsteSchritte> EintragenAsync(Datenbank db, Ausfallzeit zeitraum, DateOnly heute, CancellationToken abbruch)
    {
        db.Add(zeitraum);
        await db.SaveChangesAsync(abbruch);
        var ab = zeitraum.Von > heute ? zeitraum.Von : heute;
        var betroffen = (await LadenAsync(db, heute, ab, abbruch)).Vorkommen(ab, zeitraum.Bis).Where(v => v.Ausfall == zeitraum.Bezeichnung).ToList();
        var gruppen = await db.Gueltig<Einheitsangaben>(heute).ToDictionaryAsync(x => x.EinheitId, x => x.Name, abbruch);
        // Reservierungen fallen nicht von selbst weg; wer sperrt, spricht mit den Verantwortlichen
        var reserviert = zeitraum is not Raumsperre s ? 0 : await LadenAsync(db, heute, ab, abbruch) is var plan
            ? Belegungsregeln.ImWeg(new("neu", s.RaumId, ab.ToDateTime(TimeOnly.MinValue), s.Bis.AddDays(1).ToDateTime(TimeOnly.MinValue), ""), plan.Reservierungen.Select(Terminplan.Belegung), plan.Raeume).Count : 0;
        var zusatz = reserviert == 0 ? "" : $" {(reserviert == 1 ? "Eine Reservierung fällt" : $"{reserviert} Reservierungen fallen")} in diese Zeit; bitte aufheben, dann bekommen die Personen Bescheid.";
        return NaechsteSchritte.Mit((betroffen.Count == 0 ? $"„{zeitraum.Bezeichnung}“ ist eingetragen; kein Termin ist betroffen."
                : $"„{zeitraum.Bezeichnung}“ ist eingetragen. Es fallen aus: {string.Join(", ", betroffen.GroupBy(v => v.EinheitId).Select(g => $"{gruppen.GetValueOrDefault(g.Key, "?")} ({g.Count()}×)"))}.") + zusatz,
            new Folgeschritt("Gruppen informieren", "nachrichten", true), new Folgeschritt("Belegungsplan ansehen", "regeltermin/belegung"));
    }

    public static async Task<NaechsteSchritte> AufhebenAsync(Datenbank db, Ausfallzeit zeitraum, Vorgang vorgang, CancellationToken abbruch)
    {
        zeitraum.BeendetVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{zeitraum.Bezeichnung}“ ist aufgehoben; die Termine finden wieder statt.", new Folgeschritt("Gruppen informieren", "nachrichten", true));
    }

    /// <summary>Wer Turniere einer Einheit leitet, plant auch ihre Termine; nur die Erklärung lautet anders.</summary>
    public static async Task<Freigabe> DarfLeitenAsync(TurnierDienst turniere, Guid einheit, CancellationToken abbruch)
    {
        var f = await turniere.DarfEinheitLeitenAsync(einheit, abbruch);
        return f.Erlaubt || f.Grundcode == "NICHT_ANGEMELDET" ? f
            : Freigabe.Nein("KEINE_GRUPPENLEITUNG", "Termine einer Gruppe plant ihre Übungs-, Jugend- oder Abteilungsleitung, der Vorstand oder die Geschäftsführung.",
                "Leitung der Gruppe, Vorstand, Geschäftsführung");
    }
}

/// <summary>Ein Termin für die Anzeige; <paramref name="Bezeichnung"/> ist die der Gruppe an diesem Tag (FA-235). <paramref name="Ausfallgrund"/> sehen nur die Gruppe, ihre Familien und die Leitung.</summary>
public sealed record Trainingszeile(Terminschluessel Schluessel, Guid EinheitId, string Gruppe, DateOnly Datum, TimeOnly Beginn, TimeOnly Ende, RaumAnsicht? Raum,
    bool Verlegt, bool FaelltAus, string? Ausfallgrund, string? Hinweis, string? Feiertag, string Bezeichnung);

/// <summary>Regeltermin mit seiner heute geltenden oder nächsten Fassung und angekündigten Änderungen.</summary>
public sealed record RegelterminZeile(Guid Id, Guid EinheitId, string Gruppe, Regelterminangaben Angaben, RaumAnsicht? Raum, IReadOnlyList<Regelterminangaben> Spaeter,
    bool DarfAendern);

public sealed record TrainingAnsicht(IReadOnlyList<(Guid Id, string Name)> Gruppen, Guid? Gruppe, IReadOnlyList<Trainingszeile> Termine,
    IReadOnlyList<RegelterminZeile> Regeltermine);

public sealed record TerminAnsicht(Trainingszeile Termin, DateOnly? Plantag, Freigabe Aendern, string? Vertretung = null);

/// <param name="TrotzBelegung">Die Leitung weiß, dass der Raum schon belegt ist, und teilt ihn sich mit der anderen Gruppe.</param>
public sealed record RegelterminEntwurf(Wochentag Wochentag, TimeOnly Beginn, TimeOnly Ende, Guid? RaumId, bool AuchInFerien, DateOnly Ab, DateOnly? BisEinschliesslich,
    bool TrotzBelegung = false);

/// <summary>
/// Regeltermine, Zusatztermine, Ausfall und Verlegung (UC-701, UC-702, FA-702). Änderungen gelten nur für die Zukunft. Wie der Termin heißt
/// (Training, Probe, Sitzung), sagen <see cref="Terminbegriffe"/> je Gruppe und Tag.
/// </summary>
public sealed class TrainingDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, NachrichtenDienst nachrichten,
    Auswaerts.AuswaertsDienst auswaerts, Postausgang postausgang)
{
    public const int Vorschautage = 28;

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private Task<Freigabe> DarfLeitenAsync(Guid einheit, CancellationToken abbruch) => Terminplanlader.DarfLeitenAsync(turniere, einheit, abbruch);

    private Task<Vereinsprofil> ProfilAsync(CancellationToken abbruch) => VereinsprofilDienst.ProfilAsync(db, Heute, abbruch);

    private async Task<string> BezeichnungAsync(Guid einheit, DateOnly tag, CancellationToken abbruch) => (await VereinsprofilDienst.TerminAsync(db, einheit, tag, abbruch)).Einzahl;

    /// <summary>
    /// Wie die Übersicht der Termine für eine Person heißt (FA-235), z. B. im Menü: Haben alle ihre Gruppen (auch die ihrer Kinder) dieselbe Bezeichnung, diese; sonst und mit einer
    /// Funktion im ganzen Verein die des Vereins.
    /// </summary>
    public async Task<Terminbegriff> UebersichtsbegriffAsync(Guid person, CancellationToken abbruch = default)
    {
        var begriffe = await VereinsprofilDienst.BegriffeAsync(db, abbruch);
        var aemter = await (from f in db.Gueltig<Funktion>(Heute) join e in db.Gueltig<Einheitsangaben>(Heute) on f.EinheitId equals e.EinheitId where f.PersonId == person
            select new { f.EinheitId, f.Rolle, e.Art, e.UebergeordneteEinheitId }).ToListAsync(abbruch);
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).ToListAsync(abbruch);
        // Auch Vorstand und Kasse: Ihr Amt hängt an einem Gremium direkt unter dem Verein; wer dort nur Mitglied ist, zählt nicht
        return aemter.Any(a => a.Art is Einheitsart.Verein || (a.Art is Einheitsart.Gremium && a.Rolle != Rolle.Gremiumsmitglied && a.UebergeordneteEinheitId is { } u && verein.Contains(u))) ? begriffe.Verein(Heute) : begriffe.Gemeinsam((await MeineGruppenAsync(person, abbruch)).Union(aemter.Select(a => a.EinheitId)), Heute);
    }

    /// <summary>Gruppen, für die die angemeldete Person Termine anlegen darf.</summary>
    public async Task<IReadOnlyList<Einheitsangaben>> PlanbareGruppenAsync(CancellationToken abbruch = default) =>
        (await PlanbareEinheitenAsync(abbruch)).Where(e => e.Art != Einheitsart.Verein).ToList();

    /// <summary>Wie <see cref="PlanbareGruppenAsync"/>, dazu der ganze Verein (für Ferien).</summary>
    public Task<IReadOnlyList<Einheitsangaben>> PlanbareEinheitenAsync(CancellationToken abbruch = default) => turniere.EinheitenZumLeitenAsync(abbruch);

    /// <summary>Gruppen, die die Person angehen: eigene, die der vertretenen und begleiteten Personen und die selbst geleiteten.</summary>
    private async Task<HashSet<Guid>> MeineGruppenAsync(Guid ich, CancellationToken abbruch)
    {
        var personen = (await auswaerts.VertreteneAsync(ich, abbruch)).Append(ich).ToHashSet();
        return (await db.Gueltig<Mitgliedschaft>(Heute).Where(m => personen.Contains(m.PersonId) && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.EinheitId).ToListAsync(abbruch))
            .Concat(await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich && f.Rolle == Rolle.Uebungsleitung).Select(f => f.EinheitId).ToListAsync(abbruch)).ToHashSet();
    }

    /// <summary>Termine der nächsten vier Wochen und die Regeltermine, für die eigenen Gruppen oder für eine gewählte.</summary>
    public Task<TrainingAnsicht> AnsichtAsync(Guid? gruppe = null, CancellationToken abbruch = default) => AnsichtAsync(Heute, Heute.AddDays(Vorschautage - 1), gruppe, abbruch: abbruch);

    /// <param name="alle">Alle Gruppen statt nur der eigenen; Gründe und Hinweise bleiben den Beteiligten.</param>
    public async Task<TrainingAnsicht> AnsichtAsync(DateOnly von, DateOnly bis, Guid? gruppe = null, bool alle = false, CancellationToken abbruch = default)
    {
        var meine = await MeineGruppenAsync(Angemeldet(), abbruch);
        var plan = await Terminplanlader.LadenAsync(db, Heute, von < Heute ? von : Heute, abbruch);
        var namen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var mitTerminen = plan.Regeltermine.Select(r => r.EinheitId).Concat(plan.Gruppentermine.Select(g => g.EinheitId).OfType<Guid>()).Where(namen.ContainsKey).ToHashSet();
        var gewaehlt = gruppe is { } g && namen.ContainsKey(g) ? [g] : alle ? mitTerminen : meine;
        var raeume = (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).ToDictionary(r => r.Id);
        var profil = await ProfilAsync(abbruch);
        var begriffe = await VereinsprofilDienst.BegriffeAsync(db, abbruch);
        var leitung = new Dictionary<Guid, bool>();
        foreach (var e in gewaehlt.Where(mitTerminen.Contains))
        {
            leitung[e] = (await DarfLeitenAsync(e, abbruch)).Erlaubt;
        }

        var termine = plan.Vorkommen(von, bis, gewaehlt)
            .Select(v => Zeile(v, profil, begriffe, namen, raeume, meine.Contains(v.EinheitId) || leitung.GetValueOrDefault(v.EinheitId))).ToList();
        var regeltermine = plan.Regeltermine.Where(r => gewaehlt.Contains(r.EinheitId)).Select(r =>
            {
                var versionen = plan.Angaben.Where(a => a.RegelterminId == r.Id && (a.GueltigBis is null || a.GueltigBis > Heute)).OrderBy(a => a.GueltigVon).ToList();
                return versionen.Count == 0 ? null : new RegelterminZeile(r.Id, r.EinheitId, namen.GetValueOrDefault(r.EinheitId, "?"), versionen[0],
                    versionen[0].RaumId is { } x ? raeume.GetValueOrDefault(x) : null, versionen.Skip(1).ToList(), leitung.GetValueOrDefault(r.EinheitId));
            }).OfType<RegelterminZeile>().OrderBy(r => r.Gruppe, StringComparer.CurrentCulture).ThenBy(r => r.Angaben.Wochentag).ThenBy(r => r.Angaben.Beginn).ToList();
        return new(mitTerminen.Select(e => (e, namen[e])).OrderBy(x => x.Item2, StringComparer.CurrentCulture).ToList(),
            gruppe, termine, regeltermine);
    }

    private static Trainingszeile Zeile(Terminvorkommen v, Vereinsprofil profil, Terminbegriffe begriffe, Dictionary<Guid, string> namen, Dictionary<Guid, RaumAnsicht> raeume, bool betroffen) =>
        new(v.Schluessel, v.EinheitId, namen.GetValueOrDefault(v.EinheitId, "?"), v.Datum, v.Beginn, v.Ende, v.RaumId is { } r ? raeume.GetValueOrDefault(r) : null,
            v.Verlegt, v.Ausfall is not null, betroffen ? v.Ausfall : null, betroffen ? v.Abweichung?.Hinweis : null, profil.Feiertag(v.Datum), begriffe.Fuer(v.EinheitId, v.Datum).Einzahl);

    public async Task<TerminAnsicht> TerminAsync(Terminschluessel schluessel, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        var namen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var raeume = (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).ToDictionary(r => r.Id);
        var leiten = await DarfLeitenAsync(v.EinheitId, abbruch);
        var vertritt = await Vertretungen.AngenommenAsync(db, v.Abweichung?.Id, abbruch);
        var betroffen = leiten.Erlaubt || vertritt == ich || (await MeineGruppenAsync(ich, abbruch)).Contains(v.EinheitId);
        var vertretung = betroffen && vertritt is not null ? await db.Gueltig<Domain.Personen.Personenname>(Heute).FirstOrDefaultAsync(n => n.PersonId == vertritt, abbruch) : null;
        var profil = await ProfilAsync(abbruch);
        return new(Zeile(v, profil, await VereinsprofilDienst.BegriffeAsync(db, abbruch), namen, raeume, betroffen), schluessel.Plantag is { } p && p != v.Datum ? p : null,
            leiten.Erlaubt && v.Datum < Heute ? Vorbei : leiten, vertretung?.Anzeigename);
    }

    private static readonly Freigabe Vorbei = Freigabe.Nein("VORBEI", "Der Termin ist vorbei; geändert werden nur kommende Termine.");

    private static FachlicherFehler NichtGefunden() => Terminplanlader.NichtGefunden();

    /// <summary>Regeltermin zum Bearbeiten, nur für die Leitung.</summary>
    public async Task<RegelterminZeile> RegelterminAsync(Guid id, CancellationToken abbruch = default)
    {
        var r = await db.Q<Regeltermin>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw NichtGefunden();
        (await DarfLeitenAsync(r.EinheitId, abbruch)).Sicherstellen();
        return (await AnsichtAsync(r.EinheitId, abbruch)).Regeltermine.FirstOrDefault(x => x.Id == id)
               ?? throw new FachlicherFehler("BEENDET", "Dieser Regeltermin ist beendet. Bitte einen neuen anlegen.");
    }

    public async Task<Ergebnis<Guid>> AnlegenAsync(Guid einheitId, RegelterminEntwurf entwurf, CancellationToken abbruch = default)
    {
        await GruppePruefenAsync(einheitId, abbruch);
        return await AendernAsync(new Regeltermin { EinheitId = einheitId }, true, entwurf, abbruch);
    }

    /// <summary>
    /// Ändert den Regeltermin ab einem Tag, der nicht in der Vergangenheit liegt. Mit Enddatum gilt danach wieder, was vorher für die Zeit
    /// danach eingetragen war (z. B. nur über den Winter in der Halle).
    /// </summary>
    public async Task<Ergebnis<Guid>> AendernAsync(Guid regelterminId, RegelterminEntwurf entwurf, CancellationToken abbruch = default)
    {
        var r = await db.Q<Regeltermin>().FirstOrDefaultAsync(x => x.Id == regelterminId, abbruch) ?? throw NichtGefunden();
        (await DarfLeitenAsync(r.EinheitId, abbruch)).Sicherstellen();
        return await AendernAsync(r, false, entwurf, abbruch);
    }

    private async Task<Ergebnis<Guid>> AendernAsync(Regeltermin r, bool neu, RegelterminEntwurf e, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!Enum.IsDefined(e.Wochentag) || !Terminplan.ZeitenGueltig(e.Beginn, e.Ende) || e.BisEinschliesslich < e.Ab)
        {
            throw new FachlicherFehler("ZEITEN_UNGUELTIG", "Bitte Wochentag, Beginn und Ende angeben (über Mitternacht höchstens 12 Stunden); „gilt bis“ darf nicht vor „gilt ab“ liegen.");
        }

        ZukunftPruefen(e.Ab);
        await RaumPruefenAsync(e.RaumId, abbruch);
        return await BelegenAsync(async () =>
        {
            var vorgang = db.NeuerVorgang(neu ? "Regeltermin angelegt" : "Regeltermin geändert", ausfuehrung, zeit, e.TrotzBelegung ? "Raum wird geteilt" : null);
            if (neu)
            {
                db.Add(r);
            }

            var versionen = await db.Q<Regelterminangaben>().Where(a => a.RegelterminId == r.Id && a.ErsetztDurchId == null).ToListAsync(abbruch);
            db.Anwenden(Zeitachse.Setzen(versionen,
                new Regelterminangaben { RegelterminId = r.Id, Wochentag = e.Wochentag, Beginn = e.Beginn, Ende = e.Ende, RaumId = e.RaumId, AuchInFerien = e.AuchInFerien },
                e.Ab, e.BisEinschliesslich?.AddDays(1), vorgang, neu ? Erfassungsart.Ersterfassung : Erfassungsart.AenderungAbDatum));
            await db.SaveChangesAsync(abbruch);
            return r.Id;
        }, v => v.Schluessel.Id == r.Id, e.Ab, e.BisEinschliesslich, e.TrotzBelegung, async () => NaechsteSchritte.Mit(
            $"{await BezeichnungAsync(r.EinheitId, e.Ab, abbruch)} {e.Wochentag} {e.Beginn:HH:mm}–{e.Ende:HH:mm} Uhr gilt ab {e.Ab:dd.MM.yyyy}.",
            new Folgeschritt("Gruppe informieren", "nachrichten", true), new Folgeschritt("Termine ansehen", $"regeltermin?gruppe={r.EinheitId}")), abbruch);
    }

    /// <summary>Beendet den Regeltermin; am angegebenen Tag findet er schon nicht mehr statt.</summary>
    public async Task<NaechsteSchritte> BeendenAsync(Guid regelterminId, DateOnly ab, CancellationToken abbruch = default)
    {
        var r = await db.Q<Regeltermin>().FirstOrDefaultAsync(x => x.Id == regelterminId, abbruch) ?? throw NichtGefunden();
        (await DarfLeitenAsync(r.EinheitId, abbruch)).Sicherstellen();
        ZukunftPruefen(ab);
        var versionen = await db.Q<Regelterminangaben>().Where(a => a.RegelterminId == r.Id && a.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(versionen, null, ab, null, db.NeuerVorgang("Regeltermin beendet", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Der Regeltermin endet vor dem {ab:dd.MM.yyyy}.", new Folgeschritt("Gruppe informieren", "nachrichten", true));
    }

    /// <summary>Zusatztermin, z. B. Generalprobe oder Ferientraining.</summary>
    public async Task<Ergebnis<Terminschluessel>> ZusatzterminAsync(Guid einheitId, DateOnly datum, TimeOnly beginn, TimeOnly ende, Guid? raumId, string? hinweis,
        bool trotzBelegung = false, CancellationToken abbruch = default)
    {
        await GruppePruefenAsync(einheitId, abbruch);
        TerminPruefen(datum, beginn, ende);
        await RaumPruefenAsync(raumId, abbruch);
        var g = new Gruppentermin { EinheitId = einheitId, Datum = datum, Beginn = beginn, Ende = ende, RaumId = raumId, Hinweis = Hinweis(hinweis) };
        return await BelegenAsync(async () =>
        {
            g.AngelegtVon(db.NeuerVorgang("Zusatztermin angelegt", ausfuehrung, zeit, trotzBelegung ? "Raum wird geteilt" : null));
            db.Add(g);
            await db.SaveChangesAsync(abbruch);
            return new Terminschluessel(g.Id, null);
        }, v => v.Schluessel.Id == g.Id, datum, datum, trotzBelegung,
            () => Task.FromResult(NaechsteSchritte.Mit($"Der Termin am {datum:dd.MM.yyyy} ist eingetragen.", new Folgeschritt("Gruppe informieren", "nachrichten", true))), abbruch);
    }

    /// <summary>Verlegt einen einzelnen Termin auf einen anderen Tag, eine andere Zeit oder in einen anderen Raum.</summary>
    public async Task<NaechsteSchritte> VerlegenAsync(Terminschluessel schluessel, DateOnly datum, TimeOnly beginn, TimeOnly ende, Guid? raumId, string? hinweis,
        bool trotzBelegung = false, bool informieren = true, CancellationToken abbruch = default)
    {
        var alt = await ZumAendernAsync(schluessel, abbruch);
        TerminPruefen(datum, beginn, ende);
        await RaumPruefenAsync(raumId, abbruch);
        if (raumId is null && alt.RaumId is not null)
        {
            throw new FachlicherFehler("RAUM_FEHLT", "Bitte einen Raum wählen.");
        }

        var (wer, folge) = await BelegenAsync(async () =>
        {
            var vorgang = db.NeuerVorgang("Termin verlegt", ausfuehrung, zeit, trotzBelegung ? "Raum wird geteilt" : null);
            var g = await GespeichertAsync(schluessel, vorgang, abbruch);
            if (g.RegelterminId is null)
            {
                g.Datum = datum;
            }
            else
            {
                g.NeuesDatum = datum == g.Datum ? null : datum;
            }

            (g.Beginn, g.Ende, g.RaumId, g.Hinweis) = (beginn, ende, raumId, Hinweis(hinweis));
            await VertretungInformierenAsync(g.Id, vorgang, schluessel, "Vertretung: Termin geändert",
                $"Der Termin am {Tag(alt.Datum)}, den Sie vertreten, ist jetzt am {Tag(datum)}, {beginn:HH:mm}–{ende:HH:mm} Uhr. Passt das nicht, sagen Sie bitte am Termin ab.", abbruch);
            await db.SaveChangesAsync(abbruch);
            if (datum != alt.Datum)
            {
                await Abwesenheitsverlegung.LoesenAsync(db, postausgang, zeit, g.Id, abbruch);
            }

            var raum = raumId is { } x ? (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).FirstOrDefault(r => r.Id == x)?.Pfad : null;
            return await InformierenAsync(informieren, alt.EinheitId, $"{await BezeichnungAsync(alt.EinheitId, alt.Datum, abbruch)} am {Tag(alt.Datum)}: geändert",
                $"Der Termin am {Tag(alt.Datum)} um {alt.Beginn:HH:mm} Uhr ist jetzt am {Tag(datum)}, {beginn:HH:mm}–{ende:HH:mm} Uhr{(raum is null ? "" : $", {raum}")}."
                + (Hinweis(hinweis) is { } h ? $"\n\n{h}" : ""), abbruch);
        }, v => v.Schluessel == schluessel, datum, datum, trotzBelegung, () => Task.FromResult(NaechsteSchritte.Mit("Der Termin ist geändert.")), abbruch);
                var id = await db.Q<Gruppentermin>().Where(g => (g.Id == schluessel.Id && schluessel.Plantag == null) || (g.RegelterminId == schluessel.Id && g.Datum == schluessel.Plantag)).Select(g => g.Id).FirstOrDefaultAsync(abbruch);
        // Zusagen galten dem alten Zeitpunkt
        if ((alt.Datum != datum || alt.Beginn != beginn) && await db.Q<Einladung>().AnyAsync(e => e.GruppenterminId == id, abbruch))
        {
            folge = folge with { Schritte = [new Folgeschritt("Neu fragen, wer kommt", $"regeltermin/zusagen/{alt.EinheitId}/{schluessel}", true), .. folge.Schritte] };
        }

        return folge with { Meldung = $"{folge.Meldung} {wer}" };
    }

    /// <summary>Termin fällt aus (UC-702): Die Gruppe samt Eltern erfährt es mit dem Grund als Nachricht, wenn gewünscht.</summary>
    public async Task<NaechsteSchritte> AusfallenAsync(Terminschluessel schluessel, string? grund, bool informieren = true, CancellationToken abbruch = default)
    {
        var v = await ZumAendernAsync(schluessel, abbruch);
        if (Hinweis(grund) is not { } text)
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte kurz sagen, warum der Termin ausfällt, z. B. „Halle gesperrt“.");
        }

        if (v.Abweichung?.Beendet == true)
        {
            return NaechsteSchritte.Mit("Der Termin ist schon abgesagt; nichts geändert.");
        }

        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var vorgang = db.NeuerVorgang("Termin fällt aus", ausfuehrung, zeit, text);
        var g = await GespeichertAsync(schluessel, vorgang, abbruch);
        g.BeendetVon(vorgang);
        await VertretungInformierenAsync(g.Id, vorgang, schluessel, "Vertretung: Termin fällt aus", $"Der Termin am {Tag(v.Datum)} um {v.Beginn:HH:mm} Uhr, den Sie vertreten, fällt aus.", abbruch);
        await db.SaveChangesAsync(abbruch);
        var wer = await InformierenAsync(informieren, v.EinheitId, $"{await BezeichnungAsync(v.EinheitId, v.Datum, abbruch)} am {Tag(v.Datum)} fällt aus",
            $"Der Termin am {Tag(v.Datum)} um {v.Beginn:HH:mm} Uhr fällt aus.\n\nGrund: {text}", abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit($"Der Termin am {v.Datum:dd.MM.yyyy} fällt aus. {wer}",
            new Folgeschritt("Ersatztermin anlegen", $"regeltermin/neu?gruppe={v.EinheitId}&art=zusatz", true), new Folgeschritt("Alle Termine", $"regeltermin?gruppe={v.EinheitId}"));
    }

    /// <summary>Ein abgesagter Termin findet doch statt.</summary>
    public async Task<NaechsteSchritte> StattfindenAsync(Terminschluessel schluessel, bool trotzBelegung = false, bool informieren = true, CancellationToken abbruch = default)
    {
        var v = await ZumAendernAsync(schluessel, abbruch);
        if (v.Abweichung?.Beendet != true)
        {
            throw new FachlicherFehler("NICHT_ABGESAGT", v.Ausfall is null ? "Der Termin findet schon statt."
                : "Der Termin fällt wegen Ferien oder Raumsperre aus. Bitte diese aufheben oder einen Zusatztermin anlegen.");
        }

        var (wer, folge) = await BelegenAsync(async () =>
        {
            var vorgang = db.NeuerVorgang("Termin findet doch statt", ausfuehrung, zeit, trotzBelegung ? "Raum wird geteilt" : null);
            var g = await GespeichertAsync(schluessel, vorgang, abbruch);
            g.FindetStatt(vorgang);
            await VertretungInformierenAsync(g.Id, vorgang, schluessel, "Vertretung: Termin findet doch statt", $"Der Termin am {Tag(v.Datum)} um {v.Beginn:HH:mm} Uhr, den Sie vertreten, findet doch statt.", abbruch);
            await db.SaveChangesAsync(abbruch);
            return await InformierenAsync(informieren, v.EinheitId, $"{await BezeichnungAsync(v.EinheitId, v.Datum, abbruch)} am {Tag(v.Datum)} findet doch statt",
                $"Der Termin am {Tag(v.Datum)} um {v.Beginn:HH:mm} Uhr findet doch statt.", abbruch);
        }, x => x.Schluessel == schluessel, v.Datum, v.Datum, trotzBelegung, () => Task.FromResult(NaechsteSchritte.Mit("Der Termin findet doch statt.")), abbruch);
        return folge with { Meldung = $"{folge.Meldung} {wer}" };
    }

    /// <summary>
    /// Schreibt und prüft danach, ob der Raum doppelt belegt ist (bis zu einem Jahr voraus). Ohne Einverständnis bleibt dann alles, wie es war.
    /// </summary>
    private async Task<Ergebnis<T>> BelegenAsync<T>(Func<Task<T>> schreiben, Func<Terminvorkommen, bool> eigene, DateOnly von, DateOnly? bis, bool trotzBelegung,
        Func<Task<NaechsteSchritte>> folge, CancellationToken abbruch)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        const string Marke = "belegung";
        if (transaktion is null)
        {
            await db.Database.CurrentTransaction!.CreateSavepointAsync(Marke, abbruch);
        }

        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var wert = await schreiben();
        // Einen Tag mehr auf beiden Seiten: Termine können über Mitternacht gehen
        var plan = await Terminplanlader.LadenAsync(db, Heute, von.AddDays(-1), abbruch);
        var ende = bis is { } b && b < von.AddDays(365) ? b : von.AddDays(365);
        var jeSchluessel = plan.Vorkommen(von.AddDays(-1), ende.AddDays(1)).ToDictionary(v => v.Schluessel.ToString());
        bool Geprueft(Belegungseintrag b) => jeSchluessel.TryGetValue(b.Schluessel, out var v) && eigene(v) && v.Datum >= von && v.Datum <= ende;
        var konflikte = plan.Konflikte(von.AddDays(-1), ende.AddDays(1)).Where(k => Geprueft(k.A) || Geprueft(k.B)).ToList();
        if (konflikte.Count > 0 && !trotzBelegung)
        {
            await (transaktion?.RollbackAsync(abbruch) ?? db.Database.CurrentTransaction!.RollbackToSavepointAsync(Marke, abbruch));
            db.ChangeTracker.Clear();
            var k = Geprueft(konflikte[0].A) ? konflikte[0].B : konflikte[0].A;
            var einheit = jeSchluessel.GetValueOrDefault(k.Schluessel)?.EinheitId;
            var wer = einheit is null ? k.Art == Belegungsart.Anfrage ? "angefragt" : "reserviert"
                : await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheit).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
            throw new FachlicherFehler("RAUM_BELEGT", $"Der Raum ist schon belegt: {wer} am {k.Von:dd.MM.yyyy}, {k.Von:HH:mm}–{k.Bis:HH:mm} Uhr"
                + (konflikte.Count > 1 ? $" und {konflikte.Count - 1} weitere Male" : "") + ". Bitte anders planen oder „Raum teilen“ ankreuzen.",
                abhilfe: new("Belegungsplan ansehen", $"regeltermin/belegung?ab={k.Von:yyyy-MM-dd}"));
        }

        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        var f = await folge();
        var tage = konflikte.Select(k => k.A.Von.Date).Distinct().Count();
        return new(wert, tage > 0 ? f with { Meldung = $"{f.Meldung} Der Raum wird an {(tage == 1 ? "einem Tag" : $"{tage} Tagen")} geteilt." } : f);
    }

    private async Task<Terminvorkommen> ZumAendernAsync(Terminschluessel schluessel, CancellationToken abbruch)
    {
        Angemeldet();
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        (await DarfLeitenAsync(v.EinheitId, abbruch)).Sicherstellen();
        return v.Datum >= Heute ? v : throw new FachlicherFehler(Vorbei.Grundcode, Vorbei.Text);
    }

    /// <summary>Die Zeile zum Termin, um sie zu ändern.</summary>
    private async Task<Gruppentermin> GespeichertAsync(Terminschluessel s, Vorgang vorgang, CancellationToken abbruch)
    {
        var (g, neu) = await Terminplanlader.GruppenterminAsync(db, s, vorgang, abbruch);
        if (!neu)
        {
            g.GeaendertVon(vorgang);
        }

        return g;
    }

    /// <summary>Die Vertretung gehört nicht zur Gruppe und bekommt deren Nachricht nicht; sie erfährt jede Änderung.</summary>
    private async Task VertretungInformierenAsync(Guid termin, Vorgang vorgang, Terminschluessel schluessel, string betreff, string text, CancellationToken abbruch)
    {
        if (await Vertretungen.AngenommenAsync(db, termin, abbruch) is { } p)
        {
            await Vertretungen.BenachrichtigenAsync(postausgang, vorgang, [p], betreff, text, "Bitte den Termin ansehen.", schluessel, abbruch);
        }
    }

    /// <summary>Nachricht an die Gruppe samt Eltern. Erreicht sie niemanden, bleibt die Änderung trotzdem bestehen; die Antwort sagt es.</summary>
    private async Task<string> InformierenAsync(bool informieren, Guid einheit, string betreff, string text, CancellationToken abbruch)
    {
        if (!informieren)
        {
            return "Die Gruppe wurde nicht benachrichtigt.";
        }

        try
        {
            await nachrichten.SendenAsync(einheit, Empfaengerkreis.Alle, betreff, text, abbruch);
            return "Die Gruppe und die Eltern sind benachrichtigt.";
        }
        catch (FachlicherFehler f) when (f.Grundcode is "NIEMAND_ERREICHBAR" or "KEINE_GRUPPENLEITUNG")
        {
            return "Benachrichtigt wurde niemand: Nachrichten gehen nur an Gruppen und Ensembles mit erreichbaren Mitgliedern. Bitte selbst Bescheid geben.";
        }
    }

    private async Task GruppePruefenAsync(Guid einheit, CancellationToken abbruch)
    {
        Angemeldet();
        if (!await db.Gueltig<Einheitsangaben>(Heute).AnyAsync(e => e.EinheitId == einheit && e.Art != Einheitsart.Verein, abbruch))
        {
            throw new FachlicherFehler("GRUPPE_UNBEKANNT", "Bitte eine Gruppe wählen.");
        }

        (await DarfLeitenAsync(einheit, abbruch)).Sicherstellen();
    }

    private async Task RaumPruefenAsync(Guid? raum, CancellationToken abbruch)
    {
        if (raum is { } r && !await db.Gueltig<Raumangaben>(Heute).AnyAsync(x => x.RaumId == r, abbruch))
        {
            throw new FachlicherFehler("RAUM_UNBEKANNT", "Diesen Raum gibt es nicht.");
        }
    }

    private void ZukunftPruefen(DateOnly tag)
    {
        if (tag < Heute || tag > Heute.AddDays(730))
        {
            throw new FachlicherFehler("NUR_ZUKUNFT", "Änderungen gelten nur für heute und die Zukunft (höchstens zwei Jahre voraus).");
        }
    }

    private void TerminPruefen(DateOnly datum, TimeOnly beginn, TimeOnly ende)
    {
        ZukunftPruefen(datum);
        if (!Terminplan.ZeitenGueltig(beginn, ende))
        {
            throw new FachlicherFehler("ZEITEN_UNGUELTIG", "Das Ende muss nach dem Beginn liegen. Über Mitternacht darf ein Termin höchstens 12 Stunden dauern.");
        }
    }

    private static string? Hinweis(string? s) => string.IsNullOrWhiteSpace(s) ? null
        : s.Trim() is { Length: <= 400 } t ? t : throw new FachlicherFehler("TEXT_ZU_LANG", "Bitte höchstens 400 Zeichen.");

    private static string Tag(DateOnly d) => d.ToString("ddd dd.MM.", De);
}
