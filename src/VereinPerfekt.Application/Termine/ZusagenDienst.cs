using System.Net.Mail;
using CorePerfect.Ressourcen;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Repertoire;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Termine;

/// <summary>Ein Termin in der Übersicht der Leitung.</summary>
/// <param name="AntwortBis">Leer = noch nicht eingeladen.</param>
/// <param name="Stufen">Ergebnis je Posten, bei mehreren Stücken das schlechteste.</param>
public sealed record Zusagenzeile(Einladungsziel Ziel, DateOnly? AntwortBis, int Zugesagt, int Offen, int Abgesagt, IReadOnlyDictionary<Guid, Bedarfsstufe> Stufen)
{
    public bool Eingeladen => AntwortBis is not null;

    public int Fehlt => Stufen.Values.Count(s => s == Bedarfsstufe.Fehlt);
}

/// <param name="Vorher">So viele Tage vorher lädt die Gruppe von selbst zu Proben ein; leer = nur von Hand.</param>
public sealed record ZusagenAnsicht(Guid EinheitId, string Gruppe, Profilvorlage Begriffe, bool Zusagepflicht, int? Vorher, IReadOnlyList<Zusagenzeile> Termine, IReadOnlyList<(Guid Id, string Name)> Posten);

/// <param name="Rolle">Feste Rollen oder Stimmen, bei Aushilfen der Posten.</param>
/// <param name="Benachrichtigt">Mindestens eine Mail oder Mitteilung ging hinaus.</param>
public sealed record Zusagenperson(Guid PersonId, string Name, string Rolle, Antwort? Antwort, string? Bemerkung, bool Aushilfe, bool Benachrichtigt);

public sealed record Einspringer(Guid PersonId, string Name);

public sealed record Postenpruefung(Guid PostenId, string Name, Bedarfsstand Stand, IReadOnlyList<Einspringer> Vorschlaege);

/// <summary>Ein Stück oder eine Szene des Termins; ohne Plan alle Posten zusammen.</summary>
/// <param name="AbschnittId">Leer = gilt allgemein, oder das Werk hat noch keinen Abschnitt.</param>
public sealed record Stueckpruefung(Guid? AbschnittId, Guid? WerkId, string Titel, IReadOnlyList<Postenpruefung> Posten);

public sealed record TerminzusagenAnsicht(string Gruppe, Profilvorlage Begriffe, Einladungsziel Ziel, DateOnly? AntwortBis, bool Zusagepflicht, Freigabe Aendern, IReadOnlyList<Zusagenperson> Personen,
    IReadOnlyList<Stueckpruefung> Besetzung, IReadOnlyList<(Guid Id, string Name)> Posten)
{
    public int Offen => Personen.Count(p => p.Antwort is null);
}

/// <summary>
/// Lädt zu Proben und Aufführungen ein, erinnert und zeigt der Leitung, ob alle Rollen oder Stimmen gut besetzt sind (UC-710, UC-712, FA-712, FA-717 bis FA-721). Nur für die Leitung der Gruppe.
/// Was sie sonst noch von selbst tut, steht in <see cref="LaufAsync"/>.
/// </summary>
public sealed class ZusagenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, Postausgang postausgang, IFeldschutz schutz, OeffentlicheAdresse adresse)
{
    /// <summary>So weit reicht die Übersicht.</summary>
    public const int Vorschautage = 120;

    /// <summary>So viele Tage vor einer Aufführung geht die Mail mit der geltenden Antwort hinaus (FA-720).</summary>
    public const int VorabTage = 3;

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    private DateTime Jetzt => Vereinszeit.Lokal(zeit.GetUtcNow());

    private Einladungspost Post => new(db, postausgang, schutz, adresse, zeit);

    // ---------- Übersicht ----------

    public async Task<ZusagenAnsicht> AnsichtAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        var gruppe = await LeitenAsync(einheitId, abbruch);
        var ziele = await KommendeAsync(einheitId, abbruch);
        var stand = await StandAsync(ziele, abbruch);
        var zeilen = new List<Zusagenzeile>();
        foreach (var z in ziele)
        {
            var s = stand[z.Schluesseltext];
            var pruefung = await PruefenAsync(z, s, abbruch);
            zeilen.Add(new(z, s.Einladung?.AntwortBis, s.Personen.Count(p => s.Kommt(p) == Zusagestand.Kommt), s.Personen.Count(p => s.Kommt(p) == Zusagestand.Offen), s.Personen.Count(p => s.Kommt(p) == Zusagestand.Abgesagt),
                pruefung.SelectMany(x => x.Posten).GroupBy(p => p.PostenId).ToDictionary(g => g.Key, g => g.Min(p => p.Stand.Stufe))));
        }

