using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Turniere;

/// <summary>Eine Mannschaft im Meldeportal bzw. in der Übersicht der Turnierleitung.</summary>
public sealed record KaderAnsicht(Guid MannschaftId, string Name, string Verein, IReadOnlyList<Kadereintrag> Kader, IReadOnlyList<Befund> Befunde,
    bool Bestaetigt, DateTimeOffset? BestaetigtAm, string? BestaetigtVon, DateTimeOffset Kaderfrist, Freigabe KaderOffen, bool KaderNoetig,
    bool KaderGeloescht = false)
{
    /// <summary>Frist vorbei und Kader nicht bestätigt: die Turnierleitung muss nachfassen.</summary>
    public bool Ueberfaellig => KaderNoetig && !Bestaetigt && !KaderOffen.Erlaubt;

    public int Spieler => Kader.Count(k => k.Rolle == Kaderrolle.Spieler);

    /// <summary>Im Einzelturnier: wer eingewilligt hat, den Namen öffentlich zu zeigen; leer = nur die Startnummer (FA-912).</summary>
    public Einwilligende? NameOeffentlich { get; init; }

    public int Startnummer { get; init; }

    /// <summary>Einem Mitglied zugeordnet: Es oder seine Eltern entscheiden selbst über den Namen.</summary>
    public bool Mitglied { get; init; }

    public Domain.Finanzen.Startgeldstand Startgeld { get; init; }

    /// <summary>Mannschaft des ausrichtenden Vereins; sie zahlt kein Startgeld.</summary>
    public bool Eigene { get; init; }

    public bool Bestaetigbar => !Befunde.Any(b => b.Sperrt);
}

/// <summary>Was ein Gastverein im Meldeportal sieht.</summary>
public sealed record Portalansicht(Guid TurnierId, string Turnier, DateOnly Datum, string Ort, string Verein, DateTimeOffset? Meldeschluss,
    Kaderregeln Regeln, Freigabe Offen, IReadOnlyList<KaderAnsicht> Mannschaften, int KaderLoeschfrist)
{
    public bool Einzelturnier { get; init; }

    /// <summary>Alle Zugelassenen sind minderjährig: Einwilligen können nur Erziehungsberechtigte.</summary>
    public bool NurVertretung { get; init; }
}

/// <summary>
/// Online-Meldung (UC-802, UC-810, FA-809): Die Turnierleitung lädt Gastvereine per Link ein (ein Zugang je Verein, kein Personenkonto).
/// Der Verein meldet Mannschaften, pflegt den Kader bis zum Meldeschluss und bestätigt ihn; die Prüfregeln der Ausschreibung rechnet
/// <see cref="Kaderpruefung"/>. Kaderdaten sehen nur der meldende Verein und die Turnierleitung.
/// </summary>
public sealed class MeldeDienst(Datenbank db, TurnierDienst turniere, IAusfuehrung ausfuehrung, TimeProvider zeit, Turnierereignisse ereignisse)
{
    // ---------- Turnierleitung ----------

    /// <summary>Ausschreibung für die Meldung festlegen (Frist, Jahrgänge, Höchstzahl, Pass-Nr.).</summary>
    public async Task<NaechsteSchritte> AusschreibungSetzenAsync(Guid turnierId, DateTimeOffset? meldeschluss, Kaderregeln regeln, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(regeln);
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        Pruefen(regeln);
        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == turnierId, abbruch);
        t.Meldeschluss = meldeschluss;
        Uebernehmen(t, regeln);
        t.GeaendertVon(db.NeuerVorgang("Ausschreibung geändert", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit(regeln.KaderNoetig
            ? $"Ausschreibung gespeichert. Der Kader muss {Vorlauftext(regeln)} feststehen; die Kaderprüfung rechnet ab sofort damit."
            : "Ausschreibung gespeichert: kein Kader nötig, Gastvereine melden nur ihre Mannschaften.");
    }

    /// <summary>Prüft die Angaben einer Ausschreibung (auch beim Anlegen des Turniers).</summary>
    public static void Pruefen(Kaderregeln r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.JahrgangAb is not null && r.JahrgangBis is not null && r.JahrgangAb > r.JahrgangBis)
        {
            throw new FachlicherFehler("JAHRGANG", "Der älteste Jahrgang (ab) muss vor dem jüngsten (bis) liegen, z. B. 2016 bis 2017.");
        }

        if (r.Hoechstzahl is < 1 or > 99)
        {
            throw new FachlicherFehler("HOECHSTZAHL", "Die Höchstzahl liegt zwischen 1 und 99.");
        }

        if (r.VorlaufMinuten is < 0 or > 60 * 24 * 14)
        {
            throw new FachlicherFehler("VORLAUF", "Die Vorlaufzeit liegt zwischen 0 Minuten und 14 Tagen.");
        }
    }

