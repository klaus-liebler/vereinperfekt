using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Datenschutz;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Teilhabe;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Suche;

namespace VereinPerfekt.Application.Mitglieder;

/// <summary>Zwei Einträge, die dieselbe Person sein könnten.</summary>
public sealed record Dublettenzeile(Guid LinksId, string Links, DateOnly? LinksGeboren, Guid RechtsId, string Rechts, DateOnly? RechtsGeboren, Vergleichsergebnis Ergebnis);

/// <summary>Zwei Einträge nebeneinander.</summary>
/// <param name="Vorschlag">Welcher bleiben sollte: der mit Anmeldung, sonst der ältere.</param>
/// <param name="Verschieden">Es ist festgehalten, dass es zwei Personen sind.</param>
public sealed record Dublettenvergleich(Personenblatt Links, Personenblatt Rechts, Vergleichsergebnis Ergebnis, Guid Vorschlag, bool Verschieden);

/// <summary>
/// Doppelte Personen finden, vergleichen und zusammenführen (UC-207, FA-233). Vergleich und Regeln kommen aus dem Baustein „Personen“ (coreperfect), das
/// Überführen der Tabellen aus <see cref="Umhaengen"/>. Nichts geschieht von selbst: Ein Mensch entscheidet, sieht vorher die Folgen und kann es im
/// Änderungsprotokoll zurücknehmen (<see cref="Personenruecknahme"/>).
/// </summary>
public sealed class DublettenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder, IFeldschutz feldschutz)
{
    /// <summary>Was von den allgemeinen Regeln in <see cref="Umhaengen"/> abweicht.</summary>
    private static readonly Dictionary<Type, Umhaengeregel> Regeln = new()
    {
        // Dieselbe Nummer oder Adresse einmal, jede andere kommt hinten dazu
        [typeof(Kontaktweg)] = new(
            (d, b) => ((Kontaktweg)d).Art == ((Kontaktweg)b).Art && Suchtext.Normalisieren(((Kontaktweg)d).Wert).Replace(" ", "", StringComparison.Ordinal) == Suchtext.Normalisieren(((Kontaktweg)b).Wert).Replace(" ", "", StringComparison.Ordinal),
            (neu, dort) =>
            {
                var k = (Kontaktweg)neu;
                while (dort.Cast<Kontaktweg>().Any(b => b.Art == k.Art && b.Reihenfolge == k.Reihenfolge && b.Ueberschneidet(k.GueltigVon, k.GueltigBis)))
                {
                    k.Reihenfolge++;
                }
            }),

        // Eine Person hat nur eine Hauptwohnung
        [typeof(Haushaltsmitgliedschaft)] = new((d, b) => ((Haushaltsmitgliedschaft)d).HaushaltId == ((Haushaltsmitgliedschaft)b).HaushaltId
            || (((Haushaltsmitgliedschaft)d).Hauptwohnung && ((Haushaltsmitgliedschaft)b).Hauptwohnung)),

        [typeof(Sorgebeziehung)] = new(ZeilenZusammenfuehren: true),
    };

    /// <summary>Bleibt beim doppelten Eintrag: die Entscheidung selbst und was nur ihn betraf.</summary>
    private static readonly HashSet<Type> Ohne = [typeof(Dublettenentscheidung), typeof(Datenschutzschritt)];

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public Task<Freigabe> DarfVerwaltenAsync(CancellationToken abbruch = default) => mitglieder.DarfVerwaltenAsync(abbruch);

    /// <summary>Der Eintrag, der heute gilt; nur anders als <paramref name="personId"/>, wenn dieser zusammengeführt wurde.</summary>
    public async Task<Guid> BleibendAsync(Guid personId, CancellationToken abbruch = default) => (await Personenverbleib.BleibendAsync(db, [personId], abbruch))[personId];

    /// <summary>Alle Paare, die dieselbe Person sein könnten, sichere zuerst; ohne die als verschieden festgehaltenen und ohne anonymisierte.</summary>
    public async Task<IReadOnlyList<Dublettenzeile>> ListeAsync(CancellationToken abbruch = default)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        var personen = (await Bestand.LadenAsync(db, Heute, abbruch)).Personen;
        foreach (var g in await GeschuetztAsync(null, abbruch))
        {
            personen.Remove(g);
        }

