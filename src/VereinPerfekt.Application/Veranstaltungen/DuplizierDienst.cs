using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Veranstaltungen;

/// <summary>Was nach dem Duplizieren zu prüfen ist (FA-1407).</summary>
public sealed record Pruefhinweis(string Text, string? Link = null);

/// <param name="Leitung">Wer das Vorbild mitgeleitet hat und hier noch nicht leitet.</param>
/// <param name="Aufgaben">Zuständige des Vorbilds für Aufgaben, um die sich hier noch niemand kümmert.</param>
/// <param name="Helfer">So viele haben beim Vorbild geholfen und hier noch nicht zugesagt.</param>
public sealed record Vorjahr(string Name, DateOnly Datum, Guid VeranstaltungId, IReadOnlyList<Personenwahl> Leitung, IReadOnlyList<(Guid AufgabeId, string Text, Personenwahl Person)> Aufgaben, int Helfer, IReadOnlyList<Pruefhinweis> Hinweise);

/// <summary>
/// „Duplizieren ohne Live-Daten“ (UC-1406, FA-1405, FA-1407, FA-1412): Struktur aller Ebenen wird kopiert, Termine wandern mit dem Tag. Personen
/// kommen nicht mit, sie sind nur ein gerechneter Vorschlag aus dem Vorbild, bis die Leitung sie bestätigt. Welche Tabelle Struktur ist und
/// welche Live-Daten trägt, prüft ein Architekturtest.
/// </summary>
public sealed class DuplizierDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, VeranstaltungsDienst veranstaltungen, IFeldschutz schutz)
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<(Guid Id, NaechsteSchritte Schritte)> DuplizierenAsync(Guid quelle, string name, DateOnly datum, CancellationToken abbruch = default)
    {
        var alt = await veranstaltungen.LadenAsync(quelle, abbruch);
        (await veranstaltungen.LeitenAsync(alt, abbruch)).Sicherstellen();
        await veranstaltungen.AnlegenSicherstellenAsync(alt.EinheitId, abbruch);
        veranstaltungen.Pruefen(new(alt.EinheitId, name, alt.Ort, datum, alt.Beginn));
        var versammlungen = await db.Q<Versammlung>().AsNoTracking().Where(v => v.VeranstaltungId == quelle && v.BeendetDurchId == null).ToListAsync(abbruch);
        if (versammlungen.Count > 0)
        {
            (await Versammlungsrechte.VorbereitenAsync(db, ausfuehrung, Heute, alt.EinheitId, abbruch)).Sicherstellen();
        }

        var tage = datum.DayNumber - alt.ErsterTag.DayNumber;
        var vorgang = db.NeuerVorgang("Veranstaltung dupliziert", ausfuehrung, zeit);
        var neu = Kopie(alt, vorgang, v => (v.Name, v.ErsterTag, v.VorbildveranstaltungId, v.BeendetDurchId) = (name.Trim(), datum, quelle, null));
        var ersatz = new Dictionary<Guid, Guid>();   // alter Programmpunkt → neuer

        foreach (var p in await db.Q<Programmpunkt>().AsNoTracking().Where(p => p.VeranstaltungId == quelle && p.BeendetDurchId == null).ToListAsync(abbruch))
        {
            ersatz[p.Id] = Kopie(p, vorgang, x => x.VeranstaltungId = neu.Id).Id;
            // Programmfolge ohne Zugaben und ohne Bestätigung (FA-2707)
            foreach (var f in await db.Q<Domain.Repertoire.Programmfolge>().AsNoTracking().Where(f => f.ProgrammpunktId == p.Id && f.BeendetDurchId == null && !f.Zugabe).ToListAsync(abbruch))
            {
                Kopie(f, vorgang, x => (x.ProgrammpunktId, x.BestaetigtDurchId, x.Mitwirkende) = (ersatz[p.Id], null, null));
            }
        }

        foreach (var t in await db.Q<Turnier>().AsNoTracking().Where(t => t.VeranstaltungId == quelle).ToListAsync(abbruch))
        {
            ersatz[t.Id] = await TurnierAsync(t, neu.Id, tage, vorgang, abbruch);
        }

        foreach (var l in await db.Q<Lauf>().AsNoTracking().Where(l => l.VeranstaltungId == quelle && l.BeendetDurchId == null).ToListAsync(abbruch))
        {
            ersatz[l.Id] = await LaufAsync(l, neu.Id, tage, vorgang, abbruch);
        }

        foreach (var k in await db.Q<Kartenverkauf>().AsNoTracking().Where(k => k.VeranstaltungId == quelle && k.BeendetDurchId == null).ToListAsync(abbruch))
        {
            ersatz[k.Id] = await KartenverkaufAsync(k, neu.Id, tage, vorgang, abbruch);
        }

        foreach (var v in versammlungen)
        {
            ersatz[v.Id] = await VersammlungAsync(v, neu, vorgang, abbruch);
        }

        var aufgaben = await Aufgabenbezug.AufgabenAsync(db, quelle, abbruch);
        foreach (var a in aufgaben)
        {
            Guid? Neu(Guid? id) => id is { } i ? ersatz[i] : null;
            var n = new Aufgabe
            {
                VeranstaltungId = a.VeranstaltungId is null ? null : neu.Id, ProgrammpunktId = Neu(a.ProgrammpunktId), TurnierId = Neu(a.TurnierId), VersammlungId = Neu(a.VersammlungId),
                LaufId = Neu(a.LaufId),
                Ebene = a.Ebene, Reihenfolge = a.Reihenfolge, Text = a.Text, Fristtage = Aufgabenregeln.Tage(a, alt.ErsterTag), Meldeart = a.Meldeart, Rolle = a.Rolle, VorbildaufgabeId = a.Id,
            };
            n.AngelegtVon(vorgang);
            db.Add(n);
        }

        var schichten = await db.Q<Schicht>().AsNoTracking().Where(s => s.VeranstaltungId == quelle && s.BeendetDurchId == null).ToListAsync(abbruch);
        schichten.ForEach(s => Kopie(s, vorgang, x => x.VeranstaltungId = neu.Id));
        foreach (var s in await db.Q<Servicestelle>().AsNoTracking().Where(s => s.VeranstaltungId == quelle && s.BeendetDurchId == null).OrderBy(s => s.Id).ToListAsync(abbruch))
        {
            var stelle = Kopie(s, vorgang, x => x.VeranstaltungId = neu.Id);
            var speisen = await db.Q<Speiseangebot>().AsNoTracking().Where(a => a.ServicestelleId == s.Id && a.BeendetDurchId == null).OrderBy(a => a.Id).ToListAsync(abbruch);
            speisen.ForEach(a => Kopie(a, vorgang, x => (x.ServicestelleId, x.Ausverkauft) = (stelle.Id, false)));
        }

        foreach (var fassung in await db.Q<Vorlagenanwendung>().Where(a => a.VeranstaltungId == quelle).Select(a => a.ChecklistenfassungId).Distinct().ToListAsync(abbruch))
        {
            var a = new Vorlagenanwendung { VeranstaltungId = neu.Id, ChecklistenfassungId = fassung };
            a.Durch(vorgang);
            db.Add(a);
        }

        await db.SaveChangesAsync(abbruch);
        return (neu.Id, VeranstaltungsDienst.Schritte(neu.Id, $"„{neu.Name}“ {neu.ImSatz()} ist angelegt, übernommen sind {Anzahl(ersatz.Count, "Programmpunkt", "Programmpunkte")}, {Anzahl(aufgaben.Count, "Aufgabe", "Aufgaben")} und {Anzahl(schichten.Count, "Schicht", "Schichten")}.",
            "Abweichungen prüfen"));
    }

    private static string Anzahl(int n, string einzahl, string mehrzahl) => n == 1 ? $"1 {einzahl}" : $"{n} {mehrzahl}";

    /// <summary>Kopiert alle Spalten einer Strukturzeile unter neuer Id; was abweicht, setzt <paramref name="anpassen"/>.</summary>
    private T Kopie<T>(T alt, Vorgang vorgang, Action<T> anpassen) where T : Arbeitsdatensatz, new()
    {
        var neu = new T();
        var id = neu.Id;
        foreach (var p in db.Model.FindEntityType(typeof(T))!.GetProperties().Where(p => p.PropertyInfo?.CanWrite == true))
        {
            p.PropertyInfo!.SetValue(neu, p.PropertyInfo.GetValue(alt));
        }

        (neu.Id, neu.GeaendertDurchId) = (id, null);
        neu.AngelegtVon(vorgang);
        anpassen(neu);
        db.Add(neu);
        return neu;
    }

    /// <summary>Format, Ausschreibung, Tabellenregeln und Folien des Turniers; keine Mannschaften, Spiele und Lose; Adressen für Monitore und Felder bekommt es neu.</summary>
    private async Task<Guid> TurnierAsync(Turnier alt, Guid veranstaltung, int tage, Vorgang vorgang, CancellationToken abbruch)
    {
        var neu = Kopie(alt, vorgang, t => (t.VeranstaltungId, t.Meldeschluss, t.Monitorcode) = (veranstaltung, Verschoben(alt.Meldeschluss, tage), null));
        await Turniercodes.ErgaenzenAsync(db, schutz, neu, vorgang, abbruch);
        foreach (var k in await db.Q<Turnierkriterium>().AsNoTracking().Where(k => k.TurnierId == alt.Id).ToListAsync(abbruch))
        {
            Kopie(k, vorgang, x => x.TurnierId = neu.Id);
        }

        foreach (var f in await db.Q<Hinweisfolie>().AsNoTracking().Where(f => f.TurnierId == alt.Id).ToListAsync(abbruch))
        {
            Kopie(f, vorgang, x => (x.TurnierId, x.SichtbarAb, x.SichtbarBis) = (neu.Id, Verschoben(f.SichtbarAb, tage), Verschoben(f.SichtbarBis, tage)));
        }

        foreach (var f in await db.Q<Folienplanschritt>().AsNoTracking().Where(f => f.TurnierId == alt.Id).ToListAsync(abbruch))
        {
            Kopie(f, vorgang, x => x.TurnierId = neu.Id);
        }

        foreach (var r in await db.Q<Domain.Regie.Hallenregie>().AsNoTracking().Where(r => r.TurnierId == alt.Id).ToListAsync(abbruch))
        {
            Kopie(r, vorgang, x => x.TurnierId = neu.Id);
        }

        // Jingles einzelner Mannschaften entfallen mit den Mannschaften
        foreach (var j in await db.Q<Domain.Regie.Jinglezuordnung>().AsNoTracking().Where(j => j.TurnierId == alt.Id && j.TurniermannschaftId == null).ToListAsync(abbruch))
        {
            Kopie(j, vorgang, x => x.TurnierId = neu.Id);
        }

        return neu.Id;
    }

    /// <summary>Ausschreibung, Wettbewerbe und Preise; keine Anmeldungen und Ergebnisse. Die Anmeldung bleibt zu, bis die Leitung sie öffnet.</summary>
    private async Task<Guid> LaufAsync(Lauf alt, Guid veranstaltung, int tage, Vorgang vorgang, CancellationToken abbruch)
    {
        var neu = Kopie(alt, vorgang, l => (l.VeranstaltungId, l.MeldungAb, l.Meldeschluss) = (veranstaltung, null, Verschoben(alt.Meldeschluss, tage)!.Value));
        foreach (var w in await db.Q<Laufwettbewerb>().AsNoTracking().Where(w => w.LaufId == alt.Id && w.BeendetDurchId == null).ToListAsync(abbruch))
        {
            var id = Kopie(w, vorgang, x => (x.LaufId, x.ErgebnisseFreigegebenDurchId) = (neu.Id, null)).Id;
            foreach (var p in await db.Q<Startpreis>().AsNoTracking().Where(p => p.LaufwettbewerbId == w.Id && p.BeendetDurchId == null).ToListAsync(abbruch))
            {
                Kopie(p, vorgang, x => (x.LaufwettbewerbId, x.Bis) = (id, p.Bis?.AddDays(tage)));
            }
        }

        return neu.Id;
    }

    /// <summary>Saalplan, Zeiten und Preise; keine Bestellungen und Karten. Der Verkauf bleibt zu, bis die Leitung ihn öffnet.</summary>
    private async Task<Guid> KartenverkaufAsync(Kartenverkauf alt, Guid veranstaltung, int tage, Vorgang vorgang, CancellationToken abbruch)
    {
        var neu = Kopie(alt, vorgang, k => (k.VeranstaltungId, k.VerkaufAb, k.VerkaufBis) = (veranstaltung, null, Verschoben(alt.VerkaufBis, tage)!.Value));
        foreach (var p in await db.Q<Kartenpreis>().AsNoTracking().Where(p => p.KartenverkaufId == alt.Id && p.BeendetDurchId == null).ToListAsync(abbruch))
        {
            Kopie(p, vorgang, x => x.KartenverkaufId = neu.Id);
        }

        return neu.Id;
    }

    /// <summary>
    /// Gerüst der Tagesordnung ohne Anträge, vertagte und vertrauliche Punkte einzelner Personen; was inzwischen vertagt ist, kommt wie bei jeder neuen
    /// Versammlung dazu. Versammlungsleitung und Protokoll werden neu bestimmt.
    /// </summary>
    private async Task<Guid> VersammlungAsync(Versammlung alt, Veranstaltung rahmen, Vorgang vorgang, CancellationToken abbruch)
    {
        var neu = new Versammlung { VeranstaltungId = rahmen.Id, Tagversatz = alt.Tagversatz, Ort = alt.Ort, Bezeichnung = alt.Bezeichnung, Form = alt.Form, Beginn = alt.Beginn, Onlinezugang = alt.Onlinezugang };
        neu.AngelegtVon(vorgang);
        db.Add(neu);
        var punkte = await db.Q<Tagesordnungspunkt>().AsNoTracking().Where(p => p.VersammlungId == alt.Id && p.BeendetDurchId == null && p.VersammlungsantragId == null && p.VertagterPunktId == null && p.Stand != Punktstand.Vertagt)
            .OrderBy(p => p.Reihenfolge).ToListAsync(abbruch);
        var ids = punkte.Select(p => (Guid?)p.Id).ToList();
        var vertraulich = await db.Q<Vertraulichkeit>().AsNoTracking().Where(x => x.BeendetDurchId == null && ids.Contains(x.TagesordnungspunktId)).ToDictionaryAsync(x => x.TagesordnungspunktId!.Value, abbruch);
        var geruest = punkte.Where(p => vertraulich.GetValueOrDefault(p.Id) is not { } x || (x.PersonId is null && x.OrganisationId is null))
            .Select(p => (Alt: p.Id, Neu: new Tagesordnungspunkt { Art = p.Art, Titel = p.Titel })).ToList();
        await VersammlungsDienst.TagesordnungAsync(db, neu.Id, rahmen.EinheitId, geruest.Select(g => g.Neu).ToList(), vorgang, abbruch);
        foreach (var (a, n) in geruest.Where(g => vertraulich.ContainsKey(g.Alt)))
        {
            Kopie(vertraulich[a], vorgang, x => x.TagesordnungspunktId = n.Id);
        }

        return neu.Id;
    }

    /// <summary>Gleiche Uhrzeit in Ortszeit, auch über die Zeitumstellung.</summary>
    internal static DateTimeOffset? Verschoben(DateTimeOffset? zeitpunkt, int tage)
    {
        if (zeitpunkt is not { } z)
        {
            return null;
        }

        var lokal = Vereinszeit.Lokal(z).AddDays(tage);
        return new DateTimeOffset(lokal, Vereinszeit.Zone.GetUtcOffset(lokal));
    }

    // ---- Wie im Vorjahr ----

    /// <summary>Vorschläge und Prüfhinweise aus dem Vorbild, gerechnet; <c>null</c> ohne Vorbild, ohne Leitung oder wenn die Veranstaltung vorbei ist.</summary>
    public async Task<Vorjahr?> VorjahrAsync(Guid veranstaltungId, CancellationToken abbruch = default)
    {
        var v = await veranstaltungen.SehenAsync(veranstaltungId, abbruch);
        if (v.VorbildveranstaltungId is not { } vorbildId || v.Beendet || v.LetzterTag < Heute || !(await veranstaltungen.LeitenAsync(v, abbruch)).Erlaubt)
        {
            return null;
        }

        var vorbild = await veranstaltungen.LadenAsync(vorbildId, abbruch);
        var waehlbar = (await veranstaltungen.WaehlbareAsync(v, abbruch)).ToDictionary(p => p.Id);
        var leiten = await db.Q<Veranstaltungsleitung>().Where(l => l.VeranstaltungId == veranstaltungId && l.BeendetDurchId == null).Select(l => l.PersonId).ToListAsync(abbruch);
        var leiteten = await db.Q<Veranstaltungsleitung>().Where(l => l.VeranstaltungId == vorbildId && l.BeendetDurchId == null).Select(l => l.PersonId).ToListAsync(abbruch);
        var offen = (await Aufgabenbezug.AufgabenAsync(db, veranstaltungId, abbruch)).Where(a => a.PersonId is null && !a.Erledigt && a.VorbildaufgabeId is not null).ToList();
        var alte = offen.Select(a => a.VorbildaufgabeId!.Value).ToList();
        var zustaendig = await db.Q<Aufgabe>().Where(a => alte.Contains(a.Id) && a.PersonId != null).ToDictionaryAsync(a => a.Id, a => a.PersonId!.Value, abbruch);
        return new(vorbild.Name, vorbild.ErsterTag, vorbildId, leiteten.Except(leiten).Where(waehlbar.ContainsKey).Select(p => waehlbar[p]).ToList(),
            offen.Where(a => zustaendig.TryGetValue(a.VorbildaufgabeId!.Value, out var p) && waehlbar.ContainsKey(p)).Select(a => (a.Id, a.Text, waehlbar[zustaendig[a.VorbildaufgabeId!.Value]])).ToList(),
            (await SchichtDienst.VorjahreshelferAsync(db, v, waehlbar.Keys, Heute, abbruch)).Count, await HinweiseAsync(v, vorbild, abbruch));
    }

    private async Task<IReadOnlyList<Pruefhinweis>> HinweiseAsync(Veranstaltung v, Veranstaltung vorbild, CancellationToken abbruch)
    {
        var hinweise = new List<Pruefhinweis>();
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        if (v.ErsterTag.DayOfWeek != vorbild.ErsterTag.DayOfWeek)
        {
            hinweise.Add(new($"Die Veranstaltung {(v.Mehrtaegig ? "beginnt an" : "liegt auf")} einem {v.ErsterTag.ToString("dddd", de)}, beim letzten Mal war es ein {vorbild.ErsterTag.ToString("dddd", de)}."));
        }

        var profil = await VereinsprofilDienst.ProfilAsync(db, Heute, abbruch);
        for (var tag = v.ErsterTag; tag <= v.LetzterTag; tag = tag.AddDays(1))
        {
            if (profil.Feiertag(tag) is { } feiertag)
            {
                hinweise.Add(new(v.Mehrtaegig ? $"Der {tag:dd.MM.} ist ein Feiertag: {feiertag}." : $"Der Tag ist ein Feiertag: {feiertag}."));
            }
        }

        var um = await VeranstaltungsDienst.EinheitenUmAsync(db, Heute, v.EinheitId, abbruch);
        var ferien = await db.Q<Ferienzeit>().Where(s => s.BeendetDurchId == null && s.Von <= v.LetzterTag && s.Bis >= v.ErsterTag && um.Contains(s.EinheitId)).Select(s => s.Bezeichnung).Distinct().ToListAsync(abbruch);
        hinweise.AddRange(ferien.Select(s => new Pruefhinweis($"{(v.Mehrtaegig ? "In diesen Tagen" : "An dem Tag")} ist eingetragen: {s}.", "verwaltung/ferien")));
        hinweise.AddRange((await veranstaltungen.ListeAsync(abbruch)).Kommende.Where(x => x.Datum <= v.LetzterTag && x.Bis >= v.ErsterTag && x.Id != v.Id && !x.Abgesagt)
            .Select(x => new Pruefhinweis($"{(v.Mehrtaegig ? "In denselben Tagen" : "Am selben Tag")} ist auch „{x.Name}“ ({x.Einheit}).", $"veranstaltungen/{x.Id}")));

        foreach (var t in await db.Q<Turnier>().AsNoTracking().Where(t => t.VeranstaltungId == v.Id).ToListAsync(abbruch))
        {
            if ((t.JahrgangAb ?? t.JahrgangBis) is not null && v.Tag(t).Year != vorbild.ErsterTag.Year)
            {
                hinweise.Add(new($"Zugelassene Jahrgänge ({string.Join(" bis ", new[] { t.JahrgangAb, t.JahrgangBis }.OfType<int>())}) stammen vom letzten Mal. Passen sie noch zur Altersklasse?", $"turniere/{t.Id}"));
            }

            if (t.Meldeschluss <= zeit.GetUtcNow())
            {
                hinweise.Add(new("Der Meldeschluss des Turniers ist schon vorbei.", $"turniere/{t.Id}"));
            }
        }

        foreach (var l in await db.Q<Lauf>().AsNoTracking().Where(l => l.VeranstaltungId == v.Id && l.BeendetDurchId == null).ToListAsync(abbruch))
        {
            if (l.MeldungAb is null)
            {
                hinweise.Add(new($"Die Anmeldung zu „{l.Bezeichnung}“ ist noch zu. Vor dem Öffnen Ausschreibung, Preise und Jahrgänge prüfen.", $"veranstaltungen/laeufe/{l.Id}"));
            }
        }

        foreach (var k in await db.Q<Kartenverkauf>().AsNoTracking().Where(k => k.VeranstaltungId == v.Id && k.BeendetDurchId == null && k.VerkaufAb == null).ToListAsync(abbruch))
        {
            hinweise.Add(new($"Der Kartenverkauf „{k.Bezeichnung}“ ist noch zu. Vor dem Öffnen Saalplan und Preise prüfen.", $"veranstaltungen/karten/{k.Id}"));
        }

        foreach (var s in await db.Q<Versammlung>().AsNoTracking().Where(s => s.VeranstaltungId == v.Id && s.BeendetDurchId == null).ToListAsync(abbruch))
        {
            var bis = (await Versammlungsrechte.RegelnAsync(db, v.EinheitId, Heute, abbruch)).LetzterEinladungstag(v.Tag(s));
            if (!await db.Q<Versammlungseinladung>().AnyAsync(e => e.VersammlungId == s.Id, abbruch))
            {
                hinweise.Add(new(bis < Heute ? "Für die Ladungsfrist der Versammlung ist es schon zu spät." : $"Die Einladung zur Versammlung muss spätestens am {bis:dd.MM.yyyy} hinaus. Wortlaut und Tagesordnung vorher prüfen.", $"versammlungen/{s.Id}"));
            }

            if (s.Onlinezugang is not null)
            {
                hinweise.Add(new("Der Link zur Videokonferenz stammt vom letzten Mal.", $"versammlungen/{s.Id}"));
            }
        }

        return hinweise;
    }
}
