using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Versammlungen;

/// <param name="FertigAm">Stand der jüngsten Datei; leer = noch kein Protokoll.</param>
/// <param name="Veraltet">Seitdem wurde mitgeschrieben oder berichtigt.</param>
/// <param name="Fertigstellen">Darf das Protokoll fertigstellen.</param>
/// <param name="Beschluesse">Beschlüsse in der Sammlung aus dieser Versammlung.</param>
/// <param name="Unterschriften">Wer das Protokoll unterschreibt und wer es auf dem Bildschirm schon getan hat; leer ohne Protokoll.</param>
public sealed record Protokollstand(DateTimeOffset? FertigAm, bool Veraltet, Freigabe Fertigstellen, int Beschluesse, IReadOnlyList<Unterschriftsstand> Unterschriften);

/// <param name="Darf">Hier unterschreiben: die Person selbst oder auf dem Gerät der Leitung.</param>
public sealed record Unterschriftsstand(Guid PersonId, string Name, string Aufgaben, DateTimeOffset? Am, bool Darf);

/// <summary>Protokoll aus Mitschrift und Abstimmungen (UC-1206) und Übernahme der Beschlüsse in die Sammlung (UC-1207).</summary>
public sealed class ProtokollDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, SitzungsDienst sitzungen, IPdfErzeuger pdf)
{
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public async Task<Protokollstand> StandAsync(Guid versammlungId, CancellationToken abbruch = default) => await StandAsync(await sitzungen.AnsichtAsync(versammlungId, abbruch), abbruch);

    private async Task<Protokollstand> StandAsync(Sitzungsansicht a, CancellationToken abbruch)
    {
        var datei = await JuengstesAsync(a.Id, abbruch);
        var fertig = datei?.Zeitpunkt;
        var schon = datei is null ? [] : await UnterschriftenAsync(datei.Value.Id, abbruch);
        var punkte = a.Punkte.Select(p => p.Id).ToList();
        var veraltet = fertig is { } am && await db.Q<Tagesordnungspunkt>().AnyAsync(p => punkte.Contains(p.Id) && p.GeaendertDurch!.Zeitpunkt > am, abbruch);
        return new(fertig, veraltet, !a.Leiten.Erlaubt ? a.Leiten : a.Stand == Versammlungsstand.Geschlossen ? Freigabe.Ja : Freigabe.Nein("LAEUFT_NOCH", "Das Protokoll lässt sich nach dem Ende der Versammlung fertigstellen."),
            await db.Q<Beschluss>().CountAsync(b => db.Q<Abstimmung>().Any(x => x.Id == b.AbstimmungId && punkte.Contains(x.TagesordnungspunktId)), abbruch),
            datei is null ? [] : Unterzeichnende(a).Select(u => new Unterschriftsstand(u.PersonId, u.Name, Aufgaben(u.Aufgaben), schon.FirstOrDefault(x => x.PersonId == u.PersonId)?.Vorgang.Zeitpunkt,
                !veraltet && (u.PersonId == ausfuehrung.PersonId || a.Leiten.Erlaubt) && schon.All(x => x.PersonId != u.PersonId))).ToList());
    }

    private async Task<(Guid Id, DateTimeOffset Zeitpunkt)?> JuengstesAsync(Guid versammlungId, CancellationToken abbruch) =>
        await db.Q<Versammlungsprotokoll>().Where(p => p.VersammlungId == versammlungId).OrderByDescending(p => p.Vorgang.Zeitpunkt).ThenByDescending(p => p.Id).Select(p => new { p.Id, p.Vorgang.Zeitpunkt }).FirstOrDefaultAsync(abbruch)
            is { } p ? (p.Id, p.Zeitpunkt) : null;

    private Task<List<Protokollunterschrift>> UnterschriftenAsync(Guid protokollId, CancellationToken abbruch) =>
        db.Q<Protokollunterschrift>().AsNoTracking().Include(u => u.Vorgang).Where(u => u.VersammlungsprotokollId == protokollId).ToListAsync(abbruch);

    private static string Aufgaben(IEnumerable<Versammlungsaufgabe> aufgaben) => string.Join(" und ", aufgaben.Select(y => Anzeige.Text(y)));

