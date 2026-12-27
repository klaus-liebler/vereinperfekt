using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Fundbuero;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Termine;

public enum Terminart
{
    Auswaertsturnier,
    EigenesTurnier,

    /// <summary>Training, Probe oder Sitzung einer Gruppe (Modul 7).</summary>
    Training,

    /// <summary>Versammlung oder Sitzung, zu der eingeladen ist (Modul 12).</summary>
    Versammlung,

    /// <summary>Zugesagte Helferschicht (Modul 14).</summary>
    Schicht,

    /// <summary>Fest oder Feier mit Einladung (Modul 14).</summary>
    Veranstaltung,

    /// <summary>Konzert oder Vorstellung mit Einladung (UC-710).</summary>
    Auffuehrung,

    /// <summary>Spiel in einer Liga, die ein anderer führt (Modul 11).</summary>
    Ligaspiel,
}

/// <summary>Wen der Termin betrifft (man selbst, ein Kind, eine begleitete Person) und die bisherige Antwort.</summary>
public sealed record Terminperson(Guid PersonId, string Vorname, bool Ich, Antwort? Antwort, bool DarfAntworten);

public sealed record Termin(Guid Id, Terminart Art, string Titel, string Mannschaft, DateOnly Datum, TimeOnly? Beginn, string Ort, string? Treffpunkt,
    DateTimeOffset? RueckmeldungBis, Freigabe Antworten, string Link, IReadOnlyList<Terminperson> Personen,
    TimeOnly? Ende = null, string? Ausfall = null, string? Feiertag = null,
    Terminschluessel? Schluessel = null, bool Zusagepflicht = true, bool Geleitet = false, bool Vertretung = false)
{
    /// <summary>Ohne Zusagepflicht gelten alle als dabei; dann fehlt keine Antwort.</summary>
    public bool AntwortFehlt => Zusagepflicht && Personen.Any(p => p.DarfAntworten && p.Antwort is null);

    /// <summary>Alle Betroffenen haben abgesagt: gehört nicht in den Kalender, außer man leitet die Gruppe.</summary>
    public bool Abgesagt => !Geleitet && Personen.Count > 0 && Personen.All(p => p.Antwort == Antwort.Absage);
}

/// <summary>Was zu tun ist: ungelesene Nachrichten und Aufgaben der eigenen Funktion im Verein.</summary>
public sealed record ZuTun(string Text, string Link);

public sealed record HeuteAnsicht(string Vorname, DateOnly Heute, IReadOnlyList<Termin> Termine, IReadOnlyList<ZuTun> Aufgaben);

