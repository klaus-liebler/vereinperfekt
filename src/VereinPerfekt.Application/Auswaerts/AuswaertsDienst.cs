using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Auswaerts;

public sealed record AuswaertsZeile(Guid Id, string Name, string Veranstalter, DateOnly Datum, string Mannschaft, bool Leitend, int Zusagen, int OffenBeiMir);

/// <summary>Ein Kind bzw. eine Person der Mannschaft mit Rückmeldung und Kaderstatus.</summary>
public sealed record Teilnehmerzeile(Guid PersonId, string Name, DateOnly? Geburtsdatum, Antwort? Antwort, string? Bemerkung, string? Von,
    DateTimeOffset? Zeitpunkt, bool ImKader, Kaderrolle Rolle, bool Angepasst, bool DarfAntworten, bool Mitglied, int? Rueckennummer = null, string? Position = null);

public sealed record AngebotAnsicht(Guid Id, string Fahrer, Fahrtrichtung Richtung, int Plaetze, int FreiePlaetze, int Kindersitze, bool Rollstuhlplatz,
    string? Abfahrt, IReadOnlyList<string> Mitfahrende, bool Eigenes, bool DarfZuordnen);

public sealed record GesuchAnsicht(Guid Id, Guid PersonId, string Person, Fahrtrichtung Richtung, int Plaetze, bool Kindersitz, bool Rollstuhl, Guid? AngebotId,
    string? Fahrer, bool Eigenes);

public sealed record AuswaertsAnsicht(Guid Id, string Name, string Veranstalter, string Ort, DateOnly Datum, TimeOnly? Beginn, string? Treffpunkt,
    DateTimeOffset? RueckmeldungBis, string? Hinweis, string? Meldeweg, string Mannschaft, DateTimeOffset? WeitergeleitetAm, bool Leitend,
    Freigabe RueckmeldungOffen, IReadOnlyList<Teilnehmerzeile> Teilnehmer, IReadOnlyList<AngebotAnsicht> Angebote, IReadOnlyList<GesuchAnsicht> Gesuche,
    IReadOnlyList<(Guid GesuchId, Guid AngebotId)> Vorschlag)
{
    public int Zusagen => Teilnehmer.Count(t => t.Antwort == Antwort.Zusage);

    public int Absagen => Teilnehmer.Count(t => t.Antwort == Antwort.Absage);

    public int Offen => Teilnehmer.Count(t => t.Mitglied && t.Antwort is null);

    public IEnumerable<Teilnehmerzeile> Kader => Teilnehmer.Where(t => t.ImKader);
}

public sealed record AuswaertsEntwurf(Guid EinheitId, string Name, string Veranstalter, string Ort, DateOnly Datum, TimeOnly? Beginn, string? Treffpunkt,
    DateTimeOffset? RueckmeldungBis, string? Hinweis, string? Meldeweg);

/// <summary>Teilnahme an einem fremden Turnier mit ihrer Veranstaltung und dem Namen des einladenden Vereins.</summary>
internal sealed record Einladung(Auswaertsteilnahme Teilnahme, Veranstaltung Veranstaltung, string Veranstalter)
{
    public Guid Id => Teilnahme.Id;

    public Guid EinheitId => Veranstaltung.EinheitId;

    public string Name => Veranstaltung.Name;

    public DateOnly Datum => Veranstaltung.Datum;
}

