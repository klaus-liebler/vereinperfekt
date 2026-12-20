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

/// <summary>Ergebnis eines Versuchs. Mit <paramref name="EmpfaengerWeg"/> gibt es keinen weiteren; ein Gerät wird dann abgemeldet.</summary>
public sealed record Zustellergebnis(bool Erfolgreich, string? Bemerkung, bool EmpfaengerWeg = false);

/// <summary>Port zur Zustellung (Mail, Push). Echte Adapter erst nach Prüfung; in Entwicklung und Demo der Mock (Demo-Schutz, Q-13).</summary>
public interface IZustellung
{
    string Name { get; }

    /// <summary>Wofür der Adapter zuständig ist; andere Nachrichten bekommt er nicht.</summary>
    IReadOnlyList<Zustellweg> Wege { get; }

    /// <param name="eintrag">Die Nachricht.</param>
    /// <param name="geraet">Das Gerät bei <see cref="Zustellweg.Push"/>, sonst <c>null</c>.</param>
    /// <param name="abbruch">Abbruch beim Herunterfahren.</param>
    Task<Zustellergebnis> ZustellenAsync(Postausgangseintrag eintrag, Pushabo? geraet, CancellationToken abbruch = default);
}

/// <summary>Zeile der Postausgangsübersicht.</summary>
public sealed record PostausgangZeile(Guid Id, DateTimeOffset Eingestellt, string Empfaenger, string Adresse, string Betreff, string Anlass,
    Zustellstand Stand, int Versuche, string? Bemerkung);