    /// <summary>
    /// Unterschrift auf dem Bildschirm unter die jüngste Fassung (FA-1205). Unterschreiben sollen alle, die geleitet oder Protokoll geführt haben; auf dem Gerät der Leitung geht es
    /// auch ohne eigene Anmeldung, dann nennt das Unterschriftenblatt das Gerät. Eine berichtigte Fassung braucht neue Unterschriften.
    /// </summary>
    public async Task<NaechsteSchritte> UnterschreibenAsync(Guid versammlungId, Guid personId, DateTimeOffset fassung, byte[] bild, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(bild);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Protokoll {versammlungId}", abbruch);
        var stand = await StandAsync(versammlungId, abbruch);
        if (stand.Unterschriften.FirstOrDefault(u => u.PersonId == personId) is not { Darf: true } u || stand.FertigAm != fassung)
        {
            throw new FachlicherFehler("NICHT_UNTERSCHREIBEN", stand.FertigAm != fassung ? "Es gibt inzwischen eine neue Fassung des Protokolls. Bitte neu laden und lesen."
                : stand.Veraltet ? "Der Text wurde nach dem Fertigstellen geändert. Bitte zuerst eine berichtigte Fassung erstellen."
                : "Unterschreiben können nur Versammlungsleitung und Protokollführung, jede Person einmal.");
        }

        if (bild.Length is 0 or > Protokollunterschrift.HoechstensBytes || Dateiformate.Erkennen(bild) != Dateiformat.Png)
        {
            throw new FachlicherFehler("BILD_UNGUELTIG", "Die Unterschrift ist nicht angekommen. Bitte noch einmal unterschreiben.");
        }

        var neu = new Protokollunterschrift { VersammlungsprotokollId = (await JuengstesAsync(versammlungId, abbruch))!.Value.Id, PersonId = personId, Bild = bild };
        neu.Durch(db.NeuerVorgang("Protokoll unterschrieben", ausfuehrung, zeit));
        db.Add(neu);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        var offen = stand.Unterschriften.Where(x => x.Am is null && x.PersonId != personId).Select(x => x.Name).ToList();
        return NaechsteSchritte.Mit($"{u.Name} hat unterschrieben. " + (offen.Count == 0 ? "Damit ist das Protokoll vollständig." : $"Es fehlt noch: {string.Join(", ", offen)}."));
    }

