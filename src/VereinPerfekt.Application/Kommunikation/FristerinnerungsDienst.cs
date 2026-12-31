using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Kommunikation;

/// <summary>
/// Erinnert von selbst, tagsüber und je Anlass einmal: Umlauf vor dem Ende der Frist (UC-1208), Nachweis für eine Ermäßigung vor dem Ablauf (UC-310),
/// fehlende Pflichtstunden im Herbst (UC-1403) und Auswärtsfahrt am Vortag (UC-1003).
/// </summary>
public sealed class FristerinnerungsDienst(Datenbank db, TimeProvider zeit, Postausgang postausgang)
{
    /// <summary>So viele Tage vor dem Ende eines Umlaufs, aber nie am Tag des Starts.</summary>
    public const int UmlaufVorlauf = 2;

    /// <summary>So viele Tage vor dem Ablauf eines Nachweises.</summary>
    public const int NachweisVorlauf = 30;

    /// <summary>Im Oktober und November bleibt noch Zeit für eine Schicht.</summary>
    public const int HerbstVon = 10, HerbstBis = 11;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private bool Tagsueber => Vereinszeit.Lokal(zeit.GetUtcNow()).Hour is >= 9 and < 20;

    /// <summary>Wer im Gremium noch nicht abgestimmt hat. Worum es geht, steht wegen der Vertraulichkeit nur in der Anwendung.</summary>
    public async Task<int> UmlaeufeAsync(CancellationToken abbruch = default)
    {
        if (!Tagsueber)
        {
            return 0;
        }

        var (heute, bis) = (Heute, Heute.AddDays(UmlaufVorlauf));
        var offen = (await db.Q<Umlaufverfahren>().Include(u => u.AngelegtDurch)
                .Where(u => u.BeendetDurchId == null && u.GeschlossenDurchId == null && u.ErinnertDurchId == null && u.Bis >= heute && u.Bis <= bis).ToListAsync(abbruch))
            .Where(u => Tag(u.AngelegtDurch.Zeitpunkt) < heute).ToList();
        if (offen.Count == 0)
        {
            return 0;
        }

        var vorgang = db.AutomatikVorgang("An Umlaufbeschluss erinnert", $"{UmlaufVorlauf} Tage vor dem Ende der Frist", zeit);
        foreach (var u in offen)
        {
            var abgestimmt = await db.Q<Umlaufstimme>().Where(s => s.UmlaufverfahrenId == u.Id).Select(s => s.PersonId).ToListAsync(abbruch);
            var an = (await Versammlungsrechte.MitgliederAsync(db, u.EinheitId, heute, abbruch)).Select(m => m.PersonId).Except(abgestimmt).ToList();
            await postausgang.PushEinstellenAsync(vorgang, an, "Umlaufbeschluss", $"Ihre Stimme fehlt noch, bitte bis {u.Bis:dd.MM.} abstimmen.", "beschluesse", "Umlaufbeschluss", abbruch);
            foreach (var (person, mail) in await postausgang.MailadressenAsync(an, abbruch))
            {
                postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, "Umlaufbeschluss: Ihre Stimme fehlt noch",
                    $"Guten Tag,\n\nder Umlauf endet am {u.Bis:dd.MM.yyyy}, und Ihre Stimme fehlt noch. Bitte stimmen Sie in VereinPerfekt unter „Beschlüsse“ ab. Worum es geht, steht aus Gründen der Vertraulichkeit nur dort.", "Umlaufbeschluss");
            }

            (u.ErinnertDurch, u.ErinnertDurchId) = (vorgang, vorgang.Id);
        }

