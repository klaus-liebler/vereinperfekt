using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Umfragen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using CorePerfect.Abstimmungen;

namespace VereinPerfekt.Application.Umfragen;

/// <summary>
/// Umfragen und Terminfindung (UC-407, FA-408, WK-1120). Fragen darf, wer in der Einheit für die anderen handelt (Leitung, im Gremium jedes Mitglied); antworten jedes Mitglied der
/// Einheit und ihrer Untergruppen, für Kinder auch die Eltern. Namen sieht nur, wer fragen dürfte; bei anonymen Umfragen niemand.
/// </summary>
public sealed class UmfrageDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Postausgang postausgang) : IUmfragequelle
{
    private DateOnly Heute => Vereinszeit.Heute(zeit);

    private Guid Angemeldet() => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    private static FachlicherFehler Unbekannt() => new("UNBEKANNT", "Diese Umfrage gibt es nicht (mehr), oder sie richtet sich nicht an Sie.", abhilfe: new("Umfragen", "umfragen"));

    /// <summary>Mitglieder je Einheit samt Untergruppen; im Gremium, wer dort ein Amt hat.</summary>
    private sealed class Gefragte(Dictionary<Guid, Einheitsangaben> einheiten, ILookup<Guid, Guid> mitglieder, ILookup<Guid, Guid> aemter)
    {
        private readonly Dictionary<Guid, Guid?> eltern = einheiten.ToDictionary(e => e.Key, e => e.Value.UebergeordneteEinheitId);
        private readonly Dictionary<Guid, HashSet<Guid>> fertig = [];

        public IReadOnlyDictionary<Guid, Einheitsangaben> Einheiten => einheiten;

        public HashSet<Guid> In(Guid einheit)
        {
            if (!fertig.TryGetValue(einheit, out var personen))
            {
                fertig[einheit] = personen = einheiten.GetValueOrDefault(einheit) is not { } e ? []
                    : e.Art == Einheitsart.Gremium ? [.. aemter[einheit]]
                    : einheiten.Keys.Where(k => k == einheit || Domain.Termine.Terminplan.Gehoert(k, einheit, eltern)).SelectMany(k => mitglieder[k]).ToHashSet();
            }

            return personen;
        }
    }

    private static async Task<Gefragte> GefragteAsync(Datenbank db, DateOnly heute, CancellationToken abbruch) => new(
        await db.Gueltig<Einheitsangaben>(heute).AsNoTracking().ToDictionaryAsync(e => e.EinheitId, abbruch),
        (await db.Gueltig<Mitgliedschaft>(heute).Select(m => new { m.EinheitId, m.PersonId }).ToListAsync(abbruch)).ToLookup(m => m.EinheitId, m => m.PersonId),
        (await db.Gueltig<Funktion>(heute).Where(f => f.Rolle != Rolle.Kassenpruefung).Select(f => new { f.EinheitId, f.PersonId }).ToListAsync(abbruch)).ToLookup(f => f.EinheitId, f => f.PersonId));

