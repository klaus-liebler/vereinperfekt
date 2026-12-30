using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Application.Kommunikation;

/// <summary>
/// Postausgang (Q-13): Fachdienste stellen Nachrichten in derselben Transaktion ein wie ihre Änderung; der Versand läuft getrennt davon über den
/// Baustein <c>CorePerfect.Post</c> und wiederholt Fehlschläge bis <see cref="Zustellregel.HoechstVersuche"/>.
/// </summary>
public sealed class Postausgang(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, Teilhabe.IFeldschutz? schutz = null, Identitaet.IZugangslinkgeber? zugangslinks = null) : IPostspeicher, IPostausgangsquelle
{
    /// <summary>Nachricht einstellen (ohne zu speichern – das macht der aufrufende Dienst mit seiner Änderung).</summary>
    public Postausgangseintrag Einstellen(Vorgang vorgang, Guid empfaenger, Zustellweg weg, string adresse, string betreff, string text, string anlass)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        return Einstellen(vorgang, new Postausgangseintrag
        {
            EmpfaengerPersonId = empfaenger, Weg = weg, Adresse = adresse, Betreff = betreff, Text = text, Anlass = anlass,
        });
    }

    /// <summary>Mail zu einem Mitgliedsantrag (UC-201) an die antragstellende oder erziehungsberechtigte Person, die es als Person noch nicht gibt.</summary>
    /// <remarks>Mit <paramref name="unterdrueckt"/> wird sie nur dokumentiert, nicht verschickt.</remarks>
    public Postausgangseintrag Einstellen(Vorgang vorgang, Mitgliedsantrag antrag, string adresse, string betreff, string text, string anlass,
        Unterdrueckungsgrund? unterdrueckt = null)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        ArgumentNullException.ThrowIfNull(antrag);
        return Einstellen(vorgang, new Postausgangseintrag
        {
            MitgliedsantragId = antrag.Id, Weg = Zustellweg.Mail, Adresse = adresse, Betreff = betreff, Text = text, Anlass = anlass,
            Unterdrueckt = unterdrueckt,
        });
    }

    /// <summary>Mail zu einer Bestellung (UC-2302, UC-1503) an einen Gast; mit <paramref name="unterdrueckt"/> nur dokumentiert.</summary>
    public Postausgangseintrag Einstellen(Vorgang vorgang, Bestellung bestellung, string betreff, string text, string anlass, Unterdrueckungsgrund? unterdrueckt = null)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        ArgumentNullException.ThrowIfNull(bestellung);
        return Einstellen(vorgang, new Postausgangseintrag
        {
            BestellungId = bestellung.Id, Weg = Zustellweg.Mail, Adresse = bestellung.Mail, Betreff = betreff, Text = text, Anlass = anlass, Unterdrueckt = unterdrueckt,
        });
    }

    /// <summary>
    /// Mitteilung auf alle angemeldeten Geräte der Personen (FA-402), ohne zu speichern. Sie erscheint auf dem gesperrten Bildschirm: keine Namen,
    /// nichts Vertrauliches; Einzelheiten stehen hinter dem Link. Gesperrte Zugänge bekommen nichts.
    /// </summary>
    /// <returns>Die Personen mit mindestens einem Gerät; ist die Menge leer, braucht es auch keinen Vorgang.</returns>
    public async Task<IReadOnlySet<Guid>> PushEinstellenAsync(Vorgang vorgang, IReadOnlyCollection<Guid> personen, string titel, string text, string link, string anlass,
        CancellationToken abbruch = default, Guid? rundschreiben = null)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        var abos = await Geraete(personen).AsNoTracking().ToListAsync(abbruch);
        foreach (var a in abos)
        {
            Einstellen(vorgang, new Postausgangseintrag
            {
                Weg = Zustellweg.Push, PushaboId = a.Id, Betreff = titel, Text = text, Link = link, Anlass = anlass, RundschreibenId = rundschreiben,
            });
        }

        return abos.Select(a => a.PersonId).ToHashSet();
    }

    /// <summary>Mitteilung zu einer Einladung: je Gerät ein eigener Link, weil jeder Code nach dem Versand vergessen wird.</summary>
    internal async Task PushEinstellenAsync(Vorgang vorgang, Guid person, string titel, string text, Func<string> link, string anlass, Guid einladung, CancellationToken abbruch)
    {
        foreach (var a in await Geraete([person]).AsNoTracking().ToListAsync(abbruch))
        {
            Einstellen(vorgang, new Postausgangseintrag { Weg = Zustellweg.Push, PushaboId = a.Id, Betreff = titel, Text = text, Link = link(), Anlass = anlass, EinladungId = einladung });
        }
    }

    /// <summary>Wer mindestens ein angemeldetes Gerät und einen offenen Zugang hat.</summary>
    public async Task<IReadOnlyList<Guid>> MitGeraetAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch = default) =>
        await Geraete(personen).Select(a => a.PersonId).Distinct().ToListAsync(abbruch);

    /// <summary>Die Person möchte nur Mitteilungen, hat aber kein Gerät (mehr) eingeschaltet.</summary>
    internal async Task<bool> OhneGeraetAsync(Guid person, CancellationToken abbruch) =>
        await db.Q<Zustellwunsch>().AnyAsync(w => w.PersonId == person && w.Wahl == Zustellwahl.Mitteilung, abbruch) && !await Geraete([person]).AnyAsync(abbruch);

    private IQueryable<Pushabo> Geraete(IReadOnlyCollection<Guid> personen)
    {
        var gesperrt = db.Gueltig<Zugangssperre>(Vereinszeit.Heute(zeit)).Select(s => s.ZugangId);
        return db.Q<Pushabo>().Where(a => personen.Contains(a.PersonId) && a.BeendetDurchId == null && db.Q<Zugang>().Any(z => z.PersonId == a.PersonId && !gesperrt.Contains(z.Id)));
    }

    /// <summary>Mailadresse je Person (Zustelladresse vor den übrigen); wer keine hat, fehlt.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> MailadressenAsync(IReadOnlyCollection<Guid> personen, CancellationToken abbruch = default) =>
        (await db.Gueltig<Kontaktweg>(Vereinszeit.Heute(zeit)).Where(k => personen.Contains(k.PersonId) && k.Art == Kontaktart.Mail).ToListAsync(abbruch))
        .GroupBy(k => k.PersonId)
        .ToDictionary(g => g.Key, g => g.OrderBy(k => k.Verwendung != Kontaktverwendung.Zustellung).ThenBy(k => k.Reihenfolge).First().Wert);

    private Postausgangseintrag Einstellen(Vorgang vorgang, Postausgangseintrag e)
    {
        e.Durch(vorgang);
        db.Add(e);
        return e;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Sendung>> WartendeAsync(IReadOnlyList<Zustellweg> wege, int hoechstens, CancellationToken abbruch = default)
    {
        var wartend = await (from e in db.Q<Postausgangseintrag>().AsNoTracking()
                             where e.Unterdrueckt == null && wege.Contains(e.Weg)
                                   && !db.Q<Zustellversuch>().Any(v => v.PostausgangseintragId == e.Id && (v.Erfolgreich || v.Endgueltig))
                                   && db.Q<Zustellversuch>().Count(v => v.PostausgangseintragId == e.Id) < Zustellregel.HoechstVersuche
                             orderby e.Id
                             select new { Eintrag = e, Geraet = db.Q<Pushabo>().FirstOrDefault(a => a.Id == e.PushaboId && a.BeendetDurchId == null) }).Take(hoechstens).ToListAsync(abbruch);
        var rundschreiben = wartend.Where(w => w.Eintrag.Weg == Zustellweg.Mail).Select(w => w.Eintrag.RundschreibenId).OfType<Guid>().Distinct().ToList();
        var gestaltet = await RundschreibenDienst.GestaltetAsync(db, rundschreiben, cid: true, abbruch);
        var bilder = await RundschreibenDienst.MailbilderAsync(db, rundschreiben, abbruch);
        var (links, einzeln) = await AntwortlinksAsync(wartend.ConvertAll(w => w.Eintrag), abbruch);
        var zugaenge = await ZugangslinksAsync(wartend.ConvertAll(w => w.Eintrag), abbruch);
        wartend.RemoveAll(w => Identitaet.Zugangspost.In(w.Eintrag) is not null && !zugaenge.ContainsKey(w.Eintrag.Id));   // Zugang inzwischen gesperrt oder weg: kein Link, keine Mail
        string? Mit(string? text) => links.Count == 0 ? text : Termine.Einladungspost.Einsetzen(text, links, schutz!);
        return wartend.ConvertAll(w => new Sendung(w.Eintrag.Id, w.Eintrag.Weg, w.Eintrag.Betreff,
            zugaenge.TryGetValue(w.Eintrag.Id, out var zugang) ? Identitaet.Zugangspost.Einsetzen(w.Eintrag.Text, zugang) : Mit(w.Eintrag.Text)!, w.Eintrag.Anlass)
        {
            Aktionen = w.Eintrag.Weg == Zustellweg.Push && w.Eintrag.EinladungId is { } e && einzeln.Contains(w.Eintrag.Id)
                ? [new("Zusagen", $"{Mit(w.Eintrag.Link)}/{e}/zusage", "Zugesagt"), new("Absagen", $"{Mit(w.Eintrag.Link)}/{e}/absage", "Abgesagt")] : [],
            Adresse = w.Eintrag.Adresse, Link = Mit(w.Eintrag.Link),
            Html = Gestaltet(gestaltet, w.Eintrag) ?? (w.Eintrag.Weg == Zustellweg.Mail && (w.Eintrag.EinladungId is not null || w.Eintrag.Anlass == Termine.Einladungspost.Helferanlass) ? Termine.Einladungspost.Gestaltet(Mit(w.Eintrag.Text)!) : null), Bilder = w.Eintrag is { Weg: Zustellweg.Mail, RundschreibenId: { } r } ? [.. bilder[r]] : [],
            Geraet = w.Geraet is { } g ? new(g.Endpunkt, g.P256dh, g.Auth) : null,
            Empfaengerkennung = w.Eintrag switch
            {
                { EmpfaengerPersonId: { } p } => CorePerfect.Personen.Pseudonym.Person(p),
                { MitgliedsantragId: { } a } => $"Antrag {CorePerfect.Personen.Pseudonym.Kurz(a)}",
                { BestellungId: { } b } => $"Bestellung {CorePerfect.Personen.Pseudonym.Kurz(b)}",
                _ => "unbekannt",
            },
        });
    }

    /// <summary>Zugangslinks entstehen erst jetzt, je Versuch neu; gespeichert werden sie nie.</summary>
    private async Task<Dictionary<Guid, string>> ZugangslinksAsync(IReadOnlyList<Postausgangseintrag> eintraege, CancellationToken abbruch)
    {
        var links = new Dictionary<Guid, string>();
        foreach (var e in eintraege)
        {
            if (Identitaet.Zugangspost.In(e) is { } zugang && zugangslinks is not null && await zugangslinks.LinkAsync(zugang, abbruch) is { } link)
            {
                links[e.Id] = link;
            }
        }

        return links;
    }

    /// <summary>Antwort-Links in den Nachrichten und die Mitteilungen, die mit Schaltflächen auskommen: nur für die Person selbst und genau einen Termin.</summary>
    private async Task<(Dictionary<Guid, Zugangslink> Links, HashSet<Guid> Einzeln)> AntwortlinksAsync(IReadOnlyList<Postausgangseintrag> eintraege, CancellationToken abbruch)
    {
        var je = eintraege.ToDictionary(e => e.Id, Termine.Einladungspost.LinksIn);
        var ids = je.Values.SelectMany(i => i).ToList();
        if (ids.Count == 0)
        {
            return ([], []);
        }

        _ = schutz ?? throw new InvalidOperationException("Antwort-Links brauchen den Feldschutz.");
        var links = await db.Q<Zugangslink>().AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, abbruch);
        var vorgaenge = links.Values.Select(l => l.AngelegtDurchId).Distinct().ToList();
        var termine = (await db.Q<Zugangslink>().Where(l => l.EinladungId != null && vorgaenge.Contains(l.AngelegtDurchId)).Select(l => new { l.AngelegtDurchId, l.PersonId, l.FuerPersonId, l.EinladungId }).Distinct().ToListAsync(abbruch))
            .ToLookup(l => (l.AngelegtDurchId, l.PersonId, l.FuerPersonId));
        return (links, eintraege.Where(e => e.Weg == Zustellweg.Push && je[e.Id] is [var id] && links.GetValueOrDefault(id) is { } l && l.PersonId == l.FuerPersonId
            && termine[(l.AngelegtDurchId, l.PersonId, l.FuerPersonId)].Count() == 1).Select(e => e.Id).ToHashSet());
    }

    /// <inheritdoc />
    public async Task FesthaltenAsync(Sendung sendung, string kanal, Zustellergebnis ergebnis, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(sendung);
        ArgumentNullException.ThrowIfNull(ergebnis);
        if (ergebnis.EmpfaengerWeg && sendung.Weg == Zustellweg.Push
            && await db.Q<Pushabo>().FirstOrDefaultAsync(a => a.BeendetDurchId == null && db.Q<Postausgangseintrag>().Any(e => e.Id == sendung.Id && e.PushaboId == a.Id), abbruch) is { } geraet)
        {
            geraet.Beenden(db.AutomatikVorgang("Gerät abgemeldet", "Push-Dienst meldet: Empfänger gibt es nicht mehr", zeit));
        }

        db.Add(new Zustellversuch
        {
            PostausgangseintragId = sendung.Id, Zeitpunkt = zeit.GetUtcNow(), Erfolgreich = ergebnis.Erfolgreich, Endgueltig = ergebnis.EmpfaengerWeg, Kanal = kanal, Bemerkung = ergebnis.Bemerkung,
        });
        await db.SaveChangesAsync(abbruch);
        var eintrag = await db.Q<Postausgangseintrag>().AsNoTracking().FirstAsync(e => e.Id == sendung.Id, abbruch);
        if (Termine.Einladungspost.LinksIn(eintrag) is { Count: > 0 } links
            && (ergebnis.Erfolgreich || ergebnis.EmpfaengerWeg || await db.Q<Zustellversuch>().CountAsync(v => v.PostausgangseintragId == sendung.Id, abbruch) >= Zustellregel.HoechstVersuche))
        {
            // Aufräumen ohne eigenen Vorgang: Der Zustellversuch hält Zeitpunkt und Ergebnis schon fest
            await db.Q<Zugangslink>().Where(l => links.Contains(l.Id)).ExecuteUpdateAsync(s => s.SetProperty(l => l.CodeGeschuetzt, (string?)null), abbruch);
        }
    }

    public async Task<Freigabe> DarfEinsehenAsync(CancellationToken abbruch = default)
    {
        if (ausfuehrung.PersonId is not { } person)
        {
            return Freigabe.Nein("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");
        }

        var heute = Vereinszeit.Heute(zeit);
        return await db.Gueltig<Funktion>(heute).AnyAsync(f => f.PersonId == person
                   && (f.Rolle == Rolle.Vorstand || f.Rolle == Rolle.Geschaeftsfuehrung || f.Rolle == Rolle.Systemverwaltung), abbruch)
            ? Freigabe.Ja
            : Freigabe.Nein("NICHT_VERWALTEND", "Den Postausgang sehen Vorstand, Geschäftsführung und Systemverwaltung.", "Vorstand, Geschäftsführung");
    }

    /// <summary>Anlässe, die im Postausgang vorkommen, zum Filtern.</summary>
    public async Task<IReadOnlyList<string>> AnlaesseAsync(CancellationToken abbruch = default)
    {
        (await DarfEinsehenAsync(abbruch)).Sicherstellen();
        return await db.Q<Postausgangseintrag>().Select(e => e.Anlass).Distinct().OrderBy(a => a).ToListAsync(abbruch);
    }

    /// <summary>Sucht, filtert, sortiert und zählt in der Datenbank: Der Postausgang wächst ohne Grenze.</summary>
    /// <returns>Der Ausschnitt und die Zahl aller Treffer.</returns>
    public async Task<(IReadOnlyList<Postzeile> Zeilen, int Gesamt)> SeiteAsync(Postabfrage frage, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(frage);
        (await DarfEinsehenAsync(abbruch)).Sicherstellen();
        var treffer = frage.Treffer(Zeilen());
        return (await frage.Ausschnitt(treffer).ToListAsync(abbruch), await treffer.CountAsync(abbruch));
    }

    /// <summary>Die ganze Nachricht zum Nachlesen; Verweise mit Zugangscode kürzt erst die Anzeige.</summary>
    public async Task<Postinhalt> InhaltAsync(Guid id, CancellationToken abbruch = default)
    {
        (await DarfEinsehenAsync(abbruch)).Sicherstellen();
        var e = await db.Q<Postausgangseintrag>().AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, abbruch) ?? throw new FachlicherFehler("UNBEKANNT", "Diese Nachricht gibt es nicht.");
        return new(e.Betreff, Identitaet.Zugangspost.Geschwaerzt(Termine.Einladungspost.Geschwaerzt(e.Text)), Gestaltet(await RundschreibenDienst.GestaltetAsync(db, e.RundschreibenId is { } r ? [r] : [], cid: false, abbruch), e));
    }

    private static string? Gestaltet(Dictionary<Guid, Func<string, string>> gestaltet, Postausgangseintrag e) =>
        e is { Weg: Zustellweg.Mail, RundschreibenId: { } r } && gestaltet.TryGetValue(r, out var html) ? html(e.Text) : null;

    /// <summary>Stand wie <see cref="Zustellregel.Stand"/>, Empfänger je nach Art der Nachricht; alles als Teil der Abfrage.</summary>
    private IQueryable<Postzeile> Zeilen()
    {
        var namen = db.Gueltig<Personenname>(Vereinszeit.Heute(zeit));
        return from e in db.Q<Postausgangseintrag>()
               join v in db.Q<Vorgang>() on e.VorgangId equals v.Id
               select new Postzeile
               {
                   Id = e.Id, Eingestellt = v.Zeitpunkt, Betreff = e.Betreff, Anlass = e.Anlass, Weg = e.Weg, Versuche = db.Q<Zustellversuch>().Count(x => x.PostausgangseintragId == e.Id),
                   Adresse = e.Adresse ?? db.Q<Pushabo>().Where(a => a.Id == e.PushaboId).Select(a => a.Geraet).FirstOrDefault(),
                   Empfaenger = e.BestellungId != null ? (db.Q<Bestellung>().Where(b => b.Id == e.BestellungId).Select(b => b.Name).FirstOrDefault() ?? "gelöscht") + " (Gast)"
                       : e.MitgliedsantragId != null ? db.Q<Mitgliedsantrag>().Where(a => a.Id == e.MitgliedsantragId)
                           .Select(a => a.Mail == e.Adresse ? a.Vorname + " " + a.Nachname + " (Antrag)" : a.ErziehungsberechtigtName + " (Antrag " + a.Vorname + " " + a.Nachname + ")").FirstOrDefault()
                       : namen.Where(n => n.PersonId == (e.EmpfaengerPersonId ?? db.Q<Pushabo>().Where(a => a.Id == e.PushaboId).Select(a => (Guid?)a.PersonId).FirstOrDefault()))
                           .Select(n => (n.Rufname ?? n.Vorname) + " " + n.Nachname).FirstOrDefault(),
                   Stand = e.Unterdrueckt != null ? Zustellstand.Unterdrueckt : db.Q<Zustellversuch>().Any(x => x.PostausgangseintragId == e.Id && x.Erfolgreich) ? Zustellstand.Zugestellt
                       : db.Q<Zustellversuch>().Count(x => x.PostausgangseintragId == e.Id) >= Zustellregel.HoechstVersuche || db.Q<Zustellversuch>().Any(x => x.PostausgangseintragId == e.Id && x.Endgueltig) ? Zustellstand.Fehlgeschlagen : Zustellstand.Wartet,
                   Bemerkung = e.Unterdrueckt != null ? "Mailgrenze: nicht verschickt, wird nicht nachgeholt" : db.Q<Zustellversuch>().Where(x => x.PostausgangseintragId == e.Id).OrderByDescending(x => x.Zeitpunkt).Select(x => x.Bemerkung).FirstOrDefault(),
               };
    }
}