    /// <summary>Erzeugt die Datei zum Unterschreiben. Beim ersten Mal kommen die Beschlüsse in die Sammlung; eine Berichtigung braucht einen Grund.</summary>
    public async Task<NaechsteSchritte> FertigstellenAsync(Guid versammlungId, string? grund, CancellationToken abbruch = default)
    {
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Protokoll {versammlungId}", abbruch);
        var a = await sitzungen.AnsichtAsync(versammlungId, abbruch);
        var stand = await StandAsync(a, abbruch);
        stand.Fertigstellen.Sicherstellen();
        grund = stand.FertigAm is null ? null : VersammlungsDienst.Kurz(grund, "Das Protokoll ist schon fertig. Bitte sagen, was berichtigt ist");
        var vorgang = db.NeuerVorgang(stand.FertigAm is null ? "Protokoll fertiggestellt" : "Protokoll berichtigt", ausfuehrung, zeit, grund);
        var neu = new Versammlungsprotokoll { VersammlungId = versammlungId, Inhalt = pdf.Erzeugen(await SchriftstueckAsync(a, grund, abbruch)) };
        neu.Durch(vorgang);
        db.Add(neu);
        var gefasst = a.Punkte.Where(p => p.Art != Punktart.Formalie).SelectMany(p => p.Abstimmungen).Where(x => x is { Sitze: null, Ergebnis.Angenommen: true }).Select(x => x.Id).ToList();
        var vorhanden = await db.Q<Beschluss>().Where(b => b.AbstimmungId != null && gefasst.Contains(b.AbstimmungId.Value)).Select(b => b.AbstimmungId!.Value).ToListAsync(abbruch);
        var punkte = a.Punkte.Select(p => p.Id).ToList();
        var vertraulich = await db.Q<Vertraulichkeit>().AsNoTracking().Where(x => x.BeendetDurchId == null && punkte.Contains(x.TagesordnungspunktId!.Value)).ToDictionaryAsync(x => x.TagesordnungspunktId!.Value, abbruch);
        var gremium = await db.Q<Versammlung>().AnyAsync(v => v.Id == versammlungId && db.Q<Veranstaltung>().Any(r => r.Id == v.VeranstaltungId
            && db.Gueltig<Einheitsangaben>(Vereinszeit.Heute(zeit)).Any(e => e.EinheitId == r.EinheitId && e.Art == Einheitsart.Gremium)), abbruch);
        var offen = 0;
        foreach (var x in gefasst.Except(vorhanden))
        {
            var b = new Beschluss { AbstimmungId = x };
            b.AngelegtVon(vorgang);
            db.Add(b);
            var punkt = a.Punkte.Single(p => p.Abstimmungen.Any(y => y.Id == x));
            // Wen ein Gremium in ein Amt holt, ist eine Personalangelegenheit, auch wenn nur mit Ja oder Nein abgestimmt wurde
            if ((vertraulich.GetValueOrDefault(punkt.Id) ?? (gremium && punkt.Art.IstWahl() ? new Vertraulichkeit { Thema = Vertraulichkeitsthema.Personal } : null)) is { } v)
            {
                BeschlussDienst.Uebernehmen(db, b, v, vorgang);
            }
            else
            {
                offen++;
            }
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit("Das Protokoll ist fertig. Jetzt fehlen die Unterschriften, hier auf dem Bildschirm oder auf Papier." + (gefasst.Count > vorhanden.Count ? $" Beschlüsse in die Sammlung übernommen: {gefasst.Count - vorhanden.Count}{(gremium ? $", davon für alle Mitglieder lesbar: {offen}" : "")}." : ""),
            a.Punkte.Any(p => p.Art == Punktart.Satzungsaenderung && p.Abstimmungen.Any(x => gefasst.Contains(x.Id)))
                ? new Folgeschritt("Neue Satzung zum Vereinsregister anmelden, nach der Eintragung in Kraft setzen", "/ordnungen", true)
                : new Folgeschritt("Beschlüsse", "/beschluesse", false));
    }

    /// <summary>Jüngstes Protokoll; lesen dürfen es alle, die zur Versammlung gehören.</summary>
    public async Task<(string Name, byte[] Inhalt)> DateiAsync(Guid versammlungId, CancellationToken abbruch = default)
    {
        var a = await sitzungen.AnsichtAsync(versammlungId, abbruch);
        var id = (await JuengstesAsync(versammlungId, abbruch) ?? throw new FachlicherFehler("KEIN_PROTOKOLL", "Das Protokoll ist noch nicht fertig.")).Id;
        var inhalt = await db.Q<Versammlungsprotokoll>().Where(p => p.Id == id).Select(p => p.Inhalt).SingleAsync(abbruch);
        if (await UnterschriftenAsync(id, abbruch) is { Count: > 0 } unterschriften)
        {
            var namen = await Versammlungsrechte.NamenAsync(db, Heute, unterschriften.Select(u => u.Vorgang.HandelndePersonId).OfType<Guid>().Distinct().ToList(), abbruch);
            var wer = Unterzeichnende(a).ToDictionary(u => u.PersonId);
            inhalt = pdf.MitUnterschriften(inhalt, $"Unterschriften zum Protokoll: {a.Name}, {a.Datum:dd.MM.yyyy}", unterschriften.OrderBy(u => u.Vorgang.Zeitpunkt).Select(u => new Unterschriftszeile(wer[u.PersonId].Name, Aufgaben(wer[u.PersonId].Aufgaben),
                $"am {Vereinszeit.Lokal(u.Vorgang.Zeitpunkt):dd.MM.yyyy} um {Uhr(u.Vorgang.Zeitpunkt)} Uhr" + (u.Vorgang.HandelndePersonId is { } h && h != u.PersonId ? $", auf dem Gerät von {namen.GetValueOrDefault(h, "?")}" : ""), u.Bild)).ToList());
        }

        return ($"protokoll-{a.Datum:yyyy-MM-dd}.pdf", inhalt);
    }

    /// <summary>Liste der Anwesenden mit Uhrzeiten, nur für Leitung und Vorstand; im Protokoll stehen bei Mitgliederversammlungen nur Zahlen.</summary>
    public async Task<(string Name, byte[] Inhalt)> AnwesenheitslisteAsync(Guid versammlungId, CancellationToken abbruch = default)
    {
        var a = await sitzungen.AnsichtAsync(versammlungId, abbruch);
        a.Leiten.Sicherstellen();
        var teilnahmen = await db.Q<Versammlungsteilnahme>().AsNoTracking().Include(t => t.AngelegtDurch).Include(t => t.BeendetDurch).Where(t => t.VersammlungId == versammlungId).ToListAsync(abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, teilnahmen.SelectMany(t => new[] { t.PersonId, t.BevollmaechtigtePersonId ?? t.PersonId }).Distinct().ToList(), abbruch);
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        return ($"anwesenheit-{a.Datum:yyyy-MM-dd}.pdf", pdf.Erzeugen(new Schriftstueck(absender, [], $"{ort}, {Heute:dd.MM.yyyy}", $"Anwesenheitsliste: {a.Name}",
            [new($"{a.Datum.ToString("dddd, d. MMMM yyyy", Deutsch)}. Die Liste enthält personenbezogene Daten und gehört nur zu den Unterlagen des Vorstands.")],
            [new("Anwesende", ["Name", "Teilnahme", "Von", "Bis"], teilnahmen.OrderBy(t => namen.GetValueOrDefault(t.PersonId, "?"), StringComparer.CurrentCulture).ThenBy(t => t.AngelegtDurch.Zeitpunkt)
                .Select(t => (IReadOnlyList<string>)[namen.GetValueOrDefault(t.PersonId, "?"), t.BevollmaechtigtePersonId is { } b ? $"Vollmacht an {namen.GetValueOrDefault(b, "?")}" : t.Online ? "online" : "vor Ort",
                    Uhr(t.AngelegtDurch.Zeitpunkt), t.BeendetDurch is { } e ? Uhr(e.Zeitpunkt) : a.GeschlossenAm is { } g ? Uhr(g) : ""]).ToList())])));
    }

    private async Task<Schriftstueck> SchriftstueckAsync(Sitzungsansicht a, string? grund, CancellationToken abbruch)
    {
        var v = await db.Q<Versammlung>().AsNoTracking().SingleAsync(x => x.Id == a.Id, abbruch);
        var r = await db.Q<Veranstaltung>().AsNoTracking().SingleAsync(x => x.Id == v.VeranstaltungId, abbruch);
        var einheit = await db.Gueltig<Einheitsangaben>(a.Datum).SingleAsync(e => e.EinheitId == a.EinheitId, abbruch);
        var einladungen = await db.Q<Versammlungseinladung>().Where(e => e.VersammlungId == a.Id).OrderBy(e => e.Vorgang.Zeitpunkt).Select(e => e.Vorgang.Zeitpunkt).ToListAsync(abbruch);
        var frist = (await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Stimmzettel;
        var (absender, ort) = await Briefe.BriefkopfAsync(db, Heute, abbruch);
        var text = new List<Absatz>
        {
            new($"{einheit.Name}\n{a.Datum.ToString("dddd, d. MMMM yyyy", Deutsch)}, {Uhr(a.EroeffnetAm!.Value)} bis {Uhr(a.GeschlossenAm!.Value)} Uhr\nOrt: {r.OrtVon(v)} ({Anzeige.Text(v.Form)})\n{string.Join("\n", Aufgaben(a))}"),
            new($"Eingeladen am {string.Join(", ", einladungen.Select(e => Vereinszeit.Lokal(e).ToString("dd.MM.yyyy", Deutsch)).Distinct())}. "
                + (a.Punkte.All(p => p.ZuSpaet) ? "Die Ladungsfrist war nicht eingehalten. " : "")
                + $"Zu Beginn waren {a.StimmenZuBeginn} von {a.Stimmberechtigte} Stimmen anwesend oder vertreten, nötig waren {a.NoetigeStimmen}. Die Versammlung war {(a.StimmenZuBeginn >= a.NoetigeStimmen ? "" : "zu Beginn nicht ")}beschlussfähig."),
        };
        if (einheit.Art == Einheitsart.Gremium)
        {
            text.Add(new($"Anwesend: {string.Join(", ", a.Anwesende.Select(p => p.Name + (p.VertretenDurch is { } b ? $" (vertreten durch {b})" : "")))}"));
        }

        foreach (var p in a.Punkte)
        {
            text.Add(new($"{p.Nummer}. {p.Titel}", Fett: true));
            if (p.ZuSpaet && !a.Punkte.All(x => x.ZuSpaet))
            {
                text.Add(new("Dieser Punkt war nicht rechtzeitig in der Einladung angekündigt.", Klein: true));
            }

            if (p.Protokolltext is { } t)
            {
                text.Add(new(t));
            }

            text.AddRange(p.Abstimmungen.Where(x => !x.Offen).Select(x => new Absatz(Ergebnis(x))));
            text.AddRange(p.Abstimmungen.Where(x => !x.Offen && x.OhneStimme.Count > 0).Select(x => new Absatz($"Nicht mitgestimmt haben, weil es um sie selbst ging (§ 34 BGB): {string.Join(", ", x.OhneStimme.Select(p => p.Name))}.")));
            text.AddRange(p.Abstimmungen.SelectMany(x => x.Anteile).Select(x => new Absatz($"Vorgabe der Satzung, mindestens {x.Noetig} {x.Wer}: {(x.Erreicht ? "erreicht" : "nicht erreicht")}.", Klein: true)));
            text.AddRange(p.Abstimmungen.Where(x => !x.Offen && x.Urne is not null).Select(x => new Absatz(
                $"Geheim am Handy mit verdeckter Unterschrift (RFC 9474): {x.Urne!.Ausgegeben} Stimmzettel ausgegeben, {x.Abgegeben} abgegeben. Sie bleiben ohne Namen {frist} Tage zum Nachzählen gespeichert.", Klein: true)));
            if (p.Stand == Punktstand.Vertagt)
            {
                text.Add(new("Vertagt auf die nächste Versammlung."));
            }
        }

        if (grund is not null)
        {
            text.Add(new($"Berichtigte Fassung vom {Heute:dd.MM.yyyy}: {grund}", Klein: true));
        }

        text.AddRange(Unterzeichnende(a).Select(x => $"{x.Name}, {Aufgaben(x.Aufgaben)}").Select(x => new Absatz($"\n\n______________________________\n{x}")));
        return new(absender, [], $"{ort}, {Heute:dd.MM.yyyy}", $"Protokoll: {a.Name}", text);
    }

    /// <summary>Alle, die geleitet oder Protokoll geführt haben, je Person einmal.</summary>
    internal static List<(Guid PersonId, string Name, IReadOnlyList<Versammlungsaufgabe> Aufgaben)> Unterzeichnende(Sitzungsansicht a) =>
        a.Aufgaben.GroupBy(x => x.PersonId).Select(g => (g.Key, g.First().Name, Liste: (IReadOnlyList<Versammlungsaufgabe>)g.Select(x => x.Aufgabe).Distinct().Order().ToList())).OrderBy(x => x.Liste[0]).ToList();

    /// <summary>„Leitung: …“, bei einem Wechsel mit Uhrzeiten.</summary>
    private static IEnumerable<string> Aufgaben(Sitzungsansicht a) => a.Aufgaben.GroupBy(x => x.Aufgabe).OrderBy(g => g.Key).Select(g => $"{Anzeige.Text(g.Key)}: "
        + string.Join(", ", g.Select(x => g.Count() == 1 && g.Key != Versammlungsaufgabe.Wahlleitung ? x.Name : $"{x.Name} ({Uhr(x.Von)} bis {Uhr(x.Bis ?? a.GeschlossenAm!.Value)} Uhr)")));

    /// <summary>Abstimmung in Worten, für Protokoll und Beschlusssammlung gleich.</summary>
    internal static string Ergebnis(Abstimmungsansicht a)
    {
        var zahlen = string.Join(", ", a.Optionen.Where(o => o.Stimmen is not null).Select(o => $"{o.Name} {o.Stimmen}"));
        var wie = $"{zahlen} ({Anzeige.Text(a.Verfahren)}{(a.Auswahl || a.Listenwahl ? "" : $", nötig: {Anzeige.Text(a.Mehrheit)}")})";
        if (a.Sitze is null)
        {
            return $"Beschluss: {a.Text}\n{(a.Ergebnis!.Angenommen ? "Angenommen" : "Abgelehnt")}: {wie}";
        }

        var gewaehlt = a.Optionen.Where(o => o.Gewaehlt).Select(o => $"{o.Name} ({o.Angenommen switch { true => "nimmt die Wahl an", false => "nimmt die Wahl nicht an", _ => "Annahme offen" }})").ToList();
        return $"{(a.Text.StartsWith("Wahl", StringComparison.Ordinal) ? "" : "Wahl: ")}{a.Text}\n{wie}\n{(gewaehlt.Count > 0 ? $"Gewählt: {string.Join(", ", gewaehlt)}" : a.Ergebnis!.Stichwahl.Count > 0 ? "Niemand hat die nötige Mehrheit, es folgt eine Stichwahl." : "Niemand ist gewählt.")}";
    }

    private static string Uhr(DateTimeOffset z) => Vereinszeit.Lokal(z).ToString("HH:mm", Deutsch);
}