    /// <summary>Für wen jemand antworten darf: sich selbst und alle, deren Post die Person bekommt.</summary>
    private static async Task<List<Guid>> FuerAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch) =>
        (await Familienrechte.VertretungenAsync(db, heute, s => s.PersonId == ich, abbruch)).Where(v => v.Befugnisse.Contains(Befugnis.Zustellung)).Select(v => v.KindId).Prepend(ich).Distinct().ToList();

    /// <summary>Wer schon geantwortet hat, je Umfrage; namentlich und anonym.</summary>
    private static async Task<ILookup<Guid, Guid>> BeantwortetAsync(Datenbank db, IReadOnlyCollection<Guid> umfragen, CancellationToken abbruch) =>
        (await (from a in db.Q<Umfrageantwort>()
                join p in db.Q<Umfragepunkt>() on a.UmfragepunktId equals p.Id
                where umfragen.Contains(p.UmfrageId)
                select new { p.UmfrageId, a.PersonId }).Distinct().ToListAsync(abbruch))
        .Concat(await db.Q<Stimmvermerk>().Where(v => v.UmfrageId != null && umfragen.Contains(v.UmfrageId.Value)).Select(v => new { UmfrageId = v.UmfrageId!.Value, v.PersonId }).ToListAsync(abbruch))
        .ToLookup(x => x.UmfrageId, x => x.PersonId);

    // ---- Ansehen ----

    public async Task<Umfragenuebersicht> UmfragenAsync(CancellationToken abbruch = default)
    {
        var ich = Angemeldet();
        var gefragte = await GefragteAsync(db, Heute, abbruch);
        var leitet = await Versammlungsrechte.HandelndAsync(db, ich, Heute, abbruch);
        var fuer = await FuerAsync(db, ich, Heute, abbruch);
        var sichtbar = (await db.Q<Umfrage>().AsNoTracking().Include(u => u.AngelegtDurch).Where(u => u.BeendetDurchId == null).ToListAsync(abbruch))
            .Where(u => Leitet(leitet, u.EinheitId) || gefragte.In(u.EinheitId).Overlaps(fuer)).ToList();
        var zeilen = await ZeilenAsync(sichtbar, gefragte, fuer, abbruch);
        return new(zeilen.OrderBy(z => z.Beendet).ThenByDescending(z => z.Fehlt).ThenBy(z => z.Beendet ? -z.Frist.DayNumber : z.Frist.DayNumber).ToList(),
            gefragte.Einheiten.Values.Where(e => Leitet(leitet, e.EinheitId)).Select(e => new Umfragekreis(e.EinheitId, e.Name, gefragte.In(e.EinheitId).Count)).Where(k => k.Personen > 0)
                .OrderBy(k => k.Name, StringComparer.CurrentCulture).ToList());
    }

    private static bool Leitet(HashSet<Guid>? leitet, Guid einheit) => leitet is null || leitet.Contains(einheit);

    private async Task<List<Umfragezeile>> ZeilenAsync(IReadOnlyCollection<Umfrage> umfragen, Gefragte gefragte, List<Guid> fuer, CancellationToken abbruch)
    {
        var beantwortet = await BeantwortetAsync(db, umfragen.Select(u => u.Id).ToList(), abbruch);
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, umfragen.Select(u => u.AngelegtDurch.HandelndePersonId).OfType<Guid>().Distinct().ToList(), abbruch);
        return umfragen.Select(u =>
        {
            var (kreis, da, laeuft) = (gefragte.In(u.EinheitId), beantwortet[u.Id].ToHashSet(), u.Laeuft(Heute));
            return new Umfragezeile(u.Id, u.Titel, gefragte.Einheiten.GetValueOrDefault(u.EinheitId)?.Name ?? "aufgelöste Gruppe", u.Art, u.Anonym, u.Frist, !laeuft,
                laeuft && fuer.Any(p => kreis.Contains(p) && !da.Contains(p)), da.Count, laeuft ? kreis.Union(da).Count() : null,
                u.AngelegtDurch.HandelndePersonId is { } p ? namen.GetValueOrDefault(p, "?") : "?");
        }).ToList();
    }

    public async Task<Umfrageansicht> UmfrageAsync(Guid id, CancellationToken abbruch = default)
    {
        var (u, gefragte, fuer, leiten) = await LadenAsync(id, abbruch);
        var kopf = (await ZeilenAsync([u], gefragte, fuer, abbruch))[0];
        var punkte = await PunkteAsync(id, abbruch);
        var ids = punkte.Select(p => p.Id).ToList();
        var antworten = await db.Q<Umfrageantwort>().AsNoTracking().Where(a => ids.Contains(a.UmfragepunktId)).ToListAsync(abbruch);
        var kreis = gefragte.In(u.EinheitId);
        var da = (await BeantwortetAsync(db, [id], abbruch))[id].ToHashSet();
        var offen = leiten && !kopf.Beendet ? kreis.Except(da).ToList() : [];
        var ich = Angemeldet();
        var namen = await Versammlungsrechte.NamenAsync(db, Heute, fuer.Concat(offen).Concat(leiten ? antworten.Select(a => a.PersonId) : []).Distinct().ToList(), abbruch);
        string Name(Guid p) => namen.GetValueOrDefault(p, "?");

        var optionen = punkte.Select(p => new Umfrageoption(p.Id, p.Bezeichnung, p.Tag is { } t ? t.ToDateTime(p.Beginn ?? TimeOnly.MinValue) : null)).ToList();
        var je = antworten.ToLookup(a => a.UmfragepunktId);
        int Zahl(Guid punkt, Umfragewahl w) => je[punkt].Count(a => a.Wahl == w);
        IReadOnlyList<Umfragestand> ergebnis = [];
        string? hinweis = null;
        if (!u.Anonym)
        {
            ergebnis = optionen.Select(o => new Umfragestand(o, Zahl(o.Id, Umfragewahl.Ja), Zahl(o.Id, Umfragewahl.Vielleicht), Zahl(o.Id, Umfragewahl.Nein),
                leiten ? je[o.Id].Select(a => (Name(a.PersonId), a.Wahl)).OrderBy(x => x.Item1, StringComparer.CurrentCulture).ToList() : [])).ToList();
        }
        else if (!kopf.Beendet)
        {
            hinweis = "Die Umfrage ist anonym. Das Ergebnis erscheint nach dem Ende.";
        }
        else if (u.GeschlossenDurchId is null)
        {
            hinweis = "Die Antworten werden in der nächsten Stunde ausgezählt.";
        }
        else if (punkte.Any(p => p.Stimmen is null))
        {
            hinweis = $"Es haben weniger als {Umfrageregeln.MindestensAnonym} Personen geantwortet. Damit niemand erkennbar ist, gibt es kein Ergebnis.";
        }
        else
        {
            ergebnis = punkte.Zip(optionen, (p, o) => new Umfragestand(o, p.Stimmen!.Value, 0, 0, [])).ToList();
        }

        return new(kopf, u.Bemerkung, optionen,
            fuer.Where(kreis.Contains).Select(p => new Umfrageperson(p, Name(p), p == ich, da.Contains(p), antworten.Where(a => a.PersonId == p).ToDictionary(a => a.UmfragepunktId, a => a.Wahl))).ToList(),
            ergebnis, hinweis, offen.Select(Name).Order(StringComparer.CurrentCulture).ToList(), punkte.FirstOrDefault(p => p.FestgelegtDurchId is not null)?.Id, leiten);
    }

    private Task<List<Umfragepunkt>> PunkteAsync(Guid umfrage, CancellationToken abbruch) => db.Q<Umfragepunkt>().Where(p => p.UmfrageId == umfrage).OrderBy(p => p.Reihenfolge).ToListAsync(abbruch);

    private async Task<(Umfrage U, Gefragte Gefragte, List<Guid> Fuer, bool Leiten)> LadenAsync(Guid id, CancellationToken abbruch)
    {
        var ich = Angemeldet();
        var u = await db.Q<Umfrage>().Include(x => x.AngelegtDurch).FirstOrDefaultAsync(x => x.Id == id && x.BeendetDurchId == null, abbruch) ?? throw Unbekannt();
        var gefragte = await GefragteAsync(db, Heute, abbruch);
        var fuer = await FuerAsync(db, ich, Heute, abbruch);
        var leiten = Leitet(await Versammlungsrechte.HandelndAsync(db, ich, Heute, abbruch), u.EinheitId);
        return leiten || gefragte.In(u.EinheitId).Overlaps(fuer) ? (u, gefragte, fuer, leiten) : throw Unbekannt();
    }

    private async Task<(Umfrage U, Gefragte Gefragte)> ZumLeitenAsync(Guid id, CancellationToken abbruch)
    {
        var (u, gefragte, _, leiten) = await LadenAsync(id, abbruch);
        return leiten ? (u, gefragte) : throw new FachlicherFehler("KEINE_BEFUGNIS", "Umfragen beenden und entfernen darf die Leitung, in einem Gremium jedes Mitglied.", "Leitung, Vorstand, Geschäftsführung");
    }

    // ---- Ändern ----

    public async Task<NaechsteSchritte> UmfrageAnlegenAsync(Umfrageentwurf entwurf, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(entwurf);
        var ich = Angemeldet();
        if (!Leitet(await Versammlungsrechte.HandelndAsync(db, ich, Heute, abbruch), entwurf.Kreis))
        {
            throw new FachlicherFehler("KEINE_BEFUGNIS", "Umfragen startet die Leitung, in einem Gremium jedes Mitglied; Vorstand und Geschäftsführung überall.", "Leitung, Vorstand, Geschäftsführung");
        }

        var gefragte = await GefragteAsync(db, Heute, abbruch);
        var kreis = gefragte.In(entwurf.Kreis);
        if (kreis.Count == 0)
        {
            throw new FachlicherFehler("NIEMAND_GEFRAGT", "In dieser Gruppe ist niemand, der antworten könnte.");
        }

        var e = Umfrageregeln.Pruefen(entwurf, Vereinszeit.Lokal(zeit.GetUtcNow()), kreis.Count);
        var vorgang = db.NeuerVorgang("Umfrage gestartet", ausfuehrung, zeit);
        var u = new Umfrage { EinheitId = e.Kreis, Titel = e.Titel, Bemerkung = e.Beschreibung, Art = e.Art, Anonym = e.Anonym, Frist = e.Frist };
        u.AngelegtVon(vorgang);
        db.Add(u);
        var reihe = 0;
        foreach (var p in e.Antworten.Select(a => new Umfragepunkt { Bezeichnung = a })
            .Concat(e.Termine.Select(t => new Umfragepunkt { Tag = DateOnly.FromDateTime(t), Beginn = t.TimeOfDay == TimeSpan.Zero ? null : TimeOnly.FromDateTime(t) })))
        {
            (p.UmfrageId, p.Reihenfolge) = (u.Id, ++reihe);
            p.AngelegtVon(vorgang);
            db.Add(p);
        }

        var name = gefragte.Einheiten[e.Kreis].Name;
        await BescheidAsync(vorgang, u, kreis, ich, $"{name}: {e.Titel}", $"{name} fragt: {e.Titel}{(e.Beschreibung is { } b ? $"\n\n{b}" : "")}\n\nBitte bis {e.Frist:dd.MM.yyyy} antworten (umfragen/{u.Id}).",
            "Neue Umfrage", $"{name}: bitte bis {e.Frist:dd.MM.} antworten.", abbruch);
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit(kreis.Count == 1 ? "Die Umfrage läuft. Eine Person ist gefragt." : $"Die Umfrage läuft. {kreis.Count} Personen sind gefragt.", new Folgeschritt("Umfrage ansehen", $"umfragen/{u.Id}"));
    }

    public async Task<NaechsteSchritte> UmfrageBeantwortenAsync(Guid id, Guid person, IReadOnlyDictionary<Guid, Umfragewahl> antworten, CancellationToken abbruch = default)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Sperre(id), abbruch);   // gegen doppelte Antworten beider Eltern und gegen das Auszählen
        var (u, gefragte, fuer, _) = await LadenAsync(id, abbruch);
        if (!u.Laeuft(Heute))
        {
            throw new FachlicherFehler("UMFRAGE_BEENDET", "Diese Umfrage ist beendet.");
        }

        if (!fuer.Contains(person) || !gefragte.In(u.EinheitId).Contains(person))
        {
            throw new FachlicherFehler("NICHT_GEFRAGT", "Antworten können Sie für sich und für Ihre Kinder, wenn sie zur Gruppe gehören.");
        }

        var punkte = (await PunkteAsync(id, abbruch)).Select(p => p.Id).ToList();
        var wahl = Umfrageregeln.Antwort(u.Art, punkte, antworten);
        if (u.Anonym)
        {
            if (await db.Q<Stimmvermerk>().AnyAsync(v => v.UmfrageId == id && v.PersonId == person, abbruch))
            {
                throw new FachlicherFehler("SCHON_GEANTWORTET", "Diese Antwort ist schon gezählt und lässt sich nicht mehr zuordnen.");
            }

            // Wie bei der geheimen Wahl (FA-1202): kein Vorgang, denn sein Zeitpunkt verriete die Verbindung
            db.Add(new Stimmvermerk { UmfrageId = id, PersonId = person });
            db.AddRange(wahl.Where(w => w.Value == Umfragewahl.Ja).Select(w => new Stimmzettel { UmfragepunktId = w.Key }));
        }
        else
        {
            var bisher = await db.Q<Umfrageantwort>().Where(a => punkte.Contains(a.UmfragepunktId) && a.PersonId == person).ToListAsync(abbruch);
            var vorgang = db.NeuerVorgang(bisher.Count == 0 ? "Umfrage beantwortet" : "Umfrageantwort geändert", ausfuehrung, zeit);
            db.RemoveRange(bisher.Where(a => !wahl.ContainsKey(a.UmfragepunktId)));
            foreach (var (punkt, w) in wahl)
            {
                if (bisher.FirstOrDefault(a => a.UmfragepunktId == punkt) is { } alt)
                {
                    alt.Wahl = w;
                    alt.GeaendertVon(vorgang);
                }
                else
                {
                    var neu = new Umfrageantwort { UmfragepunktId = punkt, PersonId = person, Wahl = w };
                    neu.AngelegtVon(vorgang);
                    db.Add(neu);
                }
            }
        }

        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return NaechsteSchritte.Mit(u.Anonym ? "Danke. Die Antwort ist gezählt; von wem sie kommt, ist nicht gespeichert." : $"Danke. Ändern geht bis {u.Frist:dd.MM.yyyy}.", new Folgeschritt("Alle Umfragen", "umfragen"));
    }

    public async Task<NaechsteSchritte> UmfrageBeendenAsync(Guid id, Guid? termin, CancellationToken abbruch = default)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await db.SperrenAsync(Sperre(id), abbruch);
        var (u, gefragte) = await ZumLeitenAsync(id, abbruch);
        if (termin is null && !u.Laeuft(Heute))
        {
            throw new FachlicherFehler("UMFRAGE_BEENDET", "Diese Umfrage ist schon beendet.");
        }

        var vorgang = db.NeuerVorgang(termin is null ? "Umfrage beendet" : "Termin aus Umfrage festgelegt", ausfuehrung, zeit);
        if (u.GeschlossenDurchId is null)
        {
            await SchliessenAsync(u, vorgang, abbruch);
        }

        var schritte = NaechsteSchritte.Mit("Die Umfrage ist beendet.");
        if (termin is { } punktId)
        {
            var punkte = await PunkteAsync(id, abbruch);
            var p = u.Art == Umfrageart.Termin ? punkte.FirstOrDefault(x => x.Id == punktId) : null;
            if (p?.Tag is not { } tag)
            {
                throw new FachlicherFehler("KEIN_TERMIN", "Diesen Termin gibt es in der Umfrage nicht.");
            }

            if (punkte.Any(x => x.FestgelegtDurchId is not null))
            {
                throw new FachlicherFehler("SCHON_FESTGELEGT", "Der Termin steht schon fest, und alle haben Bescheid. Ein anderer Termin braucht eine neue Umfrage oder eine Nachricht an die Gruppe.");
            }

            (p.FestgelegtDurch, p.FestgelegtDurchId) = (vorgang, vorgang.Id);
            p.GeaendertVon(vorgang);
            var wann = $"{tag:dd.MM.yyyy}{(p.Beginn is { } b ? $", {b:HH:mm} Uhr" : "")}";
            await BescheidAsync(vorgang, u, gefragte.In(u.EinheitId), Angemeldet(), $"Termin steht: {u.Titel}", $"Der Termin für „{u.Titel}“ steht fest: {wann}.\n\nWer wann kann, steht in VereinPerfekt (umfragen/{u.Id}).",
                "Termin steht fest", $"Es ist der {tag:dd.MM.}. Einzelheiten in der App.", abbruch);
            schritte = NaechsteSchritte.Mit($"Festgelegt: {wann}. Alle Gefragten bekommen Bescheid.", new Folgeschritt("Veranstaltung dafür anlegen", $"veranstaltungen/neu?Am={tag:yyyy-MM-dd}"), new Folgeschritt("Alle Umfragen", "umfragen"));
        }

        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return schritte;
    }

    public async Task<NaechsteSchritte> UmfrageEntfernenAsync(Guid id, CancellationToken abbruch = default)
    {
        var (u, _) = await ZumLeitenAsync(id, abbruch);
        var punkte = (await PunkteAsync(id, abbruch)).Select(p => (Guid?)p.Id).ToList();
        db.RemoveRange(await db.Q<Stimmzettel>().Where(z => punkte.Contains(z.UmfragepunktId)).ToListAsync(abbruch));
        u.BeendetVon(db.NeuerVorgang("Umfrage entfernt", ausfuehrung, zeit));
        await db.SaveChangesAsync(abbruch);
        return NaechsteSchritte.Mit($"„{u.Titel}“ ist entfernt.", new Folgeschritt("Alle Umfragen", "umfragen"));
    }

    private static string Sperre(Guid id) => $"Umfrage {id}";

    /// <summary>Schließt; anonyme Stimmen werden gezählt und die Stimmzettel gelöscht. Unter der Mindestzahl bleibt keine Zahl übrig.</summary>
    private async Task SchliessenAsync(Umfrage u, Vorgang vorgang, CancellationToken abbruch)
    {
        (u.GeschlossenDurch, u.GeschlossenDurchId) = (vorgang, vorgang.Id);
        u.GeaendertVon(vorgang);
        if (!u.Anonym)
        {
            return;
        }

        var punkte = await PunkteAsync(u.Id, abbruch);
        var ids = punkte.Select(p => (Guid?)p.Id).ToList();
        var zettel = await db.Q<Stimmzettel>().Where(z => ids.Contains(z.UmfragepunktId)).ToListAsync(abbruch);
        if (await db.Q<Stimmvermerk>().CountAsync(v => v.UmfrageId == u.Id, abbruch) >= Umfrageregeln.MindestensAnonym)
        {
            foreach (var p in punkte)
            {
                p.Stimmen = zettel.Count(z => z.UmfragepunktId == p.Id);
                p.GeaendertVon(vorgang);
            }
        }

        db.RemoveRange(zettel);
    }

    /// <summary>Mail an alle mit Adresse und Mitteilung aufs Handy, bei Minderjährigen an die Eltern; je Person einmal.</summary>
    private async Task BescheidAsync(Vorgang vorgang, Umfrage u, IReadOnlyCollection<Guid> kreis, Guid? ohne, string betreff, string text, string titel, string kurz, CancellationToken abbruch)
    {
        var an = await PostAnAsync(kreis, ohne, abbruch);
        foreach (var (person, mail) in await postausgang.MailadressenAsync(an, abbruch))
        {
            postausgang.Einstellen(vorgang, person, Zustellweg.Mail, mail, betreff, $"Hallo,\n\n{text}", "Umfrage");
        }

        await postausgang.PushEinstellenAsync(vorgang, an, titel, kurz, $"umfragen/{u.Id}", "Umfrage", abbruch);
    }

    private async Task<List<Guid>> PostAnAsync(IReadOnlyCollection<Guid> kreis, Guid? ohne, CancellationToken abbruch) =>
        (await Versammlungsrechte.EmpfaengerAsync(db, kreis.Select(p => new Teilnahmeberechtigt(p, "Umfrage")).ToList(), Heute, abbruch)).Select(e => e.Person).Where(p => p != ohne).Distinct().ToList();

    // ---- Automatik und andere Dienste ----

    /// <summary>Stündlich: abgelaufene Umfragen auszählen und schließen; tagsüber am Vortag der Frist alle erinnern, deren Antwort fehlt.</summary>
    public async Task<int> AbschliessenUndErinnernAsync(CancellationToken abbruch = default)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        var morgen = Heute.AddDays(1);
        var alle = await db.Q<Umfrage>().Include(u => u.AngelegtDurch).Where(u => u.BeendetDurchId == null && u.GeschlossenDurchId == null && u.Frist <= morgen).ToListAsync(abbruch);
        var abgelaufen = alle.Where(u => u.Frist < Heute).ToList();
        if (abgelaufen.Count > 0)
        {
            var vorgang = db.AutomatikVorgang("Umfragen abgeschlossen", "Frist abgelaufen", zeit);
            vorgang.Grund = abgelaufen.Count == 1 ? "1 Umfrage" : $"{abgelaufen.Count} Umfragen";
            foreach (var u in abgelaufen)
            {
                await db.SperrenAsync(Sperre(u.Id), abbruch);
                await SchliessenAsync(u, vorgang, abbruch);
            }
        }

        // Wer erst heute gefragt wurde, braucht noch keine Erinnerung
        var bald = Vereinszeit.Lokal(zeit.GetUtcNow()).Hour is < 9 or >= 20 ? []
            : alle.Where(u => u.Frist == morgen && u.ErinnertDurchId is null && DateOnly.FromDateTime(Vereinszeit.Lokal(u.AngelegtDurch.Zeitpunkt)) < Heute).ToList();
        if (bald.Count > 0)
        {
            var gefragte = await GefragteAsync(db, Heute, abbruch);
            var beantwortet = await BeantwortetAsync(db, bald.Select(u => u.Id).ToList(), abbruch);
            var vorgang = db.AutomatikVorgang("An Umfrage erinnert", "Vortag der Frist, Antwort fehlt", zeit);
            foreach (var u in bald)
            {
                await postausgang.PushEinstellenAsync(vorgang, await PostAnAsync(gefragte.In(u.EinheitId).Except(beantwortet[u.Id]).ToList(), null, abbruch), "Umfrage endet morgen",
                    "Ihre Antwort fehlt noch.", $"umfragen/{u.Id}", "Umfrage", abbruch);
                (u.ErinnertDurch, u.ErinnertDurchId) = (vorgang, vorgang.Id);
                u.GeaendertVon(vorgang);
            }
        }

        await db.SaveChangesAsync(abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }

        return abgelaufen.Count + bald.Count;
    }

    /// <summary>Löscht Umfragen samt Antworten nach der Frist für Nachrichten im Vereinsprofil, gerechnet ab der Antwortfrist.</summary>
    public async Task<int> AlteLoeschenAsync(CancellationToken abbruch = default)
    {
        var frist = (await Verein.VereinsprofilDienst.ProfilAsync(db, Heute, abbruch)).Fristen.Nachrichten;
        var grenze = Heute.AddDays(-frist);
        var alte = await db.Q<Umfrage>().Where(u => u.Frist < grenze).ToListAsync(abbruch);
        if (alte.Count == 0)
        {
            return 0;
        }

        var ids = alte.Select(u => u.Id).ToList();
        var punkte = await db.Q<Umfragepunkt>().Where(p => ids.Contains(p.UmfrageId)).ToListAsync(abbruch);
        var punktIds = punkte.Select(p => p.Id).ToList();
        db.RemoveRange(await db.Q<Umfrageantwort>().Where(a => punktIds.Contains(a.UmfragepunktId)).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Stimmvermerk>().Where(v => v.UmfrageId != null && ids.Contains(v.UmfrageId.Value)).ToListAsync(abbruch));
        db.RemoveRange(await db.Q<Stimmzettel>().Where(z => z.UmfragepunktId != null && punktIds.Contains(z.UmfragepunktId.Value)).ToListAsync(abbruch));
        db.Add(Vorgang.Neu("Umfragen gelöscht", zeit.GetUtcNow(), Kanal.Automatik, regel: $"Löschfrist {frist} Tage nach dem Ende", grund: $"{alte.Count} Umfragen"));
        db.RemoveRange(punkte);
        db.RemoveRange(alte);
        await db.SaveChangesAsync(abbruch);
        return alte.Count;
    }

    /// <summary>Für „Heute“: laufende Umfragen, bei denen eine eigene Antwort oder die für ein Kind fehlt.</summary>
    internal static async Task<IReadOnlyList<ZuTun>> ZuTunAsync(Datenbank db, Guid ich, DateOnly heute, CancellationToken abbruch)
    {
        var offen = await db.Q<Umfrage>().AsNoTracking().Where(u => u.BeendetDurchId == null && u.GeschlossenDurchId == null && u.Frist >= heute).OrderBy(u => u.Frist).ToListAsync(abbruch);
        if (offen.Count == 0)
        {
            return [];
        }

        var gefragte = await GefragteAsync(db, heute, abbruch);
        var fuer = await FuerAsync(db, ich, heute, abbruch);
        var beantwortet = await BeantwortetAsync(db, offen.Select(u => u.Id).ToList(), abbruch);
        return offen.Where(u => fuer.Any(p => gefragte.In(u.EinheitId).Contains(p) && !beantwortet[u.Id].Contains(p)))
            .Select(u => new ZuTun($"Umfrage: {u.Titel}, bitte bis {u.Frist:dd.MM.} antworten", $"umfragen/{u.Id}")).ToList();
    }
}