/// <summary>
/// Startseite „Heute“ (UC-402): die nächsten Termine der eigenen Familie und der geleiteten Mannschaften sowie offene Aufgaben. Termine
/// entstehen aus Auswärtsturnieren, eigenen Turnieren und den Regel- und Zusatzterminen der Gruppen (Modul 7).
/// </summary>
public sealed class HeuteDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AuswaertsDienst auswaerts, MitgliederDienst mitglieder,
    FundbueroDienst fundbuero, AufgabenDienst aufgabenDienst, Finanzen.AbrechnungsDienst abrechnungen, Postausgang postausgang)
{
    /// <summary>So weit schaut die Startseite voraus.</summary>
    public const int Vorschautage = 60;

    /// <summary>Training und Proben wiederholen sich; mehr als zwei Wochen davon verdecken die besonderen Termine.</summary>
    public const int VorschautageTraining = 14;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<HeuteAnsicht> AnsichtAsync(CancellationToken abbruch = default)
    {
        var ich = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        return new HeuteAnsicht((await VornamenAsync([ich], abbruch)).GetValueOrDefault(ich, ""), Heute,
            (await TermineAsync(ich, Heute.AddDays(-1), Heute.AddDays(Vorschautage), abbruch))
                .Where(t => t.Datum >= Heute || (t.Ende < t.Beginn && Heute.ToDateTime(t.Ende.Value) > Vereinszeit.Lokal(zeit.GetUtcNow())))   // läuft noch seit gestern Abend
                .Where(t => t.Art != Terminart.Training || t.Vertretung || t.Datum < Heute.AddDays(VorschautageTraining)).ToList(), await AufgabenAsync(ich, abbruch));
    }

    /// <summary>Termine einer Person im Zeitraum (Tage einschließlich). Ohne Rechteprüfung: nur für die Person selbst und ihr Kalender-Abo.</summary>
    internal async Task<IReadOnlyList<Termin>> TermineAsync(Guid person, DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        var vertreten = await auswaerts.AntwortendAsync(person, abbruch);
        var betroffen = vertreten.Append(person).Distinct().ToList();
        var mitgliedschaften = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => betroffen.Contains(m.PersonId) && m.Status == Mitgliedsstatus.Aktiv)
            .Select(m => new { m.PersonId, m.EinheitId }).ToListAsync(abbruch);
        // Zum Fest sind auch passive, fördernde und Ehrenmitglieder eingeladen
        var alleMitgliedschaften = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => betroffen.Contains(m.PersonId)).Select(m => new { m.PersonId, m.EinheitId }).ToListAsync(abbruch);
        var meineEinheiten = alleMitgliedschaften.Select(m => m.EinheitId).Distinct().ToList();
        var geleitet = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == person && f.Rolle == Rolle.Uebungsleitung).Select(f => f.EinheitId).ToListAsync(abbruch);
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, abbruch);
        var vornamen = await VornamenAsync(betroffen, abbruch);

        var meine = mitgliedschaften.Select(m => m.EinheitId).Concat(geleitet).ToHashSet();
        var einladungen = await (from t in db.Q<Auswaertsteilnahme>().AsNoTracking()
                                 join v in db.Q<Veranstaltung>().AsNoTracking() on t.VeranstaltungId equals v.Id
                                 where v.Datum >= von && v.Datum <= bis && meine.Contains(v.EinheitId)
                                 select new { t, v }).ToListAsync(abbruch);
        var ids = einladungen.Select(a => a.t.Id).ToList();
        var antworten = (await db.Q<Rueckmeldung>().AsNoTracking().Include(r => r.Vorgang)
                .Where(r => r.AuswaertsteilnahmeId != null && ids.Contains(r.AuswaertsteilnahmeId.Value) && betroffen.Contains(r.PersonId)).ToListAsync(abbruch))
            .GroupBy(r => (r.AuswaertsteilnahmeId!.Value, r.PersonId)).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Vorgang.Zeitpunkt).ThenBy(r => r.Id).Last().Antwort);
        var termine = einladungen.Select(x =>
        {
            var (a, v) = (x.t, x.v);
            var offen = auswaerts.RueckmeldungOffen(new Auswaertseinladung(a, v, string.Empty));
            var personen = mitgliedschaften.Where(m => m.EinheitId == v.EinheitId).Select(m => m.PersonId).Distinct()
                .Select(p => new Terminperson(p, vornamen.GetValueOrDefault(p, "?"), p == person,
                    antworten.TryGetValue((a.Id, p), out var antwort) ? antwort : null, offen.Erlaubt && vertreten.Contains(p)))
                .OrderByDescending(p => p.Ich).ThenBy(p => p.Vorname, StringComparer.CurrentCulture).ToList();
            return new Termin(a.Id, Terminart.Auswaertsturnier, v.Name, einheiten.GetValueOrDefault(v.EinheitId)?.Name ?? "?", v.Datum, v.Beginn, v.Ort, a.Treffpunkt,
                a.RueckmeldungBis, offen, $"auswaerts/{a.Id}", personen, Geleitet: geleitet.Contains(v.EinheitId));
        }).ToList();

        // Eigene Turniere auch, wenn die Abteilung oder der ganze Verein über der eigenen Mannschaft ausrichtet
        var ausrichtend = new HashSet<Guid>();
        foreach (var start in meine)
        {
            for (Guid? e = start; e is { } id && ausrichtend.Add(id); e = einheiten.GetValueOrDefault(id)?.UebergeordneteEinheitId)
            {
            }
        }

        termine.AddRange((await (from t in db.Q<Turnier>().AsNoTracking()
                                 join v in db.Q<Veranstaltung>().AsNoTracking() on t.VeranstaltungId equals v.Id
                                 where v.Datum >= von && v.Datum <= bis && ausrichtend.Contains(v.EinheitId)
                                 select new { t, v }).ToListAsync(abbruch))
            .Select(x => new Termin(x.t.Id, Terminart.EigenesTurnier, TurnierDienst.Turniername(x.v, x.t),
                einheiten.GetValueOrDefault(x.v.EinheitId)?.Name ?? "?", x.v.Datum, x.t.Beginn, x.v.Ort, null, null,
                Freigabe.Nein("KEINE_RUECKMELDUNG", "Für eigene Turniere gibt es keine Zu- oder Absage."), $"turniere/{x.t.Id}/live", [])));
        termine.AddRange((await Fremdergebnisse.FremdergebnisDienst.LigaspieleAsync(db, meine, von, bis, abbruch)).Select(x => new Termin(x.Spiel.Id, Terminart.Ligaspiel, $"{x.Spiel.Heim} – {x.Spiel.Gast}",
            einheiten.GetValueOrDefault(x.Wettbewerb.EinheitId!.Value)?.Name ?? "?", x.Spiel.Tag!.Value, x.Spiel.Beginn, x.Wettbewerb.Bezeichnung!, null, null,
            Freigabe.Nein("KEINE_RUECKMELDUNG", "Für Ligaspiele gibt es keine Zu- oder Absage."), $"ergebnisse/{x.Wettbewerb.Id}", [])));
        var tagende = await Versammlungen.Versammlungsrechte.MeineEinheitenAsync(db, person, Heute, abbruch);
        termine.AddRange((await (from s in db.Q<Versammlung>().AsNoTracking()
                                 join v in db.Q<Veranstaltung>().AsNoTracking() on s.VeranstaltungId equals v.Id
                                 where s.BeendetDurchId == null && v.Datum >= von && v.Datum <= bis && tagende.Contains(v.EinheitId) && db.Q<Versammlungseinladung>().Any(e => e.VersammlungId == s.Id)
                                 select new { s, v }).ToListAsync(abbruch))
            .Select(x => new Termin(x.s.Id, Terminart.Versammlung, x.v.Name, einheiten.GetValueOrDefault(x.v.EinheitId)?.Name ?? "?", x.v.Datum, x.s.Beginn, x.v.Ort, null, null,
                Freigabe.Nein("KEINE_RUECKMELDUNG", "Für Versammlungen gibt es keine Zu- oder Absage."), $"versammlungen/{x.s.Id}", [])));
        // Aufbau und Abbau liegen bis zu 30 Tage neben dem Veranstaltungstag
        termine.AddRange((await (from z in db.Q<Schichtzusage>().AsNoTracking()
                                 join s in db.Q<Schicht>().AsNoTracking() on z.SchichtId equals s.Id
                                 join v in db.Q<Veranstaltung>().AsNoTracking() on s.VeranstaltungId equals v.Id
                                 where z.BeendetDurchId == null && s.BeendetDurchId == null && v.BeendetDurchId == null && betroffen.Contains(z.PersonId) && v.Datum >= von.AddDays(-30) && v.Datum <= bis.AddDays(30)
                                 select new { z, s, v }).ToListAsync(abbruch))
            .Where(x => x.v.Datum.AddDays(x.s.Tagversatz) >= von && x.v.Datum.AddDays(x.s.Tagversatz) <= bis).GroupBy(x => x.s.Id)
            .Select(g => (g.First().s, g.First().v, Personen: g.Select(x => x.z.PersonId).ToList()))
            .Select(x => new Termin(x.s.Id, Terminart.Schicht, $"Helfen: {x.s.Titel}", x.v.Name, x.v.Datum.AddDays(x.s.Tagversatz), x.s.Beginn, x.s.Ort ?? x.v.Ort, null, null,
                Freigabe.Nein("KEINE_RUECKMELDUNG", "Austragen können Sie sich im Schichtplan der Veranstaltung."), SchichtDienst.Link(x.v.Id),
                x.Personen.Select(p => new Terminperson(p, vornamen.GetValueOrDefault(p, "?"), p == person, Antwort.Zusage, false)).OrderByDescending(p => p.Ich).ThenBy(p => p.Vorname, StringComparer.CurrentCulture).ToList(), x.s.Ende)));
        var feste = (await (from e in db.Q<Einladung>().AsNoTracking()
                            join v in db.Q<Veranstaltung>().AsNoTracking() on e.VeranstaltungId equals v.Id
                            where v.BeendetDurchId == null && v.Datum >= von && v.Datum <= bis && meineEinheiten.Contains(e.EinheitId!.Value)
                            select new { e, v }).ToListAsync(abbruch)).GroupBy(x => x.v.Id).ToList();
        var zusagen = await EinladungsDienst.LetzteAsync(db, feste.Select(g => g.Key).ToList(), betroffen, abbruch);
        termine.AddRange(feste.Select(g =>
        {
            var v = g.First().v;
            return new Termin(v.Id, Terminart.Veranstaltung, v.Name, einheiten.GetValueOrDefault(v.EinheitId)?.Name ?? "?", v.Datum, v.Beginn, v.Ort, null,
                Domain.Karten.Kartenregeln.Beginn(g.Max(x => x.e.AntwortBis), new(23, 59)), Freigabe.Ja, $"veranstaltungen/{v.Id}",
                alleMitgliedschaften.Where(m => g.Any(x => x.e.EinheitId == m.EinheitId)).Select(m => m.PersonId).Distinct()
                    .Select(p => new Terminperson(p, vornamen.GetValueOrDefault(p, "?"), p == person, zusagen.GetValueOrDefault((v.Id, p))?.Antwort, v.Datum >= Heute && vertreten.Contains(p)))
                    .OrderByDescending(p => p.Ich).ThenBy(p => p.Vorname, StringComparer.CurrentCulture).ToList());
        }));
        termine.AddRange(await AuffuehrungenAsync(person, von, bis, betroffen, vertreten, mitgliedschaften.Select(m => (m.PersonId, m.EinheitId)).ToList(), vornamen, geleitet, abbruch));
        var profil = await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch);
        var bezeichnung = profil.Vorlage.Regeltermin;
        var raeume = (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).ToDictionary(r => r.Id);
        var vertretungen = (await db.Q<Vertretungsanfrage>().Where(a => a.PersonId == person && a.BeendetDurchId == null && a.Antwort == Antwort.Zusage)
            .Select(a => a.GruppenterminId).ToListAsync(abbruch)).ToHashSet();
        bool Vertritt(Terminvorkommen v) => v.Abweichung is { } a && vertretungen.Contains(a.Id);
        var trainings = (await Terminplanlader.LadenAsync(db, Heute, von, abbruch)).Vorkommen(von, bis, vertretungen.Count > 0 ? null : meine)
            .Where(v => meine.Contains(v.EinheitId) || Vertritt(v)).ToList();
        var eingeladen = await Probenplan.EingeladenAsync(db, trainings.Select(v => v.Abweichung?.Id).OfType<Guid>().ToList(), abbruch);
        List<Guid> Teilnehmende(Terminvorkommen v) => mitgliedschaften.Where(m => m.EinheitId == v.EinheitId).Select(m => m.PersonId).Distinct()
            .Where(p => v.Abweichung is not { } a || eingeladen.GetValueOrDefault(a.Id) is not { } e || e.Contains(p)).ToList();
        // Nach Probenplan nicht gebraucht: kein Termin
        trainings = trainings.Where(v => geleitet.Contains(v.EinheitId) || Vertritt(v) || Teilnehmende(v).Count > 0).ToList();
        var pflicht = await Rueckmeldungen.ZusagepflichtAsync(db, trainings.Select(v => v.EinheitId).ToHashSet(), abbruch);
        var abmeldungen = await Rueckmeldungen.LetzteAsync(db, trainings.Select(v => v.Abweichung?.Id).OfType<Guid>().ToList(), abbruch);
        termine.AddRange(trainings.Select(v =>
        {
            var offen = v.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", "Der Termin fällt aus.")
                : Rueckmeldungen.Begonnen(v, zeit) ? Freigabe.Nein("BEGONNEN", "Der Termin hat schon begonnen.") : Freigabe.Ja;
            var raum = v.RaumId is { } r ? raeume.GetValueOrDefault(r) : null;
            return new Termin(v.Schluessel.Kennung, Terminart.Training, bezeichnung, einheiten.GetValueOrDefault(v.EinheitId)?.Name ?? "?", v.Datum, v.Beginn,
                raum is null ? "" : raum.Adresse is { } ort ? $"{raum.Pfad}, {ort}" : raum.Pfad, null, null,
                offen, $"training/termin/{v.Schluessel}",
                Teilnehmende(v)
                    .Select(p => new Terminperson(p, vornamen.GetValueOrDefault(p, "?"), p == person,
                        abmeldungen.GetValueOrDefault((v.Abweichung?.Id ?? Guid.Empty, p))?.Antwort, offen.Erlaubt && vertreten.Contains(p)))
                    .OrderByDescending(p => p.Ich).ThenBy(p => p.Vorname, StringComparer.CurrentCulture).ToList(), v.Ende, v.Ausfall,
                Schluessel: v.Schluessel, Zusagepflicht: pflicht(v.EinheitId, v.Datum), Geleitet: geleitet.Contains(v.EinheitId) || Vertritt(v), Vertretung: Vertritt(v));
        }));
        return termine.Select(t => t with { Feiertag = profil.Feiertag(t.Datum) }).OrderBy(t => t.Datum).ThenBy(t => t.Beginn).ThenBy(t => t.Titel, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Aufführungen, zu denen eine eigene Gruppe oder jemand als Aushilfe eingeladen ist.</summary>
    private async Task<List<Termin>> AuffuehrungenAsync(Guid person, DateOnly von, DateOnly bis, List<Guid> betroffen, HashSet<Guid> vertreten, List<(Guid PersonId, Guid EinheitId)> mitgliedschaften,
        Dictionary<Guid, string> vornamen, List<Guid> geleitet, CancellationToken abbruch)
    {
        var einheiten = mitgliedschaften.Select(m => m.EinheitId).Concat(geleitet).ToHashSet();
        var einladungen = await (from e in db.Q<Einladung>().AsNoTracking().Include(e => e.Vorgang)
                                 join p in db.Q<Programmpunkt>() on e.ProgrammpunktId equals p.Id
                                 join v in db.Q<Veranstaltung>() on p.VeranstaltungId equals v.Id
                                 where v.Datum >= von && v.Datum <= bis && ((e.EinheitId != null && einheiten.Contains(e.EinheitId.Value)) || (e.PersonId != null && betroffen.Contains(e.PersonId.Value)))
                                 select e).ToListAsync(abbruch);
        var ziele = await Einladungsziele.FuerAsync(db, Heute, einladungen, abbruch);
        var antworten = await Rueckmeldungen.LetzteJeZielAsync(db, einladungen.Select(e => e.ProgrammpunktId!.Value).Distinct().ToList(), abbruch);
        var termine = new List<Termin>();
        foreach (var punkt in einladungen.Where(e => ziele.ContainsKey(e.Id)).GroupBy(e => e.ProgrammpunktId!.Value))
        {
            var z = ziele[punkt.First().Id];
            var personen = new HashSet<Guid>();
            foreach (var e in punkt)
            {
                personen.UnionWith(e.PersonId is { } aushilfe ? [aushilfe]
                    : (await Einladungsziele.EingeladeneAsync(db, Heute, ziele[e.Id], abbruch)).Intersect(mitgliedschaften.Where(m => m.EinheitId == e.EinheitId).Select(m => m.PersonId)));
            }

            var leitet = punkt.Any(e => geleitet.Contains(ziele[e.Id].EinheitId));
            if (personen.Count == 0 && !leitet)
            {
                continue;   // nach der Programmfolge nicht gebraucht
            }

            var offen = z.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", z.Ausfall)
                : Vereinszeit.Lokal(zeit.GetUtcNow()) >= z.BeginntAm ? Freigabe.Nein("BEGONNEN", "Der Termin hat schon begonnen.") : Freigabe.Ja;
            termine.Add(new Termin(punkt.Key, Terminart.Auffuehrung, z.Titel, string.Join(", ", punkt.Select(e => ziele[e.Id].Gruppe).Distinct().Order(StringComparer.CurrentCulture)), z.Datum, z.Beginn, z.Ort, null,
                Domain.Karten.Kartenregeln.Beginn(punkt.OrderByDescending(e => e.Vorgang.Zeitpunkt).First().AntwortBis, new(23, 59)), offen, leitet ? AntwortDienst.Seite(ziele[punkt.First(e => geleitet.Contains(ziele[e.Id].EinheitId)).Id]) : z.Link,
                personen.Select(p => new Terminperson(p, vornamen.GetValueOrDefault(p, "?"), p == person, antworten.GetValueOrDefault((punkt.Key, p))?.Antwort, offen.Erlaubt && (vertreten.Contains(p) || p == person)))
                    .OrderByDescending(p => p.Ich).ThenBy(p => p.Vorname, StringComparer.CurrentCulture).ToList(), z.Ende, z.Ausfall, Geleitet: leitet));
        }

        return termine;
    }

    private async Task<IReadOnlyList<ZuTun>> AufgabenAsync(Guid ich, CancellationToken abbruch)
    {
        var aufgaben = new List<ZuTun>();
        if (await NachrichtenDienst.Ungelesen(db, ich).CountAsync(abbruch) is > 0 and var nachrichten)
        {
            aufgaben.Add(new(nachrichten == 1 ? "1 Nachricht ist noch nicht gelesen" : $"{nachrichten} Nachrichten sind noch nicht gelesen", "nachrichten"));
        }

        if (await Versammlungen.BeschlussDienst.OhneMeineStimmeAsync(db, ich, Heute, abbruch) is > 0 and var umlaeufe)
        {
            aufgaben.Add(new(umlaeufe == 1 ? "1 Umlaufbeschluss wartet auf Ihre Stimme" : $"{umlaeufe} Umlaufbeschlüsse warten auf Ihre Stimme", "beschluesse"));
        }

        // Weiter weg als die Vorschau: sonst übersieht man die Einladung bis kurz vor dem Fest
        aufgaben.AddRange((await TermineAsync(ich, Heute.AddDays(Vorschautage + 1), Heute.AddYears(1), abbruch)).Where(t => t.Art is Terminart.Veranstaltung or Terminart.Auffuehrung && t.AntwortFehlt)
            .Select(t => new ZuTun($"Einladung: {t.Titel} am {t.Datum:dd.MM.}, bitte bis {Vereinszeit.Lokal(t.RueckmeldungBis!.Value):dd.MM.} antworten", t.Link)));

        if (await postausgang.OhneGeraetAsync(ich, abbruch))
        {
            aufgaben.Add(new("Mitteilungen kommen auf keinem Gerät an; Einladungen kommen so lange als Mail", "mitteilungen"));
        }

        // Gespeicherte Aufgaben (FA-1805); alles andere hier ist berechnet
        var gespeichert = (await aufgabenDienst.HeuteAsync(abbruch)).ToLookup(z => z.Weitergegeben && !z.Meine && !z.ImKorb && !z.InVertretung);
        if (gespeichert[true].Count() is > 0 and var liegen)
        {
            aufgaben.Add(new(liegen == 1 ? "1 überfällige Aufgabe bleibt liegen, bitte entscheiden" : $"{liegen} überfällige Aufgaben bleiben liegen, bitte entscheiden", "aufgaben"));
        }

        aufgaben.AddRange(gespeichert[false].Select(z => new ZuTun(
            (z.ImKorb ? $"{Anzeige.Text(z.Angaben.Rolle!.Value)}: " : z.InVertretung ? $"Für {z.Person}: " : "") + z.Angaben.Text + (z.Veranstaltung is { } v ? $" ({v})" : "")
            + (z.Frist is { } f ? z.Ueberfaellig ? $", überfällig seit {f:dd.MM.}" : $", bis {f:dd.MM.}" : ""),
            z.Angaben.VeranstaltungId is { } id ? $"veranstaltungen/{id}#aufgabe-{z.Id}" : z.Ziel?.Adresse ?? "aufgaben")));

        aufgaben.AddRange(await Repertoire.MusikfolgeDienst.ZuTunAsync(db, ich, Heute, abbruch));
        aufgaben.AddRange(await Repertoire.AuffuehrungsrechtDienst.ZuTunAsync(db, ich, Heute, abbruch));

        if (await Sponsoring.SponsoringDienst.LaufenAusAsync(db, ich, Heute, abbruch) is > 0 and var verlaengern)
        {
            aufgaben.Add(new(verlaengern == 1 ? "1 Sponsoringvertrag läuft bald aus" : $"{verlaengern} Sponsoringverträge laufen bald aus", "sponsoren"));
        }

        aufgaben.AddRange((await SchichtDienst.UnterbesetztAsync(db, ich, Heute, abbruch)).Select(x => new ZuTun(
            $"{x.V.Name} am {x.V.Datum:dd.MM.}: {(x.Frei == 1 ? "1 Helferplatz ist" : $"{x.Frei} Helferplätze sind")} noch frei", SchichtDienst.Link(x.V.Id))));

        var gefragt = (await db.Q<Vertretungsanfrage>().Where(a => a.PersonId == ich && a.BeendetDurchId == null && a.Antwort == null).Select(a => a.GruppenterminId).ToListAsync(abbruch)).ToHashSet();
        if (gefragt.Count > 0)
        {
            foreach (var v in (await Terminplanlader.LadenAsync(db, Heute, Heute, abbruch)).Vorkommen(Heute, Heute.AddDays(730))
                         .Where(v => v.Abweichung is { } a && gefragt.Contains(a.Id) && v.Ausfall is null && !Rueckmeldungen.Begonnen(v, zeit)))
            {
                var name = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == v.EinheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
                aufgaben.Add(new($"Vertretung gesucht: {name}, {v.Datum:dd.MM.} {v.Beginn:HH:mm} Uhr", $"training/termin/{v.Schluessel}"));
            }
        }

        aufgaben.AddRange(await VertretungDienst.OhneVertretungAsync(db, ich, zeit, abbruch));

        // Nur Gruppen, die die Anwesenheit schon einmal eingetragen haben: Wer sie nicht nutzt, wird nicht erinnert
        var geleitet = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == ich && f.Rolle == Rolle.Uebungsleitung).Select(f => f.EinheitId).Distinct().ToListAsync(abbruch);
        foreach (var gruppe in geleitet)
        {
            if (await db.Q<Anwesenheit>().AnyAsync(a => db.Q<Gruppentermin>().Any(g => g.Id == a.GruppenterminId
                    && (g.EinheitId == gruppe || db.Q<Regeltermin>().Any(r => r.Id == g.RegelterminId && r.EinheitId == gruppe))), abbruch)
                && (await AnwesenheitDienst.OhneAnwesenheitAsync(db, Heute, zeit, [gruppe], 7, abbruch)).Count is > 0 and var offene)
            {
                var name = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == gruppe).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
                aufgaben.Add(new($"Anwesenheit eintragen: {name}, {(offene == 1 ? "1 Termin" : $"{offene} Termine")}", $"training/gruppe/{gruppe}"));
            }
        }

        if ((await mitglieder.DarfVerwaltenAsync(abbruch)).Erlaubt
            && await db.Q<Mitgliedsantrag>().CountAsync(a => !db.Q<Antragsentscheidung>().Any(e => e.MitgliedsantragId == a.Id), abbruch) is > 0 and var antraege)
        {
            aufgaben.Add(new(antraege == 1 ? "1 Mitgliedsantrag wartet auf eine Entscheidung" : $"{antraege} Mitgliedsanträge warten auf eine Entscheidung", "mitglieder/antraege"));
        }

        aufgaben.AddRange(await Umfragen.UmfrageDienst.ZuTunAsync(db, ich, Heute, abbruch));
        aufgaben.AddRange(await abrechnungen.ZuTunAsync(abbruch));
        aufgaben.AddRange(await Finanzen.AuslagenDienst.ZuTunAsync(db, ausfuehrung, ich, Heute, abbruch));
        aufgaben.AddRange(await Inventar.InventarDienst.ZuTunAsync(db, ich, Heute, abbruch));
        aufgaben.AddRange(await Instandhaltung.InstandhaltungsDienst.ZuTunAsync(db, ich, Heute, abbruch));
        aufgaben.AddRange(await RaumDienst.ZuTunAsync(db, ich, Heute, zeit.GetUtcNow(), abbruch));

        var fundsachen = await fundbuero.AnsichtAsync(abbruch);
        if (fundsachen.Verwalten.Erlaubt && fundsachen.Offen.Count(f => f.AbgabeFaellig) is > 0 and var faellig)
        {
            aufgaben.Add(new(faellig == 1 ? "1 Fundsache ist abzugeben (Frist abgelaufen)" : $"{faellig} Fundsachen sind abzugeben (Frist abgelaufen)", "fundbuero"));
        }

        return aufgaben;
    }

    private async Task<Dictionary<Guid, string>> VornamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch) =>
        (await db.Gueltig<Personenname>(Heute).Where(n => ids.Contains(n.PersonId)).ToListAsync(abbruch))
        .GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First().Rufname ?? g.First().Vorname);
}