        var verschieden = (await db.Q<Dublettenentscheidung>().Where(d => d.Art == Dublettenart.Verschieden && d.BeendetDurchId == null)
            .Select(d => new { d.PersonId, d.AnderePersonId }).ToListAsync(abbruch)).Select(d => (d.PersonId, d.AnderePersonId)).ToHashSet();
        return [.. Personenindex<Guid>.Paare(personen.Values.Select(p => (p.Id, new Personenangaben(p.Vorname, p.Nachname, p.Geboren))), (a, b) => verschieden.Contains((a, b)))
            .Select(p => new Dublettenzeile(p.A, personen[p.A].Anzeige, personen[p.A].Geboren, p.B, personen[p.B].Anzeige, personen[p.B].Geboren, p.Ergebnis))];
    }

    /// <summary>Beide Einträge nebeneinander.</summary>
    public async Task<Dublettenvergleich> VergleichAsync(Guid links, Guid rechts, CancellationToken abbruch = default)
    {
        await PruefenAsync(links, rechts, abbruch);
        var (l, r) = (await AkteAsync(links, abbruch), await AkteAsync(rechts, abbruch));
        var zugaenge = await db.Q<Zugang>().AsNoTracking().Where(z => z.PersonId == links || z.PersonId == rechts).ToDictionaryAsync(z => z.PersonId, z => z.Kennung, abbruch);
        // Der Eintrag mit Anmeldung, dann der länger bestehende, dann die kleinere Mitgliedsnummer
        var vorschlag = new[] { l, r }.OrderBy(p => zugaenge.ContainsKey(p.PersonId) ? 0 : 1)
            .ThenBy(p => p.Mitgliedschaften.Select(m => m.Von).DefaultIfEmpty(DateOnly.MaxValue).Min()).ThenBy(p => p.Nummer ?? int.MaxValue).First().PersonId;
        var (a, b) = Paar(links, rechts);
        return new(Blatt(l, zugaenge.GetValueOrDefault(links)), Blatt(r, zugaenge.GetValueOrDefault(rechts)), Personenvergleich.Vergleichen(Angaben(l), Angaben(r)), vorschlag,
            await db.Q<Dublettenentscheidung>().AnyAsync(d => d.PersonId == a && d.AnderePersonId == b && d.Art == Dublettenart.Verschieden && d.BeendetDurchId == null, abbruch));
    }

    /// <summary>Was das Zusammenführen täte: ein Probelauf, der immer verworfen wird.</summary>
    public async Task<Zusammenfuehrungsvorschau> VorschauAsync(Guid doppelt, Guid bleibt, CancellationToken abbruch = default)
    {
        await PruefenAsync(doppelt, bleibt, abbruch);
        var name = await Personenverbleib.LetzteNamenAsync(db, [doppelt, bleibt], abbruch);
        var hinweise = await HinweiseAsync(doppelt, bleibt, abbruch);
        var posten = await Umhaengen.ProbeAsync(db, () => AusfuehrenAsync(doppelt, bleibt, db.NeuerVorgang("Probe", ausfuehrung, zeit), abbruch), abbruch);
        if (posten.Any(p => p.Tabelle == nameof(Forderung) && p.Verbleibt > 0))
        {
            hinweise.Add("Beide haben im selben Beitragslauf eine Forderung bekommen. Bitte danach prüfen, ob eine davon storniert werden muss.");
        }

        return new(name.GetValueOrDefault(doppelt, "?"), name.GetValueOrDefault(bleibt, "?"), Zeilen(posten, p => p.Uebernommen), Zeilen(posten, p => p.Entfaellt),
            Zeilen(posten, p => p.Verbleibt), hinweise);
    }

    /// <summary>
    /// Führt <paramref name="doppelt"/> in <paramref name="bleibt"/> zusammen. Was der bleibende Eintrag schon hat, gilt; der doppelte füllt nur Lücken.
    /// Danach steht der doppelte in keiner Liste mehr, seine Adresse führt zum bleibenden.
    /// </summary>
    public async Task<NaechsteSchritte> ZusammenfuehrenAsync(Guid doppelt, Guid bleibt, CancellationToken abbruch = default)
    {
        await PruefenAsync(doppelt, bleibt, abbruch);
        db.NeuBeginnen();
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(nameof(Dublettenentscheidung), abbruch);
        await PruefenAsync(doppelt, bleibt, abbruch);   // jemand könnte schneller gewesen sein
        // Kein Name im Vorgang: Er bliebe nach dem Anonymisieren stehen
        await AusfuehrenAsync(doppelt, bleibt, db.NeuerVorgang(Personenruecknahme.Art_, ausfuehrung, zeit), abbruch);
        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        var name = (await Personenverbleib.LetzteNamenAsync(db, [bleibt], abbruch)).GetValueOrDefault(bleibt, "Die Person");
        return NaechsteSchritte.Mit($"{name} gibt es jetzt nur noch einmal. Zurücknehmen geht im Änderungsprotokoll.",
            new Folgeschritt("Akte öffnen", $"personen/{bleibt}", true), new Folgeschritt("Weitere doppelte Einträge", "mitglieder/doppelte"), new Folgeschritt("Änderungsprotokoll", "verwaltung/protokoll"));
    }

    /// <summary>Hält fest, dass es zwei Personen sind (z. B. Zwillinge); das Paar erscheint nicht mehr.</summary>
    public async Task<NaechsteSchritte> VerschiedenAsync(Guid links, Guid rechts, CancellationToken abbruch = default)
    {
        await PruefenAsync(links, rechts, abbruch);
        db.NeuBeginnen();
        var (a, b) = Paar(links, rechts);
        if (!await db.Q<Dublettenentscheidung>().AnyAsync(d => d.PersonId == a && d.AnderePersonId == b && d.BeendetDurchId == null, abbruch))
        {
            db.Add(Entscheidung(a, b, Dublettenart.Verschieden, db.NeuerVorgang("Als verschiedene Personen festgehalten", ausfuehrung, zeit)));
            await db.SaveChangesAsync(abbruch);
        }

        return NaechsteSchritte.Mit("Festgehalten: Es sind zwei Personen. Das Paar erscheint nicht mehr in der Liste.", new Folgeschritt("Weitere doppelte Einträge", "mitglieder/doppelte", true));
    }

    private async Task<IReadOnlyList<Umhaengeposten>> AusfuehrenAsync(Guid doppelt, Guid bleibt, Vorgang vorgang, CancellationToken abbruch)
    {
        if (doppelt == ausfuehrung.PersonId)
        {
            throw new FachlicherFehler("EIGENER_EINTRAG", "Mit diesem Eintrag sind Sie gerade angemeldet, er muss bleiben. Bitte den anderen aufgehen lassen.");
        }

        var posten = await Umhaengen.AusfuehrenAsync(db, typeof(Person), doppelt, bleibt, vorgang, Regeln, Ohne, feldschutz, abbruch);
        // Zwei Anmeldungen: Die des doppelten Eintrags geht nicht mehr
        if (posten.Any(p => p.Tabelle == nameof(Zugang) && p.Verbleibt > 0))
        {
            var zugang = await db.Q<Zugang>().Where(z => z.PersonId == doppelt).Select(z => z.Id).SingleAsync(abbruch);
            var bisher = await db.Q<Zugangssperre>().Where(s => s.ZugangId == zugang && s.ErsetztDurchId == null).ToListAsync(abbruch);
            db.Anwenden(Zeitachse.Setzen(bisher, new Zugangssperre { ZugangId = zugang }, Heute, null, vorgang, Erfassungsart.AenderungAbDatum));
        }

        var (a, b) = Paar(doppelt, bleibt);
        foreach (var d in await db.Q<Dublettenentscheidung>().Where(d => d.PersonId == a && d.AnderePersonId == b && d.BeendetDurchId == null).ToListAsync(abbruch))
        {
            d.BeendetVon(vorgang);
        }

        // Der bisherige Eintrag zum Paar muss vor dem neuen beendet sein (Eindeutigkeit)
        await db.SaveChangesAsync(abbruch);
        db.Add(Entscheidung(doppelt, bleibt, Dublettenart.Zusammengefuehrt, vorgang));
        return posten;
    }

    private static Dublettenentscheidung Entscheidung(Guid person, Guid andere, Dublettenart art, Vorgang vorgang)
    {
        var d = new Dublettenentscheidung { PersonId = person, AnderePersonId = andere, Art = art };
        d.AngelegtVon(vorgang);
        return d;
    }

    private async Task PruefenAsync(Guid doppelt, Guid bleibt, CancellationToken abbruch)
    {
        (await DarfVerwaltenAsync(abbruch)).Sicherstellen();
        if (doppelt == bleibt)
        {
            throw new FachlicherFehler("DIESELBE", "Bitte zwei verschiedene Einträge wählen.");
        }

        if (await db.Q<Person>().CountAsync(p => p.Id == doppelt || p.Id == bleibt, abbruch) < 2)
        {
            throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");
        }

        if (await db.Q<Dublettenentscheidung>().AnyAsync(d => (d.PersonId == doppelt || d.PersonId == bleibt) && d.Art == Dublettenart.Zusammengefuehrt && d.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SCHON_ZUSAMMENGEFUEHRT", "Einer der beiden Einträge ist schon in einem anderen aufgegangen.");
        }

        if ((await GeschuetztAsync([doppelt, bleibt], abbruch)).Count > 0)
        {
            throw new FachlicherFehler("ANONYMISIERT", "Einer der beiden Einträge ist anonymisiert oder eingeschränkt und lässt sich nicht mehr zusammenführen.");
        }
    }

    /// <summary>Anonymisierte und eingeschränkte Personen.</summary>
    private Task<List<Guid>> GeschuetztAsync(IReadOnlyCollection<Guid>? von, CancellationToken abbruch) => Personenruecknahme.GeschuetztAsync(db, von, abbruch);

    private async Task<List<string>> HinweiseAsync(Guid doppelt, Guid bleibt, CancellationToken abbruch)
    {
        var hinweise = new List<string>();
        var kennung = await db.Q<Zugang>().Where(z => z.PersonId == doppelt || z.PersonId == bleibt).ToDictionaryAsync(z => z.PersonId, z => z.Kennung, abbruch);
        if (kennung.Count == 2)
        {
            hinweise.Add($"Beide haben eine Anmeldung. „{kennung[bleibt]}“ gilt weiter, „{kennung[doppelt]}“ wird gesperrt.");
        }

        var nummer = await db.Q<Mitgliedsnummer>().Where(n => n.PersonId == doppelt || n.PersonId == bleibt).ToDictionaryAsync(n => n.PersonId, n => n.Nummer, abbruch);
        if (nummer.Count == 2)
        {
            hinweise.Add($"Es gilt die Mitgliedsnummer {nummer[bleibt]}; {nummer[doppelt]} wird nicht neu vergeben.");
        }

        var profil = await db.Q<Teilhabeangabe>().Where(a => a.PersonId == doppelt || a.PersonId == bleibt).Select(a => a.PersonId).Distinct().CountAsync(abbruch);
        if (profil == 2)
        {
            hinweise.Add("Beide haben ein Teilhabeprofil. Zu jeder Frage gilt die neuere Angabe; bitte die Familie danach um einen Blick darauf bitten.");
        }

        return hinweise;
    }

    /// <summary>Überschriften wie in der Datenauskunft, z. B. „Mitgliedschaften (2)“.</summary>
    private static List<string> Zeilen(IReadOnlyList<Umhaengeposten> posten, Func<Umhaengeposten, int> zahl) =>
        [.. posten.Where(p => zahl(p) > 0).Select(p => $"{Personendaten.Bereiche.First(b => b.Tabelle == p.Tabelle).Ueberschrift} ({zahl(p)})")];

    private async Task<Personenakte> AkteAsync(Guid id, CancellationToken abbruch) =>
        await mitglieder.AkteAsync(id, Heute, abbruch) ?? throw new FachlicherFehler("PERSON_UNBEKANNT", "Diese Person gibt es nicht.");

    private static Personenangaben Angaben(Personenakte p) => new(p.Name?.Vorname ?? "", p.Name?.Nachname ?? "", p.Kern?.Geburtsdatum);

    private static Personenblatt Blatt(Personenakte p, string? kennung) => new(p.PersonId, p.Name?.Anzeigename ?? "(ohne Namen)", $"personen/{p.PersonId}",
    [
        Personenangabe.Mit("Vorname", p.Name?.Vorname),
        Personenangabe.Mit("Nachname", p.Name?.Nachname),
        Personenangabe.Mit("Geburtstag", p.Kern?.Geburtsdatum.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)),
        Personenangabe.Mit("Mitgliedsnummer", p.Nummer?.ToString(CultureInfo.InvariantCulture)),
        Personenangabe.Mit("Anschrift", p.Anschrift is { } a ? $"{a.Strasse}, {a.Postleitzahl} {a.Ort}" : null),
        .. p.Kontakte.GroupBy(k => k.Art).Select(g => new Personenangabe(Anzeige.Text(g.Key), [.. g.Select(k => k.Wert)])),
        new("Mitgliedschaften", [.. p.Mitgliedschaften.Select(m => $"{m.Einheit}, {Anzeige.Text(m.Status)}, {Zeitraum(m.Von, m.Bis)}")]),
        new("Funktionen", [.. p.Funktionen.Select(f => $"{Anzeige.Text(f.Rolle)}, {f.Einheit}, {Zeitraum(f.Von, f.Bis)}")]),
        new("Familie", [.. p.Familie.Select(f => $"{f.AndererName}, {f.Beschreibung}")]),
        Personenangabe.Mit("Anmeldung", kennung),
    ]);

    private static string Zeitraum(DateOnly von, DateOnly? bis) => bis is { } b
        ? string.Create(CultureInfo.InvariantCulture, $"{von:dd.MM.yyyy} bis {b.AddDays(-1):dd.MM.yyyy}")
        : string.Create(CultureInfo.InvariantCulture, $"seit {von:dd.MM.yyyy}");

    /// <summary>In der Reihenfolge der Datenbank, wie die Prüfbedingung der Tabelle sie verlangt.</summary>
    private static (Guid, Guid) Paar(Guid a, Guid b) => string.CompareOrdinal(a.ToString(), b.ToString()) < 0 ? (a, b) : (b, a);
}

