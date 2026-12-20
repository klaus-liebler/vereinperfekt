using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Fundbuero;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

public enum Terminart
{
    Auswaertsturnier,
    EigenesTurnier,

    /// <summary>Training, Probe oder Sitzung einer Gruppe (Modul 7).</summary>
    Training,
}

/// <summary>Wen der Termin betrifft (man selbst, ein Kind, eine begleitete Person) und die bisherige Antwort.</summary>
public sealed record Terminperson(Guid PersonId, string Vorname, bool Ich, Antwort? Antwort, bool DarfAntworten);

public sealed record Termin(Guid Id, Terminart Art, string Titel, string Mannschaft, DateOnly Datum, TimeOnly? Beginn, string Ort, string? Treffpunkt,
    DateTimeOffset? RueckmeldungBis, Freigabe Antworten, string Link, IReadOnlyList<Terminperson> Personen,
    TimeOnly? Ende = null, string? Ausfall = null, string? Feiertag = null)
{
    public bool AntwortFehlt => Personen.Any(p => p.DarfAntworten && p.Antwort is null);

    /// <summary>Alle Betroffenen haben abgesagt: gehört nicht in den Kalender.</summary>
    public bool Abgesagt => Personen.Count > 0 && Personen.All(p => p.Antwort == Antwort.Absage);
}

/// <summary>Was zu tun ist: ungelesene Nachrichten und Aufgaben der eigenen Funktion im Verein.</summary>
public sealed record Aufgabe(string Text, string Link);

public sealed record HeuteAnsicht(string Vorname, DateOnly Heute, IReadOnlyList<Termin> Termine, IReadOnlyList<Aufgabe> Aufgaben);

