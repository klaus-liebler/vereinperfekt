using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Was „Heute“, Kalender und Anwesenheit gemeinsam über den Probenplan wissen müssen.</summary>
internal static class Probenplan
{
    /// <summary>
    /// Wer an den Terminen gebraucht wird (Erst- und Zweitbesetzung der Posten in den geprobten Abschnitten). Ein Termin ohne Eintrag lädt alle
    /// ein: kein Abschnitt geplant, ein Abschnitt braucht die ganze Gruppe, oder noch niemand ist besetzt.
    /// </summary>
    public static async Task<Dictionary<Guid, HashSet<Guid>>> EingeladenAsync(Datenbank db, IReadOnlyCollection<Guid> termine, CancellationToken abbruch)
    {
        var plan = await (from t in db.Q<Terminabschnitt>()
                          join a in db.Q<Probenabschnitt>() on t.ProbenabschnittId equals a.Id
                          where termine.Contains(t.GruppenterminId) && t.BeendetDurchId == null && a.BeendetDurchId == null
                          select new { t.GruppenterminId, AbschnittId = a.Id }).ToListAsync(abbruch);
        if (plan.Count == 0)
        {
            return [];
        }

        var abschnitte = plan.Select(p => p.AbschnittId).Distinct().ToList();
        var posten = (await (from x in db.Q<Abschnittsposten>()
                             join p in db.Q<Besetzungsposten>() on x.BesetzungspostenId equals p.Id
                             where abschnitte.Contains(x.ProbenabschnittId) && x.BeendetDurchId == null && p.BeendetDurchId == null
                             select new { x.ProbenabschnittId, PostenId = p.Id }).ToListAsync(abbruch)).ToLookup(x => x.ProbenabschnittId, x => x.PostenId);
        var alle = posten.SelectMany(g => g).Distinct().ToList();
        var besetzt = (await db.Q<Besetzung>().Where(b => alle.Contains(b.BesetzungspostenId) && b.BeendetDurchId == null).ToListAsync(abbruch))
            .ToLookup(b => b.BesetzungspostenId, b => b.PersonId);
        return plan.GroupBy(p => p.GruppenterminId).Where(g => g.All(p => posten[p.AbschnittId].Any()))
            .Select(g => (g.Key, Personen: g.SelectMany(p => posten[p.AbschnittId]).SelectMany(p => besetzt[p]).ToHashSet()))
            .Where(x => x.Personen.Count > 0).ToDictionary(x => x.Key, x => x.Personen);
    }