/// <summary>Nimmt „Personen zusammengeführt“ zurück (FA-233): Beide Einträge gibt es wieder, jeder mit dem Stand von vorher.</summary>
public sealed class Personenruecknahme(Datenbank db, IFeldschutz feldschutz) : IFachlicheRuecknahme
{
    public const string Art_ = "Personen zusammengeführt";

    public string Art => Art_;

    public async Task ZuruecknehmenAsync(Vorgang vorgang, Vorgang ruecknahme, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        ArgumentNullException.ThrowIfNull(ruecknahme);
        var d = await db.Q<Dublettenentscheidung>().SingleAsync(x => x.AngelegtDurchId == vorgang.Id, abbruch);
        if (await db.Q<Dublettenentscheidung>().AnyAsync(x => x.PersonId == d.AnderePersonId && x.Art == Dublettenart.Zusammengefuehrt && x.BeendetDurchId == null, abbruch))
        {
            throw new FachlicherFehler("SPAETER_GEAENDERT", "Der bleibende Eintrag wurde inzwischen selbst zusammengeführt. Bitte zuerst das spätere Zusammenführen zurücknehmen.");
        }

        if ((await GeschuetztAsync(db, [d.PersonId, d.AnderePersonId], abbruch)).Count > 0)
        {
            throw new FachlicherFehler("ANONYMISIERT", "Die Person ist inzwischen anonymisiert oder eingeschränkt. Das Zusammenführen lässt sich nicht mehr zurücknehmen.");
        }

        // Erst das Zusammenführen beenden, dann darf eine frühere Entscheidung zum selben Paar wieder gelten
        d.BeendetVon(ruecknahme);
        await db.SaveChangesAsync(abbruch);
        await Umhaengen.ZuruecknehmenAsync(db, d.PersonId, d.AnderePersonId, vorgang.Id, ruecknahme, abbruch, feldschutz);
    }

    internal static Task<List<Guid>> GeschuetztAsync(Datenbank db, IReadOnlyCollection<Guid>? von, CancellationToken abbruch) =>
        db.Q<Datenschutzschritt>().Where(s => (s.Art == Datenschutzart.Anonymisiert || s.Art == Datenschutzart.Eingeschraenkt) && (von == null || von.Contains(s.PersonId)))
            .Select(s => s.PersonId).Distinct().ToListAsync(abbruch);
}