    public static void Uebernehmen(Turnier t, Kaderregeln r)
    {
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(r);
        (t.JahrgangAb, t.JahrgangBis, t.KaderHoechstzahl, t.PassnummerPflicht) = (r.JahrgangAb, r.JahrgangBis, r.Hoechstzahl, r.PassnummerPflicht);
        (t.Kaderangabe, t.RueckennummerPflicht, t.PositionPflicht, t.KaderVorlaufMinuten) = (r.Angabe, r.RueckennummerPflicht, r.PositionPflicht, r.VorlaufMinuten);
    }

    /// <summary>„bis zum ersten Spiel“, „60 Minuten vor dem ersten Spiel“, „2 Tage vor …“.</summary>
    public static string Vorlauftext(Kaderregeln r) => (r ?? throw new ArgumentNullException(nameof(r))).VorlaufMinuten switch
    {
        null or 0 => "bis zum ersten Spiel",
        { } m when m % 1440 == 0 => $"{m / 1440} Tag(e) vor dem ersten Spiel",
        { } m when m % 60 == 0 && m >= 120 => $"{m / 60} Stunden vor dem ersten Spiel",
        { } m => $"{m} Minuten vor dem ersten Spiel",
    };

    /// <summary>Aktuelle Ausschreibung (für das Formular der Turnierleitung).</summary>
    public async Task<(DateTimeOffset? Meldeschluss, Kaderregeln Regeln)> AusschreibungAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        var t = await db.Q<Turnier>().AsNoTracking().FirstAsync(x => x.Id == turnierId, abbruch);
        return (t.Meldeschluss, Regeln(t));
    }

    /// <summary>Lädt einen Gastverein ein. Der Link wird nur jetzt angezeigt (gespeichert ist der Hash) und lässt sich widerrufen.</summary>
    public async Task<Ergebnis<string>> EinladenAsync(Guid turnierId, string verein, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        if (string.IsNullOrWhiteSpace(verein))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte den Namen des Gastvereins angeben.");
        }

        var code = Turniercodes.Neu(24);
        var vorgang = db.NeuerVorgang("Gastverein eingeladen", ausfuehrung, zeit);
        var organisation = await Verein.OrganisationsDienst.FindenOderAnlegenAsync(db, verein, vorgang, abbruch);
        var link = new Zugangslink { TurnierId = turnierId, Art = Zugangslinkart.Gastverein, OrganisationId = organisation.Id, CodeHash = Zugangslink.Hash(code) };
        link.AngelegtVon(vorgang);
        db.Add(link);
        await db.SaveChangesAsync(abbruch);
        return new($"meldung/{code}", NaechsteSchritte.Mit($"Einladung für „{verein.Trim()}“ erstellt. Den Link bitte an den Verein schicken; er ist nur jetzt sichtbar."));
    }

    /// <summary>Alle Mannschaften mit Kader und Prüfbefunden (nur Turnierleitung).</summary>
    public async Task<IReadOnlyList<KaderAnsicht>> UebersichtAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var (t, v) = await turniere.LadenAsync(turnierId, abbruch: abbruch);
        return await KaderAsync(t, v, null, abbruch);
    }

    // ---------- Meldeportal (ohne Konto) ----------

    public async Task<Portalansicht?> PortalAsync(string code, CancellationToken abbruch = default)
    {
        var zugang = await turniere.GeraetAsync(code, Zugangslinkart.Gastverein, abbruch);
        if (zugang is null)
        {
            return null;
        }

        var (t, v) = await turniere.LadenAsync(zugang.TurnierId!.Value, abbruch: abbruch);
        var verein = await db.Q<Domain.Verein.Organisation>().Where(o => o.Id == zugang.OrganisationId).Select(o => o.Name).FirstAsync(abbruch);
        return new Portalansicht(t.Id, TurnierDienst.Turniername(v, t), v.Tag(t), v.OrtVon(t), verein, t.Meldeschluss, Regeln(t), await OffenAsync(t, abbruch),
            await KaderAsync(t, v, zugang.OrganisationId, abbruch), await LoeschfristAsync(abbruch))
        {
            Einzelturnier = t.Einzelturnier, NurVertretung = Namensregeln.NurVertretung(t.JahrgangAb, v.Tag(t).Year),
        };
    }

    /// <summary>
    /// Einwilligung oder Widerruf für einen eigenen Namen (FA-912). Anders als die Meldung selbst auch nach Meldeschluss und Auslosung, solange der
    /// Link gilt; danach nimmt die Turnierleitung den Widerruf entgegen.
    /// </summary>
    public async Task<NaechsteSchritte> NamensfreigabeAsync(string code, Guid mannschaftId, Einwilligende? einwilligung, CancellationToken abbruch = default)
    {
        var zugang = await turniere.GeraetAsync(code, Zugangslinkart.Gastverein, abbruch)
                     ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Meldelink gilt nicht (mehr). Bitte bei der Turnierleitung nachfragen.");
        var (t, v) = await turniere.LadenAsync(zugang.TurnierId!.Value, abbruch: abbruch);
        var m = await EigeneMannschaftAsync(zugang, mannschaftId, abbruch);
        TurnierDienst.Namensfreigeben(db, t, v.Tag(t).Year, m.Id, einwilligung,
            db.NeuerVorgang(einwilligung is null ? "Namensfreigabe widerrufen" : "Namensfreigabe erteilt", ausfuehrung, zeit, zugangslink: zugang.Id));
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(t.Id);
        return NaechsteSchritte.Mit(TurnierDienst.Freigabetext(m, einwilligung));
    }

    public async Task<NaechsteSchritte> MannschaftMeldenAsync(string code, string name, Einwilligende? nameOeffentlich = null, CancellationToken abbruch = default)
    {
        var (zugang, t) = await OffenerZugangAsync(code, abbruch);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte einen Namen für die Mannschaft angeben, z. B. „SV Auental E1“.");
        }

        var vorhandene = await db.Q<Turniermannschaft>().Where(m => m.TurnierId == t.Id).ToListAsync(abbruch);
        // Im Einzelturnier nur unter den eigenen prüfen: Gleiche Namen gibt es, und die Meldung verriete sonst fremde Teilnehmende.
        if (vorhandene.Any(m => !m.Beendet && (!t.Einzelturnier || m.OrganisationId == zugang.OrganisationId) && string.Equals(m.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new FachlicherFehler("DOPPELT", $"Eine Mannschaft „{name.Trim()}“ ist schon gemeldet. Bitte einen eindeutigen Namen wählen.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var mannschaft = new Turniermannschaft { TurnierId = t.Id, Name = name.Trim(), OrganisationId = zugang.OrganisationId, Setzplatz = TurnierDienst.NaechsterSetzplatz(vorhandene) };
        var vorgang = db.NeuerVorgang("Mannschaft gemeldet", ausfuehrung, zeit, zugangslink: zugang.Id);
        mannschaft.AngelegtVon(vorgang);
        db.Add(mannschaft);
        var datum = await db.Q<Veranstaltung>().Where(v => v.Id == t.VeranstaltungId).Select(v => v.ErsterTag.AddDays(t.Tagversatz)).FirstAsync(abbruch);
        if (nameOeffentlich is not null)
        {
            TurnierDienst.Namensfreigeben(db, t, datum.Year, mannschaft.Id, nameOeffentlich, vorgang);
        }

        var startgeld = await Turnierstartgeld.FordernAsync(db, vorgang, t, datum, Vereinszeit.Heute(zeit), [mannschaft], abbruch);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(t.Id);
        return NaechsteSchritte.Mit($"„{name.Trim()}“ ist gemeldet." + TurnierDienst.OhneFreigabe(t, mannschaft, nameOeffentlich) +
            (startgeld > 0 ? $" Das Startgeld beträgt {Domain.Finanzen.Geld.Text(startgeld)}; wie Sie zahlen, steht unten." : string.Empty) +
            (Regeln(t).KaderNoetig ? " Jetzt den Kader eintragen und bestätigen." : string.Empty));
    }

    public async Task<NaechsteSchritte> MannschaftZurueckziehenAsync(string code, Guid mannschaftId, CancellationToken abbruch = default)
    {
        var (zugang, t) = await OffenerZugangAsync(code, abbruch);
        var m = await EigeneMannschaftAsync(zugang, mannschaftId, abbruch);
        var (name, gezahlt) = await ZurueckziehenAsync(t, m, null, zugang.Id, abbruch);
        return NaechsteSchritte.Mit($"„{name}“ ist zurückgezogen; der Kader ist gelöscht."
            + (gezahlt ? " Das Startgeld ist schon gezahlt; ob es zurückgeht, klären Sie bitte mit dem Ausrichter." : string.Empty));
    }

    /// <summary>
    /// Was ein Rückzug durch die Turnierleitung jetzt bedeutet (UC-813). Nach der Auslosung entfallen in der Gruppenphase alle Spiele der Mannschaft, auch
    /// gespielte; in der Endrunde kommt die andere Mannschaft ohne Spiel weiter.
    /// </summary>
    public async Task<(Freigabe Darf, string Folgen)> RueckzugsfolgenAsync(Guid mannschaftId, CancellationToken abbruch = default)
    {
        var m = await db.Q<Turniermannschaft>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == mannschaftId && x.BeendetDurchId == null, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Meldung gibt es nicht.");
        var leiten = await turniere.DarfLeitenAsync(m.TurnierId, abbruch);
        if (!leiten.Erlaubt)
        {
            return (leiten, string.Empty);
        }

        var a = await turniere.EigeneAnsichtAsync(m.TurnierId, abbruch);
        var spiele = a.Spiele.Where(s => s.Heim == m.Id || s.Gast == m.Id).ToList();
        switch (a.Phase)
        {
            case Turnierphase.Planung:
                return (Freigabe.Ja, "Noch ist nicht ausgelost: Die Meldung verschwindet, der Kader wird gelöscht.");
            case Turnierphase.Gruppenphase when a.Tabellen.Values.Single(z => z.Any(x => x.Teilnehmer == m.Id)).Count <= 2:
                return (Freigabe.Nein("GRUPPE_ZU_KLEIN", "In der Gruppe bliebe nur eine Mannschaft, damit gäbe es keine Endrunde. Bitte die Spiele stattdessen als verloren eintragen."), string.Empty);
            case Turnierphase.Gruppenphase:
                return (Freigabe.Ja, $"{(spiele.Count == 1 ? "1 Gruppenspiel entfällt" : $"{spiele.Count} Gruppenspiele entfallen")} und zählen für niemanden, auch schon gespielte nicht"
                    + (spiele.Count(s => s.Gespielt) is > 0 and var schon ? $" (hier {schon})" : string.Empty) + ". Der Zeitplan der übrigen Spiele bleibt.");
            default:
                return spiele.FirstOrDefault(s => s.Stufe == Spielstufe.Endrunde && !s.Gespielt) is { } naechstes
                    ? (Freigabe.Ja, $"{naechstes.Kurztext} entfällt" + (naechstes.Besetzt ? $", {(naechstes.Heim == m.Id ? naechstes.GastText : naechstes.HeimText)} gewinnt kampflos." : "; wer dort antreten würde, gewinnt kampflos."))
                    : (Freigabe.Nein("NICHTS_OFFEN", "Diese Mannschaft hat kein Spiel mehr; zurückziehen ändert nichts."), string.Empty);
        }
    }

    /// <summary>Turnierleitung zieht eine Mannschaft zurück, auch nach Meldeschluss und Auslosung (UC-813, FA-820).</summary>
    public async Task<NaechsteSchritte> LeitungZiehtZurueckAsync(Guid mannschaftId, string grund, CancellationToken abbruch = default)
    {
        if (string.IsNullOrWhiteSpace(grund))
        {
            throw new FachlicherFehler("GRUND_FEHLT", "Bitte einen Grund angeben; er bleibt im Verein.");
        }

        var (darf, folgen) = await RueckzugsfolgenAsync(mannschaftId, abbruch);
        darf.Sicherstellen();
        var m = await db.Q<Turniermannschaft>().SingleAsync(x => x.Id == mannschaftId, abbruch);
        var t = await db.Q<Turnier>().SingleAsync(x => x.Id == m.TurnierId, abbruch);
        var (name, gezahlt) = await ZurueckziehenAsync(t, m, grund.Trim(), null, abbruch);
        return NaechsteSchritte.Mit($"„{name}“ ist zurückgezogen. {folgen}{(gezahlt ? " Das Startgeld ist schon gezahlt; erstatten kann es die Kasse." : string.Empty)}{(m.EinheitId is null ? " Bitte sagen Sie es dem Verein." : string.Empty)}",
            [.. gezahlt ? [new Folgeschritt("Offene Forderungen", "/finanzen/offen", true)] : Array.Empty<Folgeschritt>(), new Folgeschritt("Spielplan", $"/turniere/{t.Id}", !gezahlt)]);
    }

    private async Task<(string Name, bool Gezahlt)> ZurueckziehenAsync(Turnier t, Turniermannschaft m, string? grund, Guid? link, CancellationToken abbruch)
    {
        db.RemoveRange(await db.Q<Kadereintrag>().Where(k => k.TurniermannschaftId == m.Id).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Kaderbestaetigung>().Where(k => k.TurniermannschaftId == m.Id).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Namensfreigabe>().Where(f => f.TurniermannschaftId == m.Id).ToListAsync(abbruch));
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        var vorgang = db.NeuerVorgang("Mannschaft zurückgezogen", ausfuehrung, zeit, grund, link);
        var datum = await db.Q<Veranstaltung>().Where(v => v.Id == t.VeranstaltungId).Select(v => v.ErsterTag.AddDays(t.Tagversatz)).FirstAsync(abbruch);
        var gezahlt = await Turnierstartgeld.ZuruecknehmenAsync(db, vorgang, [m.Id], datum, Vereinszeit.Heute(zeit), abbruch);
        var name = m.Name;
        if (t.Einzelturnier)
        {
            m.PersonId = null;
            m.Name = Namensregeln.Startnummer(m.Setzplatz);   // der Name der Person wird nicht mehr gebraucht
        }

        m.Bemerkung = null;
        m.BeendetVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(t.Id);
        return (name, gezahlt);
    }

    public async Task<NaechsteSchritte> KaderEintragenAsync(string code, Guid mannschaftId, Kaderrolle rolle, string name, int? geburtsjahr,
        string? passnummer, string? bemerkung, int? rueckennummer = null, string? position = null, CancellationToken abbruch = default)
    {
        var (m, _, link) = await OffenerKaderAsync(code, mannschaftId, abbruch);
        if (rueckennummer is < 0 or > 999)
        {
            throw new FachlicherFehler("RUECKENNUMMER", "Die Rückennummer liegt zwischen 0 und 999.");
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte einen Namen angeben.");
        }

        if (geburtsjahr is { } j && (j < 1900 || j > zeit.GetUtcNow().Year))
        {
            throw new FachlicherFehler("JAHRGANG", "Bitte ein gültiges Geburtsjahr angeben, z. B. 2016.");
        }

        var eintrag = new Kadereintrag
        {
            TurniermannschaftId = m.Id, Rolle = rolle, Name = name.Trim(), Geburtsjahr = geburtsjahr,
            Passnummer = string.IsNullOrWhiteSpace(passnummer) ? null : passnummer.Trim(), Bemerkung = string.IsNullOrWhiteSpace(bemerkung) ? null : bemerkung.Trim(),
            Rueckennummer = rueckennummer, Position = string.IsNullOrWhiteSpace(position) ? null : position.Trim(),
        };
        eintrag.AngelegtVon(db.NeuerVorgang("Kader eingetragen", ausfuehrung, zeit, zugangslink: link));
        db.Add(eintrag);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{name.Trim()} steht im Kader von „{m.Name}“.");
    }

    /// <summary>
    /// Kader aus der Zwischenablage einfügen (Format „Name;Rolle;Jahrgang;Rückennummer;Position;Pass-Nr.“, auch Tab-getrennt, z. B. aus dem
    /// Export eines anderen VereinPerfekt). Lesbare Zeilen werden übernommen, unlesbare gemeldet.
    /// </summary>
    public async Task<NaechsteSchritte> KaderEinfuegenAsync(string code, Guid mannschaftId, string text, CancellationToken abbruch = default)
    {
        var (m, _, link) = await OffenerKaderAsync(code, mannschaftId, abbruch);
        var (gelesen, fehler) = Domain.Auswaerts.Kaderexport.Einlesen(text ?? string.Empty);
        if (gelesen.Count == 0)
        {
            throw new FachlicherFehler("NICHTS_GELESEN", "Keine Zeile lesbar. " + string.Join(" ", fehler.Take(5)));
        }

        var vorgang = db.NeuerVorgang("Kader eingefügt", ausfuehrung, zeit, zugangslink: link);
        foreach (var k in gelesen)
        {
            k.TurniermannschaftId = m.Id;
            k.AngelegtVon(vorgang);
            db.Add(k);
        }

        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{gelesen.Count} Einträge übernommen." + (fehler.Count > 0 ? " Nicht übernommen: " + string.Join(" ", fehler.Take(5)) : string.Empty) +
            " Bitte prüfen und bestätigen.");
    }

    public async Task<NaechsteSchritte> KaderEntfernenAsync(string code, Guid kadereintragId, CancellationToken abbruch = default)
    {
        var k = await db.Q<Kadereintrag>().FirstOrDefaultAsync(x => x.Id == kadereintragId && x.TurniermannschaftId != null, abbruch)
                ?? throw new FachlicherFehler("UNBEKANNT", "Diesen Eintrag gibt es nicht.");
        await OffenerKaderAsync(code, k.TurniermannschaftId!.Value, abbruch);
        db.Remove(k);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"{k.Name} ist aus dem Kader entfernt. Bitte den Kader neu bestätigen.");
    }

    /// <summary>Bestätigt Kader und Ausschreibung (UC-810). Gesperrt, solange eine Prüfregel verletzt ist.</summary>
    public async Task<NaechsteSchritte> BestaetigenAsync(string code, Guid mannschaftId, string bestaetigtVon, CancellationToken abbruch = default)
    {
        var (m, t, link) = await OffenerKaderAsync(code, mannschaftId, abbruch);
        if (string.IsNullOrWhiteSpace(bestaetigtVon))
        {
            throw new FachlicherFehler("NAME_FEHLT", "Bitte angeben, wer bestätigt (Name der verantwortlichen Person).");
        }

        var kader = await db.Q<Kadereintrag>().Where(k => k.TurniermannschaftId == m.Id).ToListAsync(abbruch);
        var sperrend = Kaderpruefung.Pruefen(Regeln(t), kader).Where(b => b.Sperrt).ToList();
        if (sperrend.Count > 0)
        {
            throw new FachlicherFehler("KADER_FEHLERHAFT", "Der Kader verletzt die Ausschreibung: " + string.Join(" ", sperrend.Select(b => b.Text)));
        }

        var bestaetigung = new Kaderbestaetigung { TurniermannschaftId = m.Id, Eintraege = kader.Count, BestaetigtVon = bestaetigtVon.Trim() };
        bestaetigung.Durch(db.NeuerVorgang("Kader bestätigt", ausfuehrung, zeit, zugangslink: link));
        db.Add(bestaetigung);
        await db.SaveChangesAsync(abbruch);
        ereignisse.Melden(t.Id);
        return NaechsteSchritte.Mit($"Kader von „{m.Name}“ ist bestätigt. Änderungen sind {Vorlauftext(Regeln(t))} möglich und verlangen eine neue Bestätigung.");
    }

    // ---------- Automatik ----------

    /// <summary>
    /// Löscht Kader und Bestätigungen vergangener Turniere nach der Frist im Vereinsprofil (FA-809). Mannschaften und Ergebnisse
    /// bleiben. Liefert die Zahl der gelöschten Kadereinträge; das Protokoll nennt nur die Anzahl, keine Namen.
    /// </summary>
    public async Task<int> KaderdatenLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = await LoeschfristAsync(abbruch);
        var grenze = Vereinszeit.Heute(zeit).AddDays(-frist);
        var vergangen = from t in db.Q<Turnier>() join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id where v.ErsterTag.AddDays(t.Tagversatz) < grenze select t.Id;
        var mannschaften = db.Q<Turniermannschaft>().Where(m => vergangen.Contains(m.TurnierId)).Select(m => (Guid?)m.Id);
        var kader = await db.Q<Kadereintrag>().Where(k => mannschaften.Contains(k.TurniermannschaftId)).ToListAsync(abbruch);
        var bestaetigungen = await db.Q<Kaderbestaetigung>().Where(b => mannschaften.Contains(b.TurniermannschaftId)).ToListAsync(abbruch);
        if (kader.Count + bestaetigungen.Count == 0)
        {
            return 0;
        }

        db.RemoveRange(kader);
        db.RemoveRange(bestaetigungen);
        // Die Vorgänge der gelöschten Zeilen bleiben: Sie nennen keine Namen, nur Art und Zeitpunkt.
        db.Add(Vorgang.Neu("Kaderdaten gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Turnier",
            grund: $"{kader.Count} Kadereinträge"));
        await db.SaveChangesAsync(abbruch);
        return kader.Count;
    }

    // ---------- intern ----------

    private async Task<int> LoeschfristAsync(CancellationToken abbruch) =>
        (await Verein.VereinsprofilDienst.ProfilAsync(db, Vereinszeit.Heute(zeit), abbruch)).Fristen.Kaderdaten;

    private static Kaderregeln Regeln(Turnier t) =>
        new(t.JahrgangAb, t.JahrgangBis, t.KaderHoechstzahl, t.PassnummerPflicht, t.Kaderangabe, t.RueckennummerPflicht, t.PositionPflicht, t.KaderVorlaufMinuten);

    /// <summary>Erstes Spiel der Mannschaft; vor der Auslosung der Turnierbeginn.</summary>
    private async Task<DateTimeOffset> ErstesSpielAsync(Turnier t, DateOnly datum, Guid mannschaftId, CancellationToken abbruch)
    {
        var erstes = await db.Q<Spiel>().Where(s => s.TurnierId == t.Id && (s.HeimMannschaftId == mannschaftId || s.GastMannschaftId == mannschaftId))
            .OrderBy(s => s.Beginn).Select(s => (DateTimeOffset?)s.Beginn).FirstOrDefaultAsync(abbruch);
        return erstes ?? new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(datum.ToDateTime(t.Beginn), Vereinszeit.Zone), TimeSpan.Zero);
    }

    private async Task<(DateTimeOffset Frist, Freigabe Offen)> KaderfristAsync(Turnier t, DateOnly datum, Guid mannschaftId, CancellationToken abbruch)
    {
        var regeln = Regeln(t);
        var frist = regeln.Kaderfrist(await ErstesSpielAsync(t, datum, mannschaftId, abbruch));
        if (!regeln.KaderNoetig)
        {
            return (frist, Freigabe.Nein("KEIN_KADER", "Für dieses Turnier ist kein Kader nötig; gemeldet wird nur die Mannschaft."));
        }

        return (frist, zeit.GetUtcNow() >= frist
            ? Freigabe.Nein("KADERFRIST", $"Der Kader musste bis {Vereinszeit.Lokal(frist):dd.MM. HH:mm} Uhr feststehen ({Vorlauftext(regeln)}). Änderungen bitte mit der Turnierleitung klären.")
            : Freigabe.Ja);
    }

    /// <summary>Gültiger Link, eigene Mannschaft und Kaderfrist offen (die Auslosung sperrt den Kader nicht – erst das erste Spiel).</summary>
    private async Task<(Turniermannschaft Mannschaft, Turnier Turnier, Guid Link)> OffenerKaderAsync(string code, Guid mannschaftId, CancellationToken abbruch)
    {
        var zugang = await turniere.GeraetAsync(code, Zugangslinkart.Gastverein, abbruch)
                     ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Meldelink gilt nicht (mehr). Bitte bei der Turnierleitung nachfragen.");
        var (t, v) = await turniere.LadenAsync(zugang.TurnierId!.Value, abbruch: abbruch);
        var m = await EigeneMannschaftAsync(zugang, mannschaftId, abbruch);
        (await KaderfristAsync(t, v.Tag(t), m.Id, abbruch)).Offen.Sicherstellen();
        return (m, t, zugang.Id);
    }

    private async Task<Freigabe> OffenAsync(Turnier t, CancellationToken abbruch)
    {
        if (await db.Q<Losprotokoll>().AnyAsync(l => l.TurnierId == t.Id && l.Zweck == Loszweck.Gruppeneinteilung, abbruch))
        {
            return Freigabe.Nein("AUSGELOST", "Das Turnier ist ausgelost; neue Mannschaften und Rückzüge gehen nur noch über die Turnierleitung.");
        }

        return t.Meldeschluss is { } schluss && zeit.GetUtcNow() >= schluss
            ? Freigabe.Nein("MELDESCHLUSS", $"Meldeschluss war am {Vereinszeit.Lokal(schluss):dd.MM.yyyy HH:mm} Uhr. Änderungen bitte mit der Turnierleitung klären.")
            : Freigabe.Ja;
    }

    private async Task<(Zugangslink Zugang, Turnier Turnier)> OffenerZugangAsync(string code, CancellationToken abbruch)
    {
        var zugang = await turniere.GeraetAsync(code, Zugangslinkart.Gastverein, abbruch)
                     ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Meldelink gilt nicht (mehr). Bitte bei der Turnierleitung nachfragen.");
        var t = await db.Q<Turnier>().FirstAsync(x => x.Id == zugang.TurnierId, abbruch);
        (await OffenAsync(t, abbruch)).Sicherstellen();
        return (zugang, t);
    }

    /// <summary>Mannschaft des eingeladenen Vereins (auch von der Turnierleitung für ihn gemeldete).</summary>
    private async Task<Turniermannschaft> EigeneMannschaftAsync(Zugangslink zugang, Guid mannschaftId, CancellationToken abbruch) =>
        await db.Q<Turniermannschaft>().FirstOrDefaultAsync(m => m.Id == mannschaftId && m.BeendetDurchId == null && m.TurnierId == zugang.TurnierId && m.OrganisationId == zugang.OrganisationId, abbruch)
        ?? throw new FachlicherFehler("FREMD", "Diese Mannschaft gehört nicht zu diesem Meldelink.");

    private async Task<IReadOnlyList<KaderAnsicht>> KaderAsync(Turnier t, Veranstaltung v, Guid? nurOrganisation, CancellationToken abbruch)
    {
        var mannschaften = await db.Q<Turniermannschaft>().AsNoTracking()
            .Where(m => m.TurnierId == t.Id && m.BeendetDurchId == null && (nurOrganisation == null || m.OrganisationId == nurOrganisation)).OrderBy(m => m.Setzplatz).ToListAsync(abbruch);
        var vereine = await turniere.VereineAsync(mannschaften, abbruch);
        var ids = mannschaften.Select(m => (Guid?)m.Id).ToList();
        var kader = await db.Q<Kadereintrag>().AsNoTracking().Include(k => k.AngelegtDurch).Include(k => k.GeaendertDurch)
            .Where(k => ids.Contains(k.TurniermannschaftId)).ToListAsync(abbruch);
        var bestaetigungen = await db.Q<Kaderbestaetigung>().AsNoTracking().Include(b => b.Vorgang).Where(b => ids.Contains(b.TurniermannschaftId)).ToListAsync(abbruch);
        var geloescht = Kaderloeschung.Faellig(v.Tag(t), Vereinszeit.Heute(zeit), await LoeschfristAsync(abbruch));
        // Nach der Löschfrist wird kein Kader mehr erwartet (sonst erschiene er als versäumt).
        var regeln = geloescht ? Regeln(t) with { Angabe = Kaderangabe.Keine } : Regeln(t);
        var freigaben = await TurnierDienst.NamensfreigabenAsync(db, mannschaften.Select(m => m.Id).ToList(), abbruch);
        var startgeld = await Turnierstartgeld.StaendeAsync(db, mannschaften.Select(m => m.Id).ToList(), abbruch);
        var ergebnis = new List<KaderAnsicht>();
        foreach (var m in mannschaften)
        {
            var eigene = kader.Where(k => k.TurniermannschaftId == m.Id).OrderBy(k => k.Rolle).ThenBy(k => k.Rueckennummer ?? int.MaxValue)
                .ThenBy(k => k.Name, StringComparer.CurrentCulture).ToList();
            var letzte = bestaetigungen.Where(b => b.TurniermannschaftId == m.Id).OrderBy(b => b.Vorgang.Zeitpunkt).LastOrDefault();
            var (frist, offen) = await KaderfristAsync(t, v.Tag(t), m.Id, abbruch);
            ergebnis.Add(new KaderAnsicht(m.Id, m.Anzeigename, vereine[m.Id], eigene, Kaderpruefung.Pruefen(regeln, eigene), Kaderstand.Bestaetigt(letzte, eigene),
                letzte?.Vorgang.Zeitpunkt, letzte?.BestaetigtVon, frist, offen, regeln.KaderNoetig && !(t.Einzelturnier && m.EinheitId is not null), geloescht)
            {
                NameOeffentlich = freigaben.GetValueOrDefault(m.Id), Startnummer = m.Setzplatz, Mitglied = m.PersonId is not null,
                Startgeld = startgeld[m.Id], Eigene = m.EinheitId is not null,
            });
        }

        return ergebnis;
    }
}