        var einstellung = await EinstellungAsync(einheitId, abbruch);
        return new(einheitId, gruppe, await BegriffeAsync(abbruch), einstellung?.Zusagepflicht ?? false, einstellung?.EinladenTageVorher, zeilen, await PostenAsync(einheitId, abbruch));
    }

    public async Task<TerminzusagenAnsicht> TerminAsync(Guid einheitId, string? termin, CancellationToken abbruch = default)
    {
        var gruppe = await LeitenAsync(einheitId, abbruch);
        var z = await ZielAsync(einheitId, termin, abbruch);
        var s = (await StandAsync([z], abbruch))[z.Schluesseltext];
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, s.Personen, abbruch);
        var rollen = await Einladungsziele.RollenAsync(db, einheitId, s.Personen, abbruch);
        var posten = await PostenAsync(einheitId, abbruch);
        var postennamen = posten.ToDictionary(p => p.Id, p => p.Name);
        var personen = s.Personen.Select(p => new Zusagenperson(p, namen.GetValueOrDefault(p, "?"), s.Aushilfen.TryGetValue(p, out var a) ? postennamen.GetValueOrDefault(a, "?") : string.Join(", ", rollen[p]),
            s.Antworten.GetValueOrDefault(p)?.Antwort, s.Antworten.GetValueOrDefault(p)?.Bemerkung, s.Aushilfen.ContainsKey(p), s.Benachrichtigt.Contains(p))).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
        return new(gruppe, await BegriffeAsync(abbruch), z, s.Einladung?.AntwortBis, s.Zusagepflicht, Einladbar(z), personen, await PruefenAsync(z, s, abbruch), posten);
    }

    // ---------- Einladen ----------

    /// <param name="termine">Ziele aus <see cref="Einladungsziel.Schluesseltext"/>.</param>
    /// <param name="neuFragen">Auch schon eingeladene Termine noch einmal, z. B. nach einer Verlegung; bisherige Antworten gelten dann als offen.</param>
    public async Task<NaechsteSchritte> EinladenAsync(Guid einheitId, IReadOnlyCollection<string> termine, string? text, DateOnly antwortBis, bool neuFragen = false, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(termine);
        await LeitenAsync(einheitId, abbruch);
        var worte = text?.ReplaceLineEndings("\n").Trim() ?? string.Empty;
        if (termine.Count == 0 || termine.Distinct().Count() > Einladungsregeln.HoechstensTermine || worte.Length > 2000)
        {
            throw new FachlicherFehler("EINGABE_UNGUELTIG", $"Bitte 1 bis {Einladungsregeln.HoechstensTermine} Termine wählen; der Text hat höchstens 2.000 Zeichen.");
        }

        return await UnterSperreAsync(async () =>
        {
            var ziele = new List<Einladungsziel>();
            foreach (var t in termine.Distinct())
            {
                ziele.Add(await ZielAsync(einheitId, t, abbruch));
            }

            foreach (var z in ziele)
            {
                Einladbar(z).Sicherstellen();
            }

            if (antwortBis < Heute || antwortBis > ziele.Min(z => z.Datum))
            {
                throw new FachlicherFehler("ANTWORTFRIST", "Um Antwort bitten können Sie ab heute bis zum Tag des ersten gewählten Termins.");
            }

            var stand = await StandAsync(ziele, abbruch);
            if (!neuFragen && ziele.Find(z => stand[z.Schluesseltext].Einladung is not null) is { } schon)
            {
                throw new FachlicherFehler("SCHON_EINGELADEN", $"Zu {schon.Titel} am {schon.Datum:dd.MM.} ist schon eingeladen. Bitte „neu fragen“ oder „erinnern“ wählen.");
            }

            var vorgang = db.NeuerVorgang("Zu Terminen eingeladen", ausfuehrung, zeit);
            var (angeschrieben, nicht) = await AnlegenAsync(vorgang, ziele, antwortBis, worte, neuFragen, abbruch);
            await db.SaveChangesAsync(abbruch);
            return NaechsteSchritte.Mit($"{(ziele.Count == 1 ? "Eingeladen zu 1 Termin" : $"Eingeladen zu {ziele.Count} Terminen")}. {Bekommen(angeschrieben)}{await NichtErreichbarAsync(nicht, abbruch)}",
                new Folgeschritt("Antworten ansehen", ziele.Count == 1 ? AntwortDienst.Seite(ziele[0]) : $"training/zusagen/{einheitId}", true));
        }, abbruch);
    }

    /// <summary>Legt die Einladungen an und schickt sie hinaus, ohne zu speichern.</summary>
    private async Task<(int Angeschrieben, IReadOnlySet<Guid> Nicht)> AnlegenAsync(Vorgang vorgang, IReadOnlyList<Einladungsziel> ziele, DateOnly antwortBis, string text, bool auchBeantwortete, CancellationToken abbruch)
    {
        var liste = new List<(Einladung, Einladungsziel, IReadOnlySet<Guid>)>();
        var antworten = await Rueckmeldungen.LetzteJeZielAsync(db, ziele.Select(z => z.GruppenterminId ?? z.ProgrammpunktId).OfType<Guid>().ToList(), abbruch);
        foreach (var z in ziele)
        {
            // Vor dem Anlegen der Zeile: danach stünde nichts Neues darin, aber die Abfrage sähe sie noch nicht
            var personen = await Einladungsziele.EingeladeneAsync(db, Heute, z, abbruch);
            var ziel = z.Schluessel is { } s && z.GruppenterminId is null ? z with { GruppenterminId = (await Terminplanlader.GruppenterminAsync(db, s, vorgang, abbruch)).Termin.Id } : z;
            var e = new Einladung { GruppenterminId = ziel.GruppenterminId, ProgrammpunktId = ziel.ProgrammpunktId, EinheitId = ziel.EinheitId, AntwortBis = antwortBis, Text = text };
            e.Durch(vorgang);
            db.Add(e);
            if (!auchBeantwortete)
            {
                // Wer schon abgemeldet ist, braucht keine Frage mehr; wer über eine andere Gruppe eingeladen ist, keine zweite Mail
                personen.RemoveWhere(p => antworten.GetValueOrDefault((ziel.GruppenterminId ?? ziel.ProgrammpunktId!.Value, p))?.Antwort is not null);
                personen.ExceptWith(await BenachrichtigteAsync(ziel, abbruch));
            }

            liste.Add((e, ziel, personen));
        }

        return await Post.SendenAsync(vorgang, liste, Einladungsanlass.Einladung, abbruch);
    }

    /// <summary>Erinnert alle ohne Antwort, sofort (FA-720).</summary>
    public async Task<NaechsteSchritte> ErinnernAsync(Guid einheitId, string? termin, CancellationToken abbruch = default)
    {
        await LeitenAsync(einheitId, abbruch);
        return await UnterSperreAsync(async () =>
        {
            var z = await ZielAsync(einheitId, termin, abbruch);
            Einladbar(z).Sicherstellen();
            var s = (await StandAsync([z], abbruch))[z.Schluesseltext];
            var liste = Offene(z, s);
            if (s.Einladung is null && s.Aushilfeneinladungen.Count == 0)
            {
                throw new FachlicherFehler("NICHT_EINGELADEN", "Zu diesem Termin ist noch nicht eingeladen.");
            }

            var (angeschrieben, nicht) = await Post.SendenAsync(db.NeuerVorgang("An Einladung erinnert", ausfuehrung, zeit), liste, Einladungsanlass.Erinnerung, abbruch);
            if (angeschrieben == 0 && nicht.Count == 0)
            {
                db.NeuBeginnen();
                return NaechsteSchritte.Mit("Alle haben schon geantwortet; es ging keine Erinnerung hinaus.");
            }

            await db.SaveChangesAsync(abbruch);
            return NaechsteSchritte.Mit($"Erinnert. {Bekommen(angeschrieben)}{await NichtErreichbarAsync(nicht, abbruch)}");
        }, abbruch);
    }

    private static List<(Einladung, Einladungsziel, IReadOnlySet<Guid>)> Offene(Einladungsziel z, Zusagestaende s)
    {
        var liste = new List<(Einladung, Einladungsziel, IReadOnlySet<Guid>)>();
        bool Offen(Guid p) => s.Antworten.GetValueOrDefault(p)?.Antwort is null;
        if (s.Einladung is { } e)
        {
            liste.Add((e, z, s.Personen.Where(p => !s.Aushilfen.ContainsKey(p) && Offen(p)).ToHashSet()));
        }

        liste.AddRange(s.Aushilfeneinladungen.Where(a => Offen(a.PersonId!.Value)).Select(a => (a, z, (IReadOnlySet<Guid>)new HashSet<Guid> { a.PersonId!.Value })));
        return liste;
    }

    /// <summary>Lädt die Gruppe künftig von selbst ein, so viele Tage vor jeder Probe; leer = nur von Hand (FA-712).</summary>
    public async Task<NaechsteSchritte> VorherSetzenAsync(Guid einheitId, int? tage, CancellationToken abbruch = default)
    {
        var gruppe = await LeitenAsync(einheitId, abbruch);
        if (tage is < 1 or > Einladungsregeln.VorherHoechstens)
        {
            throw new FachlicherFehler("EINGABE_UNGUELTIG", $"Bitte 1 bis {Einladungsregeln.VorherHoechstens} Tage angeben oder das Feld leer lassen.");
        }

        var versionen = await db.Q<Gruppeneinstellung>().Where(g => g.EinheitId == einheitId && g.ErsetztDurchId == null).ToListAsync(abbruch);
        var bisher = versionen.Find(g => g.GiltAm(Heute));
        if (bisher?.EinladenTageVorher != tage)
        {
            db.Anwenden(Zeitachse.Setzen(versionen, new Gruppeneinstellung { EinheitId = einheitId, Zusagepflicht = bisher?.Zusagepflicht ?? false, EinladenTageVorher = tage }, Heute, null,
                db.NeuerVorgang("Einladung der Gruppe eingestellt", ausfuehrung, zeit), Erfassungsart.AenderungAbDatum));
            await db.SaveChangesAsync(abbruch);
        }

        return NaechsteSchritte.Mit(tage is { } t ? $"{gruppe} lädt ab jetzt von selbst {(t == 1 ? "einen Tag" : $"{t} Tage")} vorher ein." : $"{gruppe} lädt nur noch von Hand ein.");
    }

    // ---------- Einspringen und Aushilfen ----------

    /// <summary>Übernimmt einen Vorschlag: feste Besetzung nur für dieses Stück, ohne Stück allgemein.</summary>
    public async Task<NaechsteSchritte> EinspringenAsync(Guid einheitId, Guid postenId, Guid personId, Guid? abschnittId, Guid? werkId, CancellationToken abbruch = default)
    {
        await LeitenAsync(einheitId, abbruch);
        return await UnterSperreAsync(async () =>
        {
            var posten = await db.Q<Besetzungsposten>().FirstOrDefaultAsync(p => p.Id == postenId && p.EinheitId == einheitId && p.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
            var lage = await Besetzungslage.LadenAsync(db, [postenId], abbruch);
            var gewaehlt = new HashSet<Guid> { postenId };
            if (!lage.Moeglich(abschnittId, gewaehlt).Concat(lage.Fest(abschnittId, gewaehlt)).Any(b => b.PersonId == personId))
            {
                throw new FachlicherFehler("NICHT_MOEGLICH", "Diese Person ist für den Posten nicht als „kann übernehmen“ eingetragen.");
            }

            var vorgang = db.NeuerVorgang("Einspringen für ein Stück festgelegt", ausfuehrung, zeit);
            if (abschnittId is null && werkId is { } werk)
            {
                abschnittId = (await AbschnittAsync(einheitId, werk, vorgang, abbruch)).Id;
            }
            else if (abschnittId is { } a && !await db.Q<Probenabschnitt>().AnyAsync(x => x.Id == a && x.EinheitId == einheitId && x.BeendetDurchId == null, abbruch))
            {
                throw Unbekannt();
            }

            var bisher = await db.Q<Besetzung>().FirstOrDefaultAsync(b => b.BesetzungspostenId == postenId && b.PersonId == personId && b.ProbenabschnittId == abschnittId && b.BeendetDurchId == null, abbruch);
            if (bisher is null)
            {
                bisher = new Besetzung { BesetzungspostenId = postenId, PersonId = personId, Art = Besetzungsart.Erstbesetzung, ProbenabschnittId = abschnittId };
                bisher.AngelegtVon(vorgang);
                db.Add(bisher);
            }
            else
            {
                bisher.Art = Besetzungsart.Erstbesetzung;
                bisher.GeaendertVon(vorgang);
            }

            await db.SaveChangesAsync(abbruch);
            var name = (await Versammlungsrechte.NamenAsync(db, Heute, [personId], abbruch)).GetValueOrDefault(personId, "?");
            return NaechsteSchritte.Mit($"{name} übernimmt {posten.Name}{(abschnittId is null ? "" : " in diesem Stück")}. Bitte kurz Bescheid sagen; von selbst geht keine Nachricht hinaus.");
        }, abbruch);
    }

    private async Task<Probenabschnitt> AbschnittAsync(Guid einheitId, Guid werk, Vorgang vorgang, CancellationToken abbruch)
    {
        if (await db.Q<Probenabschnitt>().FirstOrDefaultAsync(a => a.EinheitId == einheitId && a.WerkId == werk && a.Titel == null && a.BeendetDurchId == null, abbruch) is { } da)
        {
            return da;
        }

        if (!await db.Q<Werk>().AnyAsync(w => w.Id == werk, abbruch))
        {
            throw Unbekannt();
        }

        var neu = new Probenabschnitt { EinheitId = einheitId, WerkId = werk, Titel = null, Position = 1 + (await db.Q<Probenabschnitt>().Where(a => a.EinheitId == einheitId).MaxAsync(a => (int?)a.Position, abbruch) ?? 0) };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        return neu;
    }

    /// <summary>Volljährige, die der Verein kennt und die nicht zur Gruppe gehören, mit Mailadresse.</summary>
    public async Task<IReadOnlyList<(Guid Id, string Name)>> AushilfenAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        await LeitenAsync(einheitId, abbruch);
        var mitglieder = db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == einheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId);
        // Nur wer im Verein eine Mitgliedschaft hat oder schon einmal ausgeholfen hat: Die Leitung soll nicht alle Kontakte des Vereins sehen
        var kandidaten = await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId)
            .Union(db.Q<Einladung>().Where(e => e.PersonId != null && db.Q<Besetzungsposten>().Any(p => p.Id == e.BesetzungspostenId && p.EinheitId == einheitId)).Select(e => e.PersonId!.Value))
            .Where(p => !mitglieder.Contains(p)).ToListAsync(abbruch);
        var minderjaehrig = (await db.Gueltig<Personenkern>(Heute).Where(k => kandidaten.Contains(k.PersonId)).ToListAsync(abbruch)).Where(k => !Lebensalter.Volljaehrig(k.Geburtsdatum, Heute)).Select(k => k.PersonId).ToHashSet();
        var mails = await postausgang.MailadressenAsync(kandidaten, abbruch);
        return (await Versammlungsrechte.NamenAsync(db, Heute, kandidaten.Where(p => mails.ContainsKey(p) && !minderjaehrig.Contains(p)).ToList(), abbruch))
            .Select(n => (n.Key, n.Value)).OrderBy(n => n.Value, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Lädt eine einzelne Person für einen Posten ein, auch ohne Mitgliedschaft (FA-721). Entweder <paramref name="personId"/> oder Name und Mailadresse.</summary>
    public async Task<NaechsteSchritte> AushilfeEinladenAsync(Guid einheitId, string? termin, Guid postenId, Guid? personId, string? vorname, string? nachname, string? mail, string? text, CancellationToken abbruch = default)
    {
        await LeitenAsync(einheitId, abbruch);
        var bekannte = personId is null ? [] : await AushilfenAsync(einheitId, abbruch);
        var (vor, nach, an, worte) = (vorname?.Trim() ?? "", nachname?.Trim() ?? "", mail?.Trim() ?? "", text?.ReplaceLineEndings("\n").Trim() ?? "");
        if (personId is { } bekannt ? bekannte.All(b => b.Id != bekannt)
            : vor.Length is 0 or > 100 || nach.Length is 0 or > 100 || an.Length > 200 || !MailAddress.TryCreate(an, out var adr) || adr.Address != an)
        {
            throw new FachlicherFehler("AUSHILFE_UNGUELTIG", "Bitte eine Person aus der Liste wählen oder Vorname, Nachname und eine gültige Mailadresse angeben.");
        }

        if (worte.Length > 2000)
        {
            throw new FachlicherFehler("EINGABE_UNGUELTIG", "Der Text hat höchstens 2.000 Zeichen.");
        }

        return await UnterSperreAsync(async () =>
        {
            var z = await ZielAsync(einheitId, termin, abbruch);
            Einladbar(z).Sicherstellen();
            var posten = await db.Q<Besetzungsposten>().FirstOrDefaultAsync(p => p.Id == postenId && p.EinheitId == einheitId && p.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
            var vorgang = db.NeuerVorgang("Aushilfe eingeladen", ausfuehrung, zeit);
            var person = personId ?? NeuePerson(vorgang, vor, nach, an);
            if (personId is not null && (await StandAsync([z], abbruch))[z.Schluesseltext].Aushilfen.ContainsKey(person))
            {
                throw new FachlicherFehler("SCHON_EINGELADEN", "Diese Person ist zu dem Termin schon als Aushilfe eingeladen.");
            }

            await db.SaveChangesAsync(abbruch);   // Name und Mailadresse müssen für die Einladung lesbar sein
            var ziel = z.Schluessel is { } s && z.GruppenterminId is null ? z with { GruppenterminId = (await Terminplanlader.GruppenterminAsync(db, s, vorgang, abbruch)).Termin.Id } : z;
            var e = new Einladung { GruppenterminId = ziel.GruppenterminId, ProgrammpunktId = ziel.ProgrammpunktId, PersonId = person, BesetzungspostenId = postenId, Text = worte, AntwortBis = z.Datum.AddDays(-1) < Heute ? z.Datum : z.Datum.AddDays(-1) };
            e.Durch(vorgang);
            db.Add(e);
            await Post.SendenAsync(vorgang, [(e, ziel, new HashSet<Guid> { person })], Einladungsanlass.Einladung, abbruch);
            await db.SaveChangesAsync(abbruch);
            return NaechsteSchritte.Mit($"Die Einladung für {posten.Name} ist unterwegs. Die Antwort steht hier, sobald sie da ist.");
        }, abbruch);
    }

    private Guid NeuePerson(Vorgang vorgang, string vorname, string nachname, string mail)
    {
        var person = new Person();
        db.AddRange(person, Zeitachse.Erfassen(new Personenname { PersonId = person.Id, Vorname = vorname, Nachname = nachname }, Heute, null, vorgang),
            Zeitachse.Erfassen(new Kontaktweg { PersonId = person.Id, Art = Kontaktart.Mail, Wert = mail, Verwendung = Kontaktverwendung.Zustellung }, Heute, null, vorgang));
        return person.Id;
    }

    // ---------- Von selbst ----------

    /// <summary>
    /// Automatik, stündlich und nur tagsüber: lädt zu Proben ein, wenn die Gruppe das so eingestellt hat, lädt nach, wer später dazukam, erinnert einmal vor der Frist, schickt den Ersatz per Mail (FA-723)
    /// und vor Aufführungen die geltende Antwort. Der Eintrag im Postausgang verhindert jede zweite Nachricht. Liefert die Zahl der Angeschriebenen.
    /// </summary>
    public async Task<int> LaufAsync(CancellationToken abbruch = default)
    {
        if (Jetzt.Hour is < 8 or >= 21)
        {
            return 0;
        }

        var gesamt = 0;
        foreach (var schritt in new Func<CancellationToken, Task<int>>[] { VonSelbstEinladenAsync, NachgekommeneAsync, VorFristErinnernAsync, ErsatzAsync, VorabAsync })
        {
            db.NeuBeginnen();
            gesamt += await UnterSperreAsync(async () =>
            {
                var anzahl = await schritt(abbruch);
                await db.SaveChangesAsync(abbruch);
                return anzahl;
            }, abbruch);
        }

        return gesamt;
    }

    private Vorgang Automatik(string art, string regel) => Vorgang.Neu(art, zeit.GetUtcNow(), Kanal.Automatik, regel: regel);   // wird erst mit der ersten Nachricht gespeichert

    private async Task<int> VonSelbstEinladenAsync(CancellationToken abbruch)
    {
        var gesamt = 0;
        foreach (var g in await db.Gueltig<Gruppeneinstellung>(Heute).AsNoTracking().Where(g => g.EinladenTageVorher != null).ToListAsync(abbruch))
        {
            var proben = (await KommendeAsync(g.EinheitId, abbruch)).Where(z => !z.Auffuehrung && z.Datum <= Heute.AddDays(g.EinladenTageVorher!.Value) && Einladbar(z).Erlaubt).ToList();
            var stand = await StandAsync(proben, abbruch);
            foreach (var z in proben.Where(z => stand[z.Schluesseltext].Einladung is null))
            {
                var vorgang = Automatik("Zu Terminen eingeladen", $"Gruppe lädt {g.EinladenTageVorher} Tage vorher ein");
                var bis = z.Datum.AddDays(-1);
                gesamt += (await AnlegenAsync(vorgang, [z], bis < Heute ? z.Datum : bis, string.Empty, false, abbruch)).Angeschrieben;
            }
        }

        return gesamt;
    }

    /// <summary>Alle Einladungen von Gruppen zu Terminen, die noch kommen, mit Stand.</summary>
    private async Task<List<(Einladungsziel Ziel, Zusagestaende Stand)>> LaufendeAsync(CancellationToken abbruch)
    {
        var einladungen = await db.Q<Einladung>().AsNoTracking().Where(e => e.VeranstaltungId == null
            && (db.Q<Gruppentermin>().Any(g => g.Id == e.GruppenterminId && (g.NeuesDatum ?? g.Datum) >= Heute)
                || db.Q<Programmpunkt>().Any(p => p.Id == e.ProgrammpunktId && db.Q<Veranstaltung>().Any(v => v.Id == p.VeranstaltungId && v.Datum >= Heute)))).ToListAsync(abbruch);
        var ziele = (await Einladungsziele.FuerAsync(db, Heute, einladungen, abbruch)).Values.Where(z => Einladbar(z).Erlaubt).DistinctBy(z => (z.Schluesseltext, z.EinheitId)).ToList();
        var ergebnis = new List<(Einladungsziel, Zusagestaende)>();
        foreach (var gruppe in ziele.GroupBy(z => z.EinheitId))
        {
            var stand = await StandAsync(gruppe.ToList(), abbruch);
            ergebnis.AddRange(gruppe.Select(z => (z, stand[z.Schluesseltext])));
        }

        return ergebnis;
    }

    private async Task<int> NachgekommeneAsync(CancellationToken abbruch)
    {
        var gesamt = 0;
        foreach (var (z, s) in (await LaufendeAsync(abbruch)).Where(x => x.Stand.Einladung is not null))
        {
            var neu = s.Personen.Where(p => !s.Aushilfen.ContainsKey(p) && !s.Benachrichtigt.Contains(p) && s.Antworten.GetValueOrDefault(p)?.Antwort is null).ToHashSet();
            gesamt += (await Post.SendenAsync(Automatik("Nachträglich eingeladen", "Kam nach der Einladung dazu"), [(s.Einladung!, z, neu)], Einladungsanlass.Einladung, abbruch)).Angeschrieben;
        }

        return gesamt;
    }

    private async Task<int> VorFristErinnernAsync(CancellationToken abbruch)
    {
        var gesamt = 0;
        foreach (var (z, s) in await LaufendeAsync(abbruch))
        {
            // Wo ohne Antwort alle als dabei gelten, fehlt keine; am Tag der Einladung wäre eine Erinnerung nur lästig
            var faellig = Offene(z, s).Where(o => (s.Zusagepflicht || o.Item1.PersonId is not null) && Heute >= o.Item1.AntwortBis.AddDays(-1) && Heute <= o.Item1.AntwortBis).ToList();
            var ids = faellig.ConvertAll(o => o.Item1.Id);
            var heuteFrueh = Vereinszeit.Zeitpunkt(Heute.ToDateTime(TimeOnly.MinValue));
            var ausgenommen = (await db.Q<Einladung>().Where(e => ids.Contains(e.Id) && e.Vorgang.Zeitpunkt >= heuteFrueh).Select(e => e.Id).ToListAsync(abbruch)).ToHashSet();
            var gestern = heuteFrueh.AddDays(-1);
            ausgenommen.UnionWith((await db.Q<Postausgangseintrag>().Where(p => p.EinladungId != null && ids.Contains(p.EinladungId.Value) && p.Anlass == Einladungsanlass.Erinnerung && p.Vorgang.Zeitpunkt >= gestern)
                .Select(p => p.EinladungId!.Value).ToListAsync(abbruch)));
            gesamt += (await Post.SendenAsync(Automatik("An Einladung erinnert", "Einmal vor der Antwortfrist"), faellig.Where(o => !ausgenommen.Contains(o.Item1.Id)).ToList(), Einladungsanlass.Erinnerung, abbruch)).Angeschrieben;
        }

        return gesamt;
    }

    private async Task<int> ErsatzAsync(CancellationToken abbruch)
    {
        var laufend = await LaufendeAsync(abbruch);
        var ids = laufend.SelectMany(x => x.Stand.Aushilfeneinladungen.Select(e => e.Id).Append(x.Stand.Einladung?.Id ?? Guid.Empty)).ToHashSet();
        var mitteilungen = await (from p in db.Q<Postausgangseintrag>()
                                  join a in db.Q<Pushabo>() on p.PushaboId equals a.Id
                                  where p.EinladungId != null && ids.Contains(p.EinladungId.Value)
                                  select new
                                  {
                                      p.VorgangId, a.PersonId, p.Vorgang.Zeitpunkt, Versuche = db.Q<Zustellversuch>().Count(v => v.PostausgangseintragId == p.Id),
                                      Gelungen = db.Q<Zustellversuch>().Any(v => v.PostausgangseintragId == p.Id && v.Erfolgreich), Endgueltig = db.Q<Zustellversuch>().Any(v => v.PostausgangseintragId == p.Id && v.Endgueltig),
                                  }).ToListAsync(abbruch);
        var personen = mitteilungen.Select(m => m.PersonId).Distinct().ToList();
        var links = await db.Q<Zugangslink>().AsNoTracking().Include(l => l.AngelegtDurch).Where(l => l.EinladungId != null && ids.Contains(l.EinladungId.Value) && personen.Contains(l.PersonId!.Value)).ToListAsync(abbruch);
        var mails = (await db.Q<Postausgangseintrag>().Where(p => p.EmpfaengerPersonId != null && personen.Contains(p.EmpfaengerPersonId.Value) && p.EinladungId != null).Select(p => new { p.VorgangId, Person = p.EmpfaengerPersonId!.Value }).ToListAsync(abbruch))
            .Select(m => (m.VorgangId, m.Person)).ToHashSet();
        var gesamt = 0;
        foreach (var gruppe in mitteilungen.GroupBy(m => (m.VorgangId, m.PersonId)))
        {
            var meine = links.Where(l => l.AngelegtDurchId == gruppe.Key.VorgangId && l.PersonId == gruppe.Key.PersonId).ToList();
            // Es ging schon eine Mail: mit der Mitteilung oder danach zu einem der Termine
            var einladungen = meine.Select(l => l.EinladungId!.Value).ToHashSet();
            if (mails.Contains(gruppe.Key) || links.Any(l => l.PersonId == gruppe.Key.PersonId && einladungen.Contains(l.EinladungId!.Value) && l.AngelegtDurch.Zeitpunkt >= gruppe.First().Zeitpunkt && mails.Contains((l.AngelegtDurchId, gruppe.Key.PersonId))))
            {
                continue;
            }

            var offen = laufend.SelectMany(x => Offene(x.Ziel, x.Stand)).Select(o => (o.Item1, o.Item2, Fuer: (IReadOnlySet<Guid>)o.Item3.Where(p => meine.Any(l => l.EinladungId == o.Item1.Id && l.FuerPersonId == p)).ToHashSet()))
                .Where(o => o.Fuer.Count > 0).ToList();
            if (Zustellwahlregel.MailNachholen(gruppe.Select(m => Zustellregel.Stand(m.Versuche, m.Gelungen, m.Endgueltig)).ToList(), zeit.GetUtcNow() - gruppe.First().Zeitpunkt, offen.Count == 0))
            {
                gesamt += (await Post.SendenAsync(Automatik("Einladung als Mail nachgeholt", "Mitteilung ohne Antwort oder kein Gerät erreichbar (FA-723)"), offen, Einladungsanlass.Ersatz, abbruch, new HashSet<Guid> { gruppe.Key.PersonId })).Angeschrieben;
            }
        }

        return gesamt;
    }

    private async Task<int> VorabAsync(CancellationToken abbruch)
    {
        var gesamt = 0;
        var gestern = zeit.GetUtcNow().AddDays(-1);
        foreach (var (z, s) in (await LaufendeAsync(abbruch)).Where(x => x.Ziel.Auffuehrung && x.Ziel.Datum <= Heute.AddDays(VorabTage)))
        {
            var alle = new List<(Einladung, Einladungsziel, IReadOnlySet<Guid>)>(s.Aushilfeneinladungen.Select(a => (a, z, (IReadOnlySet<Guid>)new HashSet<Guid> { a.PersonId!.Value })));
            if (s.Einladung is { } e)
            {
                alle.Add((e, z, s.Personen.Where(p => !s.Aushilfen.ContainsKey(p)).ToHashSet()));
            }

            var ids = alle.ConvertAll(a => a.Item1.Id);
            var schon = (await db.Q<Postausgangseintrag>().Where(p => p.EinladungId != null && ids.Contains(p.EinladungId.Value) && p.Anlass == Einladungsanlass.Vorab).Select(p => p.EinladungId!.Value)
                .Union(db.Q<Einladung>().Where(x => ids.Contains(x.Id) && x.Vorgang.Zeitpunkt > gestern).Select(x => x.Id)).ToListAsync(abbruch)).ToHashSet();
            gesamt += (await Post.SendenAsync(Automatik("Vor der Aufführung erinnert", $"{VorabTage} Tage vor einer Aufführung"), alle.Where(a => !schon.Contains(a.Item1.Id)).ToList(), Einladungsanlass.Vorab, abbruch)).Angeschrieben;
        }

        return gesamt;
    }

    // ---------- Stand und Besetzungsprüfung ----------

    /// <summary>Wer zu einem Ziel eingeladen ist oder wäre und was gilt.</summary>
    /// <param name="Einladung">Jüngste Einladung der Gruppe; leer = noch nicht eingeladen.</param>
    /// <param name="Aushilfen">Aushilfe → Posten.</param>
    private sealed record Zusagestaende(Einladung? Einladung, IReadOnlyList<Einladung> Aushilfeneinladungen, IReadOnlyList<Guid> Personen, IReadOnlyDictionary<Guid, Guid> Aushilfen,
        IReadOnlyDictionary<Guid, Rueckmeldung> Antworten, IReadOnlySet<Guid> Benachrichtigt, bool Zusagepflicht)
    {
        public Zusagestand Kommt(Guid person) => Antworten.GetValueOrDefault(person)?.Antwort switch
        {
            Antwort.Zusage => Zusagestand.Kommt,
            Antwort.Absage => Zusagestand.Abgesagt,
            _ => Zusagepflicht || Aushilfen.ContainsKey(person) ? Zusagestand.Offen : Zusagestand.Kommt,
        };
    }

    /// <param name="ziele">Ziele derselben Gruppe.</param>
    private async Task<Dictionary<string, Zusagestaende>> StandAsync(IReadOnlyList<Einladungsziel> ziele, CancellationToken abbruch)
    {
        var ids = ziele.Select(z => z.GruppenterminId ?? z.ProgrammpunktId).OfType<Guid>().ToList();
        var einladungen = (await db.Q<Einladung>().AsNoTracking().Include(e => e.Vorgang).Where(e => (e.GruppenterminId != null && ids.Contains(e.GruppenterminId.Value)) || (e.ProgrammpunktId != null && ids.Contains(e.ProgrammpunktId.Value)))
            .ToListAsync(abbruch)).ToLookup(e => e.GruppenterminId ?? e.ProgrammpunktId!.Value);
        var antworten = (await Rueckmeldungen.LetzteJeZielAsync(db, ids, abbruch)).ToLookup(a => a.Key.Ziel, a => a.Value);
        var alleIds = einladungen.SelectMany(g => g).Select(e => e.Id).ToList();
        var benachrichtigt = (await db.Q<Zugangslink>().Where(l => l.EinladungId != null && alleIds.Contains(l.EinladungId.Value)).Select(l => new { l.EinladungId, l.FuerPersonId }).Distinct().ToListAsync(abbruch))
            .ToLookup(l => l.EinladungId!.Value, l => l.FuerPersonId!.Value);
        var pflicht = await Rueckmeldungen.ZusagepflichtAsync(db, ziele.Select(z => z.EinheitId).Distinct().ToList(), abbruch);
        var postenDerGruppe = (await db.Q<Besetzungsposten>().Where(p => ziele.Select(z => z.EinheitId).Contains(p.EinheitId)).Select(p => p.Id).ToListAsync(abbruch)).ToHashSet();
        var ergebnis = new Dictionary<string, Zusagestaende>();
        foreach (var z in ziele)
        {
            var id = z.GruppenterminId ?? z.ProgrammpunktId ?? Guid.Empty;
            var gruppe = einladungen[id].Where(e => e.EinheitId == z.EinheitId).OrderByDescending(e => e.Vorgang.Zeitpunkt).ThenByDescending(e => e.Id).FirstOrDefault();
            var aushilfen = einladungen[id].Where(e => e.PersonId is not null && postenDerGruppe.Contains(e.BesetzungspostenId!.Value)).OrderByDescending(e => e.Vorgang.Zeitpunkt).DistinctBy(e => e.PersonId).ToList();
            var mitglieder = await Einladungsziele.EingeladeneAsync(db, Heute, z, abbruch);
            aushilfen.RemoveAll(a => mitglieder.Contains(a.PersonId!.Value));   // inzwischen selbst in der Gruppe
            ergebnis[z.Schluesseltext] = new(gruppe, aushilfen, mitglieder.Concat(aushilfen.Select(a => a.PersonId!.Value)).ToList(), aushilfen.ToDictionary(a => a.PersonId!.Value, a => a.BesetzungspostenId!.Value),
                antworten[id].ToDictionary(r => r.PersonId), einladungen[id].SelectMany(e => benachrichtigt[e.Id]).ToHashSet(), z.Auffuehrung || pflicht(z.EinheitId, z.Datum));
        }

        return ergebnis;
    }

    private async Task<HashSet<Guid>> BenachrichtigteAsync(Einladungsziel z, CancellationToken abbruch) =>
        (await db.Q<Zugangslink>().Where(l => l.EinladungId != null && db.Q<Einladung>().Any(e => e.Id == l.EinladungId && ((z.GruppenterminId != null && e.GruppenterminId == z.GruppenterminId) || (z.ProgrammpunktId != null && e.ProgrammpunktId == z.ProgrammpunktId))))
            .Select(l => l.FuerPersonId!.Value).Distinct().ToListAsync(abbruch)).ToHashSet();

    /// <summary>Je Stück oder Szene alle gebrauchten Posten; ohne Probenplan und Programmfolge alle Posten der Gruppe (FA-719).</summary>
    private async Task<IReadOnlyList<Stueckpruefung>> PruefenAsync(Einladungsziel z, Zusagestaende s, CancellationToken abbruch)
    {
        var alle = await db.Q<Besetzungsposten>().AsNoTracking().Where(p => p.EinheitId == z.EinheitId && p.BeendetDurchId == null).ToDictionaryAsync(p => p.Id, abbruch);
        if (alle.Count == 0)
        {
            return [];
        }

        var stuecke = await StueckeAsync(z, abbruch);
        var lage = await Besetzungslage.LadenAsync(db, alle.Keys.ToList(), abbruch);
        var abschnitte = stuecke.Select(x => x.Abschnitt).OfType<Guid>().ToList();
        var bedarf = (await db.Q<Abschnittsposten>().AsNoTracking().Where(a => abschnitte.Contains(a.ProbenabschnittId) && a.BeendetDurchId == null && a.Mindestzahl != null).ToListAsync(abbruch))
            .ToDictionary(a => (a.ProbenabschnittId, a.BesetzungspostenId));
        // Wer einspringen kann, ist nicht immer eingeladen; gefragt ist, wer zur Gruppe gehört und nicht abgesagt hat
        var mitglieder = (await db.Gueltig<Mitgliedschaft>(z.Datum).Where(m => m.EinheitId == z.EinheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(abbruch)).ToHashSet();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, mitglieder, abbruch);
        return stuecke.Select(x =>
        {
            var posten = (x.Posten.Count > 0 ? x.Posten : alle.Keys).Where(alle.ContainsKey).ToHashSet();
            var fest = lage.Fest(x.Abschnitt, posten).Where(b => mitglieder.Contains(b.PersonId)).ToList();
            var moeglich = lage.Moeglich(x.Abschnitt, posten).Where(b => mitglieder.Contains(b.PersonId)).ToList();
            var personen = fest.Concat(moeglich).Select(b => b.PersonId).Distinct().OrderBy(p => namen.GetValueOrDefault(p, ""), StringComparer.CurrentCulture).Select(p => new Bedarfsperson(p, s.Kommt(p),
                    fest.Where(b => b.PersonId == p && b.Art == Besetzungsart.Erstbesetzung).Select(b => b.BesetzungspostenId).ToList(),
                    fest.Where(b => b.PersonId == p && b.Art == Besetzungsart.Zweitbesetzung).Select(b => b.BesetzungspostenId).ToList(), moeglich.Where(b => b.PersonId == p).Select(b => b.BesetzungspostenId).ToList()))
                .Concat(s.Aushilfen.Where(a => posten.Contains(a.Value)).Select(a => new Bedarfsperson(a.Key, s.Kommt(a.Key), [a.Value], [], []))).ToList();
            var stand = Bedarfsregeln.Pruefen(posten.OrderBy(p => alle[p].Name, StringComparer.CurrentCulture).Select(p => x.Abschnitt is { } a && bedarf.TryGetValue((a, p), out var eigen)
                ? new Bedarf(p, eigen.Mindestzahl!.Value, eigen.Wunschzahl) : new Bedarf(p, alle[p].Mindestzahl, alle[p].Wunschzahl)).ToList(), personen);
            return new Stueckpruefung(x.Abschnitt, x.Werk, x.Titel, stand.Select(b => new Postenpruefung(b.Bedarf.Posten, alle[b.Bedarf.Posten].Name, b,
                b.Vorschlaege.Select(p => new Einspringer(p, namen.GetValueOrDefault(p, "?"))).ToList())).ToList());
        }).ToList();
    }

    private async Task<List<(Guid? Abschnitt, Guid? Werk, string Titel, IReadOnlyCollection<Guid> Posten)>> StueckeAsync(Einladungsziel z, CancellationToken abbruch)
    {
        var stuecke = new List<(Guid?, Guid?, string, IReadOnlyCollection<Guid>)>();
        if (z.GruppenterminId is { } g)
        {
            var ids = await (from t in db.Q<Terminabschnitt>()
                             join a in db.Q<Probenabschnitt>() on t.ProbenabschnittId equals a.Id
                             where t.GruppenterminId == g && t.BeendetDurchId == null && a.BeendetDurchId == null
                             orderby a.Position
                             select a.Id).ToListAsync(abbruch);
            var titel = await Werkbesetzung.AbschnittstitelAsync(db, ids, abbruch);
            var posten = await Werkbesetzung.PostenJeAbschnittAsync(db, ids, abbruch);
            stuecke.AddRange(ids.Select(a => ((Guid?)a, (Guid?)null, titel[a], (IReadOnlyCollection<Guid>)posten[a].ToList())));
        }
        else if (z.ProgrammpunktId is { } p)
        {
            var werke = await (from f in db.Q<Programmfolge>()
                               join w in db.Q<Werk>() on f.WerkId equals w.Id
                               where f.ProgrammpunktId == p && f.BeendetDurchId == null && !f.Zugabe && (f.EinheitId == null || f.EinheitId == z.EinheitId)
                               orderby f.Position
                               select new { w.Id, w.Titel, f.EinheitId }).ToListAsync(abbruch);
            var posten = (await Werkbesetzung.PostenJeProgrammpunktAsync(db, [p], abbruch)).Where(x => x.EinheitId == z.EinheitId).ToLookup(x => x.WerkId, x => x.PostenId);
            var werkIds = werke.Select(w => w.Id).ToList();
            var abschnitte = (await db.Q<Probenabschnitt>().AsNoTracking().Where(a => a.EinheitId == z.EinheitId && a.WerkId != null && werkIds.Contains(a.WerkId.Value) && a.Titel == null && a.BeendetDurchId == null).ToListAsync(abbruch))
                .GroupBy(a => a.WerkId!.Value).ToDictionary(x => x.Key, x => (Guid?)x.First().Id);
            // Nennt die Zeile kein Ensemble, gehört das Werk nur dann zu dieser Gruppe, wenn sie es einstudiert hat
            stuecke.AddRange(werke.DistinctBy(w => w.Id).Where(w => w.EinheitId is not null || posten[w.Id].Any() || abschnitte.ContainsKey(w.Id))
                .Select(w => (abschnitte.GetValueOrDefault(w.Id), (Guid?)w.Id, w.Titel, (IReadOnlyCollection<Guid>)posten[w.Id].Distinct().ToList())));
        }

        return stuecke.Count > 0 ? stuecke : [(null, null, "Ganze Gruppe", [])];
    }

    // ---------- Gemeinsames ----------

    /// <summary>Proben und Aufführungen der Gruppe, die noch kommen und stattfinden.</summary>
    private async Task<List<Einladungsziel>> KommendeAsync(Guid einheitId, CancellationToken abbruch)
    {
        var bis = Heute.AddDays(Vorschautage);
        var plan = (await Terminplanlader.LadenAsync(db, Heute, Heute, abbruch)).Vorkommen(Heute, bis, new HashSet<Guid> { einheitId }).Where(v => v.Ausfall is null).ToList();
        return (await Einladungsziele.ProbenAsync(db, Heute, plan, abbruch)).Concat(await Einladungsziele.AuffuehrungenAsync(db, Heute, await PunkteAsync(einheitId, bis, abbruch), abbruch))
            .Where(z => Einladbar(z).Erlaubt).OrderBy(z => z.BeginntAm).ToList();
    }

    /// <summary>Konzerte und Vorstellungen, an denen die Gruppe beteiligt ist: selbst ausgerichtet, von der Einheit darüber, in der Programmfolge genannt oder schon eingeladen.</summary>
    private async Task<List<(Guid, Guid)>> PunkteAsync(Guid einheitId, DateOnly bis, CancellationToken abbruch)
    {
        var eltern = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch);
        var ueber = new HashSet<Guid>();
        for (Guid? e = einheitId; e is { } id && ueber.Add(id); e = eltern.GetValueOrDefault(id))
        {
        }

        return (await (from p in db.Q<Programmpunkt>()
                       join v in db.Q<Veranstaltung>() on p.VeranstaltungId equals v.Id
                       where Einladungsziele.Auffuehrungsarten.Contains(p.Art) && p.BeendetDurchId == null && v.BeendetDurchId == null && v.Datum >= Heute && v.Datum <= bis
                             && (ueber.Contains(v.EinheitId) || db.Q<Programmfolge>().Any(f => f.ProgrammpunktId == p.Id && f.EinheitId == einheitId && f.BeendetDurchId == null)
                                 || db.Q<Einladung>().Any(e => e.ProgrammpunktId == p.Id && e.EinheitId == einheitId))
                       select p.Id).ToListAsync(abbruch)).ConvertAll(p => (p, einheitId));
    }

    private async Task<Einladungsziel> ZielAsync(Guid einheitId, string? termin, CancellationToken abbruch)
    {
        if (termin is ['p', .. var rest] && Guid.TryParseExact(rest, "N", out var punkt))
        {
            return (await PunkteAsync(einheitId, DateOnly.MaxValue, abbruch)).Contains((punkt, einheitId)) || await db.Q<Einladung>().AnyAsync(e => e.ProgrammpunktId == punkt && e.EinheitId == einheitId, abbruch)
                ? (await Einladungsziele.AuffuehrungenAsync(db, Heute, [(punkt, einheitId)], abbruch))[0] : throw Terminplanlader.NichtGefunden();
        }

        var schluessel = Terminschluessel.Lesen(termin) ?? throw Terminplanlader.NichtGefunden();
        var v = await Terminplanlader.FindenAsync(db, Heute, schluessel, abbruch);
        return v.EinheitId == einheitId ? (await Einladungsziele.ProbenAsync(db, Heute, [v], abbruch))[0] : throw Terminplanlader.NichtGefunden();
    }

    private Freigabe Einladbar(Einladungsziel z) => z.Ausfall is not null ? Freigabe.Nein("FAELLT_AUS", "Der Termin fällt aus.")
        : Jetzt >= z.BeginntAm ? Freigabe.Nein("BEGONNEN", "Der Termin hat schon begonnen.") : Freigabe.Ja;

    private static string Bekommen(int anzahl) => anzahl == 1 ? "1 Person bekommt Post." : $"{anzahl} Personen bekommen Post.";

    private async Task<string> NichtErreichbarAsync(IReadOnlySet<Guid> personen, CancellationToken abbruch) => personen.Count == 0 ? string.Empty
        : $" Nicht erreichbar, bitte selbst ansprechen: {string.Join(", ", (await Versammlungsrechte.NamenAsync(db, Heute, personen, abbruch)).Values.Order(StringComparer.CurrentCulture))}.";

    private async Task<string> LeitenAsync(Guid einheitId, CancellationToken abbruch)
    {
        _ = ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        (await Terminplanlader.DarfLeitenAsync(turniere, einheitId, abbruch)).Sicherstellen();
        return await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == einheitId && e.Art != Einheitsart.Verein).Select(e => e.Name).FirstOrDefaultAsync(abbruch)
               ?? throw new FachlicherFehler("GRUPPE_UNBEKANNT", "Diese Gruppe gibt es nicht.");
    }

    private Task<Gruppeneinstellung?> EinstellungAsync(Guid einheitId, CancellationToken abbruch) => db.Gueltig<Gruppeneinstellung>(Heute).AsNoTracking().FirstOrDefaultAsync(g => g.EinheitId == einheitId, abbruch);

    private async Task<Profilvorlage> BegriffeAsync(CancellationToken abbruch) => (await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Vorlage;

    private async Task<IReadOnlyList<(Guid Id, string Name)>> PostenAsync(Guid einheitId, CancellationToken abbruch) =>
        (await db.Q<Besetzungsposten>().Where(p => p.EinheitId == einheitId && p.BeendetDurchId == null).Select(p => new { p.Id, p.Name }).ToListAsync(abbruch))
        .Select(p => (p.Id, p.Name)).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();

    private static FachlicherFehler Unbekannt() => new("EINTRAG_UNBEKANNT", "Diesen Eintrag gibt es nicht mehr. Bitte die Seite neu laden.");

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