/// <summary>
/// Postausgang (Q-13): Fachdienste stellen Nachrichten in derselben Transaktion ein wie ihre Änderung; der Versand läuft getrennt und
/// wiederholt Fehlschläge bis <see cref="Zustellregel.HoechstVersuche"/>.
/// </summary>
public sealed class Postausgang(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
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
        CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(vorgang);
        var gesperrt = db.Gueltig<Zugangssperre>(Vereinszeit.Heute(zeit)).Select(s => s.ZugangId);
        var abos = await db.Q<Pushabo>().AsNoTracking().Where(a => personen.Contains(a.PersonId) && a.BeendetDurchId == null
            && db.Q<Zugang>().Any(z => z.PersonId == a.PersonId && !gesperrt.Contains(z.Id))).ToListAsync(abbruch);
        foreach (var a in abos)
        {
            Einstellen(vorgang, new Postausgangseintrag
            {
                Weg = Zustellweg.Push, PushaboId = a.Id, Betreff = titel, Text = text, Link = link, Anlass = anlass,
            });
        }

        return abos.Select(a => a.PersonId).ToHashSet();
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

    /// <summary>Ein Versanddurchlauf: alle wartenden Nachrichten, für die der Adapter zuständig ist; liefert die Zahl der Versuche.</summary>
    public async Task<int> VersendenAsync(IZustellung zustellung, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(zustellung);
        var wege = zustellung.Wege;
        var wartend = await db.Q<Postausgangseintrag>()
            .Where(e => e.Unterdrueckt == null && wege.Contains(e.Weg)
                        && !db.Q<Zustellversuch>().Any(v => v.PostausgangseintragId == e.Id && (v.Erfolgreich || v.Endgueltig))
                        && db.Q<Zustellversuch>().Count(v => v.PostausgangseintragId == e.Id) < Zustellregel.HoechstVersuche)
            .OrderBy(e => e.Id).Take(100).ToListAsync(abbruch);
        foreach (var e in wartend)
        {
            var geraet = e.PushaboId is { } id ? await db.Q<Pushabo>().FirstAsync(a => a.Id == id, abbruch) : null;
            Zustellergebnis ergebnis;
            try
            {
                ergebnis = geraet is { BeendetDurchId: not null }
                    ? new(false, "Gerät ist abgemeldet", EmpfaengerWeg: true)
                    : await zustellung.ZustellenAsync(e, geraet, abbruch);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !abbruch.IsCancellationRequested)   // auch Zeitüberschreitung
            {
                ergebnis = new(false, ex.GetType().Name);
            }

            if (ergebnis.EmpfaengerWeg && geraet is { BeendetDurchId: null })
            {
                geraet.Beenden(db.AutomatikVorgang("Gerät abgemeldet", "Push-Dienst meldet: Empfänger gibt es nicht mehr", zeit));
            }

            db.Add(new Zustellversuch
            {
                PostausgangseintragId = e.Id, Zeitpunkt = zeit.GetUtcNow(), Erfolgreich = ergebnis.Erfolgreich, Endgueltig = ergebnis.EmpfaengerWeg,
                Kanal = zustellung.Name, Bemerkung = ergebnis.Bemerkung,
            });
            await db.SaveChangesAsync(abbruch);   // je Nachricht: ein Abbruch verschickt höchstens die laufende doppelt
        }

        return wartend.Count;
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

    public async Task<IReadOnlyList<PostausgangZeile>> UebersichtAsync(CancellationToken abbruch = default)
    {
        (await DarfEinsehenAsync(abbruch)).Sicherstellen();
        var heute = Vereinszeit.Heute(zeit);
        var eintraege = await db.Q<Postausgangseintrag>()
            .Join(db.Q<Vorgang>(), e => e.VorgangId, v => v.Id, (e, v) => new { e, v.Zeitpunkt })
            .OrderByDescending(x => x.Zeitpunkt).Take(200).ToListAsync(abbruch);
        var ids = eintraege.Select(x => x.e.Id).ToList();
        var versuche = (await db.Q<Zustellversuch>().Where(v => ids.Contains(v.PostausgangseintragId)).ToListAsync(abbruch))
            .ToLookup(v => v.PostausgangseintragId);
        var aboIds = eintraege.Select(x => x.e.PushaboId).OfType<Guid>().Distinct().ToList();
        var geraete = await db.Q<Pushabo>().AsNoTracking().Where(a => aboIds.Contains(a.Id))
            .Select(a => new { a.Id, a.PersonId, a.Geraet }).ToDictionaryAsync(a => a.Id, abbruch);
        var personen = eintraege.Select(x => x.e.EmpfaengerPersonId).OfType<Guid>().Concat(geraete.Values.Select(g => g.PersonId)).Distinct().ToList();
        var namen = await db.Gueltig<Personenname>(heute).Where(n => personen.Contains(n.PersonId)).ToDictionaryAsync(n => n.PersonId, abbruch);
        var antragIds = eintraege.Select(x => x.e.MitgliedsantragId).OfType<Guid>().Distinct().ToList();
        var antraege = await db.Q<Mitgliedsantrag>().AsNoTracking().Where(a => antragIds.Contains(a.Id))
            .Select(a => new { a.Id, Name = a.Vorname + " " + a.Nachname, a.Mail, a.ErziehungsberechtigtName }).ToDictionaryAsync(a => a.Id, abbruch);
        var bestellungIds = eintraege.Select(x => x.e.BestellungId).OfType<Guid>().Distinct().ToList();
        var gaeste = await db.Q<Bestellung>().Where(m => bestellungIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Name, abbruch);
        return eintraege.Select(x =>
        {
            var v = versuche[x.e.Id].OrderBy(y => y.Zeitpunkt).ToList();
            var geraet = x.e.PushaboId is { } abo ? geraete.GetValueOrDefault(abo) : null;
            var empfaenger = (x.e.EmpfaengerPersonId ?? geraet?.PersonId) is { } p ? namen.GetValueOrDefault(p)?.Anzeigename
                : x.e.BestellungId is { } b ? $"{gaeste.GetValueOrDefault(b) ?? "gelöscht"} (Gast)"
                : x.e.MitgliedsantragId is { } id && antraege.TryGetValue(id, out var a)
                    ? a.Mail == x.e.Adresse ? $"{a.Name} (Antrag)" : $"{a.ErziehungsberechtigtName} (Antrag {a.Name})"
                    : null;
            return new PostausgangZeile(x.e.Id, x.Zeitpunkt, empfaenger ?? "?", x.e.Adresse ?? geraet?.Geraet ?? "?",
                x.e.Betreff, x.e.Anlass, x.e.Unterdrueckt is null ? Zustellregel.Stand(v) : Zustellstand.Unterdrueckt, v.Count,
                x.e.Unterdrueckt is { } grund ? $"{grund}: nicht verschickt, wird nicht nachgeholt" : v.LastOrDefault()?.Bemerkung);
        }).ToList();
    }
}