        await db.SaveChangesAsync(abbruch);
        return offen.Count;
    }

    /// <summary>Wessen Ermäßigung bald endet und noch nicht verlängert ist. Betreff und Mitteilung nennen den Grund nicht (Q-26).</summary>
    public async Task<int> NachweiseAsync(CancellationToken abbruch = default)
    {
        if (!Tagsueber)
        {
            return 0;
        }

        var heute = Heute;
        var ablaufend = (await Ermaessigungsablauf.LadenAsync(db, heute, heute.AddDays(NachweisVorlauf), abbruch))
            .Where(a => a.ErinnertAm is null).ToList();
        if (ablaufend.Count == 0)
        {
            return 0;
        }

        var vorgang = db.AutomatikVorgang("An Nachweis erinnert", $"{NachweisVorlauf} Tage vor dem Ablauf", zeit);
        foreach (var g in ablaufend.GroupBy(a => (a.Bis, Haertefall: a.Art == Ermaessigungsart.Haertefall)))
        {
            await Familienpost.AnAsync(db, postausgang, vorgang, heute, [.. g.Select(a => a.PersonId)], "", "Ihr Vereinsbeitrag: bitte melden",
                g.Key.Haertefall
                    ? $"die Vereinbarung zum Mitgliedsbeitrag gilt noch bis {g.Key.Bis:dd.MM.yyyy}. Danach gilt der normale Beitrag. Wenn sie weiter nötig ist, sprechen Sie bitte vertraulich mit der Kasse."
                    : $"der Nachweis für den ermäßigten Mitgliedsbeitrag gilt noch bis {g.Key.Bis:dd.MM.yyyy}. Danach gilt der normale Beitrag. Wenn die Ermäßigung weiter zutrifft, geben Sie der Kasse bitte vorher einen neuen Nachweis.",
                "Beitrag", abbruch);
            Merken(vorgang, g.Select(a => a.PersonId), Fristanlass.Ermaessigungsnachweis, g.Key.Bis);
        }

        await db.SaveChangesAsync(abbruch);
        return ablaufend.Count;
    }

    /// <summary>
    /// Wem im Oktober oder November noch Stunden fehlen, einmal im Jahr. Wartet eine Schicht auf ihre Bestätigung, wäre die Zahl falsch; dann kommt die Erinnerung später oder gar nicht.
    /// </summary>
    public async Task<int> PflichtstundenAsync(CancellationToken abbruch = default)
    {
        var heute = Heute;
        if (!Tagsueber || heute.Month is < HerbstVon or > HerbstBis)
        {
            return 0;
        }

        DateOnly ende = new(heute.Year, 12, 31);
        var stand = await Stundenrechnung.RechnenAsync(db, heute.Year, heute, abbruch);
        if (!stand.HatRegel)
        {
            return 0;
        }

        var erinnert = await db.Q<Fristerinnerung>().Where(e => e.Anlass == Fristanlass.Pflichtstunden && e.Stichtag == ende).Select(e => e.PersonId).ToListAsync(abbruch);
        var mitglieder = (await (from m in db.Gueltig<Mitgliedschaft>(heute) join e in db.Gueltig<Einheitsangaben>(heute) on m.EinheitId equals e.EinheitId
                                 where e.Art == Einheitsart.Verein select m.PersonId).ToListAsync(abbruch)).ToHashSet();
        var fehlt = stand.Konten.Values.Where(k => k.Fehlend > 0 && mitglieder.Contains(k.PersonId) && !stand.Unbestaetigt.Contains(k.PersonId)).ExceptBy(erinnert, k => k.PersonId).ToList();
        if (fehlt.Count == 0)
        {
            return 0;
        }

        var vorgang = db.AutomatikVorgang("An Pflichtstunden erinnert", "Im Oktober und November, wenn Stunden fehlen", zeit);
        var namen = await Personenverbleib.NamenAsync(db, heute, fehlt.ConvertAll(k => k.PersonId), abbruch);
        foreach (var k in fehlt.OrderBy(k => k.PersonId))
        {
            await Familienpost.AnAsync(db, postausgang, vorgang, heute, [k.PersonId], "veranstaltungen", $"Arbeitseinsätze {heute.Year}",
                $"für {namen.GetValueOrDefault(k.PersonId, "Sie")} fehlen in diesem Jahr noch {Stundenrechnung.Stunden(k.Fehlend)}. Zugesagte Schichten, die noch kommen, sind dabei nicht mitgezählt. "
                + "Wo noch Hilfe gebraucht wird, steht in VereinPerfekt unter „Veranstaltungen“; auch kurze Einsätze und Aufgaben im Sitzen zählen. Wenn Helfen gerade nicht geht, sagen Sie bitte der Kasse Bescheid, einen Grund brauchen Sie nicht zu nennen.",
                "Pflichtstunden", abbruch);
        }

        Merken(vorgang, fehlt.Select(k => k.PersonId), Fristanlass.Pflichtstunden, ende);
        await db.SaveChangesAsync(abbruch);
        return fehlt.Count;
    }

    /// <summary>Am Vortag an alle, die mitfahren: Treffpunkt und eigene Mitfahrt. Wer fährt, ohne im Kader zu stehen, bekommt nur die Zahl seiner Mitfahrenden.</summary>
    public async Task<int> FahrtenAsync(CancellationToken abbruch = default)
    {
        if (!Tagsueber)
        {
            return 0;
        }

        var (heute, morgen) = (Heute, Heute.AddDays(1));
        var fahrten = await (from t in db.Q<Auswaertsteilnahme>().Include(t => t.ErinnertDurch)
                             join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id
                             where v.ErsterTag == morgen && v.BeendetDurchId == null
                             select new { T = t, V = v }).ToListAsync(abbruch);
        // Verlegt nach einer Erinnerung: Dann gilt sie nicht mehr
        fahrten = fahrten.Where(f => f.T.ErinnertDurch is not { } e || Tag(e.Zeitpunkt) < heute).ToList();
        if (fahrten.Count == 0)
        {
            return 0;
        }

        var ids = fahrten.ConvertAll(f => f.T.Id);
        var ziele = (await Einladungsziele.SpieleAsync(db, heute, ids, abbruch)).ToDictionary(z => z.Id!.Value);
        var antworten = await Rueckmeldungen.LetzteJeZielAsync(db, ids, abbruch);
        var kader = await db.Q<Kadereintrag>().AsNoTracking().Where(k => k.PersonId != null && k.AuswaertsteilnahmeId != null && ids.Contains(k.AuswaertsteilnahmeId.Value)).ToListAsync(abbruch);
        Vorgang? vorgang = null;
        var erinnert = 0;
        foreach (var f in fahrten.Where(f => ziele[f.T.Id] is { Ausfall: null, Vorab: false }))
        {
            vorgang ??= db.AutomatikVorgang("An Auswärtsfahrt erinnert", "Erinnerung am Vortag", zeit);
            var angepasst = kader.Where(k => k.AuswaertsteilnahmeId == f.T.Id).ToDictionary(k => k.PersonId!.Value, k => k.Aufgestellt);
            var dabei = antworten.Where(a => a.Key.Ziel == f.T.Id && a.Value.Antwort == Antwort.Zusage).Select(a => a.Key.PersonId).Where(p => angepasst.GetValueOrDefault(p, true))
                .Union(angepasst.Where(k => k.Value).Select(k => k.Key)).Order().ToList();
            var gesuche = await db.Q<Mitfahrgesuch>().AsNoTracking().Where(g => g.VeranstaltungId == f.V.Id && g.BeendetDurchId == null).ToListAsync(abbruch);
            var angebote = await db.Q<Fahrangebot>().AsNoTracking().Where(a => a.VeranstaltungId == f.V.Id && a.BeendetDurchId == null).ToListAsync(abbruch);
            var gesuchIds = gesuche.ConvertAll(g => g.Id);
            var plaetze = await db.Q<Mitfahrt>().Where(m => gesuchIds.Contains(m.MitfahrgesuchId) && m.BeendetDurchId == null).ToDictionaryAsync(m => m.MitfahrgesuchId, m => m.FahrangebotId, abbruch);
            var fahrende = angebote.ToDictionary(a => a.Id);
            var namen = await Personenverbleib.NamenAsync(db, heute, [.. angebote.Select(a => a.FahrendePersonId).Distinct()], abbruch);

            var kopf = $"morgen geht es zu „{f.V.Name}“ in {f.V.Ort}{(f.V.Beginn is { } b ? $", Beginn {b:HH:mm} Uhr" : "")}."
                       + (f.T.Treffpunkt is { } t ? $" Treffpunkt: {t}." : "") + (f.T.Uebernachtung ? " Bitte an die Sachen für die Übernachtung denken." : "");
            string Mitfahrt(Guid person) => string.Join(" ", gesuche.Where(g => g.MitfahrendePersonId == person).Select(g =>
                plaetze.TryGetValue(g.Id, out var a) && fahrende.TryGetValue(a, out var x)
                    ? $"Mitfahrt ({Anzeige.Text(g.Richtung)}) bei {namen.GetValueOrDefault(x.FahrendePersonId, "einem Vereinsmitglied")}{(x.Abfahrt is { } ab ? $", Abfahrt: {ab}" : "")}."
                    : $"Für die Mitfahrt ({Anzeige.Text(g.Richtung)}) ist noch kein Platz gefunden. Bitte sehen Sie in VereinPerfekt nach oder sprechen Sie die Übungsleitung an."));
            string Fahren(Guid person) => angebote.Where(a => a.FahrendePersonId == person).Sum(a => gesuche.Where(g => plaetze.TryGetValue(g.Id, out var x) && x == a.Id).Sum(g => g.Plaetze)) is > 0 and var n
                ? $"Mit Ihnen {(n == 1 ? "fährt 1 Person" : $"fahren {n} Personen")} mit; wer, steht in VereinPerfekt." : "";

            var link = $"auswaerts/{f.T.Id}";
            foreach (var g in dabei.GroupBy(Mitfahrt))
            {
                await Familienpost.AnAsync(db, postausgang, vorgang, heute, [.. g], link, $"Morgen: {f.V.Name}", string.Join(" ", new[] { kopf, g.Key }.Where(x => x.Length > 0)), "Auswärtsfahrt", abbruch);
            }

            var fahrer = angebote.Select(a => a.FahrendePersonId).Distinct().Where(p => Fahren(p).Length > 0).Order().ToList();
            foreach (var g in fahrer.GroupBy(Fahren))
            {
                await Familienpost.AnAsync(db, postausgang, vorgang, heute, [.. g], link, $"Morgen fahren Sie: {f.V.Name}", $"{kopf} {g.Key}", "Auswärtsfahrt", abbruch);
            }

            (f.T.ErinnertDurch, f.T.ErinnertDurchId) = (vorgang, vorgang.Id);
            erinnert += dabei.Union(fahrer).Count();
        }

        await db.SaveChangesAsync(abbruch);
        return erinnert;
    }

    /// <summary>Vermerke, deren Stichtag länger zurückliegt als die Frist für Nachrichten.</summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var grenze = Heute.AddDays(-(await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Nachrichten);
        return await db.Q<Fristerinnerung>().Where(e => e.Stichtag < grenze).ExecuteDeleteAsync(abbruch);
    }

    private void Merken(Vorgang vorgang, IEnumerable<Guid> personen, Fristanlass anlass, DateOnly stichtag)
    {
        foreach (var p in personen)
        {
            var e = new Fristerinnerung { PersonId = p, Anlass = anlass, Stichtag = stichtag };
            e.Durch(vorgang);
            db.Add(e);
        }
    }

    private static DateOnly Tag(DateTimeOffset z) => DateOnly.FromDateTime(Vereinszeit.Lokal(z));
}