/// <summary>
/// Auswärtsturniere und Fahrgemeinschaften (Modul 10): Die Übungsleitung stellt die Einladung eines anderen Vereins ein und leitet sie an die
/// Eltern weiter (UC-1001); Eltern mit Befugnis „An- und Abmeldung“, Begleitpersonen und volljährige Spieler sagen zu oder ab. Eltern bieten
/// Mitfahrgelegenheiten an oder suchen welche (UC-1003, nie überbucht, FA-1002). Die Übungsleitung passt den Kader an und exportiert ihn im
/// Format, das der einladende Verein braucht (UC-1002).
/// </summary>
public sealed class AuswaertsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, Postausgang postausgang)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---------- Rechte ----------

    public Task<IReadOnlyList<Einheitsangaben>> MannschaftenZumLeitenAsync(CancellationToken abbruch = default) => turniere.EinheitenZumLeitenAsync(abbruch);

    public async Task<Freigabe> DarfLeitenAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        return await turniere.DarfEinheitLeitenAsync(a.EinheitId, abbruch);
    }

    /// <summary>Für wen darf die angemeldete Person antworten? Sich selbst (volljährig), Kinder mit Befugnis „An- und Abmeldung“, begleitete Personen.</summary>
    private Task<HashSet<Guid>> VertreteneAsync(CancellationToken abbruch) => VertreteneAsync(Angemeldet(), abbruch);

    internal async Task<HashSet<Guid>> VertreteneAsync(Guid ich, CancellationToken abbruch)
    {
        var ergebnis = new HashSet<Guid>();
        if (await db.Gueltig<Personenkern>(Heute).AnyAsync(k => k.PersonId == ich, abbruch)
            && Lebensalter.Volljaehrig((await db.Gueltig<Personenkern>(Heute).FirstAsync(k => k.PersonId == ich, abbruch)).Geburtsdatum, Heute))
        {
            ergebnis.Add(ich);
        }

        var beziehungen = await db.Q<Sorgebeziehung>().Where(s => s.PersonId == ich).ToListAsync(abbruch);
        var ids = beziehungen.Select(b => b.Id).ToList();
        var versionen = await db.Gueltig<Sorgebeziehungsversion>(Heute).Where(v => ids.Contains(v.SorgebeziehungId)).ToDictionaryAsync(v => v.SorgebeziehungId, abbruch);
        var abweichungen = await db.Gueltig<Befugnisabweichung>(Heute).Where(x => ids.Contains(x.SorgebeziehungId)).ToListAsync(abbruch);
        var kinder = beziehungen.Select(b => b.KindId).ToList();
        var kerne = await db.Gueltig<Personenkern>(Heute).Where(k => kinder.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, abbruch);
        var sperren = await db.Gueltig<Sperre>(Heute).Where(s => s.GesperrtePersonId == ich).Select(s => s.KindId).ToListAsync(abbruch);
        foreach (var b in beziehungen.Where(b => versionen.ContainsKey(b.Id)))
        {
            var volljaehrig = kerne.TryGetValue(b.KindId, out var k) && Lebensalter.Volljaehrig(k.Geburtsdatum, Heute);
            var befugnisse = Befugnisregel.Wirksam(versionen[b.Id].Art,
                abweichungen.Where(x => x.SorgebeziehungId == b.Id).ToDictionary(x => x.Befugnis, x => x.Erteilt), volljaehrig, sperren.Contains(b.KindId));
            if (befugnisse.Contains(Befugnis.Abmeldung))
            {
                ergebnis.Add(b.KindId);
            }
        }

        // Begleitperson „meldet mit an“ (FA-604)
        foreach (var kind in await db.Gueltig<Bezugsperson>(Heute).Where(x => x.PersonId == ich && x.Funktion == Bezugsfunktion.Begleitperson).Select(x => x.KindId)
                     .ToListAsync(abbruch))
        {
            ergebnis.Add(kind);
        }

        return ergebnis;
    }

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private async Task<List<Guid>> MannschaftAsync(Guid einheitId, CancellationToken abbruch) =>
        await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.EinheitId == einheitId && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(abbruch);

    // ---------- Lesen ----------

    /// <summary>Einladungen der eigenen Mannschaften (Leitung) und der Mannschaften der eigenen Kinder, ab einer Woche zurück.</summary>
    public async Task<IReadOnlyList<AuswaertsZeile>> ListeAsync(CancellationToken abbruch = default)
    {
        Angemeldet();
        var vertreten = await VertreteneAsync(abbruch);
        var ab = Heute.AddDays(-7);
        var ids = await (from t in db.Q<Auswaertsteilnahme>() join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id
                         where v.Datum >= ab orderby v.Datum select t.Id).ToListAsync(abbruch);
        var namen = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var zeilen = new List<AuswaertsZeile>();
        foreach (var id in ids)
        {
            var a = await LadenAsync(id, abbruch);
            var leitend = (await turniere.DarfEinheitLeitenAsync(a.EinheitId, abbruch)).Erlaubt;
            var meine = (await MannschaftAsync(a.EinheitId, abbruch)).Where(vertreten.Contains).ToList();
            if (!leitend && meine.Count == 0)
            {
                continue;
            }

            var antworten = await LetzteAntwortenAsync(a.Id, abbruch);
            zeilen.Add(new AuswaertsZeile(a.Id, a.Name, a.Veranstalter, a.Datum, namen.GetValueOrDefault(a.EinheitId, "?"), leitend,
                antworten.Values.Count(r => r.Antwort == Antwort.Zusage), meine.Count(k => !antworten.ContainsKey(k))));
        }

        return zeilen;
    }

    public async Task<AuswaertsAnsicht> AnsichtAsync(Guid id, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var a = await LadenAsync(id, abbruch);
        var leitend = (await turniere.DarfEinheitLeitenAsync(a.EinheitId, abbruch)).Erlaubt;
        var vertreten = await VertreteneAsync(abbruch);
        var mannschaft = await MannschaftAsync(a.EinheitId, abbruch);
        if (!leitend && !mannschaft.Any(vertreten.Contains))
        {
            throw new FachlicherFehler("FREMD", "Diese Einladung sehen die Übungsleitung und die Familien der eingeladenen Mannschaft.");
        }

        var antworten = await LetzteAntwortenAsync(id, abbruch);
        var anpassungen = await db.Q<Kadereintrag>().AsNoTracking().Where(k => k.AuswaertsteilnahmeId == id && k.PersonId != null)
            .ToDictionaryAsync(k => k.PersonId!.Value, abbruch);
        var personen = mannschaft.Concat(anpassungen.Keys).Distinct().ToList();
        var sichtbar = leitend ? personen : personen.Where(vertreten.Contains).ToList();
        var offen = RueckmeldungOffen(a);

        var veranstaltung = a.Veranstaltung.Id;
        var angebote = await db.Q<Fahrangebot>().AsNoTracking().Include(x => x.AngelegtDurch)
            .Where(x => x.VeranstaltungId == veranstaltung && x.BeendetDurchId == null).OrderBy(x => x.AngelegtDurch.Zeitpunkt).ToListAsync(abbruch);
        var gesuche = await db.Q<Mitfahrgesuch>().AsNoTracking().Include(x => x.AngelegtDurch)
            .Where(x => x.VeranstaltungId == veranstaltung && x.BeendetDurchId == null).OrderBy(x => x.AngelegtDurch.Zeitpunkt).ToListAsync(abbruch);
        var gesuchIds = gesuche.Select(g => g.Id).ToList();
        var fahrten = await db.Q<Mitfahrt>().AsNoTracking().Where(m => gesuchIds.Contains(m.MitfahrgesuchId) && m.BeendetDurchId == null)
            .ToDictionaryAsync(m => m.MitfahrgesuchId, abbruch);

        var beteiligte = sichtbar.Concat(angebote.Select(x => x.FahrendePersonId)).Concat(gesuche.Select(g => g.MitfahrendePersonId))
            .Concat(antworten.Values.Select(r => r.Vorgang.HandelndePersonId).OfType<Guid>()).Distinct().ToList();
        var namen = await NamenAsync(beteiligte, abbruch);
        var kerne = await db.Gueltig<Personenkern>(Heute).Where(k => beteiligte.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, k => k.Geburtsdatum, abbruch);

        var teilnehmer = sichtbar.Select(p =>
            {
                antworten.TryGetValue(p, out var r);
                anpassungen.TryGetValue(p, out var k);
                var imKader = k?.Aufgestellt ?? r?.Antwort == Antwort.Zusage;
                return new Teilnehmerzeile(p, namen.GetValueOrDefault(p, "?"), kerne.TryGetValue(p, out var g) ? g : null, r?.Antwort, r?.Bemerkung,
                    r?.Vorgang.HandelndePersonId is { } h ? namen.GetValueOrDefault(h) : null, r?.Vorgang.Zeitpunkt, imKader, k?.Rolle ?? Kaderrolle.Spieler, k is not null,
                    leitend || (offen.Erlaubt && vertreten.Contains(p)), mannschaft.Contains(p), leitend ? k?.Rueckennummer : null, leitend ? k?.Position : null);
            })
            .OrderBy(t => !t.Mitglied).ThenBy(t => t.Name, StringComparer.CurrentCulture).ToList();

        var zugeordnet = angebote.ToDictionary(x => x.Id, x => gesuche.Where(g => fahrten.TryGetValue(g.Id, out var m) && m.FahrangebotId == x.Id).ToList());
        var angebotAnsichten = angebote.Select(x =>
        {
            var frei = Mitfahrboerse.Frei(x, zugeordnet[x.Id]);
            return new AngebotAnsicht(x.Id, namen.GetValueOrDefault(x.FahrendePersonId, "?"), x.Richtung, x.Plaetze, frei.Plaetze, x.Kindersitze, x.Rollstuhlplatz,
                x.Abfahrt, zugeordnet[x.Id].Select(g => namen.GetValueOrDefault(g.MitfahrendePersonId, "?") + (g.Plaetze > 1 ? $" (+{g.Plaetze - 1})" : "")).ToList(),
                x.FahrendePersonId == ich, leitend || x.FahrendePersonId == ich);
        }).ToList();
        var gesuchAnsichten = gesuche.Select(g =>
        {
            var angebot = fahrten.TryGetValue(g.Id, out var m) ? angebote.First(x => x.Id == m.FahrangebotId) : null;
            return new GesuchAnsicht(g.Id, g.MitfahrendePersonId, namen.GetValueOrDefault(g.MitfahrendePersonId, "?"), g.Richtung, g.Plaetze, g.Kindersitz, g.Rollstuhl,
                angebot?.Id, angebot is null ? null : namen.GetValueOrDefault(angebot.FahrendePersonId),
                vertreten.Contains(g.MitfahrendePersonId) || g.AngelegtDurch.HandelndePersonId == ich);
        }).ToList();
        var vorschlag = Mitfahrboerse.Vorschlag(angebote, gesuche.Where(g => !fahrten.ContainsKey(g.Id)).ToList(), zugeordnet);

        var t = a.Teilnahme;
        var weitergeleitet = t.WeitergeleitetDurchId is { } w ? await db.Q<Vorgang>().Where(x => x.Id == w).Select(x => (DateTimeOffset?)x.Zeitpunkt).FirstAsync(abbruch) : null;
        return new AuswaertsAnsicht(a.Id, a.Name, a.Veranstalter, a.Veranstaltung.Ort, a.Datum, a.Veranstaltung.Beginn, t.Treffpunkt, t.RueckmeldungBis, t.Hinweis,
            leitend ? t.Meldeweg : null, (await db.Gueltig<Einheitsangaben>(Heute).FirstOrDefaultAsync(e => e.EinheitId == a.EinheitId, abbruch))?.Name ?? "?",
            weitergeleitet, leitend, offen, teilnehmer, angebotAnsichten, gesuchAnsichten, vorschlag);
    }

    /// <summary>Kandidaten für den Kader außerhalb der Mannschaft: Übungsleitung der Mannschaft und Begleitpersonen ihrer Kinder.</summary>
    public async Task<IReadOnlyList<(Guid PersonId, string Name, Kaderrolle Rolle)>> KaderkandidatenAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        (await turniere.DarfEinheitLeitenAsync(a.EinheitId, abbruch)).Sicherstellen();
        var mannschaft = await MannschaftAsync(a.EinheitId, abbruch);
        var trainer = await db.Gueltig<Funktion>(Heute).Where(f => f.EinheitId == a.EinheitId && f.Rolle == Rolle.Uebungsleitung).Select(f => f.PersonId).ToListAsync(abbruch);
        var begleitung = await db.Gueltig<Bezugsperson>(Heute).Where(b => mannschaft.Contains(b.KindId) && b.Funktion == Bezugsfunktion.Begleitperson)
            .Select(b => b.PersonId).ToListAsync(abbruch);
        var namen = await NamenAsync(trainer.Concat(begleitung).ToList(), abbruch);
        return trainer.Distinct().Select(p => (p, namen.GetValueOrDefault(p, "?"), Kaderrolle.Betreuer))
            .Concat(begleitung.Distinct().Except(trainer).Select(p => (p, namen.GetValueOrDefault(p, "?"), Kaderrolle.Begleitperson)))
            .Where(x => !mannschaft.Contains(x.Item1)).ToList();
    }

    // ---------- Übungsleitung ----------

    public async Task<Ergebnis<Guid>> AnlegenAsync(AuswaertsEntwurf e, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        (await turniere.DarfEinheitLeitenAsync(e.EinheitId, abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Veranstalter) || string.IsNullOrWhiteSpace(e.Ort))
        {
            throw new FachlicherFehler("ANGABEN_FEHLEN", "Bitte Turnier, einladenden Verein und Ort angeben.");
        }

        if (e.Datum < Heute)
        {
            throw new FachlicherFehler("VERGANGEN", "Das Turnier liegt in der Vergangenheit.");
        }

        if (e.RueckmeldungBis is { } bis && bis > new DateTimeOffset(e.Datum.ToDateTime(new TimeOnly(23, 59)), TimeSpan.Zero))
        {
            throw new FachlicherFehler("FRIST", "Die Rückmeldefrist muss vor dem Turnier liegen.");
        }

        var vorgang = db.NeuerVorgang("Einladung zu Auswärtsturnier angelegt", ausfuehrung, zeit);
        var veranstalter = await Verein.OrganisationsDienst.FindenOderAnlegenAsync(db, e.Veranstalter, vorgang, abbruch);
        var v = new Veranstaltung { EinheitId = e.EinheitId, OrganisationId = veranstalter.Id, Name = e.Name.Trim(), Ort = e.Ort.Trim(), Datum = e.Datum, Beginn = e.Beginn };
        v.AngelegtVon(vorgang);
        var a = new Auswaertsteilnahme
        {
            VeranstaltungId = v.Id, Treffpunkt = Leer(e.Treffpunkt), RueckmeldungBis = e.RueckmeldungBis, Hinweis = Leer(e.Hinweis), Meldeweg = Leer(e.Meldeweg),
        };
        a.AngelegtVon(vorgang);
        db.AddRange(v, a);
        await db.SaveChangesAsync(abbruch);
        return new(a.Id, NaechsteSchritte.Mit("Einladung angelegt. Jetzt an die Eltern weiterleiten.", new Folgeschritt("Einladung öffnen", $"auswaerts/{a.Id}", true)));
    }

    /// <summary>
    /// Leitet die Einladung per Postausgang weiter: an Eltern mit Befugnis „Zustellung“ bzw. volljährige Spieler selbst; je Person eine Nachricht,
    /// auch bei Geschwistern. Wer niemanden erreicht, steht in der Meldung (die Übungsleitung trägt die Antwort dann selbst ein).
    /// </summary>
    public async Task<NaechsteSchritte> WeiterleitenAsync(Guid id, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        (await turniere.DarfEinheitLeitenAsync(a.EinheitId, abbruch)).Sicherstellen();
        var mannschaft = await MannschaftAsync(a.EinheitId, abbruch);
        var kerne = await db.Gueltig<Personenkern>(Heute).Where(k => mannschaft.Contains(k.PersonId)).ToDictionaryAsync(k => k.PersonId, abbruch);
        var empfaenger = new Dictionary<Guid, List<Guid>>();
        foreach (var kind in mannschaft)
        {
            var volljaehrig = kerne.TryGetValue(kind, out var k) && Lebensalter.Volljaehrig(k.Geburtsdatum, Heute);
            var liste = volljaehrig ? [kind] : await ZustellberechtigteAsync(kind, abbruch);
            foreach (var p in liste)
            {
                (empfaenger.TryGetValue(p, out var l) ? l : empfaenger[p] = []).Add(kind);
            }
        }

        var alle = empfaenger.Keys.Concat(mannschaft).Distinct().ToList();
        var namen = await NamenAsync(alle, abbruch);
        var mails = (await db.Gueltig<Kontaktweg>(Heute).Where(k => alle.Contains(k.PersonId) && k.Art == Kontaktart.Mail).ToListAsync(abbruch))
            .GroupBy(k => k.PersonId).ToDictionary(g => g.Key, g => g.OrderBy(k => k.Verwendung != Kontaktverwendung.Zustellung).ThenBy(k => k.Reihenfolge).First().Wert);
        var vorgang = db.NeuerVorgang("Einladung Auswärtsturnier weitergeleitet", ausfuehrung, zeit);
        var (ort, beginn, t) = (a.Veranstaltung.Ort, a.Veranstaltung.Beginn, a.Teilnahme);
        var mitGeraet = await postausgang.PushEinstellenAsync(vorgang, empfaenger.Keys, "Neue Einladung", $"{a.Name} am {a.Datum:dd.MM.}: bitte zu- oder absagen.",
            $"auswaerts/{a.Id}", "Auswärtsturnier", abbruch);
        var erreicht = empfaenger.Where(e => mitGeraet.Contains(e.Key)).SelectMany(e => e.Value).ToHashSet();
        var gesendet = 0;
        foreach (var (person, kinder) in empfaenger)
        {
            if (!mails.TryGetValue(person, out var mail))
            {
                continue;
            }

            var fuer = string.Join(" und ", kinder.Select(k => namen.GetValueOrDefault(k, "?").Split(' ')[0]));
            var frage = kinder.SequenceEqual([person]) ? "Kommst du mit?" : $"Kommt {fuer} mit?";
            var text = $"Hallo {namen.GetValueOrDefault(person, "").Split(' ')[0]},\n\n{a.Veranstalter} lädt unsere Mannschaft zum „{a.Name}“ ein: " +
                       $"{a.Datum:dd.MM.yyyy}{(beginn is { } b ? $" ab {b:HH:mm} Uhr" : "")} in {ort}." +
                       (t.Treffpunkt is { } treff ? $"\nTreffpunkt: {treff}." : "") + (t.Hinweis is { } h ? $"\n\n{h}" : "") +
                       $"\n\n{frage} Bitte {(t.RueckmeldungBis is { } r ? $"bis {Vereinszeit.Lokal(r):dd.MM. HH:mm} Uhr " : "")}zu- oder absagen und gern eine " +
                       $"Mitfahrgelegenheit anbieten oder suchen: VereinPerfekt → Auswärtsturniere (auswaerts/{a.Id}).";
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, $"Einladung: {a.Name} am {a.Datum:dd.MM.}", text, "Auswärtsturnier");
            gesendet++;
            erreicht.UnionWith(kinder);
        }

        (t.WeitergeleitetDurch, t.WeitergeleitetDurchId) = (vorgang, vorgang.Id);
        await db.SaveChangesAsync(abbruch);
        var ohne = mannschaft.Where(k => !erreicht.Contains(k)).Select(k => namen.GetValueOrDefault(k, "?")).Order(StringComparer.CurrentCulture).ToList();
        return NaechsteSchritte.Mit($"{gesendet} Mail(s) im Postausgang{(mitGeraet.Count > 0 ? $", dazu Mitteilungen aufs Handy für {mitGeraet.Count} Person(en)" : "")}." +
            (ohne.Count > 0 ? $" Nicht erreichbar (keine Eltern mit Mailadresse oder angemeldetem Handy): {string.Join(", ", ohne)}. Deren Antwort bitte selbst eintragen." : ""),
            new Folgeschritt("Postausgang ansehen", "postausgang"));
    }

    /// <summary>Kader anpassen (UC-1002): aufnehmen oder herausnehmen, Rolle, bei Bedarf Rückennummer und Position (Klaus 19.12.2026).</summary>
    public async Task<NaechsteSchritte> KaderSetzenAsync(Guid id, Guid personId, bool imKader, Kaderrolle rolle, int? rueckennummer = null, string? position = null,
        CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        (await turniere.DarfEinheitLeitenAsync(a.EinheitId, abbruch)).Sicherstellen();
        if (rueckennummer is < 0 or > 999)
        {
            throw new FachlicherFehler("RUECKENNUMMER", "Die Rückennummer liegt zwischen 0 und 999.");
        }

        var vorgang = db.NeuerVorgang("Kader angepasst", ausfuehrung, zeit);
        var k = await db.Q<Kadereintrag>().FirstOrDefaultAsync(x => x.AuswaertsteilnahmeId == id && x.PersonId == personId, abbruch);
        if (k is null)
        {
            k = new Kadereintrag { AuswaertsteilnahmeId = id, PersonId = personId };
            k.AngelegtVon(vorgang);
            db.Add(k);
        }
        else
        {
            k.GeaendertVon(vorgang);
        }

        (k.Aufgestellt, k.Rolle, k.Rueckennummer, k.Position) = (imKader, rolle, rueckennummer, Leer(position));

        await db.SaveChangesAsync(abbruch);
        var name = (await NamenAsync([personId], abbruch)).GetValueOrDefault(personId, "?");
        return NaechsteSchritte.Mit(imKader ? $"{name} ist im Kader ({Anzeige.Text(rolle)})." : $"{name} ist nicht im Kader.");
    }

    /// <summary>Anpassung zurücknehmen: dann gilt wieder die Rückmeldung.</summary>
    public async Task<NaechsteSchritte> KaderZuruecksetzenAsync(Guid id, Guid personId, CancellationToken abbruch = default)
    {
        var a = await LadenAsync(id, abbruch);
        (await turniere.DarfEinheitLeitenAsync(a.EinheitId, abbruch)).Sicherstellen();
        db.RemoveRange(await db.Q<Kadereintrag>().Where(x => x.AuswaertsteilnahmeId == id && x.PersonId == personId).ToListAsync(abbruch));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Es gilt wieder die Rückmeldung.");
    }

    /// <summary>Kader im gewünschten Format für die Meldung beim einladenden Verein (ohne Kontaktdaten und Bemerkungen).</summary>
    public async Task<string> ExportAsync(Guid id, Kaderformat format, bool geburtsdatum, CancellationToken abbruch = default)
    {
        var ansicht = await AnsichtAsync(id, abbruch);
        if (!ansicht.Leitend)
        {
            throw new FachlicherFehler("KEINE_LEITUNG", "Den Kader exportiert die Übungsleitung.");
        }

        var ids = ansicht.Kader.Select(t => t.PersonId).ToList();
        var namen = await db.Gueltig<Personenname>(Heute).Where(n => ids.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, abbruch);
        var zeilen = ansicht.Kader.Select(t => new Kaderzeile(namen.TryGetValue(t.PersonId, out var n) ? n.Rufname ?? n.Vorname : t.Name,
            namen.TryGetValue(t.PersonId, out var n2) ? n2.Nachname : string.Empty, t.Rolle == Kaderrolle.Spieler ? t.Geburtsdatum : null, t.Rolle, t.Rueckennummer, t.Position));
        return Kaderexport.Formatieren(zeilen, format, geburtsdatum, $"Meldung {ansicht.Mannschaft} zum „{ansicht.Name}“ am {ansicht.Datum:dd.MM.yyyy}");
    }

    // ---------- Eltern ----------

    public async Task<NaechsteSchritte> AntwortenAsync(Guid id, Guid kindId, Antwort antwort, string? bemerkung, CancellationToken abbruch = default)
    {
        Angemeldet();
        var a = await LadenAsync(id, abbruch);
        var leitend = (await turniere.DarfEinheitLeitenAsync(a.EinheitId, abbruch)).Erlaubt;
        if (!leitend)
        {
            if (!(await VertreteneAsync(abbruch)).Contains(kindId) || !(await MannschaftAsync(a.EinheitId, abbruch)).Contains(kindId))
            {
                throw new FachlicherFehler("KEINE_BEFUGNIS", "Zu- und Absagen können Eltern mit Befugnis „An- und Abmeldung“, Begleitpersonen und volljährige Spieler selbst.");
            }

            RueckmeldungOffen(a).Sicherstellen();
        }

        var vorgang = db.NeuerVorgang(antwort == Antwort.Zusage ? "Zusage Auswärtsturnier" : "Absage Auswärtsturnier", ausfuehrung, zeit);
        var rueckmeldung = new Auswaertsrueckmeldung { AuswaertsteilnahmeId = id, PersonId = kindId, Antwort = antwort, Bemerkung = Leer(bemerkung) };
        rueckmeldung.Durch(vorgang);
        db.Add(rueckmeldung);
        var gesuchGeloescht = false;
        if (antwort == Antwort.Absage)
        {
            // Wer absagt, braucht keine Mitfahrgelegenheit mehr
            var veranstaltung = a.Veranstaltung.Id;
            var gesuche = await db.Q<Mitfahrgesuch>().Where(g => g.VeranstaltungId == veranstaltung && g.MitfahrendePersonId == kindId && g.BeendetDurchId == null)
                .ToListAsync(abbruch);
            var gids = gesuche.Select(g => g.Id).ToList();
            foreach (var x in (await db.Q<Mitfahrt>().Where(m => gids.Contains(m.MitfahrgesuchId) && m.BeendetDurchId == null).ToListAsync(abbruch))
                     .Cast<BeendbarerArbeitsdatensatz>().Concat(gesuche))
            {
                x.BeendetVon(vorgang);
            }

            gesuchGeloescht = gesuche.Count > 0;
        }

        await db.SaveChangesAsync(abbruch);
        var name = (await NamenAsync([kindId], abbruch)).GetValueOrDefault(kindId, "?").Split(' ')[0];
        return antwort == Antwort.Zusage
            ? NaechsteSchritte.Mit($"Zusage für {name} gespeichert. Mitfahrgelegenheit anbieten oder suchen?", new Folgeschritt("Zur Mitfahrbörse", $"auswaerts/{id}#mitfahren", true))
            : NaechsteSchritte.Mit($"Absage für {name} gespeichert." + (gesuchGeloescht ? " Das Mitfahrgesuch ist damit auch zurückgezogen." : ""));
    }

    // ---------- Mitfahrbörse ----------

    public async Task<NaechsteSchritte> AnbietenAsync(Guid id, Fahrtrichtung richtung, int plaetze, int kindersitze, bool rollstuhlplatz, string? abfahrt,
        CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        await AnsichtAsync(id, abbruch); // prüft die Sichtbarkeit
        var einladung = await LadenAsync(id, abbruch);
        if (plaetze is < 1 or > 8 || kindersitze < 0 || kindersitze > plaetze)
        {
            throw new FachlicherFehler("PLAETZE", "Bitte 1 bis 8 freie Plätze angeben; Kindersitze höchstens so viele wie Plätze.");
        }

        var angebot = new Fahrangebot
        {
            VeranstaltungId = einladung.Veranstaltung.Id, FahrendePersonId = ich, Richtung = richtung, Plaetze = plaetze, Kindersitze = kindersitze,
            Rollstuhlplatz = rollstuhlplatz, Abfahrt = Leer(abfahrt),
        };
        angebot.AngelegtVon(db.NeuerVorgang("Mitfahrgelegenheit angeboten", ausfuehrung, zeit));
        db.Add(angebot);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"Danke! {plaetze} Platz/Plätze angeboten ({Anzeige.Text(richtung)}).");
    }

    public async Task<NaechsteSchritte> SuchenAsync(Guid id, Guid kindId, Fahrtrichtung richtung, int plaetze, bool kindersitz, bool rollstuhl,
        CancellationToken abbruch = default)
    {
        var ansicht = await AnsichtAsync(id, abbruch);
        if (!ansicht.Teilnehmer.Any(t => t.PersonId == kindId && t.DarfAntworten))
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Eine Mitfahrgelegenheit suchen Eltern, Begleitpersonen und volljährige Spieler.");
        }

        if (ansicht.Teilnehmer.First(t => t.PersonId == kindId).Antwort != Antwort.Zusage)
        {
            throw new FachlicherFehler("KEINE_ZUSAGE", "Bitte zuerst zusagen.");
        }

        if (plaetze is < 1 or > 4)
        {
            throw new FachlicherFehler("PLAETZE", "Bitte 1 bis 4 Plätze angeben (Kind plus Begleitperson).");
        }

        var gesuch = new Mitfahrgesuch
        {
            VeranstaltungId = (await LadenAsync(id, abbruch)).Veranstaltung.Id, MitfahrendePersonId = kindId, Richtung = richtung, Plaetze = plaetze,
            Kindersitz = kindersitz, Rollstuhl = rollstuhl,
        };
        gesuch.AngelegtVon(db.NeuerVorgang("Mitfahrgelegenheit gesucht", ausfuehrung, zeit));
        db.Add(gesuch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Gesucht. Sobald jemand mit passenden Plätzen bestätigt, steht es hier.");
    }

    /// <summary>Gesuch einem Angebot zuordnen: bestätigt die Fahrerin bzw. der Fahrer oder die Übungsleitung. Nie überbucht.</summary>
    public async Task<NaechsteSchritte> ZuordnenAsync(Guid gesuchId, Guid angebotId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var g = await db.Q<Mitfahrgesuch>().Include(x => x.AngelegtDurch).FirstOrDefaultAsync(x => x.Id == gesuchId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Gesuch gibt es nicht.");
        var a = await db.Q<Fahrangebot>().FirstOrDefaultAsync(x => x.Id == angebotId && x.VeranstaltungId == g.VeranstaltungId && x.BeendetDurchId == null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Angebot gibt es nicht.");
        var teilnahme = await TeilnahmeZurVeranstaltungAsync(g.VeranstaltungId, abbruch);
        if (a.FahrendePersonId != ich && !(await DarfLeitenAsync(teilnahme, abbruch)).Erlaubt)
        {
            throw new FachlicherFehler("NUR_FAHRER", "Mitfahrten bestätigt die Fahrerin bzw. der Fahrer oder die Übungsleitung.");
        }

        if (await db.Q<Mitfahrt>().AnyAsync(m => m.MitfahrgesuchId == gesuchId && m.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_ZUGEORDNET", "Für dieses Kind ist schon eine Mitfahrt bestätigt.");
        }

        var belegt = await (from m in db.Q<Mitfahrt>() join x in db.Q<Mitfahrgesuch>() on m.MitfahrgesuchId equals x.Id
                            where m.FahrangebotId == angebotId && m.BeendetDurchId == null select x).ToListAsync(abbruch);
        Mitfahrboerse.Passt(a, g, belegt).Sicherstellen();
        var fahrt = new Mitfahrt { FahrangebotId = angebotId, MitfahrgesuchId = gesuchId };
        fahrt.AngelegtVon(db.NeuerVorgang("Mitfahrt bestätigt", ausfuehrung, zeit));
        db.Add(fahrt);
        await MitfahrtMeldenAsync(teilnahme, [g.AngelegtDurch.HandelndePersonId], "Mitfahrt bestätigt", "Es gibt einen Platz für Ihr Gesuch.", abbruch);
        await db.SaveChangesAsync(abbruch);
        var namen = await NamenAsync([g.MitfahrendePersonId, a.FahrendePersonId], abbruch);
        return NaechsteSchritte.Mit($"{namen.GetValueOrDefault(g.MitfahrendePersonId, "?")} fährt bei {namen.GetValueOrDefault(a.FahrendePersonId, "?")} mit.");
    }

    /// <summary>Gesuch, Angebot oder Mitfahrt zurückziehen (jeweils eigene; die Übungsleitung darf alles).</summary>
    public async Task<NaechsteSchritte> ZurueckziehenAsync(Guid? angebotId, Guid? gesuchId, CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        if (angebotId is { } aid)
        {
            var a = await db.Q<Fahrangebot>().FirstAsync(x => x.Id == aid && x.BeendetDurchId == null, abbruch);
            var teilnahme = await TeilnahmeZurVeranstaltungAsync(a.VeranstaltungId, abbruch);
            if (a.FahrendePersonId != ich && !(await DarfLeitenAsync(teilnahme, abbruch)).Erlaubt)
            {
                throw new FachlicherFehler("FREMD", "Nur eigene Angebote zurückziehen.");
            }

            var vorgang = db.NeuerVorgang("Mitfahrgelegenheit zurückgezogen", ausfuehrung, zeit);
            var fahrten = await db.Q<Mitfahrt>().Where(m => m.FahrangebotId == aid && m.BeendetDurchId == null).ToListAsync(abbruch);
            var gesuche = fahrten.Select(m => m.MitfahrgesuchId).ToList();
            await MitfahrtMeldenAsync(teilnahme, await db.Q<Mitfahrgesuch>().Where(x => gesuche.Contains(x.Id)).Select(x => x.AngelegtDurch.HandelndePersonId).ToListAsync(abbruch),
                "Mitfahrt fällt aus", AndereMitfahrt, abbruch);
            foreach (var x in fahrten.Cast<BeendbarerArbeitsdatensatz>().Append(a))
            {
                x.BeendetVon(vorgang);
            }

            await db.SaveChangesAsync(abbruch);
            return NaechsteSchritte.Mit("Angebot zurückgezogen; zugeordnete Kinder suchen wieder.");
        }

        var g = await db.Q<Mitfahrgesuch>().Include(x => x.AngelegtDurch).FirstAsync(x => x.Id == gesuchId && x.BeendetDurchId == null, abbruch);
        var gesucht = g.AngelegtDurch.HandelndePersonId;
        var einladung = await TeilnahmeZurVeranstaltungAsync(g.VeranstaltungId, abbruch);
        var fahrt = await db.Q<Mitfahrt>().FirstOrDefaultAsync(m => m.MitfahrgesuchId == g.Id && m.BeendetDurchId == null, abbruch);
        var darf = gesucht == ich || (await VertreteneAsync(abbruch)).Contains(g.MitfahrendePersonId) || (await DarfLeitenAsync(einladung, abbruch)).Erlaubt
                   || (fahrt is not null && await db.Q<Fahrangebot>().AnyAsync(a => a.Id == fahrt.FahrangebotId && a.FahrendePersonId == ich, abbruch));
        if (!darf)
        {
            throw new FachlicherFehler("FREMD", "Nur eigene Gesuche zurückziehen.");
        }

        if (fahrt is not null && gesucht != ich && !(await VertreteneAsync(abbruch)).Contains(g.MitfahrendePersonId))
        {
            // Fahrer oder Leitung löst nur die Zuordnung, das Gesuch bleibt
            fahrt.BeendetVon(db.NeuerVorgang("Mitfahrt gelöst", ausfuehrung, zeit));
            await MitfahrtMeldenAsync(einladung, [gesucht], "Mitfahrt fällt aus", AndereMitfahrt, abbruch);
            await db.SaveChangesAsync(abbruch);
            return NaechsteSchritte.Mit("Mitfahrt gelöst; das Kind sucht wieder.");
        }

        var ende = db.NeuerVorgang("Mitfahrgesuch zurückgezogen", ausfuehrung, zeit);
        fahrt?.BeendetVon(ende);
        g.BeendetVon(ende);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit("Gesuch zurückgezogen.");
    }

    // ---------- Hilfen ----------

    private const string AndereMitfahrt = "Bitte eine andere Mitfahrgelegenheit suchen.";

    /// <summary>Mitteilung aufs Handy der Suchenden (ohne Speichern); wer selbst handelt, weiß es schon.</summary>
    private async Task MitfahrtMeldenAsync(Guid id, IEnumerable<Guid?> personen, string titel, string text, CancellationToken abbruch)
    {
        var an = personen.OfType<Guid>().Where(p => p != ausfuehrung.PersonId).Distinct().ToList();
        var a = await LadenAsync(id, abbruch);
        var vorgang = Vorgang.Neu(titel, zeit.GetUtcNow(), ausfuehrung.Kanal, ausfuehrung.PersonId);
        if ((await postausgang.PushEinstellenAsync(vorgang, an, titel, $"{a.Name} am {a.Datum:dd.MM.}: {text}", $"auswaerts/{id}#mitfahren", "Mitfahrt", abbruch)).Count > 0)
        {
            db.Add(vorgang);
        }
    }

    internal Freigabe RueckmeldungOffen(Einladung a) =>
        a.Teilnahme.RueckmeldungBis is { } bis && zeit.GetUtcNow() > bis
            ? Freigabe.Nein("FRIST_VORBEI", $"Die Rückmeldefrist ist am {Vereinszeit.Lokal(bis):dd.MM. HH:mm} Uhr abgelaufen. Änderungen bitte direkt mit der Übungsleitung klären.",
                "Übungsleitung")
            : a.Datum < Heute ? Freigabe.Nein("VORBEI", "Das Turnier ist vorbei.") : Freigabe.Ja;

    internal async Task<Einladung> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var t = await db.Q<Auswaertsteilnahme>().FirstOrDefaultAsync(a => a.Id == id, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Einladung gibt es nicht.");
        var v = await db.Q<Veranstaltung>().FirstAsync(x => x.Id == t.VeranstaltungId, abbruch);
        var veranstalter = v.OrganisationId is { } o ? await db.Q<Organisation>().Where(x => x.Id == o).Select(x => x.Name).FirstAsync(abbruch) : string.Empty;
        return new Einladung(t, v, veranstalter);
    }

    /// <summary>Teilnahme, zu deren Veranstaltung die Mitfahrbörse gehört (heute nur Auswärtsturniere).</summary>
    private async Task<Guid> TeilnahmeZurVeranstaltungAsync(Guid veranstaltungId, CancellationToken abbruch) =>
        await db.Q<Auswaertsteilnahme>().Where(t => t.VeranstaltungId == veranstaltungId).Select(t => t.Id).FirstAsync(abbruch);

    private async Task<Dictionary<Guid, Auswaertsrueckmeldung>> LetzteAntwortenAsync(Guid id, CancellationToken abbruch) =>
        (await db.Q<Auswaertsrueckmeldung>().AsNoTracking().Include(r => r.Vorgang).Where(r => r.AuswaertsteilnahmeId == id).ToListAsync(abbruch))
        .GroupBy(r => r.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Vorgang.Zeitpunkt).ThenByDescending(r => r.Id).First());

    private async Task<List<Guid>> ZustellberechtigteAsync(Guid kind, CancellationToken abbruch)
    {
        var beziehungen = await db.Q<Sorgebeziehung>().Where(s => s.KindId == kind).ToListAsync(abbruch);
        var ids = beziehungen.Select(b => b.Id).ToList();
        var versionen = await db.Gueltig<Sorgebeziehungsversion>(Heute).Where(v => ids.Contains(v.SorgebeziehungId)).ToDictionaryAsync(v => v.SorgebeziehungId, abbruch);
        var abweichungen = await db.Gueltig<Befugnisabweichung>(Heute).Where(x => ids.Contains(x.SorgebeziehungId)).ToListAsync(abbruch);
        var gesperrt = await db.Gueltig<Sperre>(Heute).Where(s => s.KindId == kind).Select(s => s.GesperrtePersonId).ToListAsync(abbruch);
        return beziehungen.Where(b => versionen.ContainsKey(b.Id))
            .Where(b => Befugnisregel.Wirksam(versionen[b.Id].Art, abweichungen.Where(x => x.SorgebeziehungId == b.Id).ToDictionary(x => x.Befugnis, x => x.Erteilt),
                false, gesperrt.Contains(b.PersonId)).Contains(Befugnis.Zustellung))
            .Select(b => b.PersonId).ToList();
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken abbruch) =>
        ids.Count == 0
            ? []
            : (await db.Gueltig<Personenname>(Heute).Where(n => ids.Contains(n.PersonId)).ToListAsync(abbruch))
                .GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First().Anzeigename);

    private static string? Leer(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
