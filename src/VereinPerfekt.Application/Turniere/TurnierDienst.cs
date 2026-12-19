using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;
using Auslosung = VereinPerfekt.Domain.Turniere.Auslosung;

namespace VereinPerfekt.Application.Turniere;

/// <summary>
/// Turniere (Modul 8): anlegen, Mannschaften melden, auslosen mit Protokoll, Ergebnisse eintragen und korrigieren, Endrunde bestätigen.
/// Tabellen und K.o.-Besetzungen rechnet der Turnierkern zur Laufzeit. Lesen ist öffentlich (Spielplan und Tabellen enthalten nur
/// Mannschaftsnamen); schreiben darf die Turnierleitung: Vorstand, Geschäftsführung, Systemverwaltung sowie Abteilungs-, Jugend- und
/// Übungsleitung der ausrichtenden Einheit oder einer übergeordneten.
/// </summary>
public sealed class TurnierDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Turnierereignisse ereignisse)
{
    public const string Losverfahren = "Lostöpfe nach Setzliste, Vereine getrennt, System.Random(Startwert) mit Fisher-Yates";

    private static readonly Rolle[] Verwaltend = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Systemverwaltung];

    private static readonly Rolle[] Leitend = [Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung];

    public DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---------- Rechte ----------

    /// <summary>Darf die angemeldete Person dieses Turnier leiten?</summary>
    public async Task<Freigabe> DarfLeitenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var turnier = await db.Q<Turnier>().FirstOrDefaultAsync(t => t.Id == turnierId, abbruch)
                      ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Turnier gibt es nicht.");
        return await DarfEinheitLeitenAsync(turnier.EinheitId, abbruch);
    }

    /// <summary>Darf die angemeldete Person für irgendeine Einheit Turniere anlegen?</summary>
    public async Task<Freigabe> DarfAnlegenAsync(CancellationToken abbruch = default) =>
        (await EinheitenZumLeitenAsync(abbruch)).Count > 0
            ? Freigabe.Ja
            : Freigabe.Nein("KEINE_TURNIERLEITUNG", "Turniere legen Vorstand, Geschäftsführung, Abteilungs-, Jugend- oder Übungsleitung an.",
                "Vorstand, Geschäftsführung, Abteilungs-, Jugend- und Übungsleitung");

    /// <summary>Einheiten, für die die angemeldete Person Turniere anlegen und leiten darf.</summary>
    public async Task<IReadOnlyList<Einheitsangaben>> EinheitenZumLeitenAsync(CancellationToken abbruch = default)
    {
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToListAsync(abbruch);
        var erlaubt = new List<Einheitsangaben>();
        foreach (var e in einheiten)
        {
            if ((await DarfEinheitLeitenAsync(e.EinheitId, abbruch)).Erlaubt)
            {
                erlaubt.Add(e);
            }
        }

        return erlaubt.OrderBy(e => e.Art).ThenBy(e => e.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>Darf die angemeldete Person für diese Einheit Turniere leiten bzw. Einladungen verwalten (auch Modul 10)?</summary>
    public async Task<Freigabe> DarfEinheitLeitenAsync(Guid einheitId, CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        var funktionen = await db.Gueltig<Funktion>(Heute).Where(f => f.PersonId == person).ToListAsync(abbruch);
        if (funktionen.Any(f => Verwaltend.Contains(f.Rolle)))
        {
            return Freigabe.Ja;
        }

        var leitend = funktionen.Where(f => Leitend.Contains(f.Rolle)).Select(f => f.EinheitId).ToHashSet();
        if (leitend.Count > 0)
        {
            var eltern = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.UebergeordneteEinheitId, abbruch);
            for (Guid? e = einheitId; e is { } id; e = eltern.GetValueOrDefault(id))
            {
                if (leitend.Contains(id))
                {
                    return Freigabe.Ja;
                }
            }
        }

        return Freigabe.Nein("KEINE_TURNIERLEITUNG", "Dieses Turnier leitet die Abteilungs-, Jugend- oder Übungsleitung der ausrichtenden Mannschaft bzw. Abteilung.",
            "Turnierleitung der Abteilung, Vorstand, Geschäftsführung");
    }

    // ---------- Lesen (öffentlich) ----------

    public async Task<IReadOnlyList<TurnierZeile>> ListeAsync(CancellationToken abbruch = default)
    {
        var turniere = await db.Q<Turnier>().OrderByDescending(t => t.Datum).ToListAsync(abbruch);
        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToDictionaryAsync(e => e.EinheitId, e => e.Name, abbruch);
        var zeilen = new List<TurnierZeile>(turniere.Count);
        foreach (var t in turniere)
        {
            var a = await AnsichtAsync(t.Id, abbruch);
            zeilen.Add(new TurnierZeile(t.Id, t.Name, t.Datum, t.Ort, einheiten.GetValueOrDefault(t.EinheitId, "?"), a.Phase, a.Mannschaften.Count));
        }

        return zeilen;
    }

    /// <summary>Turnier, das heute läuft, sonst das nächste, sonst das letzte (für Monitor und Startseite).</summary>
    public async Task<Guid?> AktuellesAsync(CancellationToken abbruch = default)
    {
        var heute = Heute;
        return await db.Q<Turnier>().Where(t => t.Datum >= heute).OrderBy(t => t.Datum).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(abbruch)
               ?? await db.Q<Turnier>().OrderByDescending(t => t.Datum).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(abbruch);
    }

    public async Task<Turnieransicht> AnsichtAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var t = await db.Q<Turnier>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == turnierId, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Turnier gibt es nicht.");
        var ausrichter = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.EinheitId == t.EinheitId).Select(e => e.Name).FirstOrDefaultAsync(abbruch) ?? "?";
        var mannschaften = await db.Q<Turniermannschaft>().AsNoTracking().Where(m => m.TurnierId == turnierId).OrderBy(m => m.Setzplatz).ToListAsync(abbruch);
        var los = await db.Q<Losprotokoll>().AsNoTracking().FirstOrDefaultAsync(l => l.TurnierId == turnierId, abbruch);
        var gruppeVon = los is null
            ? []
            : await db.Q<Gruppeneinteilung>().AsNoTracking().Where(g => g.LosprotokollId == los.Id).ToDictionaryAsync(g => g.TurniermannschaftId, g => g.Gruppe, abbruch);
        var spiele = await db.Q<Spiel>().AsNoTracking().Where(s => s.TurnierId == turnierId).OrderBy(s => s.Nummer).ToListAsync(abbruch);
        var ids = spiele.Select(s => s.Id).ToList();
        var meldungen = await db.Q<Ergebnismeldung>().AsNoTracking().Where(m => ids.Contains(m.SpielId)).ToListAsync(abbruch);
        var zwischen = meldungen.Where(m => !m.Endstand).GroupBy(m => m.SpielId)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.Zeitpunkt).ThenBy(m => m.Id).Last());
        meldungen = meldungen.Where(m => m.Endstand).ToList();
        var geltend = meldungen.GroupBy(m => m.SpielId)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.Zeitpunkt).ThenBy(m => m.Id).Last());
        var ergebnisse = geltend.ToDictionary(x => x.Key, x => (x.Value.ToreHeim, x.Value.ToreGast));

        var besetzung = Turnierplanung.Besetzungen(
            spiele.Select(s => new Spielverweis(s.Id, s.HeimMannschaftId, s.GastMannschaftId, s.HeimVorspielId, s.HeimVorspielSieger,
                s.GastVorspielId, s.GastVorspielSieger)).ToList(),
            ergebnisse);
        var namen = mannschaften.ToDictionary(m => m.Id, m => m.Name);
        var nummer = spiele.ToDictionary(s => s.Id, s => s.Nummer);

        string Text(Guid? mannschaft, Guid? vorspiel, bool sieger) =>
            mannschaft is { } m ? namen.GetValueOrDefault(m, "?")
            : vorspiel is { } v ? $"{(sieger ? "Sieger" : "Verlierer")} Spiel {nummer.GetValueOrDefault(v)}"
            : "offen";

        var spielansichten = spiele.Select(s =>
        {
            var b = besetzung[s.Id];
            var e = geltend.GetValueOrDefault(s.Id);
            return new SpielAnsicht(s.Id, s.Nummer, s.Stufe, s.Gruppe, s.Bezeichnung, s.Feld, s.Beginn, b.Heim, b.Gast,
                Text(b.Heim, s.HeimVorspielId, s.HeimVorspielSieger), Text(b.Gast, s.GastVorspielId, s.GastVorspielSieger),
                e?.ToreHeim, e?.ToreGast, meldungen.Count(m => m.SpielId == s.Id),
                zwischen.GetValueOrDefault(s.Id)?.ToreHeim, zwischen.GetValueOrDefault(s.Id)?.ToreGast);
        }).ToList();

        var regeln = await RegelnAsync(t, abbruch);
        var lose = await db.Q<Losentscheid>().AsNoTracking().Where(l => l.TurnierId == turnierId).OrderBy(l => l.Zeitpunkt).ToListAsync(abbruch);
        var losIds = lose.Select(l => l.Id).ToList();
        var losplaetze = await db.Q<Losentscheidplatz>().AsNoTracking().Where(p => losIds.Contains(p.LosentscheidId)).ToListAsync(abbruch);
        IReadOnlyList<Guid> Reihenfolge(Losentscheid l) => losplaetze.Where(p => p.LosentscheidId == l.Id).OrderBy(p => p.Rang).Select(p => p.TurniermannschaftId).ToList();
        var tabellen = gruppeVon.GroupBy(g => g.Value).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(
            g => g.Key,
            g => Tabelle.Berechnen(g.Select(x => x.Key).ToList(),
                spiele.Where(s => s.Stufe == Spielstufe.Gruppenphase && s.Gruppe == g.Key && ergebnisse.ContainsKey(s.Id))
                    .Select(s => new Spielergebnis(s.HeimMannschaftId!.Value, s.GastMannschaftId!.Value, ergebnisse[s.Id].ToreHeim, ergebnisse[s.Id].ToreGast))
                    .ToList(),
                regeln))
            .ToDictionary(x => x.Key, x => Tabelle.LosAnwenden(x.Value, lose.Where(l => l.Gruppe == x.Key).Select(Reihenfolge)));

        var endrunde = spiele.Where(s => s.Stufe == Spielstufe.Endrunde).ToList();
        var phase = los is null ? Turnierphase.Planung
            : endrunde.Count == 0 ? Turnierphase.Gruppenphase
            : endrunde.All(s => ergebnisse.ContainsKey(s.Id)) ? Turnierphase.Beendet
            : Turnierphase.Endrunde;

        IReadOnlyList<(string, string, string)> vorschau = [];
        if (phase == Turnierphase.Gruppenphase && EndrundeMoeglich(tabellen.Count) && tabellen.Values.All(z => z.Count >= 2))
        {
            vorschau = Turnierplanung.Endrunde(tabellen.Values.Select(z => (IReadOnlyList<Guid>)z.Select(x => x.Teilnehmer).ToList()).ToList(), t.SpielUmPlatzDrei)
                .Where(k => k.Runde == 1)
                .Select(k => (k.Bezeichnung, namen[k.Heim.Mannschaft!.Value], namen[k.Gast.Mannschaft!.Value]))
                .ToList();
        }

        return new Turnieransicht(t.Id, t.Name, t.Ort, t.Datum, t.Beginn, ausrichter, t.Regelwerk, t.Felder, t.Gruppen, phase,
            mannschaften.Select(m => new MannschaftAnsicht(m.Id, m.Name, m.Verein, m.Setzplatz, gruppeVon.GetValueOrDefault(m.Id), m.Bemerkung)).ToList(),
            los?.Startwert, los?.Verfahren, los?.Zeitpunkt, tabellen, spielansichten, vorschau, regeln.Reihenfolge,
            lose.Select(l => new LosAnsicht(l.Gruppe, l.Startwert, l.Zeitpunkt, Reihenfolge(l).Select(m => namen.GetValueOrDefault(m, "?")).ToList())).ToList());
    }

    /// <summary>Regelwerk der Sportart, mit abweichender Kriterienreihenfolge des Turniers (FA-802).</summary>
    private async Task<Tabellenregeln> RegelnAsync(Turnier t, CancellationToken abbruch)
    {
        var regeln = Regelwerke.Regeln(t.Regelwerk);
        var eigene = await db.Q<Turnierkriterium>().AsNoTracking().Where(k => k.TurnierId == t.Id).OrderBy(k => k.Position).Select(k => k.Kriterium).ToListAsync(abbruch);
        return eigene.Count == 0 ? regeln : regeln with { Reihenfolge = eigene };
    }

    private static bool EndrundeMoeglich(int gruppen) => gruppen >= 1 && (gruppen & (gruppen - 1)) == 0;

    // ---------- Anlegen und melden ----------

    /// <summary>Legt ein Turnier an (UC-801). Folgeschritt: Mannschaften melden.</summary>
    public async Task<Ergebnis<Guid>> AnlegenAsync(TurnierEntwurf entwurf, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(entwurf);
        (await DarfEinheitLeitenAsync(entwurf.EinheitId, abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(entwurf.Name))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte einen Namen für das Turnier angeben.");
        }

        if (entwurf.Felder is < 1 or > 20 || entwurf.SpieldauerMinuten is < 1 or > 240 || entwurf.WechselzeitMinuten is < 0 or > 120)
        {
            throw new FachlicherFehler("ZEITEN_UNGUELTIG", "Felder (1–20), Spieldauer (1–240 Minuten) und Wechselzeit (0–120 Minuten) prüfen.");
        }

        if (!EndrundeMoeglich(entwurf.Gruppen) || entwurf.Gruppen > 8)
        {
            throw new FachlicherFehler("GRUPPEN_UNGUELTIG", "Für die Endrunde über Kreuz braucht es 1, 2, 4 oder 8 Gruppen.");
        }

        var turnier = new Turnier
        {
            EinheitId = entwurf.EinheitId, Name = entwurf.Name.Trim(), Ort = entwurf.Ort.Trim(), Datum = entwurf.Datum, Beginn = entwurf.Beginn,
            Regelwerk = entwurf.Regelwerk, Felder = entwurf.Felder, SpieldauerMinuten = entwurf.SpieldauerMinuten,
            WechselzeitMinuten = entwurf.WechselzeitMinuten, Gruppen = entwurf.Gruppen, SpielUmPlatzDrei = entwurf.SpielUmPlatzDrei,
            AngelegtAm = zeit.GetUtcNow(), Meldeschluss = entwurf.Meldeschluss,
        };
        if (entwurf.Ausschreibung is { } ausschreibung)
        {
            MeldeDienst.Pruefen(ausschreibung);
            MeldeDienst.Uebernehmen(turnier, ausschreibung);
        }

        db.Add(turnier);
        if (entwurf.Kriterien is { Count: > 0 } kriterien && !kriterien.SequenceEqual(Regelwerke.Regeln(entwurf.Regelwerk).Reihenfolge))
        {
            if (kriterien[0] != Kriterium.Punkte || kriterien.Distinct().Count() != kriterien.Count)
            {
                throw new FachlicherFehler("KRITERIEN_UNGUELTIG", "Die Reihenfolge beginnt mit den Punkten und nennt jedes Kriterium höchstens einmal.");
            }

            db.AddRange(kriterien.Select((k, i) => new Turnierkriterium { TurnierId = turnier.Id, Position = i + 1, Kriterium = k }));
        }

        await db.SaveChangesAsync(abbruch);
        return new(turnier.Id, NaechsteSchritte.Mit($"„{turnier.Name}“ ist angelegt.",
            new Folgeschritt("Mannschaften melden", $"turniere/{turnier.Id}", true)));
    }

    /// <summary>Meldet eine Mannschaft (durch die Turnierleitung; Online-Meldung folgt mit UC-802/UC-810). Nur vor der Auslosung.</summary>
    public async Task<NaechsteSchritte> MannschaftMeldenAsync(Guid turnierId, string name, string verein, string? bemerkung = null,
        CancellationToken abbruch = default)
    {
        (await DarfMeldenAsync(turnierId, abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte den Namen der Mannschaft angeben.");
        }

        var vorhandene = await db.Q<Turniermannschaft>().Where(m => m.TurnierId == turnierId).ToListAsync(abbruch);
        if (vorhandene.Any(m => string.Equals(m.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new FachlicherFehler("DOPPELT", $"„{name.Trim()}“ ist schon gemeldet.");
        }

        db.Add(new Turniermannschaft
        {
            TurnierId = turnierId, Name = name.Trim(), Verein = string.IsNullOrWhiteSpace(verein) ? name.Trim() : verein.Trim(),
            Setzplatz = vorhandene.Count + 1, Bemerkung = string.IsNullOrWhiteSpace(bemerkung) ? null : bemerkung.Trim(),
        });
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"„{name.Trim()}“ ist gemeldet (Setzplatz {vorhandene.Count + 1}).");
    }

    public async Task<Freigabe> DarfMeldenAsync(Guid turnierId, CancellationToken abbruch = default) =>
        Freigabe.Alle(
            await DarfLeitenAsync(turnierId, abbruch),
            await db.Q<Losprotokoll>().AnyAsync(l => l.TurnierId == turnierId, abbruch)
                ? Freigabe.Nein("AUSGELOST", "Nach der Auslosung kann niemand mehr nachgemeldet werden.")
                : Freigabe.Ja);

    // ---------- Auslosung ----------

    public async Task<Freigabe> DarfAuslosenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var leiten = await DarfLeitenAsync(turnierId, abbruch);
        if (!leiten.Erlaubt)
        {
            return leiten;
        }

        if (await db.Q<Losprotokoll>().AnyAsync(l => l.TurnierId == turnierId, abbruch))
        {
            return Freigabe.Nein("AUSGELOST", "Das Turnier ist schon ausgelost; das Los steht im Protokoll.");
        }

        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        var anzahl = await db.Q<Turniermannschaft>().CountAsync(m => m.TurnierId == turnierId, abbruch);
        return anzahl < t.Gruppen * 2
            ? Freigabe.Nein("ZU_WENIGE", $"Für {t.Gruppen} Gruppen braucht es mindestens {t.Gruppen * 2} Mannschaften; gemeldet sind {anzahl}.")
            : Freigabe.Ja;
    }

    /// <summary>
    /// Lost die Gruppen aus und setzt die Gruppenspiele an (UC-803, UC-804). Ohne Startwert zieht das System einen; er steht im Protokoll,
    /// sodass jede/r das Los nachrechnen kann (FA-806).
    /// </summary>
    public async Task<NaechsteSchritte> AuslosenAsync(Guid turnierId, int? startwert = null, CancellationToken abbruch = default)
    {
        (await DarfAuslosenAsync(turnierId, abbruch)).Sicherstellen();
        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        var mannschaften = await db.Q<Turniermannschaft>().Where(m => m.TurnierId == turnierId).OrderBy(m => m.Setzplatz).ToListAsync(abbruch);
        var wert = startwert ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, 1_000_000);
        var (los, einteilung, spiele) = LosUndSpielplan(t, mannschaften, wert, zeit.GetUtcNow(), ausfuehrung.PersonId);
        db.Add(los);
        db.AddRange(einteilung);
        db.AddRange(spiele);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Ausgelost mit Startwert {wert}; {spiele.Count} Gruppenspiele sind angesetzt.",
            new Folgeschritt("Monitor öffnen", $"turniere/{turnierId}/monitor", true),
            new Folgeschritt("Öffentliche Ansicht", $"turniere/{turnierId}/live"));
    }

    /// <summary>Los und Gruppenspielplan als Entitäten (auch für Demodaten).</summary>
    public static (Losprotokoll Los, IReadOnlyList<Gruppeneinteilung> Einteilung, IReadOnlyList<Spiel> Spiele) LosUndSpielplan(
        Turnier turnier, IReadOnlyList<Turniermannschaft> mannschaften, int startwert, DateTimeOffset zeitpunkt, Guid? person)
    {
        ArgumentNullException.ThrowIfNull(turnier);
        ArgumentNullException.ThrowIfNull(mannschaften);
        var setzliste = mannschaften.OrderBy(m => m.Setzplatz).Select(m => new Teilnehmer(m.Id, m.Name, m.Verein)).ToList();
        var gruppen = Auslosung.InGruppen(setzliste, turnier.Gruppen, startwert)
            .Select((g, i) => (Name: Auslosung.Gruppenname(i), Ids: (IReadOnlyList<Guid>)g.Select(x => x.Id).ToList()))
            .ToDictionary(x => x.Name, x => x.Ids);
        var los = new Losprotokoll
        {
            TurnierId = turnier.Id, Zeitpunkt = zeitpunkt, Startwert = startwert, Verfahren = Losverfahren, HandelndePersonId = person,
        };
        var einteilung = gruppen.SelectMany(g => g.Value.Select(id => new Gruppeneinteilung { LosprotokollId = los.Id, TurniermannschaftId = id, Gruppe = g.Key }))
            .ToList();
        var ansetzungen = Turnierplanung.Gruppenspiele(gruppen, turnier.Felder, Anpfiff(turnier), Takt(turnier));
        var spiele = ansetzungen.Select(a => new Spiel
        {
            TurnierId = turnier.Id, Nummer = a.Nummer, Stufe = Spielstufe.Gruppenphase, Gruppe = a.Gruppe, Runde = a.Runde, Feld = a.Feld,
            Beginn = a.Beginn, HeimMannschaftId = a.Heim, GastMannschaftId = a.Gast,
        }).ToList();
        return (los, einteilung, spiele);
    }

    private static DateTimeOffset Anpfiff(Turnier t)
    {
        var lokal = t.Datum.ToDateTime(t.Beginn);
        return new DateTimeOffset(lokal, Vereinszeit.Zone.GetUtcOffset(lokal));
    }

    private static TimeSpan Takt(Turnier t) => TimeSpan.FromMinutes(t.SpieldauerMinuten + t.WechselzeitMinuten);

    // ---------- Ergebnisse ----------

    /// <summary>
    /// Turnierleitung trägt einen Endstand ein, live oder im Nachgang (UC-805, FA-812), oder korrigiert ihn nachträglich (UC-807, Grund
    /// Pflicht). Im K.o.-Spiel braucht es einen Sieger. Die Meldung sagt, welche Folgespiele sich durch eine Korrektur ändern.
    /// </summary>
    public async Task<NaechsteSchritte> EintragenAsync(Guid spielId, int toreHeim, int toreGast, string? grund = null, CancellationToken abbruch = default)
    {
        var spiel = await db.Q<Spiel>().FirstOrDefaultAsync(s => s.Id == spielId, abbruch)
                    ?? throw new FachlicherFehler("UNBEKANNT", "Dieses Spiel gibt es nicht.");
        (await DarfLeitenAsync(spiel.TurnierId, abbruch)).Sicherstellen();
        return await EintragenAsync(spiel, toreHeim, toreGast, grund, "Turnierleitung", ausfuehrung.PersonId, abbruch);
    }

    /// <summary>
    /// Endstand per Feld-Link ohne Konto (FA-804): nur für Spiele dieses Felds. Steht schon ein Endstand fest, ändert dieselbe Meldung
    /// (Doppelerfassung von zwei Geräten) nichts; eine abweichende lehnt das System ab, denn korrigieren darf nur die Turnierleitung
    /// mit Grund (Klaus, 19.12.2026).
    /// </summary>
    public async Task<NaechsteSchritte> EintragenPerFeldAsync(string code, Guid spielId, int toreHeim, int toreGast, CancellationToken abbruch = default)
    {
        var (spiel, feld) = await FeldspielAsync(code, spielId, abbruch);
        var bisher = await GeltenderEndstandAsync(spielId, abbruch);
        if (bisher is not null && (bisher.ToreHeim, bisher.ToreGast) != (toreHeim, toreGast))
        {
            throw new FachlicherFehler("NUR_TURNIERLEITUNG",
                $"Für Spiel {spiel.Nummer} ist schon {bisher.ToreHeim}:{bisher.ToreGast} gemeldet. Korrigieren kann nur die Turnierleitung, mit Grund.",
                "Turnierleitung");
        }

        return await EintragenAsync(spiel, toreHeim, toreGast, null, $"Feld {feld}", null, abbruch);
    }

    /// <summary>
    /// Laufender Zwischenstand vom Feld (UC-805, FA-811): erscheint sofort in Live-Ansicht und Monitor, zählt aber nicht für die Tabelle.
    /// Nach dem Endstand nicht mehr möglich.
    /// </summary>
    public async Task ZwischenstandPerFeldAsync(string code, Guid spielId, int toreHeim, int toreGast, CancellationToken abbruch = default)
    {
        var (spiel, feld) = await FeldspielAsync(code, spielId, abbruch);
        if (toreHeim is < 0 or > 999 || toreGast is < 0 or > 999)
        {
            throw new FachlicherFehler("ERGEBNIS_UNGUELTIG", "Bitte einen Stand zwischen 0 und 999 eintragen.");
        }

        if (await GeltenderEndstandAsync(spielId, abbruch) is not null)
        {
            throw new FachlicherFehler("SCHON_BEENDET", $"Spiel {spiel.Nummer} hat schon einen Endstand.");
        }

        var a = await AnsichtAsync(spiel.TurnierId, abbruch);
        if (!a.Spiele.Single(s => s.Id == spielId).Besetzt)
        {
            throw new FachlicherFehler("NICHT_BESETZT", $"Die Paarung von Spiel {spiel.Nummer} steht noch nicht fest.");
        }

        db.Add(new Ergebnismeldung
        {
            SpielId = spielId, ToreHeim = toreHeim, ToreGast = toreGast, Zeitpunkt = zeit.GetUtcNow(), Quelle = $"Feld {feld}", Endstand = false,
        });
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(spiel.TurnierId);
    }

    private async Task<(Spiel Spiel, int Feld)> FeldspielAsync(string code, Guid spielId, CancellationToken abbruch)
    {
        var zugang = await GeraetAsync(code, Geraeteart.Feld, abbruch)
                     ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Feld-Link gilt nicht mehr. Bitte bei der Turnierleitung einen neuen holen.");
        var spiel = await db.Q<Spiel>().FirstOrDefaultAsync(s => s.Id == spielId, abbruch);
        if (spiel is null || spiel.TurnierId != zugang.TurnierId || spiel.Feld != zugang.Feld)
        {
            throw new FachlicherFehler("ANDERES_FELD", $"Über diesen Link werden nur Spiele auf Feld {zugang.Feld} eingetragen.");
        }

        return (spiel, zugang.Feld!.Value);
    }

    private Task<Ergebnismeldung?> GeltenderEndstandAsync(Guid spielId, CancellationToken abbruch) =>
        db.Q<Ergebnismeldung>().AsNoTracking().Where(m => m.SpielId == spielId && m.Endstand)
            .OrderByDescending(m => m.Zeitpunkt).ThenByDescending(m => m.Id).FirstOrDefaultAsync(abbruch);

    private async Task<NaechsteSchritte> EintragenAsync(Spiel spiel, int toreHeim, int toreGast, string? grund, string quelle, Guid? person,
        CancellationToken abbruch)
    {
        var spielId = spiel.Id;
        if (toreHeim is < 0 or > 999 || toreGast is < 0 or > 999)
        {
            throw new FachlicherFehler("ERGEBNIS_UNGUELTIG", "Bitte ein Ergebnis zwischen 0 und 999 eintragen.");
        }

        var vorher = await AnsichtAsync(spiel.TurnierId, abbruch);
        var s = vorher.Spiele.Single(x => x.Id == spielId);
        if (!s.Besetzt)
        {
            throw new FachlicherFehler("NICHT_BESETZT", $"Spiel {s.Nummer} steht noch nicht fest: {s.HeimText} – {s.GastText}.");
        }

        if (spiel.Stufe == Spielstufe.Endrunde && toreHeim == toreGast)
        {
            throw new FachlicherFehler("KEIN_SIEGER", "Im K.o.-Spiel braucht es einen Sieger. Bitte das Ergebnis nach Verlängerung bzw. Elfmeterschießen eintragen.");
        }

        if (s.ToreHeim == toreHeim && s.ToreGast == toreGast)
        {
            return NaechsteSchritte.Mit($"Spiel {s.Nummer} steht schon {toreHeim}:{toreGast}; nichts geändert.");
        }

        var korrektur = s.Gespielt;
        if (korrektur && string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", $"Spiel {s.Nummer} hat schon ein Ergebnis ({s.ToreHeim}:{s.ToreGast}). Für die Korrektur bitte einen Grund angeben.");
        }

        db.Add(new Ergebnismeldung
        {
            SpielId = spielId, ToreHeim = toreHeim, ToreGast = toreGast, Zeitpunkt = zeit.GetUtcNow(), HandelndePersonId = person,
            Quelle = quelle, Grund = korrektur ? grund!.Trim() : null,
        });
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(spiel.TurnierId);

        var meldung = korrektur
            ? $"Spiel {s.Nummer} korrigiert: {s.ToreHeim}:{s.ToreGast} → {toreHeim}:{toreGast}."
            : $"Spiel {s.Nummer}: {s.HeimText} – {s.GastText} {toreHeim}:{toreGast} eingetragen.";
        if (korrektur)
        {
            var nachher = await AnsichtAsync(spiel.TurnierId, abbruch);
            var geaendert = nachher.Spiele.Where(n => vorher.Spiele.Single(v => v.Id == n.Id) is var v && (v.Heim != n.Heim || v.Gast != n.Gast)).ToList();
            if (geaendert.Count > 0)
            {
                meldung += $" Geänderte Paarungen: {string.Join(", ", geaendert.Select(g => $"Spiel {g.Nummer} ({g.HeimText} – {g.GastText})"))}.";
                if (geaendert.Any(g => g.Gespielt))
                {
                    meldung += " Achtung: Davon hat schon ein Spiel ein Ergebnis; bitte prüfen.";
                }
            }

            if (spiel.Stufe == Spielstufe.Gruppenphase && vorher.Phase is Turnierphase.Endrunde or Turnierphase.Beendet)
            {
                meldung += " Die Endrunde war schon bestätigt; ihre Paarungen bleiben, die Gruppentabelle ändert sich.";
            }
        }

        return NaechsteSchritte.Mit(meldung);
    }

    // ---------- Losentscheid ----------

    /// <summary>Losentscheid ist möglich, wenn eine Gruppe fertig gespielt ist und nach allen Kriterien Gleichstand bleibt.</summary>
    public async Task<Freigabe> DarfLosentscheidAsync(Guid turnierId, string gruppe, CancellationToken abbruch = default)
    {
        var leiten = await DarfLeitenAsync(turnierId, abbruch);
        if (!leiten.Erlaubt)
        {
            return leiten;
        }

        var a = await AnsichtAsync(turnierId, abbruch);
        if (a.Phase != Turnierphase.Gruppenphase || !a.Tabellen.TryGetValue(gruppe, out var zeilen))
        {
            return Freigabe.Nein("PHASE", "Losentscheide gibt es nur in der laufenden Gruppenphase.");
        }

        var offen = a.Spiele.Count(s => s.Stufe == Spielstufe.Gruppenphase && s.Gruppe == gruppe && !s.Gespielt);
        if (offen > 0)
        {
            return Freigabe.Nein("GRUPPE_OFFEN", $"In Gruppe {gruppe} fehlen noch {offen} Ergebnisse; gelost wird erst, wenn alle Spiele gespielt sind.");
        }

        return Tabelle.Gleichstaende(zeilen).Count == 0
            ? Freigabe.Nein("KEIN_GLEICHSTAND", $"In Gruppe {gruppe} sind alle Plätze nach den Regeln entschieden.")
            : Freigabe.Ja;
    }

    /// <summary>
    /// Lost alle Gleichstände einer Gruppe aus (FA-806). Ohne Startwert zieht das System einen; er steht mit der gezogenen Reihenfolge im
    /// Protokoll und macht das Los nachprüfbar.
    /// </summary>
    public async Task<NaechsteSchritte> LosentscheidAsync(Guid turnierId, string gruppe, int? startwert = null, CancellationToken abbruch = default)
    {
        (await DarfLosentscheidAsync(turnierId, gruppe, abbruch)).Sicherstellen();
        var a = await AnsichtAsync(turnierId, abbruch);
        var wert = startwert ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, 1_000_000);
        var texte = new List<string>();
        foreach (var gleich in Tabelle.Gleichstaende(a.Tabellen[gruppe]))
        {
            var platz = a.Tabellen[gruppe].First(z => z.Teilnehmer == gleich[0]).Platz;
            var reihenfolge = Losziehung.Ziehen(gleich, wert);
            var los = new Losentscheid { TurnierId = turnierId, Gruppe = gruppe, Startwert = wert, Zeitpunkt = zeit.GetUtcNow(), HandelndePersonId = ausfuehrung.PersonId };
            db.Add(los);
            db.AddRange(reihenfolge.Select((m, i) => new Losentscheidplatz { LosentscheidId = los.Id, TurniermannschaftId = m, Rang = i + 1 }));
            texte.Add(string.Join(", ", reihenfolge.Select((m, i) => $"{platz + i}. {a.Mannschaftsname(m)}")));
        }

        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Gruppe {gruppe} per Los entschieden (Startwert {wert}): {string.Join("; ", texte)}.");
    }

    // ---------- Endrunde ----------

    public async Task<Freigabe> DarfEndrundeBestaetigenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var leiten = await DarfLeitenAsync(turnierId, abbruch);
        if (!leiten.Erlaubt)
        {
            return leiten;
        }

        var a = await AnsichtAsync(turnierId, abbruch);
        if (a.Phase != Turnierphase.Gruppenphase)
        {
            return Freigabe.Nein("PHASE", a.Phase == Turnierphase.Planung ? "Zuerst auslosen." : "Die Endrunde ist schon bestätigt.");
        }

        var offen = a.Spiele.Count(s => s.Stufe == Spielstufe.Gruppenphase && !s.Gespielt);
        if (offen > 0)
        {
            return Freigabe.Nein("GRUPPENPHASE_OFFEN", $"Es fehlen noch {offen} Ergebnisse der Gruppenphase.");
        }

        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        foreach (var (gruppe, zeilen) in a.Tabellen)
        {
            if (zeilen.Where(z => z.Platz <= t.WeiterJeGruppe).Any(z => z.Gleichstand))
            {
                return Freigabe.Nein("GLEICHSTAND", $"In Gruppe {gruppe} ist ein Platz für die Endrunde punktgleich und nach den Regeln nicht entschieden. Bitte per Losentscheid klären.");
            }
        }

        return Freigabe.Ja;
    }

    /// <summary>
    /// Bestätigt den Übergang in die Endrunde (UC-806): Gruppenplätze kommen über Kreuz in die erste K.o.-Runde, die weiteren Runden
    /// verweisen auf ihre Vorspiele. Die Spiele schließen zeitlich an die Gruppenphase an.
    /// </summary>
    public async Task<NaechsteSchritte> EndrundeBestaetigenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await DarfEndrundeBestaetigenAsync(turnierId, abbruch)).Sicherstellen();
        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        var a = await AnsichtAsync(turnierId, abbruch);
        var ko = Turnierplanung.Endrunde(a.Tabellen.Values.Select(z => (IReadOnlyList<Guid>)z.Select(x => x.Teilnehmer).ToList()).ToList(), t.SpielUmPlatzDrei);
        var letztes = a.Spiele.Max(s => s.Beginn);
        var nummer = a.Spiele.Max(s => s.Nummer);
        var takt = Takt(t);
        var neu = new List<Spiel>(ko.Count);
        var zeitpunkt = letztes;
        foreach (var runde in ko.GroupBy(k => k.Runde).OrderBy(g => g.Key))
        {
            var feld = 0;
            foreach (var k in runde)
            {
                if (feld % t.Felder == 0)
                {
                    zeitpunkt += takt;
                }

                feld++;
                neu.Add(new Spiel
                {
                    TurnierId = turnierId, Nummer = ++nummer, Stufe = Spielstufe.Endrunde, Runde = k.Runde, Bezeichnung = k.Bezeichnung,
                    Feld = (feld - 1) % t.Felder + 1, Beginn = zeitpunkt,
                    HeimMannschaftId = k.Heim.Mannschaft, GastMannschaftId = k.Gast.Mannschaft,
                    HeimVorspielId = k.Heim.Vorspiel is { } hv ? neu[hv].Id : null, HeimVorspielSieger = k.Heim.Sieger,
                    GastVorspielId = k.Gast.Vorspiel is { } gv ? neu[gv].Id : null, GastVorspielSieger = k.Gast.Sieger,
                });
            }
        }

        db.AddRange(neu);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Endrunde bestätigt: {neu.Count} Spiele angesetzt, Beginn {Vereinszeit.Lokal(neu[0].Beginn):HH:mm} Uhr.",
            new Folgeschritt("Monitor öffnen", $"turniere/{turnierId}/monitor", true));
    }
    // ---------- Geräte ohne Konto: Feld-Links und Monitore ----------

    private const string Zeichen = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // ohne 0/O, 1/I: am Fernseher abtippbar

    /// <summary>Neuer Code: 12 Zeichen (60 Bit) für Monitore, 24 Zeichen für Feld-Links.</summary>
    internal static string NeuerCode(int laenge) =>
        string.Create(laenge, 0, (z, _) =>
        {
            for (var i = 0; i < z.Length; i++)
            {
                z[i] = Zeichen[System.Security.Cryptography.RandomNumberGenerator.GetInt32(Zeichen.Length)];
            }
        });

    public static string Hash(string code) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant())));

    /// <summary>Gültiger Gerätezugang zum Code, sonst null.</summary>
    public async Task<Geraetezugang?> GeraetAsync(string code, Geraeteart art, CancellationToken abbruch = default)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            return null;
        }

        var hash = Hash(code);
        var zugang = await db.Q<Geraetezugang>().AsNoTracking().FirstOrDefaultAsync(g => g.CodeHash == hash && g.Art == art, abbruch);
        return zugang is null || await db.Q<Geraetezugangswiderruf>().AnyAsync(w => w.GeraetezugangId == zugang.Id, abbruch) ? null : zugang;
    }

    /// <summary>Aktive Gerätezugänge eines Turniers (ohne Codes).</summary>
    public async Task<IReadOnlyList<Geraetezugang>> GeraeteAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var widerrufen = db.Q<Geraetezugangswiderruf>().Select(w => w.GeraetezugangId);
        return await db.Q<Geraetezugang>().AsNoTracking().Where(g => g.TurnierId == turnierId && !widerrufen.Contains(g.Id))
            .OrderBy(g => g.Art).ThenBy(g => g.Feld).ThenBy(g => g.AngelegtAm).ToListAsync(abbruch);
    }

    /// <summary>
    /// Erzeugt je Feld einen neuen Link und widerruft die bisherigen (UC-805). Die Codes werden nur jetzt angezeigt; gespeichert ist nur
    /// ihr Hash. Ergebnis: Feld → Pfad.
    /// </summary>
    public async Task<Ergebnis<IReadOnlyList<(int Feld, string Pfad)>>> FeldLinksErzeugenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        var jetzt = zeit.GetUtcNow();
        foreach (var alt in (await GeraeteAsync(turnierId, abbruch)).Where(g => g.Art == Geraeteart.Feld))
        {
            db.Add(new Geraetezugangswiderruf { GeraetezugangId = alt.Id, Zeitpunkt = jetzt, HandelndePersonId = ausfuehrung.PersonId });
        }

        var links = new List<(int, string)>();
        for (var feld = 1; feld <= t.Felder; feld++)
        {
            var code = NeuerCode(24);
            db.Add(new Geraetezugang
            {
                TurnierId = turnierId, Art = Geraeteart.Feld, Feld = feld, Bezeichnung = $"Feld {feld}", CodeHash = Hash(code), AngelegtAm = jetzt,
                HandelndePersonId = ausfuehrung.PersonId,
            });
            links.Add((feld, $"feld/{code}"));
        }

        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);   // offene Seiten mit alten Links sperren sich
        return new(links, NaechsteSchritte.Mit($"{links.Count} Feld-Links erzeugt; frühere Feld-Links gelten nicht mehr. Die Links sind nur jetzt sichtbar – bitte gleich weitergeben."));
    }

    /// <summary>Koppelt einen Monitor (UC-901): Link mit Code, widerrufbar.</summary>
    public async Task<Ergebnis<string>> MonitorKoppelnAsync(Guid turnierId, string bezeichnung, CancellationToken abbruch = default)
    {
        (await DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var code = NeuerCode(12);
        var name = string.IsNullOrWhiteSpace(bezeichnung) ? "Monitor" : bezeichnung.Trim();
        db.Add(new Geraetezugang
        {
            TurnierId = turnierId, Art = Geraeteart.Monitor, Bezeichnung = name, CodeHash = Hash(code), AngelegtAm = zeit.GetUtcNow(),
            HandelndePersonId = ausfuehrung.PersonId,
        });
        await db.SaveChangesAsync(abbruch);
        return new($"anzeige/{code}", NaechsteSchritte.Mit($"„{name}“ ist gekoppelt. Code {code} – auf dem Gerät die Adresse öffnen oder den Code unter /anzeige eingeben."));
    }

    public async Task<NaechsteSchritte> WiderrufenAsync(Guid geraetezugangId, CancellationToken abbruch = default)
    {
        var g = await db.Q<Geraetezugang>().FirstOrDefaultAsync(x => x.Id == geraetezugangId, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Zugang gibt es nicht.");
        (await DarfLeitenAsync(g.TurnierId, abbruch)).Sicherstellen();
        if (!await db.Q<Geraetezugangswiderruf>().AnyAsync(w => w.GeraetezugangId == g.Id, abbruch))
        {
            db.Add(new Geraetezugangswiderruf { GeraetezugangId = g.Id, Zeitpunkt = zeit.GetUtcNow(), HandelndePersonId = ausfuehrung.PersonId });
            await db.SaveChangesAsync(abbruch);
            ereignisse.Melden(g.TurnierId);
        }

        return NaechsteSchritte.Mit($"„{g.Bezeichnung}“ ist widerrufen.");
    }
}
