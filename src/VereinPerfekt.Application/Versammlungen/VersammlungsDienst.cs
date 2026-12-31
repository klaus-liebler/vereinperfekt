using System.ComponentModel;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Versammlungen;

public sealed record Versammlungsentwurf(Guid EinheitId, string Name, DateOnly Datum, TimeOnly Beginn, string Ort, Versammlungsform Form, string? Onlinezugang);

public enum Versammlungsstand
{
    [Description("in Vorbereitung")]
    Vorbereitung,
    Eingeladen,
    [Description("läuft")]
    Laeuft,
    Geschlossen,
    Abgesagt,
}

public sealed record Versammlungszeile(Guid Id, string Name, string Einheit, DateOnly Datum, TimeOnly Beginn, string Ort, Versammlungsstand Stand);

public sealed record Versammlungsliste(IReadOnlyList<Versammlungszeile> Kommende, IReadOnlyList<Versammlungszeile> Vergangene, bool DarfAnlegen);

/// <param name="Id">Punkt.</param>
/// <param name="Nummer">Laufende Nummer auf der Tagesordnung.</param>
/// <param name="Art">Art.</param>
/// <param name="Titel">Titel.</param>
/// <param name="Text">Erläuterung.</param>
/// <param name="Stand">Behandelt, vertagt oder offen.</param>
/// <param name="ZuSpaet">Stand in keiner rechtzeitigen Einladung: ein Beschluss dazu ist anfechtbar.</param>
/// <param name="Vertagt">Kommt aus einer früheren Versammlung.</param>
/// <param name="AntragVon">Name des Mitglieds, das den Antrag gestellt hat.</param>
/// <param name="Unterlagen">Dateien.</param>
public sealed record Punktzeile(Guid Id, int Nummer, Punktart Art, string Titel, string? Text, Punktstand Stand, bool ZuSpaet, bool Vertagt, string? AntragVon, IReadOnlyList<Unterlagenzeile> Unterlagen);

public sealed record Unterlagenzeile(Guid Id, string Dateiname);

public sealed record Programmzeile(Guid Id, DateOnly Tag, TimeOnly? Beginn, string Titel);

public sealed record Antragszeile(Guid Id, string Titel, string Text, string Von, DateTimeOffset Am, bool Aufgenommen, string? NichtAufgenommen, bool VonMir);

public sealed record Einladungszeile(DateTimeOffset Am, bool Rechtzeitig, string? Grund, int Mails, int Briefe, IReadOnlyList<string> NichtErreichbar);

/// <summary>Alles zur Vorbereitung; <c>VeranstaltungId</c> ist der Rahmen, <c>Geaendert</c> heißt: Seit der letzten Einladung hat sich etwas geändert, ein Nachtrag ist nötig.</summary>
public sealed record Versammlungsansicht(Guid Id, Guid VeranstaltungId, string Einheit, Versammlungsentwurf Angaben, Veranstaltungen.Tagesrahmen Zeitrahmen, Versammlungsstand Stand, IReadOnlyList<Punktzeile> Punkte,
    IReadOnlyList<Programmzeile> Rahmen, IReadOnlyList<Antragszeile> Antraege, IReadOnlyList<Einladungszeile> Einladungen, DateOnly LetzterEinladungstag, DateOnly LetzterAntragstag,
    Regelwert Ladungsfrist, bool Geaendert, int Mitglieder, int Stimmberechtigte, Freigabe Vorbereiten, Freigabe Aendern, Freigabe AntragStellen);

public sealed record Regelzeile(Satzungsregelart Art, Regeleinheit Einheit, int Hoechstens, Regelwert Gilt);

/// <summary>Versammlungen vorbereiten und einladen (Modul 12, UC-1201, UC-1202) und die Regeln der Satzung dazu (FA-1302).</summary>
public sealed class VersammlungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang, IPdfErzeuger pdf)
{
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private sealed record Geladen(Versammlung V, Veranstaltung Rahmen, Einheitsangaben Einheit)
    {
        public DateOnly Tag => Rahmen.Tag(V);

        public string Name => V.Bezeichnung ?? Rahmen.Name;

        public string Ort => Rahmen.OrtVon(V);
    }

    // ---- Regeln der Satzung ----

    public Task<Freigabe> DarfRegelnAendernAsync(CancellationToken abbruch = default) => Finanzen.Kassenrechte.VorstandAsync(db, ausfuehrung, Heute, abbruch);