/// <summary>
/// Startseite „Heute“ (UC-402): die nächsten Termine der eigenen Familie und der geleiteten Mannschaften sowie offene Aufgaben. Termine
/// entstehen aus Auswärtsturnieren, eigenen Turnieren und den Regel- und Zusatzterminen der Gruppen (Modul 7).
/// </summary>
public sealed class HeuteDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, AuswaertsDienst auswaerts, MitgliederDienst mitglieder,
    FundbueroDienst fundbuero)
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
            (await TermineAsync(ich, Heute, Heute.AddDays(Vorschautage), abbruch))
                .Where(t => t.Art != Terminart.Training || t.Datum < Heute.AddDays(VorschautageTraining)).ToList(), await AufgabenAsync(ich, abbruch));
    }

    /// <summary>Termine einer Person im Zeitraum (Tage einschließlich). Ohne Rechteprüfung: nur für die Person selbst und ihr Kalender-Abo.</summary>
    internal async Task<IReadOnlyList<Termin>> TermineAsync(Guid person, DateOnly von, DateOnly bis, CancellationToken abbruch)
    {
        var vertreten = await auswaerts.VertreteneAsync(person, abbruch);
        var betroffen = vertreten.Append(person).Distinct().ToList();
        var mitgliedschaften = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => betroffen.Contains(m.PersonId) && m.Status == Mitgliedsstatus.Aktiv)
            .Select(m => new { m.PersonId, m.EinheitId }).ToListAsync(abbruch);
        var geleitet = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == person && f.Rolle == Rolle.Uebungsleitung).Select(f => f.EinheitId).ToListAsync(abbruch);
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, abbruch);
        var vornamen = await VornamenAsync(betroffen, abbruch);

        var meine = mitgliedschaften.Select(m => m.EinheitId).Concat(geleitet).ToHashSet();
        var einladungen = await (from t in db.Q<Auswaertsteilnahme>().AsNoTracking()
                                 join v in db.Q<Veranstaltung>().AsNoTracking() on t.VeranstaltungId equals v.Id
                                 where v.Datum >= von && v.Datum <= bis && meine.Contains(v.EinheitId)
                                 select new { t, v }).ToListAsync(abbruch);
        var ids = einladungen.Select(a => a.t.Id).ToList();
        var antworten = (await db.Q<Auswaertsrueckmeldung>().AsNoTracking().Include(r => r.Vorgang)
                .Where(r => ids.Contains(r.AuswaertsteilnahmeId) && betroffen.Contains(r.PersonId)).ToListAsync(abbruch))
            .GroupBy(r => (r.AuswaertsteilnahmeId, r.PersonId)).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Vorgang.Zeitpunkt).ThenBy(r => r.Id).Last().Antwort);
        var termine = einladungen.Select(x =>
        {
            var (a, v) = (x.t, x.v);
            var offen = auswaerts.RueckmeldungOffen(new Einladung(a, v, string.Empty));
            var personen = mitgliedschaften.Where(m => m.EinheitId == v.EinheitId).Select(m => m.PersonId).Distinct()
                .Select(p => new Terminperson(p, vornamen.GetValueOrDefault(p, "?"), p == person,
                    antworten.TryGetValue((a.Id, p), out var antwort) ? antwort : null, offen.Erlaubt && vertreten.Contains(p)))
                .OrderByDescending(p => p.Ich).ThenBy(p => p.Vorname, StringComparer.CurrentCulture).ToList();
            return new Termin(a.Id, Terminart.Auswaertsturnier, v.Name, einheiten.GetValueOrDefault(v.EinheitId)?.Name ?? "?", v.Datum, v.Beginn, v.Ort, a.Treffpunkt,
                a.RueckmeldungBis, offen, $"auswaerts/{a.Id}", personen);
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
        var profil = await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch);
        var bezeichnung = profil.Vorlage.Regeltermin;
        var raeume = (await RaumDienst.RaeumeAsync(db, Heute, abbruch)).ToDictionary(r => r.Id);
        termine.AddRange((await Terminplanlader.LadenAsync(db, Heute, von, abbruch)).Vorkommen(von, bis, meine).Select(v =>
        {
            var raum = v.RaumId is { } r ? raeume.GetValueOrDefault(r) : null;
            return new Termin(v.Schluessel.Kennung, Terminart.Training, bezeichnung, einheiten.GetValueOrDefault(v.EinheitId)?.Name ?? "?", v.Datum, v.Beginn,
                raum is null ? "" : raum.Adresse is { } ort ? $"{raum.Pfad}, {ort}" : raum.Pfad, null, null,
                Freigabe.Nein("KEINE_RUECKMELDUNG", "Für Training und Proben gibt es noch keine Zu- oder Absage."), $"training/termin/{v.Schluessel}",
                mitgliedschaften.Where(m => m.EinheitId == v.EinheitId).Select(m => m.PersonId).Distinct()
                    .Select(p => new Terminperson(p, vornamen.GetValueOrDefault(p, "?"), p == person, null, false))
                    .OrderByDescending(p => p.Ich).ThenBy(p => p.Vorname, StringComparer.CurrentCulture).ToList(), v.Ende, v.Ausfall);
        }));
        return termine.Select(t => t with { Feiertag = profil.Feiertag(t.Datum) }).OrderBy(t => t.Datum).ThenBy(t => t.Beginn).ThenBy(t => t.Titel, StringComparer.CurrentCulture).ToList();
    }

    private async Task<IReadOnlyList<Aufgabe>> AufgabenAsync(Guid ich, CancellationToken abbruch)
    {
        var aufgaben = new List<Aufgabe>();
        if (await NachrichtenDienst.Ungelesen(db, ich).CountAsync(abbruch) is > 0 and var nachrichten)
        {
            aufgaben.Add(new(nachrichten == 1 ? "1 Nachricht ist noch nicht gelesen" : $"{nachrichten} Nachrichten sind noch nicht gelesen", "nachrichten"));
        }

        if ((await mitglieder.DarfVerwaltenAsync(abbruch)).Erlaubt
            && await db.Q<Mitgliedsantrag>().CountAsync(a => !db.Q<Antragsentscheidung>().Any(e => e.MitgliedsantragId == a.Id), abbruch) is > 0 and var antraege)
        {
            aufgaben.Add(new(antraege == 1 ? "1 Mitgliedsantrag wartet auf eine Entscheidung" : $"{antraege} Mitgliedsanträge warten auf eine Entscheidung", "mitglieder/antraege"));
        }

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