    /// <summary>
    /// Sagt eine Erstbesetzung ab, erfährt es die Zweitbesetzung der am Termin gebrauchten Posten (FA-705), bei Kindern die Eltern. Wer abgesagt hat, steht nicht darin.
    /// </summary>
    public static async Task ZweitbesetzungHinweisenAsync(Datenbank db, Postausgang post, TimeProvider zeit, Terminvorkommen v, Guid terminId, Guid person, CancellationToken abbruch)
    {
        var posten = await (from b in db.Q<Besetzung>()
                            join p in db.Q<Besetzungsposten>() on b.BesetzungspostenId equals p.Id
                            where b.PersonId == person && b.Art == Besetzungsart.Erstbesetzung && b.BeendetDurchId == null && p.BeendetDurchId == null && p.EinheitId == v.EinheitId
                            select p.Id).ToListAsync(abbruch);
        if (posten.Count == 0)
        {
            return;
        }

        var plan = await (from t in db.Q<Terminabschnitt>()
                          join a in db.Q<Probenabschnitt>() on t.ProbenabschnittId equals a.Id
                          where t.GruppenterminId == terminId && t.BeendetDurchId == null && a.BeendetDurchId == null
                          select a.Id).ToListAsync(abbruch);
        var gebraucht = await db.Q<Abschnittsposten>().Where(x => plan.Contains(x.ProbenabschnittId) && x.BeendetDurchId == null)
            .Select(x => new { x.ProbenabschnittId, x.BesetzungspostenId }).ToListAsync(abbruch);
        if (plan.Count > 0 && plan.All(a => gebraucht.Any(g => g.ProbenabschnittId == a)))
        {
            posten = posten.Where(p => gebraucht.Any(g => g.BesetzungspostenId == p)).ToList();
        }

        var zweite = await db.Q<Besetzung>().Where(b => posten.Contains(b.BesetzungspostenId) && b.Art == Besetzungsart.Zweitbesetzung && b.BeendetDurchId == null && b.PersonId != person)
            .Select(b => b.PersonId).Distinct().ToListAsync(abbruch);
        var mitglieder = await db.Gueltig<Mitgliedschaft>(v.Datum).Where(m => m.EinheitId == v.EinheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(abbruch);
        var antworten = await Rueckmeldungen.LetzteAsync(db, [terminId], abbruch);
        zweite = zweite.Where(p => mitglieder.Contains(p) && antworten.GetValueOrDefault((terminId, p))?.Antwort != Antwort.Absage).ToList();
        if (zweite.Count == 0)
        {
            return;
        }

        var heute = Vereinszeit.Heute(zeit);
        var volljaehrig = await Familienrechte.VolljaehrigeAsync(db, heute, zweite, abbruch);
        var eltern = await Familienrechte.ZustellberechtigteAsync(db, heute, zweite, abbruch);
        var an = zweite.Where(volljaehrig.Contains).Concat(zweite.SelectMany(p => eltern[p])).ToHashSet();
        var gruppe = await db.Gueltig<Einheitsangaben>(heute).Where(e => e.EinheitId == v.EinheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch);
        var wann = $"{gruppe}, {v.Datum:dd.MM.} {v.Beginn:HH:mm} Uhr";
        // Eigener Vorgang ohne Person: Der Vorgang der Rückmeldung wird nach der Frist gelöscht, der Postausgang bleibt
        var vorgang = Vorgang.Neu("Zweitbesetzung benachrichtigt", zeit.GetUtcNow(), Kanal.Automatik, regel: "Absage der Erstbesetzung (FA-705)");
        db.Add(vorgang);
        foreach (var (empfaenger, mail) in await post.MailadressenAsync(an, abbruch))
        {
            post.Einstellen(vorgang, empfaenger, Zustellweg.Mail, mail, "Zweitbesetzung wird gebraucht",
                $"{wann}: Eine Erstbesetzung kommt nicht, die Zweitbesetzung wird gebraucht. Wer nicht kann, sagt bitte am Termin ab.\n\nZum Termin in VereinPerfekt: training/termin/{v.Schluessel}", "Besetzung");
        }

        await post.PushEinstellenAsync(vorgang, an, "Zweitbesetzung wird gebraucht", wann, $"training/termin/{v.Schluessel}", "Besetzung", abbruch);
    }
}

public sealed record Besetzungszeile(Guid Id, Guid PersonId, string Name, Besetzungsart Art, bool Abgesagt = false);

/// <param name="Id">Posten.</param>
/// <param name="Name">Rolle, Stimme oder Position.</param>
/// <param name="Personen">Erst-, dann Zweitbesetzung, je alphabetisch.</param>
public sealed record Postenzeile(Guid Id, string Name, IReadOnlyList<Besetzungszeile> Personen)
{
    /// <summary>Niemand da: nicht besetzt, oder alle haben abgesagt.</summary>
    public bool Offen => Personen.All(p => p.Abgesagt);
}

public sealed record Abschnittzeile(Guid Id, string Titel, IReadOnlySet<Guid> Posten);

public sealed record BesetzungAnsicht(string Gruppe, Profilvorlage Begriffe, IReadOnlyList<Postenzeile> Posten, IReadOnlyList<Abschnittzeile> Abschnitte,
    IReadOnlyList<(Guid PersonId, string Name)> Mitglieder);

/// <param name="Geplant">Was an dem Termin geprobt wird; leer = nichts festgelegt.</param>
/// <param name="Auswahl">Alle Abschnitte der Gruppe; nur für die Leitung.</param>
/// <param name="Posten">Gebrauchte Posten mit Absagen; nur für die Leitung.</param>
/// <param name="Alle">Alle aus der Gruppe sind eingeladen.</param>
/// <param name="Planen">Ob der Probenplan jetzt geändert werden kann.</param>
public sealed record ProbeAnsicht(Guid EinheitId, Profilvorlage Begriffe, IReadOnlyList<Abschnittzeile> Geplant, IReadOnlyList<Abschnittzeile> Auswahl,
    IReadOnlyList<Postenzeile> Posten, bool Alle, Freigabe Planen);

/// <summary>Besetzung einer Gruppe und Probenplan je Termin (UC-704, UC-705, FA-704, FA-705). Pflegen darf, wer die Gruppe leitet.</summary>
public sealed class BesetzungDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private void Angemeldet() => _ = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public async Task<BesetzungAnsicht> AnsichtAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        var gruppe = await LeitenAsync(einheitId, abbruch);
        var mitglieder = await MitgliederAsync(einheitId, Heute, abbruch);
        return new(gruppe, await BegriffeAsync(abbruch), await PostenAsync(einheitId, Heute, null, abbruch), await AbschnitteAsync(einheitId, abbruch),
            (await NamenAsync(mitglieder, abbruch)).Select(n => (n.Key, n.Value)).OrderBy(n => n.Value, StringComparer.CurrentCulture).ToList());
    }

    /// <summary>Legt Posten an, je Zeile einen; schon vorhandene Namen bleiben, wie sie sind.</summary>
    public async Task<NaechsteSchritte> PostenAnlegenAsync(Guid einheitId, string? namen, CancellationToken abbruch = default)
    {
        await LeitenAsync(einheitId, abbruch);
        var neu = Zeilen(namen);
        return await SpeichernAsync("Besetzung geändert", async vorgang =>
        {
            var vorhanden = await db.Q<Besetzungsposten>().Where(p => p.EinheitId == einheitId && p.BeendetDurchId == null).Select(p => p.Name).ToListAsync(abbruch);
            neu = neu.Except(vorhanden, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var name in neu)
            {
                Anlegen(new Besetzungsposten { EinheitId = einheitId, Name = name }, vorgang.Value);
            }

            return neu.Count == 0 ? "Das gibt es schon; nichts geändert." : $"Angelegt: {string.Join(", ", neu)}.";
        }, abbruch);
    }

    /// <summary>Streicht einen Posten samt Besetzung; geplante Proben laden dafür niemanden mehr ein.</summary>
    public async Task<NaechsteSchritte> PostenStreichenAsync(Guid postenId, CancellationToken abbruch = default)
    {
        var p = await PostenLadenAsync(postenId, abbruch);
        return await SpeichernAsync("Besetzung geändert", async vorgang =>
        {
            p.BeendetVon(vorgang.Value);
            (await db.Q<Besetzung>().Where(b => b.BesetzungspostenId == postenId && b.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(b => b.BeendetVon(vorgang.Value));
            (await db.Q<Abschnittsposten>().Where(a => a.BesetzungspostenId == postenId && a.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(a => a.BeendetVon(vorgang.Value));
            return $"„{p.Name}“ ist gestrichen.";
        }, abbruch);
    }

    public async Task<NaechsteSchritte> BesetzenAsync(Guid postenId, Guid personId, Besetzungsart art, CancellationToken abbruch = default)
    {
        var p = await PostenLadenAsync(postenId, abbruch);
        if (!Enum.IsDefined(art) || !(await MitgliederAsync(p.EinheitId, Heute, abbruch)).Contains(personId))
        {
            throw new FachlicherFehler("KEIN_MITGLIED", "Besetzen lassen sich aktive Mitglieder der Gruppe.");
        }

        var name = (await NamenAsync([personId], abbruch)).GetValueOrDefault(personId, "?");
        return await SpeichernAsync("Besetzung geändert", async vorgang =>
        {
            if (await db.Q<Besetzung>().FirstOrDefaultAsync(b => b.BesetzungspostenId == postenId && b.PersonId == personId && b.BeendetDurchId == null, abbruch) is not { } b)
            {
                Anlegen(new Besetzung { BesetzungspostenId = postenId, PersonId = personId, Art = art }, vorgang.Value);
            }
            else if (b.Art != art)
            {
                b.Art = art;
                b.GeaendertVon(vorgang.Value);
            }

            return $"{name}: {p.Name}{(art == Besetzungsart.Zweitbesetzung ? " (Zweitbesetzung)" : "")}.";
        }, abbruch);
    }

    public async Task<NaechsteSchritte> FreigebenAsync(Guid besetzungId, CancellationToken abbruch = default)
    {
        var b = await db.Q<Besetzung>().FirstOrDefaultAsync(x => x.Id == besetzungId && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var p = await PostenLadenAsync(b.BesetzungspostenId, abbruch);
        return await SpeichernAsync("Besetzung geändert", vorgang =>
        {
            b.BeendetVon(vorgang.Value);
            return Task.FromResult($"„{p.Name}“ ist nicht mehr so besetzt.");
        }, abbruch);
    }

    /// <summary>Legt Szenen oder Stücke an, je Zeile eines, am Ende der Reihenfolge.</summary>
    public async Task<NaechsteSchritte> AbschnitteAnlegenAsync(Guid einheitId, string? titel, CancellationToken abbruch = default)
    {
        await LeitenAsync(einheitId, abbruch);
        var neu = Zeilen(titel);
        return await SpeichernAsync("Probenabschnitte geändert", async vorgang =>
        {
            var vorhanden = await db.Q<Probenabschnitt>().Where(a => a.EinheitId == einheitId && a.BeendetDurchId == null).ToListAsync(abbruch);
            neu = neu.Except(vorhanden.Select(a => a.Titel), StringComparer.CurrentCultureIgnoreCase).ToList();
            var position = vorhanden.Select(a => a.Position).DefaultIfEmpty(0).Max();
            foreach (var t in neu)
            {
                Anlegen(new Probenabschnitt { EinheitId = einheitId, Titel = t, Position = ++position }, vorgang.Value);
            }

            return neu.Count == 0 ? "Das gibt es schon; nichts geändert." : $"Angelegt: {string.Join(", ", neu)}.";
        }, abbruch);
    }

    /// <summary>Streicht einen Abschnitt und nimmt ihn aus allen Probenplänen.</summary>
    public async Task<NaechsteSchritte> AbschnittStreichenAsync(Guid abschnittId, CancellationToken abbruch = default)
    {
        var a = await AbschnittLadenAsync(abschnittId, abbruch);
        return await SpeichernAsync("Probenabschnitte geändert", async vorgang =>
        {
            a.BeendetVon(vorgang.Value);
            (await db.Q<Abschnittsposten>().Where(x => x.ProbenabschnittId == abschnittId && x.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(x => x.BeendetVon(vorgang.Value));
            (await db.Q<Terminabschnitt>().Where(x => x.ProbenabschnittId == abschnittId && x.BeendetDurchId == null).ToListAsync(abbruch)).ForEach(x => x.BeendetVon(vorgang.Value));
            return $"„{a.Titel}“ ist gestrichen.";
        }, abbruch);
    }

    /// <summary>Legt fest, welche Posten in einem Abschnitt vorkommen; keiner = die ganze Gruppe.</summary>
    public async Task<NaechsteSchritte> AbschnittBesetzenAsync(Guid abschnittId, IReadOnlyCollection<Guid> posten, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(posten);
        var a = await AbschnittLadenAsync(abschnittId, abbruch);
        var gewuenscht = posten.ToHashSet();
        if (await db.Q<Besetzungsposten>().CountAsync(p => gewuenscht.Contains(p.Id) && p.EinheitId == a.EinheitId && p.BeendetDurchId == null, abbruch) != gewuenscht.Count)
        {
            throw Unbekannt();
        }

        return await SpeichernAsync("Probenabschnitte geändert", async vorgang =>
        {
            var bisher = await db.Q<Abschnittsposten>().Where(x => x.ProbenabschnittId == abschnittId && x.BeendetDurchId == null).ToListAsync(abbruch);
            bisher.Where(x => !gewuenscht.Contains(x.BesetzungspostenId)).ToList().ForEach(x => x.BeendetVon(vorgang.Value));
            foreach (var p in gewuenscht.Except(bisher.Select(x => x.BesetzungspostenId)))
            {
                Anlegen(new Abschnittsposten { ProbenabschnittId = abschnittId, BesetzungspostenId = p }, vorgang.Value);
            }

            return gewuenscht.Count == 0 ? $"„{a.Titel}“ braucht die ganze Gruppe." : $"„{a.Titel}“ ist gespeichert.";
        }, abbruch);
    }

    // ---------- Probenplan ----------

    public async Task<ProbeAnsicht> ProbeAsync(Terminschluessel schluessel, CancellationToken abbruch = default)
    {
        Angemeldet();
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        var leitend = (await Terminplanlader.DarfLeitenAsync(turniere, v.EinheitId, abbruch)).Erlaubt;
        var alle = await AbschnitteAsync(v.EinheitId, abbruch);
        var id = v.Abweichung?.Id;
        var gewaehlt = (await db.Q<Terminabschnitt>().Where(t => t.GruppenterminId == id && t.BeendetDurchId == null).Select(t => t.ProbenabschnittId).ToListAsync(abbruch)).ToHashSet();
        var geplant = alle.Where(a => gewaehlt.Contains(a.Id)).ToList();
        var gebraucht = geplant.SelectMany(a => a.Posten).ToHashSet();
        return new(v.EinheitId, await BegriffeAsync(abbruch), geplant, leitend ? alle : [],
            leitend ? (await PostenAsync(v.EinheitId, v.Datum, id, abbruch)).Where(p => gebraucht.Contains(p.Id)).ToList() : [],
            id is not { } t0 || !(await Probenplan.EingeladenAsync(db, [t0], abbruch)).ContainsKey(t0),
            leitend ? Planbar(v) : Freigabe.Nein("KEINE_GRUPPENLEITUNG", "Den Probenplan macht die Leitung der Gruppe."));
    }

    private Freigabe Planbar(Terminvorkommen v) =>
        v.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", "Der Termin fällt aus.")
        : Rueckmeldungen.Begonnen(v, zeit) ? Freigabe.Nein("BEGONNEN", "Der Termin hat schon begonnen.") : Freigabe.Ja;

    /// <summary>Legt fest, was an einem Termin geprobt wird. Eingeladen sind dann nur die gebrauchten Personen (FA-704).</summary>
    public async Task<NaechsteSchritte> PlanenAsync(Terminschluessel schluessel, IReadOnlyCollection<Guid> abschnitte, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(abschnitte);
        Angemeldet();
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        await LeitenAsync(v.EinheitId, abbruch);
        Planbar(v).Sicherstellen();
        var gewuenscht = abschnitte.ToHashSet();
        if (await db.Q<Probenabschnitt>().CountAsync(a => gewuenscht.Contains(a.Id) && a.EinheitId == v.EinheitId && a.BeendetDurchId == null, abbruch) != gewuenscht.Count)
        {
            throw Unbekannt();
        }

        var id = v.Abweichung?.Id ?? Guid.Empty;
        await SpeichernAsync("Probenplan geändert", async vorgang =>
        {
            var bisher = await db.Q<Terminabschnitt>().Where(t => t.GruppenterminId == id && t.BeendetDurchId == null).ToListAsync(abbruch);
            bisher.Where(t => !gewuenscht.Contains(t.ProbenabschnittId)).ToList().ForEach(t => t.BeendetVon(vorgang.Value));
            var neu = gewuenscht.Except(bisher.Select(t => t.ProbenabschnittId)).ToList();
            if (neu.Count > 0)
            {
                id = (await Terminplanlader.GruppenterminAsync(db, schluessel, vorgang.Value, abbruch)).Termin.Id;
                neu.ForEach(a => Anlegen(new Terminabschnitt { GruppenterminId = id, ProbenabschnittId = a }, vorgang.Value));
            }

            return "";
        }, abbruch);
        var eingeladen = (await Probenplan.EingeladenAsync(db, [id], abbruch)).GetValueOrDefault(id);
        return NaechsteSchritte.Mit(eingeladen is null ? "Probenplan gespeichert. Eingeladen ist die ganze Gruppe." : $"Probenplan gespeichert. Eingeladen: {(eingeladen.Count == 1 ? "1 Person" : $"{eingeladen.Count} Personen")}.",
            new Folgeschritt("Gruppe informieren", "nachrichten", true));
    }

    // ---------- Gemeinsames ----------

    private async Task<string> LeitenAsync(Guid einheitId, CancellationToken abbruch)
    {
        Angemeldet();
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        return await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheitId && e.Art != Einheitsart.Verein).Select(e => e.Name).FirstOrDefaultAsync(abbruch)
               ?? throw new FachlicherFehler("GRUPPE_UNBEKANNT", "Diese Gruppe gibt es nicht.");
    }

    private async Task<Besetzungsposten> PostenLadenAsync(Guid id, CancellationToken abbruch)
    {
        var p = await db.Q<Besetzungsposten>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        await LeitenAsync(p.EinheitId, abbruch);
        return p;
    }

    private async Task<Probenabschnitt> AbschnittLadenAsync(Guid id, CancellationToken abbruch)
    {
        var a = await db.Q<Probenabschnitt>().FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        await LeitenAsync(a.EinheitId, abbruch);
        return a;
    }

    private static FachlicherFehler Unbekannt() => new("EINTRAG_UNBEKANNT", "Diesen Eintrag gibt es nicht mehr. Bitte die Seite neu laden.");

    private static List<string> Zeilen(string? text)
    {
        var zeilen = (text ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        return zeilen.Count is 0 or > 200 || zeilen.Any(z => z.Length > 100)
            ? throw new FachlicherFehler("EINGABE_UNGUELTIG", "Bitte je Zeile einen Namen mit höchstens 100 Zeichen eintragen, höchstens 200 auf einmal.") : zeilen;
    }

    private void Anlegen(Arbeitsdatensatz satz, Vorgang vorgang)
    {
        satz.AngelegtVon(vorgang);
        db.Add(satz);
    }

    private async Task<NaechsteSchritte> SpeichernAsync(string art, Func<Lazy<Vorgang>, Task<string>> aktion, CancellationToken abbruch)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Terminplanlader.Sperre, abbruch);
        var meldung = await aktion(new Lazy<Vorgang>(() => db.NeuerVorgang(art, ausfuehrung, zeit)));
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit(meldung);
    }

    private async Task<Profilvorlage> BegriffeAsync(CancellationToken abbruch) => (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Vorlage;

    private async Task<HashSet<Guid>> MitgliederAsync(Guid einheitId, DateOnly tag, CancellationToken abbruch) =>
        (await db.Gueltig<Mitgliedschaft>(tag).Where(m => m.EinheitId == einheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(abbruch)).ToHashSet();

    /// <summary>Posten mit ihrer Besetzung; wer nicht mehr in der Gruppe ist, zählt nicht.</summary>
    private async Task<List<Postenzeile>> PostenAsync(Guid einheitId, DateOnly tag, Guid? terminId, CancellationToken abbruch)
    {
        var posten = await db.Q<Besetzungsposten>().AsNoTracking().Where(p => p.EinheitId == einheitId && p.BeendetDurchId == null).ToListAsync(abbruch);
        var ids = posten.Select(p => p.Id).ToList();
        var mitglieder = await MitgliederAsync(einheitId, tag, abbruch);
        var besetzt = (await db.Q<Besetzung>().AsNoTracking().Where(b => ids.Contains(b.BesetzungspostenId) && b.BeendetDurchId == null).ToListAsync(abbruch))
            .Where(b => mitglieder.Contains(b.PersonId)).ToLookup(b => b.BesetzungspostenId);
        var namen = await NamenAsync(besetzt.SelectMany(g => g).Select(b => b.PersonId).ToHashSet(), abbruch);
        var antworten = terminId is { } t ? await Rueckmeldungen.LetzteAsync(db, [t], abbruch) : [];
        return posten.OrderBy(p => p.Name, StringComparer.CurrentCulture).Select(p => new Postenzeile(p.Id, p.Name, besetzt[p.Id]
            .Select(b => new Besetzungszeile(b.Id, b.PersonId, namen.GetValueOrDefault(b.PersonId, "?"), b.Art,
                antworten.GetValueOrDefault((terminId ?? Guid.Empty, b.PersonId))?.Antwort == Antwort.Absage))
            .OrderBy(b => b.Art).ThenBy(b => b.Name, StringComparer.CurrentCulture).ToList())).ToList();
    }

    private async Task<List<Abschnittzeile>> AbschnitteAsync(Guid einheitId, CancellationToken abbruch)
    {
        var abschnitte = await db.Q<Probenabschnitt>().AsNoTracking().Where(a => a.EinheitId == einheitId && a.BeendetDurchId == null).OrderBy(a => a.Position).ToListAsync(abbruch);
        var ids = abschnitte.Select(a => a.Id).ToList();
        var posten = (await db.Q<Abschnittsposten>().Where(x => ids.Contains(x.ProbenabschnittId) && x.BeendetDurchId == null).ToListAsync(abbruch)).ToLookup(x => x.ProbenabschnittId, x => x.BesetzungspostenId);
        return abschnitte.Select(a => new Abschnittzeile(a.Id, a.Titel, posten[a.Id].ToHashSet())).ToList();
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch) =>
        (await db.Gueltig<Personenname>(Heute).Where(n => ids.Contains(n.PersonId)).ToListAsync(abbruch)).GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First().Anzeigename);
}