    /// <summary>Der Verein und seine Gremien: Für sie lassen sich eigene Regeln eintragen.</summary>
    public async Task<IReadOnlyList<Einheitsangaben>> RegeleinheitenAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        return await db.Gueltig<Einheitsangaben>(Heute).AsNoTracking().Where(e => e.Art == Einheitsart.Verein || e.Art == Einheitsart.Gremium).OrderBy(e => e.Art == Einheitsart.Verein ? 0 : 1).ThenBy(e => e.Name).ToListAsync(abbruch);
    }

    public async Task<IReadOnlyList<Regelzeile>> RegelnAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        var gremium = await RegeleinheitAsync(einheitId, abbruch) == Einheitsart.Gremium;
        var regeln = await Versammlungsrechte.RegelnAsync(db, einheitId, Heute, abbruch);
        return Enum.GetValues<Satzungsregelart>().Where(a => Satzungsregeln.GiltFuer(a, gremium)).Select(a => new Regelzeile(a, Satzungsregeln.Form(a).Einheit, Satzungsregeln.Form(a).Hoechstens, regeln[a])).ToList();
    }

    public async Task<NaechsteSchritte> RegelAendernAsync(Guid einheitId, Satzungsregelart art, int wert, string? fundstelle, DateOnly ab, CancellationToken abbruch = default)
    {
        (await DarfRegelnAendernAsync(abbruch)).Sicherstellen();
        if (!Enum.IsDefined(art) || !Satzungsregeln.GiltFuer(art, await RegeleinheitAsync(einheitId, abbruch) == Einheitsart.Gremium) || wert < 0 || wert > Satzungsregeln.Form(art).Hoechstens || fundstelle?.Length > 100)
        {
            throw new FachlicherFehler("REGEL_UNGUELTIG", $"Bitte einen Wert zwischen 0 und {Satzungsregeln.Form(art).Hoechstens} angeben, die Fundstelle mit höchstens 100 Zeichen.");
        }

        var bisher = await db.Q<Satzungsregel>().Where(r => r.EinheitId == einheitId && r.Art == art && r.ErsetztDurchId == null).ToListAsync(abbruch);
        db.Anwenden(Zeitachse.Setzen(bisher, new Satzungsregel { EinheitId = einheitId, Art = art, Wert = wert, Fundstelle = Leer(fundstelle) }, ab, null,
            db.NeuerVorgang("Regel aus der Satzung geändert", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{Anzeige.Text(art)}“ gilt ab {ab:dd.MM.yyyy}.", new Folgeschritt("Versammlungen", "/veranstaltungen?t.enthaelt=Versammlung", true));
    }

    private async Task<Einheitsart> RegeleinheitAsync(Guid id, CancellationToken abbruch) =>
        (await RegeleinheitenAsync(abbruch)).FirstOrDefault(e => e.EinheitId == id)?.Art ?? throw new FachlicherFehler("UNBEKANNT", "Eigene Regeln haben nur der Verein und seine Gremien.");

    // ---- Übersicht und Anlegen ----

    /// <summary>Einheiten, für die die angemeldete Person einberufen darf.</summary>
    public async Task<IReadOnlyList<Einheitsangaben>> EinheitenAsync(CancellationToken abbruch = default)
    {
        var erlaubt = await Versammlungsrechte.EinheitenAsync(db, Angemeldet(), Heute, abbruch);
        return (await db.Gueltig<Einheitsangaben>(Heute).ToListAsync(abbruch)).Where(e => erlaubt is null || erlaubt.Contains(e.EinheitId))
            .OrderBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture).ToList();
    }

    public async Task<Versammlungsliste> ListeAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var verwaltet = await Versammlungsrechte.EinheitenAsync(db, ich, Heute, abbruch);
        var meine = verwaltet is null ? [] : await Versammlungsrechte.MeineEinheitenAsync(db, ich, Heute, abbruch);
        var zeilen = (await (from v in db.Q<Versammlung>().AsNoTracking()
                             join r in db.Q<Veranstaltung>().AsNoTracking() on v.VeranstaltungId equals r.Id
                             join e in db.Gueltig<Einheitsangaben>(Heute) on r.EinheitId equals e.EinheitId
                             select new { V = v, R = r, E = e, Eingeladen = db.Q<Versammlungseinladung>().Any(x => x.VersammlungId == v.Id) }).ToListAsync(abbruch))
            .Where(x => verwaltet is null || verwaltet.Contains(x.E.EinheitId) || (meine.Contains(x.E.EinheitId) && x.Eingeladen))
            .Select(x => new Versammlungszeile(x.V.Id, x.V.Bezeichnung ?? x.R.Name, x.E.Name, x.R.Tag(x.V), x.V.Beginn, x.R.OrtVon(x.V), Stand(x.V, x.Eingeladen))).ToList();
        return new(zeilen.Where(z => z.Datum >= Heute).OrderBy(z => z.Datum).ThenBy(z => z.Beginn).ToList(), zeilen.Where(z => z.Datum < Heute).OrderByDescending(z => z.Datum).ToList(),
            verwaltet is null || verwaltet.Count > 0);
    }

    public Task<(Guid Id, NaechsteSchritte Schritte)> AnlegenAsync(Versammlungsentwurf e, CancellationToken abbruch = default) => AnlegenAsync(e, null, null, abbruch);

    /// <summary>Legt die Versammlung an, mit eigener Veranstaltung oder als Programmpunkt einer bestehenden.</summary>
    /// <param name="e">Angaben; bei einer bestehenden Veranstaltung gilt deren Einheit, bei nur einem Tag auch dieser. Ohne Name oder Ort gelten die der Veranstaltung.</param>
    /// <param name="tagesordnung">Eigene Punkte; leer = die übliche Tagesordnung.</param>
    /// <param name="veranstaltungId">Bestehende Veranstaltung.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<(Guid Id, NaechsteSchritte Schritte)> AnlegenAsync(Versammlungsentwurf e, IReadOnlyList<Punktvorlage>? tagesordnung, Guid? veranstaltungId, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var r = veranstaltungId is { } rahmenId
            ? await db.Q<Veranstaltung>().FirstOrDefaultAsync(x => x.Id == rahmenId && x.OrganisationId == null && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Veranstaltung gibt es nicht oder sie ist abgesagt.")
            : null;
        e = r is null ? e : e with
        {
            EinheitId = r.EinheitId, Name = string.IsNullOrWhiteSpace(e.Name) ? r.Name : e.Name, Datum = r.Mehrtaegig ? e.Datum : r.ErsterTag, Ort = string.IsNullOrWhiteSpace(e.Ort) ? r.Ort : e.Ort,
        };
        (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, e.EinheitId, abbruch)).Sicherstellen();
        var regeln = await PruefenAsync(e, abbruch);
        if (r is not null && await db.Q<Versammlung>().AnyAsync(x => x.VeranstaltungId == r.Id && x.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_VERSAMMLUNG", "Zu dieser Veranstaltung gehört schon eine Versammlung.");
        }

        var einheit = await db.Gueltig<Einheitsangaben>(Heute).FirstOrDefaultAsync(x => x.EinheitId == e.EinheitId, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Einheit gibt es nicht.");
        var punkte = (tagesordnung ?? (einheit.Art == Einheitsart.Gremium ? Tagesordnungen.Sitzung : Tagesordnungen.Mitgliederversammlung))
            .Select(p => new Tagesordnungspunkt { Art = Enum.IsDefined(p.Art) ? p.Art : Punktart.Verschiedenes, Titel = Kurz(p.Titel, "Bitte jedem Punkt der Tagesordnung einen Titel geben") }).ToList();
        var vorgang = db.NeuerVorgang("Versammlung angelegt", ausfuehrung, zeit);
        if (r is null)
        {
            r = new Veranstaltung { EinheitId = e.EinheitId, Name = e.Name.Trim(), Ort = Ort(e), ErsterTag = e.Datum, Beginn = e.Beginn };
            r.AngelegtVon(vorgang);
            db.Add(r);
        }

        var (versatz, ort) = Veranstaltungen.VeranstaltungsDienst.TagUndOrt(r, e.Datum.DayNumber - r.ErsterTag.DayNumber, Ort(e));
        var v = new Versammlung { VeranstaltungId = r.Id, Tagversatz = versatz, Ort = ort, Bezeichnung = Bezeichnung(e, r), Form = e.Form, Beginn = e.Beginn, Onlinezugang = Leer(e.Onlinezugang) };
        v.AngelegtVon(vorgang);
        db.Add(v);
        var vertagt = await TagesordnungAsync(db, v.Id, e.EinheitId, punkte, vorgang, abbruch);
        await db.SaveChangesAsync(abbruch);
        var bis = regeln.LetzterEinladungstag(e.Datum);
        return (v.Id, NaechsteSchritte.Mit($"„{e.Name.Trim()}“ ist angelegt{(vertagt > 0 ? $", {vertagt} vertagte Punkte sind übernommen" : "")}. " +
            (bis < Heute ? "Für die Ladungsfrist ist es schon zu spät." : $"Die Einladung muss spätestens am {bis:dd.MM.yyyy} hinaus."), new Folgeschritt("Tagesordnung prüfen und einladen", $"/versammlungen/{v.Id}", true)));
    }

    /// <summary>
    /// Legt die Tagesordnung an. Vertagte Punkte früherer Versammlungen derselben Einheit stehen vor dem letzten Punkt („Verschiedenes“) und bleiben
    /// vertraulich, wenn sie es waren. Rückgabe: Zahl der vertagten Punkte.
    /// </summary>
    internal static async Task<int> TagesordnungAsync(Datenbank db, Guid versammlungId, Guid einheitId, List<Tagesordnungspunkt> geruest, Vorgang vorgang, CancellationToken abbruch)
    {
        var vertagt = await (from p in db.Q<Tagesordnungspunkt>().AsNoTracking()
                             join alt in db.Q<Versammlung>() on p.VersammlungId equals alt.Id
                             join rahmen in db.Q<Veranstaltung>() on alt.VeranstaltungId equals rahmen.Id
                             where rahmen.EinheitId == einheitId && p.BeendetDurchId == null && p.Stand == Punktstand.Vertagt
                                   && !db.Q<Tagesordnungspunkt>().Any(n => n.VertagterPunktId == p.Id && n.BeendetDurchId == null)
                             orderby rahmen.ErsterTag.AddDays(alt.Tagversatz), p.Reihenfolge
                             select p).ToListAsync(abbruch);
        var punkte = geruest.ToList();
        punkte.InsertRange(Math.Max(0, punkte.Count - 1), vertagt.Select(p => new Tagesordnungspunkt { Art = p.Art, Titel = p.Titel, Text = p.Text, VertagterPunktId = p.Id }));
        foreach (var (p, i) in punkte.Select((p, i) => (p, i)))
        {
            (p.VersammlungId, p.Reihenfolge) = (versammlungId, i + 1);
            p.AngelegtVon(vorgang);
            db.Add(p);
        }

        var ids = vertagt.Select(p => (Guid?)p.Id).ToList();
        foreach (var x in await db.Q<Vertraulichkeit>().AsNoTracking().Where(x => x.BeendetDurchId == null && ids.Contains(x.TagesordnungspunktId)).ToListAsync(abbruch))
        {
            var neu = new Vertraulichkeit { TagesordnungspunktId = punkte.Single(p => p.VertagterPunktId == x.TagesordnungspunktId).Id, Thema = x.Thema, PersonId = x.PersonId, OrganisationId = x.OrganisationId };
            neu.AngelegtVon(vorgang);
            db.Add(neu);
        }

        return vertagt.Count;
    }

    public async Task<NaechsteSchritte> AendernAsync(Guid id, Versammlungsentwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var g = await ZumVorbereitenAsync(id, abbruch);
        await PruefenAsync(e, abbruch);
        var vorgang = db.NeuerVorgang("Versammlung geändert", ausfuehrung, zeit);
        var verlegt = g.Tag != e.Datum;
        if (g.Rahmen.Mehrtaegig)
        {
            // Nur die Versammlung wandert; die übrigen Tage und Teile bleiben
            (g.V.Tagversatz, g.V.Ort) = Veranstaltungen.VeranstaltungsDienst.TagUndOrt(g.Rahmen, e.Datum.DayNumber - g.Rahmen.ErsterTag.DayNumber, Ort(e));
            g.V.Bezeichnung = Bezeichnung(e, g.Rahmen);
        }
        else
        {
            g.Rahmen.ErsterTag = e.Datum;
            if (g.V.Bezeichnung is null)
            {
                g.Rahmen.Name = e.Name.Trim();
            }
            else
            {
                g.V.Bezeichnung = Bezeichnung(e, g.Rahmen);
            }

            if (g.V.Ort is null)
            {
                g.Rahmen.Ort = Ort(e);
            }
            else
            {
                (_, g.V.Ort) = Veranstaltungen.VeranstaltungsDienst.TagUndOrt(g.Rahmen, 0, Ort(e));
            }

            if (g.Rahmen.Beginn is null || g.Rahmen.Beginn == g.V.Beginn || g.Rahmen.Beginn > e.Beginn)
            {
                g.Rahmen.Beginn = e.Beginn;
            }

            g.Rahmen.GeaendertVon(vorgang);
        }

        (g.V.Form, g.V.Beginn, g.V.Onlinezugang) = (e.Form, e.Beginn, Leer(e.Onlinezugang));
        g.V.GeaendertVon(vorgang);
        if (verlegt && !g.Rahmen.Mehrtaegig)
        {
            await Veranstaltungen.SchichtDienst.AlleHelferAsync(db, postausgang, vorgang, Heute, g.Rahmen, $"Verlegt: {g.Rahmen.Name}", $"„{g.Rahmen.Name}“ ist auf den {g.Tag:dd.MM.yyyy} verlegt, Ihre Schicht wandert mit. Wenn Sie da nicht können, tragen Sie sich bitte aus.", abbruch);
        }

        await db.SaveChangesAsync(abbruch);
        return Schritte(id, "Die Angaben sind gespeichert.");
    }

    public async Task<NaechsteSchritte> AbsagenAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        var g = await ZumVorbereitenAsync(id, abbruch);
        grund = Kurz(grund, "Bitte einen Grund angeben, er steht in der Absage");
        var vorgang = db.NeuerVorgang("Versammlung abgesagt", ausfuehrung, zeit, grund);
        g.V.BeendetVon(vorgang);
        var auchRahmen = !(await Veranstaltungen.VeranstaltungsDienst.ProgrammartenAsync(db, [g.Rahmen.Id], abbruch))[g.Rahmen.Id].Any(a => a != Veranstaltungen.Programmarten.Versammlung);
        if (auchRahmen)
        {
            g.Rahmen.BeendetVon(vorgang);   // ohne Versammlung bliebe eine leere Veranstaltung stehen
            await Veranstaltungen.SchichtDienst.AlleHelferAsync(db, postausgang, vorgang, Heute, g.Rahmen, $"Abgesagt: {g.Rahmen.Name}", $"„{g.Rahmen.Name}“ {g.Rahmen.ImSatz()} fällt aus, Ihre Schicht entfällt. Grund: {grund}", abbruch);
        }

        var eingeladen = await (from e in db.Q<Einladungsempfaenger>()
                                join x in db.Q<Versammlungseinladung>() on e.VersammlungseinladungId equals x.Id
                                where x.VersammlungId == id
                                select e.PersonId).Distinct().ToListAsync(abbruch);
        var mails = await postausgang.MailadressenAsync(eingeladen, abbruch);
        var namen = await NamenAsync(eingeladen, abbruch);
        var verein = await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch);
        foreach (var (person, mail) in mails)
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, $"Abgesagt: {g.Name}",
                $"Guten Tag {namen.GetValueOrDefault(person)},\n\n„{g.Name}“ am {Tag(g.Tag)} fällt aus. Grund: {grund}\n\nMit freundlichen Grüßen\n{verein}", "Absage einer Versammlung");
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{g.Name}“ ist abgesagt."
            + (mails.Count > 0 ? $" Mails im Postausgang: {mails.Count}." : "") + (eingeladen.Count > mails.Count ? $" Eingeladene ohne Mailadresse: {eingeladen.Count - mails.Count}, bitte anders Bescheid sagen." : ""),
            auchRahmen ? new Folgeschritt("Veranstaltungen", "/veranstaltungen", true) : new Folgeschritt(g.Rahmen.Name, $"/veranstaltungen/{g.Rahmen.Id}", true));
    }

    // ---- Ansicht ----

    public async Task<Versammlungsansicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var g = await LadenAsync(id, abbruch);
        var vorbereiten = await Versammlungsrechte.SehenAsync(db, ausfuehrung, Heute, id, g.Rahmen.EinheitId, abbruch);
        var einladungen = await EinladungenAsync(id, abbruch);
        var regeln = await Versammlungsrechte.RegelnAsync(db, g.Rahmen.EinheitId, g.Tag, abbruch);
        var letzter = regeln.LetzterEinladungstag(g.Tag);
        bool Rechtzeitig(DateTimeOffset am) => LokalerTag(am) <= letzter;
        var punkte = await db.Q<Tagesordnungspunkt>().AsNoTracking().Include(p => p.AngelegtDurch).Where(p => p.VersammlungId == id && p.BeendetDurchId == null).OrderBy(p => p.Reihenfolge).ToListAsync(abbruch);
        var ids = punkte.Select(p => p.Id).ToList();
        var unterlagen = (await db.Q<Versammlungsunterlage>().Where(u => ids.Contains(u.TagesordnungspunktId)).OrderBy(u => u.Dateiname)
            .Select(u => new { u.TagesordnungspunktId, u.Id, u.Dateiname }).ToListAsync(abbruch)).ToLookup(u => u.TagesordnungspunktId, u => new Unterlagenzeile(u.Id, u.Dateiname));
        var antraege = await db.Q<Versammlungsantrag>().AsNoTracking().Include(a => a.AngelegtDurch).Include(a => a.BeendetDurch).Where(a => a.VersammlungId == id).OrderBy(a => a.AngelegtDurch.Zeitpunkt).ToListAsync(abbruch);
        var empfaenger = (await (from e in db.Q<Einladungsempfaenger>().AsNoTracking()
                                 join x in db.Q<Versammlungseinladung>() on e.VersammlungseinladungId equals x.Id
                                 where x.VersammlungId == id
                                 select e).ToListAsync(abbruch)).ToLookup(e => e.VersammlungseinladungId);
        var namen = await NamenAsync(antraege.Select(a => a.AngelegtDurch.HandelndePersonId).OfType<Guid>()
            .Concat(empfaenger.SelectMany(e => e).Where(e => e.Weg == Einladungsweg.Keiner).Select(e => e.PersonId)).Distinct().ToList(), abbruch);
        string Von(Versammlungsantrag a) => a.AngelegtDurch.HandelndePersonId is { } p ? namen.GetValueOrDefault(p, "?") : "?";
        int Zahl(Guid einladung, Einladungsweg weg) => empfaenger[einladung].Where(x => x.Weg == weg).Select(x => x.PersonId).Distinct().Count();
        var mitglieder = await Versammlungsrechte.MitgliederAsync(db, g.Rahmen.EinheitId, g.Tag, abbruch);
        var stellen = einladungen.Count == 0 ? Freigabe.Nein("NICHT_EINGELADEN", "Anträge sind nach der Einladung möglich.")
            : g.V.Beendet || g.V.EroeffnetDurchId is not null ? Freigabe.Nein("ZU_SPAET", "Die Tagesordnung ist geschlossen.")
            : Heute > regeln.LetzterAntragstag(g.Tag) ? Freigabe.Nein("ANTRAGSFRIST", $"Anträge waren bis {regeln.LetzterAntragstag(g.Tag):dd.MM.yyyy} möglich. Dringliche Anträge stellen Sie in der Versammlung.", "Versammlungsleitung")
            : Freigabe.Ja;
        return new(id, g.Rahmen.Id, g.Einheit.Name, new(g.Rahmen.EinheitId, g.Name, g.Tag, g.V.Beginn, g.Ort, g.V.Form, g.V.Onlinezugang), Veranstaltungen.Tagesrahmen.Aus(g.Rahmen), Stand(g.V, einladungen.Count > 0),
            punkte.Select((p, i) => new Punktzeile(p.Id, i + 1, p.Art, p.Titel, p.Text, p.Stand,
                einladungen.Count > 0 && !einladungen.Any(e => e.Vorgang.Zeitpunkt >= p.AngelegtDurch.Zeitpunkt && Rechtzeitig(e.Vorgang.Zeitpunkt)), p.VertagterPunktId is not null,
                antraege.FirstOrDefault(a => a.Id == p.VersammlungsantragId) is { } a ? Von(a) : null, unterlagen[p.Id].ToList())).ToList(),
            (await db.Q<Programmpunkt>().AsNoTracking().Where(r => r.VeranstaltungId == g.Rahmen.Id && r.BeendetDurchId == null).OrderBy(r => r.Tagversatz).ThenBy(r => r.Beginn).ThenBy(r => r.Titel).ToListAsync(abbruch))
                .Select(r => new Programmzeile(r.Id, g.Rahmen.Tag(r), r.Beginn, r.Titel)).ToList(),
            antraege.Select(a => new Antragszeile(a.Id, a.Titel, a.Text, Von(a), a.AngelegtDurch.Zeitpunkt, punkte.Any(p => p.VersammlungsantragId == a.Id), a.BeendetDurch is { } b ? b.Grund ?? "zurückgezogen" : null,
                a.AngelegtDurch.HandelndePersonId == ich)).Where(a => vorbereiten.Erlaubt || a.Aufgenommen || a.VonMir).ToList(),
            !vorbereiten.Erlaubt ? [] : einladungen.Select(e => new Einladungszeile(e.Vorgang.Zeitpunkt, Rechtzeitig(e.Vorgang.Zeitpunkt), e.Vorgang.Grund, Zahl(e.Id, Einladungsweg.Mail), Zahl(e.Id, Einladungsweg.Brief),
                empfaenger[e.Id].Where(x => x.Weg == Einladungsweg.Keiner).Select(x => namen.GetValueOrDefault(x.PersonId, "?")).Distinct().Order(StringComparer.CurrentCulture).ToList())).ToList(),
            letzter, regeln.LetzterAntragstag(g.Tag), regeln[Satzungsregelart.Ladungsfrist], await GeaendertAsync(g, einladungen, abbruch), mitglieder.Count, mitglieder.Count(m => m.Stimmrecht),
            vorbereiten, Aenderbar(g.V, vorbereiten), stellen);
    }

    // ---- Tagesordnung ----

    public async Task<NaechsteSchritte> PunktAnlegenAsync(Guid id, Punktart art, string titel, string? text, CancellationToken abbruch = default)
    {
        await ZumVorbereitenAsync(id, abbruch);
        (titel, text) = PunktPruefen(art, titel, text);
        await EinreihenAsync(db, new() { VersammlungId = id, Art = art, Titel = titel, Text = text }, db.NeuerVorgang("Tagesordnungspunkt angelegt", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"„{titel}“ steht auf der Tagesordnung.");
    }

    /// <summary>Wortlaut ändern. Nach der Einladung nur noch entfernen und neu aufnehmen, damit klar bleibt, was angekündigt war.</summary>
    public async Task<NaechsteSchritte> PunktAendernAsync(Guid punktId, Punktart art, string titel, string? text, CancellationToken abbruch = default)
    {
        var p = await PunktAsync(punktId, abbruch);
        await ZumVorbereitenAsync(p.VersammlungId, abbruch);
        if (await db.Q<Versammlungseinladung>().AnyAsync(e => e.VersammlungId == p.VersammlungId, abbruch))
        {
            throw new FachlicherFehler("SCHON_EINGELADEN", "Dieser Punkt steht schon so in der Einladung. Entfernen Sie ihn, legen Sie ihn neu an und senden Sie einen Nachtrag.");
        }

        (p.Titel, p.Text) = PunktPruefen(art, titel, text);
        p.Art = art;
        p.GeaendertVon(db.NeuerVorgang("Tagesordnungspunkt geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(p.VersammlungId, "Der Punkt ist geändert.");
    }

    public async Task<NaechsteSchritte> PunktEntfernenAsync(Guid punktId, CancellationToken abbruch = default)
    {
        var p = await PunktAsync(punktId, abbruch);
        await ZumVorbereitenAsync(p.VersammlungId, abbruch);
        p.BeendetVon(db.NeuerVorgang("Tagesordnungspunkt entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(p.VersammlungId, $"„{p.Titel}“ ist von der Tagesordnung genommen.");
    }

    /// <param name="punktId">Punkt.</param>
    /// <param name="richtung">-1 = nach oben, 1 = nach unten.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task<NaechsteSchritte> PunktVerschiebenAsync(Guid punktId, int richtung, CancellationToken abbruch = default)
    {
        var p = await PunktAsync(punktId, abbruch);
        await ZumVorbereitenAsync(p.VersammlungId, abbruch);
        var alle = await PunkteAsync(db, p.VersammlungId, abbruch);
        var i = alle.IndexOf(p);
        var ziel = i + Math.Sign(richtung);
        if (ziel >= 0 && ziel < alle.Count && ziel != i)
        {
            var vorgang = db.NeuerVorgang("Tagesordnung umgestellt", ausfuehrung, zeit);
            (p.Reihenfolge, alle[ziel].Reihenfolge) = (alle[ziel].Reihenfolge, p.Reihenfolge);
            p.GeaendertVon(vorgang);
            alle[ziel].GeaendertVon(vorgang);
            await db.SaveChangesAsync(abbruch);
        }

        return Schritte(p.VersammlungId, $"„{p.Titel}“ ist verschoben.");
    }

    public async Task<NaechsteSchritte> UnterlageHinzufuegenAsync(Guid punktId, string dateiname, byte[] inhalt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(inhalt);
        var p = await PunktAsync(punktId, abbruch);
        (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, (await LadenAsync(p.VersammlungId, abbruch)).Rahmen.EinheitId, abbruch)).Sicherstellen();
        if (inhalt.Length > Versammlungsunterlage.HoechstensBytes || Dateiformate.Erkennen(inhalt) is not { } format)
        {
            throw new FachlicherFehler("DATEI_UNGEEIGNET", $"Eine Unterlage muss ein PDF oder ein Bild (JPEG, PNG) mit höchstens {Versammlungsunterlage.HoechstensBytes / 1024 / 1024} MB sein.");
        }

        var u = new Versammlungsunterlage { TagesordnungspunktId = punktId, Dateiname = Dateiname(dateiname), Format = format, Inhalt = inhalt };
        u.Durch(db.NeuerVorgang("Unterlage abgelegt", ausfuehrung, zeit));
        db.Add(u);
        await db.SaveChangesAsync(abbruch);
        return Schritte(p.VersammlungId, $"„{u.Dateiname}“ liegt bei „{p.Titel}“.");
    }

    public async Task<(Dateiformat Format, byte[] Inhalt)> UnterlageAsync(Guid id, CancellationToken abbruch = default)
    {
        var versammlung = await (from u in db.Q<Versammlungsunterlage>()
                                 join p in db.Q<Tagesordnungspunkt>() on u.TagesordnungspunktId equals p.Id
                                 where u.Id == id
                                 select (Guid?)p.VersammlungId).FirstOrDefaultAsync(abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Unterlage gibt es nicht.");
        await Versammlungsrechte.SehenAsync(db, ausfuehrung, Heute, versammlung, (await LadenAsync(versammlung, abbruch)).Rahmen.EinheitId, abbruch);
        var datei = await db.Q<Versammlungsunterlage>().Where(u => u.Id == id).Select(u => new { u.Format, Inhalt = u.Inhalt ?? db.Q<Domain.Finanzen.Pruefbericht>().Where(b => b.Id == u.PruefberichtId).Select(b => b.Inhalt).First() }).SingleAsync(abbruch);
        return (datei.Format, datei.Inhalt);
    }

    public async Task<NaechsteSchritte> RahmenpunktAnlegenAsync(Guid id, TimeOnly? beginn, string titel, CancellationToken abbruch = default)
    {
        var g = await ZumVorbereitenAsync(id, abbruch);
        var r = new Programmpunkt { VeranstaltungId = g.Rahmen.Id, Tagversatz = g.V.Tagversatz, Art = Programmart.Sonstiges, Beginn = beginn, Titel = Kurz(titel, "Bitte sagen, was im Rahmenprogramm stattfindet") };
        r.AngelegtVon(db.NeuerVorgang("Rahmenprogramm ergänzt", ausfuehrung, zeit));
        db.Add(r);
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"„{r.Titel}“ steht im Rahmenprogramm.");
    }

    public async Task<NaechsteSchritte> RahmenpunktEntfernenAsync(Guid id, Guid rahmenpunktId, CancellationToken abbruch = default)
    {
        var g = await ZumVorbereitenAsync(id, abbruch);
        var r = await db.Q<Programmpunkt>().FirstOrDefaultAsync(x => x.Id == rahmenpunktId && x.VeranstaltungId == g.Rahmen.Id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Programmteil gibt es nicht mehr.");
        r.BeendetVon(db.NeuerVorgang("Rahmenprogramm gekürzt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, $"„{r.Titel}“ ist aus dem Rahmenprogramm genommen.");
    }

    // ---- Anträge der Mitglieder ----

    public async Task<NaechsteSchritte> AntragStellenAsync(Guid id, string titel, string text, CancellationToken abbruch = default)
    {
        (await AnsichtAsync(id, abbruch)).AntragStellen.Sicherstellen();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 8000)
        {
            throw new FachlicherFehler("ANTRAG_UNVOLLSTAENDIG", "Bitte den Wortlaut angeben (höchstens 8000 Zeichen).");
        }

        var a = new Versammlungsantrag { VersammlungId = id, Titel = Kurz(titel, "Bitte sagen, worum es geht"), Text = text.Trim() };
        a.AngelegtVon(db.NeuerVorgang("Antrag zur Tagesordnung gestellt", ausfuehrung, zeit));
        db.Add(a);
        await db.SaveChangesAsync(abbruch);
        return Schritte(id, "Ihr Antrag ist eingegangen. Der Vorstand nimmt ihn in die Tagesordnung auf oder begründet, warum nicht.");
    }

    public async Task<NaechsteSchritte> AntragAufnehmenAsync(Guid antragId, CancellationToken abbruch = default)
    {
        var a = await AntragAsync(antragId, abbruch);
        await ZumVorbereitenAsync(a.VersammlungId, abbruch);
        await EinreihenAsync(db, new() { VersammlungId = a.VersammlungId, Art = Punktart.Antrag, Titel = a.Titel, Text = a.Text.Length <= 4000 ? a.Text : null, VersammlungsantragId = a.Id },
            db.NeuerVorgang("Antrag aufgenommen", ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        return Schritte(a.VersammlungId, $"„{a.Titel}“ steht auf der Tagesordnung. Schicken Sie einen Nachtrag zur Einladung.");
    }

    /// <summary>Nicht aufnehmen (Vorstand, mit Grund) oder zurückziehen (wer ihn gestellt hat).</summary>
    public async Task<NaechsteSchritte> AntragBeendenAsync(Guid antragId, string? grund, CancellationToken abbruch = default)
    {
        var a = await AntragAsync(antragId, abbruch);
        if (a.AngelegtDurch.HandelndePersonId != Angemeldet())
        {
            await ZumVorbereitenAsync(a.VersammlungId, abbruch);
            grund = Kurz(grund, "Bitte begründen, warum der Antrag nicht auf die Tagesordnung kommt");
        }

        a.BeendetVon(db.NeuerVorgang("Antrag zur Tagesordnung beendet", ausfuehrung, zeit, grund));
        await db.SaveChangesAsync(abbruch);
        return Schritte(a.VersammlungId, "Der Antrag ist erledigt.");
    }

    // ---- Einladung ----

    /// <summary>Lädt alle Mitglieder der Einheit ein, beim zweiten Mal als Nachtrag. Nach der Ladungsfrist nur mit Begründung.</summary>
    public async Task<NaechsteSchritte> EinladenAsync(Guid id, string? grund, CancellationToken abbruch = default)
    {
        var g = await ZumVorbereitenAsync(id, abbruch);
        var regeln = await Versammlungsrechte.RegelnAsync(db, g.Rahmen.EinheitId, g.Tag, abbruch);
        if (g.V.Form != Versammlungsform.Praesenz && g.V.Onlinezugang is null)
        {
            throw new FachlicherFehler("ONLINEZUGANG_FEHLT", "Bitte zuerst angeben, wie man online teilnimmt. Das gehört in die Einladung.");
        }

        if (g.Tag < Heute)
        {
            throw new FachlicherFehler("TERMIN_VORBEI", "Der Termin liegt in der Vergangenheit. Bitte zuerst einen neuen Tag eintragen.");
        }

        var zuSpaet = Heute > regeln.LetzterEinladungstag(g.Tag);
        if (zuSpaet && string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("LADUNGSFRIST", $"Die Ladungsfrist ist am {regeln.LetzterEinladungstag(g.Tag):dd.MM.yyyy} abgelaufen. Beschlüsse einer zu spät einberufenen Versammlung sind anfechtbar. " +
                "Verlegen Sie den Termin oder begründen Sie, warum Sie trotzdem einladen.");
        }

        var mitglieder = await Versammlungsrechte.MitgliederAsync(db, g.Rahmen.EinheitId, g.Tag, abbruch);
        var empfaenger = await Versammlungsrechte.EmpfaengerAsync(db, mitglieder, Heute, abbruch);
        if (empfaenger.Count == 0)
        {
            throw new FachlicherFehler("NIEMAND_EINZULADEN", $"„{g.Einheit.Name}“ hat am {g.Tag:dd.MM.yyyy} keine Mitglieder.");
        }

        var personen = empfaenger.Select(e => e.Person).Distinct().ToList();
        var mails = regeln.Ja(Satzungsregelart.EinladungPerMail) || g.Einheit.Art == Einheitsart.Gremium ? await postausgang.MailadressenAsync(personen, abbruch) : new Dictionary<Guid, string>();
        var anschriften = await Briefe.AnschriftenAsync(db, Heute, personen, abbruch);
        var nachtrag = await db.Q<Versammlungseinladung>().AnyAsync(e => e.VersammlungId == id, abbruch);
        var vorgang = db.NeuerVorgang(nachtrag ? "Nachtrag zur Einladung" : "Einladung zur Versammlung", ausfuehrung, zeit, zuSpaet ? grund : null);
        var einladung = new Versammlungseinladung { VersammlungId = id };
        einladung.Durch(vorgang);
        db.Add(einladung);
        db.AddRange(empfaenger.Select(e => new Einladungsempfaenger
        {
            VersammlungseinladungId = einladung.Id, PersonId = e.Person, FuerPersonId = e.Fuer,
            Weg = mails.ContainsKey(e.Person) ? Einladungsweg.Mail : anschriften.ContainsKey(e.Person) ? Einladungsweg.Brief : Einladungsweg.Keiner,
        }));

        var namen = await NamenAsync(empfaenger.SelectMany(e => new[] { e.Person, e.Fuer }).Distinct().ToList(), abbruch);
        var text = await TextAsync(g, regeln, Heute, abbruch);
        var betreff = Titel(nachtrag, g.Name) + $" am {g.Tag:dd.MM.yyyy}";
        foreach (var (person, mail) in mails)
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, betreff,
                string.Join("\n\n", text.Prepend(Anrede(namen, person, empfaenger)).Append($"Unterlagen und Anträge: in VereinPerfekt unter versammlungen/{id}")), "Einladung zur Versammlung");
        }

        await postausgang.PushEinstellenAsync(vorgang, personen, nachtrag ? "Nachtrag zur Einladung" : "Einladung", $"{g.Einheit.Name}: {g.Tag:dd.MM.yyyy}, {g.V.Beginn:HH:mm} Uhr", $"versammlungen/{id}", "Einladung zur Versammlung", abbruch);
        await db.SaveChangesAsync(abbruch);
        var briefe = personen.Count(p => !mails.ContainsKey(p) && anschriften.ContainsKey(p));
        var keiner = personen.Count(p => !mails.ContainsKey(p) && !anschriften.ContainsKey(p));
        return NaechsteSchritte.Mit($"Die {(nachtrag ? "Nachträge" : "Einladungen")} sind auf dem Weg, per Mail: {mails.Count}." + (briefe > 0 ? $" Briefe zum Drucken: {briefe}. Sie müssen vor Beginn der Ladungsfrist ankommen." : "") +
            (keiner > 0 ? $" Ohne Mail und Anschrift: {keiner}, bitte persönlich einladen." : ""), new Folgeschritt("Versammlung", $"/versammlungen/{id}", true), new Folgeschritt("Postausgang", "/postausgang"));
    }

    /// <summary>Briefe der letzten Einladung an alle ohne Mailadresse, in einer Datei zum Drucken.</summary>
    public async Task<(string Name, byte[] Inhalt)> BriefeAsync(Guid id, CancellationToken abbruch = default)
    {
        var g = await LadenAsync(id, abbruch);
        (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, g.Rahmen.EinheitId, abbruch)).Sicherstellen();
        var einladungen = await EinladungenAsync(id, abbruch);
        if (einladungen.Count == 0 || await GeaendertAsync(g, einladungen, abbruch))
        {
            throw new FachlicherFehler("EINLADUNG_VERALTET", "Seit der letzten Einladung hat sich etwas geändert. Senden Sie zuerst einen Nachtrag, dann passen die Briefe dazu.");
        }

        var letzte = einladungen[^1];
        var tag = LokalerTag(letzte.Vorgang.Zeitpunkt);
        var empfaenger = (await db.Q<Einladungsempfaenger>().AsNoTracking().Where(e => e.VersammlungseinladungId == letzte.Id && e.Weg == Einladungsweg.Brief).ToListAsync(abbruch)).Select(e => (Person: e.PersonId, Fuer: e.FuerPersonId)).ToList();
        var personen = empfaenger.Select(e => e.Person).Distinct().ToList();
        var anschriften = await Briefe.AnschriftenAsync(db, Heute, personen, abbruch);
        var namen = await NamenAsync(empfaenger.SelectMany(e => new[] { e.Person, e.Fuer }).Distinct().ToList(), abbruch);
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        var text = await TextAsync(g, await Versammlungsrechte.RegelnAsync(db, g.Rahmen.EinheitId, g.Tag, abbruch), tag, abbruch);
        var briefe = personen.Where(anschriften.ContainsKey).OrderBy(p => namen[p], StringComparer.CurrentCulture).Select(p => new Schriftstueck(absender,
            [namen[p], anschriften[p].Strasse, $"{anschriften[p].Postleitzahl} {anschriften[p].Ort}"], $"{ort}, {tag:dd.MM.yyyy}", Titel(einladungen.Count > 1, g.Name),
            text.Prepend(Anrede(namen, p, empfaenger)).Select(a => new Absatz(a)).ToList())).ToList();
        return briefe.Count == 0 ? throw new FachlicherFehler("KEINE_BRIEFE", "Alle Einladungen dieser Versammlung gehen per Mail.") : ("einladungen.pdf", pdf.Erzeugen(briefe));
    }

    private static string Titel(bool nachtrag, string name) => (nachtrag ? "Nachtrag zur Einladung: " : "Einladung: ") + name;

    private static string Anrede(Dictionary<Guid, string> namen, Guid person, IEnumerable<(Guid Person, Guid Fuer)> empfaenger)
    {
        var fuer = empfaenger.Where(e => e.Person == person && e.Fuer != person).Select(e => namen[e.Fuer]).Order(StringComparer.CurrentCulture).ToList();
        return $"Guten Tag {namen[person]}," + (fuer.Count == 0 ? "" : $"\n\ndiese Einladung bekommen Sie für {string.Join(", ", fuer)}.");
    }

    private async Task<IReadOnlyList<string>> TextAsync(Geladen g, Satzungsregeln regeln, DateOnly tag, CancellationToken abbruch)
    {
        var punkte = await PunkteAsync(db, g.V.Id, abbruch);
        var rahmen = await db.Q<Programmpunkt>().AsNoTracking().Where(r => r.VeranstaltungId == g.Rahmen.Id && r.BeendetDurchId == null).OrderBy(r => r.Tagversatz).ThenBy(r => r.Beginn).ThenBy(r => r.Titel).ToListAsync(abbruch);
        var ort = g.V.Form == Versammlungsform.Virtuell ? "" : $"\nOrt: {g.Ort}";
        var online = g.V.Onlinezugang is { } o ? $"\nOnline: {o}" : "";
        var text = new List<string>
        {
            $"wir laden Sie herzlich ein: {g.Name} ({g.Einheit.Name}).",
            $"Tag: {Tag(g.Tag)}, {g.V.Beginn:HH:mm} Uhr{ort}{online}",
            "Tagesordnung\n" + string.Join('\n', punkte.Select((p, i) => $"{i + 1}. {p.Titel}" + (string.IsNullOrWhiteSpace(p.Text) ? "" : $"\n    {p.Text.ReplaceLineEndings("\n    ")}"))),
        };
        if (rahmen.Count > 0)
        {
            text.Add("Außerdem im Programm\n" + string.Join('\n', rahmen.Select(r => string.Concat(g.Rahmen.Mehrtaegig ? $"{g.Rahmen.Tag(r):dd.MM.}{(r.Beginn is null ? ": " : ", ")}" : "", r.Beginn is { } b ? $"{b:HH:mm} Uhr: " : "", r.Titel))));
        }

        if (tag <= regeln.LetzterAntragstag(g.Tag))
        {
            text.Add($"Anträge zur Tagesordnung nehmen wir bis {regeln.LetzterAntragstag(g.Tag):dd.MM.yyyy} entgegen.");
        }

        text.Add($"Mit freundlichen Grüßen\n{await VereinsprofilDienst.VereinsnameAsync(db, Heute, abbruch)}");
        return text;
    }

    // ---- Hilfen ----

    internal static Versammlungsstand Stand(Versammlung v, bool eingeladen) => v.Beendet ? Versammlungsstand.Abgesagt : v.GeschlossenDurchId is not null ? Versammlungsstand.Geschlossen
        : v.EroeffnetDurchId is not null ? Versammlungsstand.Laeuft : eingeladen ? Versammlungsstand.Eingeladen : Versammlungsstand.Vorbereitung;

    private static Freigabe Aenderbar(Versammlung v, Freigabe vorbereiten) => !vorbereiten.Erlaubt ? vorbereiten : v.Beendet ? Freigabe.Nein("ABGESAGT", "Die Versammlung ist abgesagt.")
        : v.EroeffnetDurchId is not null ? Freigabe.Nein("SCHON_EROEFFNET", "Die Versammlung ist eröffnet, Einladung und Tagesordnung stehen fest.") : Freigabe.Ja;

    /// <summary>Angaben, Tagesordnung oder Programm sind jünger als die letzte Einladung.</summary>
    private async Task<bool> GeaendertAsync(Geladen g, List<Versammlungseinladung> einladungen, CancellationToken abbruch)
    {
        if (einladungen.Count == 0 || g.V.EroeffnetDurchId is not null || g.V.Beendet)
        {
            return false;
        }

        var am = einladungen[^1].Vorgang.Zeitpunkt;
        return await db.Q<Versammlung>().AnyAsync(v => v.Id == g.V.Id && v.GeaendertDurch!.Zeitpunkt > am, abbruch)
            || await db.Q<Tagesordnungspunkt>().AnyAsync(p => p.VersammlungId == g.V.Id && (p.BeendetDurchId == null ? p.AngelegtDurch.Zeitpunkt > am : p.AngelegtDurch.Zeitpunkt <= am && p.BeendetDurch!.Zeitpunkt > am), abbruch)
            || await db.Q<Programmpunkt>().AnyAsync(p => p.VeranstaltungId == g.Rahmen.Id && (p.BeendetDurchId == null ? p.AngelegtDurch.Zeitpunkt > am : p.AngelegtDurch.Zeitpunkt <= am && p.BeendetDurch!.Zeitpunkt > am), abbruch);
    }

    private Task<List<Versammlungseinladung>> EinladungenAsync(Guid id, CancellationToken abbruch) =>
        db.Q<Versammlungseinladung>().AsNoTracking().Include(e => e.Vorgang).Where(e => e.VersammlungId == id).OrderBy(e => e.Vorgang.Zeitpunkt).ThenBy(e => e.Id).ToListAsync(abbruch);

    private async Task<Geladen> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var v = await db.Q<Versammlung>().FirstOrDefaultAsync(x => x.Id == id, abbruch) ?? throw new FachlicherFehler("VERSAMMLUNG_UNBEKANNT", "Diese Versammlung gibt es nicht.", abhilfe: new("Versammlungen", "veranstaltungen?t.enthaelt=Versammlung"));
        var r = await db.Q<Veranstaltung>().SingleAsync(x => x.Id == v.VeranstaltungId, abbruch);
        return new(v, r, await db.Gueltig<Einheitsangaben>(Heute).SingleAsync(e => e.EinheitId == r.EinheitId, abbruch));
    }

    private async Task<Geladen> ZumVorbereitenAsync(Guid id, CancellationToken abbruch)
    {
        var g = await LadenAsync(id, abbruch);
        Aenderbar(g.V, await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, g.Rahmen.EinheitId, abbruch)).Sicherstellen();
        return g;
    }

    private async Task<Satzungsregeln> PruefenAsync(Versammlungsentwurf e, CancellationToken abbruch)
    {
        Kurz(e.Name, "Bitte einen Namen angeben, z. B. „Jahreshauptversammlung“");
        if (e.Datum < Heute || !Enum.IsDefined(e.Form) || (e.Form != Versammlungsform.Virtuell && string.IsNullOrWhiteSpace(e.Ort)) || e.Ort?.Length > 200 || e.Onlinezugang?.Length > 400)
        {
            throw new FachlicherFehler("ANGABEN_UNVOLLSTAENDIG", "Bitte einen Tag ab heute und einen Ort angeben.");
        }

        if (e.Form == Versammlungsform.Praesenz && !string.IsNullOrWhiteSpace(e.Onlinezugang))
        {
            throw new FachlicherFehler("FORM_PASST_NICHT", "Wer online teilnehmen kann, braucht die Form „vor Ort und online“ oder „nur online“.");
        }

        var regeln = await Versammlungsrechte.RegelnAsync(db, e.EinheitId, e.Datum, abbruch);
        return e.Form == Versammlungsform.Virtuell && !regeln.Ja(Satzungsregelart.VirtuelleVersammlung)
            ? throw new FachlicherFehler("VIRTUELL_NICHT_ERLAUBT", "Eine rein virtuelle Versammlung braucht die Satzung oder einen Beschluss der Mitglieder. Vor Ort mit Online-Teilnahme geht auch ohne.",
                "Vorstand trägt die Regel ein", new("Regeln aus der Satzung", "verwaltung/satzungsregeln"))
            : regeln;
    }

    /// <summary>Eigener Name nur, wenn er vom Namen der Veranstaltung abweicht.</summary>
    private static string? Bezeichnung(Versammlungsentwurf e, Veranstaltung rahmen) => e.Name.Trim() == rahmen.Name ? null : e.Name.Trim();

    private static string Ort(Versammlungsentwurf e) => e.Form == Versammlungsform.Virtuell ? "online" : e.Ort.Trim();

    private static (string Titel, string? Text) PunktPruefen(Punktart art, string titel, string? text) =>
        !Enum.IsDefined(art) || text?.Length > 4000 ? throw new FachlicherFehler("PUNKT_UNVOLLSTAENDIG", "Die Erläuterung darf höchstens 4000 Zeichen haben.")
            : (Kurz(titel, "Bitte einen Titel für den Punkt angeben"), Leer(text));

    /// <summary>Neue Punkte kommen vor „Verschiedenes“.</summary>
    internal static async Task EinreihenAsync(Datenbank db, Tagesordnungspunkt neu, Vorgang vorgang, CancellationToken abbruch)
    {
        var ende = (await PunkteAsync(db, neu.VersammlungId, abbruch)).LastOrDefault();
        neu.Reihenfolge = (ende?.Reihenfolge ?? 0) + 1;
        if (ende is { Art: Punktart.Verschiedenes } && neu.Art != Punktart.Verschiedenes)
        {
            (ende.Reihenfolge, neu.Reihenfolge) = (neu.Reihenfolge, ende.Reihenfolge);
            ende.GeaendertVon(vorgang);
        }

        neu.AngelegtVon(vorgang);
        db.Add(neu);
    }

    internal static Task<List<Tagesordnungspunkt>> PunkteAsync(Datenbank db, Guid versammlungId, CancellationToken abbruch) =>
        db.Q<Tagesordnungspunkt>().Where(p => p.VersammlungId == versammlungId && p.BeendetDurchId == null).OrderBy(p => p.Reihenfolge).ToListAsync(abbruch);

    private async Task<Tagesordnungspunkt> PunktAsync(Guid id, CancellationToken abbruch) =>
        await db.Q<Tagesordnungspunkt>().FirstOrDefaultAsync(p => p.Id == id && p.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Tagesordnungspunkt gibt es nicht mehr.");

    /// <summary>Offener Antrag: weder beendet noch schon auf der Tagesordnung.</summary>
    private async Task<Versammlungsantrag> AntragAsync(Guid id, CancellationToken abbruch)
    {
        var a = await db.Q<Versammlungsantrag>().Include(x => x.AngelegtDurch).FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Antrag gibt es nicht mehr.");
        return await db.Q<Tagesordnungspunkt>().AnyAsync(p => p.VersammlungsantragId == id && p.BeendetDurchId == null, abbruch)
            ? throw new FachlicherFehler("SCHON_AUFGENOMMEN", "Dieser Antrag steht schon auf der Tagesordnung.", "Vorstand")
            : a;
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch) =>
        await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch);

    private static DateOnly LokalerTag(DateTimeOffset am) => DateOnly.FromDateTime(Vereinszeit.Lokal(am));

    private static string Tag(DateOnly tag) => tag.ToString("dddd, d. MMMM yyyy", Deutsch);

    private static NaechsteSchritte Schritte(Guid id, string meldung) => NaechsteSchritte.Mit(meldung, new Folgeschritt("Versammlung", $"/versammlungen/{id}", true));

    internal static string? Leer(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    internal static string Kurz(string? text, string aufforderung) => Leer(text) is { Length: <= 200 } t && !t.Any(char.IsControl) ? t
        : throw new FachlicherFehler("TEXT_FEHLT", $"{aufforderung} (höchstens 200 Zeichen).");

    private static string Dateiname(string? name)
    {
        var n = new string(Path.GetFileName(name ?? "").Where(c => !char.IsControl(c) && c is not ('"' or '\\' or '/')).ToArray()).Trim();
        return n.Length == 0 ? "unterlage" : n[..Math.Min(n.Length, 200)];
    }

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
}
