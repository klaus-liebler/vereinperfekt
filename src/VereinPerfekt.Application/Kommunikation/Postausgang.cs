using System.Linq.Expressions;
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
    Zustellstand Stand, int Versuche, string? Bemerkung, Zustellweg Weg);

public enum Postausgangsspalte
{
    Eingestellt,
    Empfaenger,
    Adresse,
    Betreff,
    Anlass,
    Weg,
    Stand,
    Bemerkung,
}

/// <summary>Ausschnitt des Postausgangs; leere Angaben schränken nicht ein.</summary>
/// <param name="Suche">Jedes Wort muss in Empfänger, Adresse, Betreff, Anlass oder Bemerkung vorkommen.</param>
/// <param name="Sortierung">Wichtigste Spalte zuerst; ohne Angabe das Neueste.</param>
/// <param name="Nur">Nur diese Einträge.</param>
public sealed record Postausgangsabfrage(string? Suche = null, IReadOnlyCollection<Zustellstand>? Stand = null, IReadOnlyCollection<string>? Anlass = null, IReadOnlyCollection<Zustellweg>? Weg = null,
    IReadOnlyList<(Postausgangsspalte Spalte, bool Absteigend)>? Sortierung = null, int Ab = 0, int Anzahl = 200, IReadOnlyCollection<Guid>? Nur = null);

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

    /// <summary>Anlässe, die im Postausgang vorkommen, zum Filtern.</summary>
    public async Task<IReadOnlyList<string>> AnlaesseAsync(CancellationToken abbruch = default)
    {
        (await DarfEinsehenAsync(abbruch)).Sicherstellen();
        return await db.Q<Postausgangseintrag>().Select(e => e.Anlass).Distinct().OrderBy(a => a).ToListAsync(abbruch);
    }

    /// <summary>Hält fest, dass Namen und Adressen das System verlassen haben; die Datei selbst wird nicht aufbewahrt.</summary>
    public async Task AusgabeFesthaltenAsync(int zeilen, IReadOnlyList<string> spalten, string format, CancellationToken abbruch = default)
    {
        (await DarfEinsehenAsync(abbruch)).Sicherstellen();
        db.NeuerVorgang("Postausgang exportiert", ausfuehrung, zeit, $"{zeilen} Zeilen als {format}: {string.Join(", ", spalten)}");
        await db.SaveChangesAsync(abbruch);
    }

    /// <summary>Sucht, filtert, sortiert und zählt in der Datenbank: Der Postausgang wächst ohne Grenze.</summary>
    /// <returns>Der Ausschnitt und die Zahl aller Treffer.</returns>
    public async Task<(IReadOnlyList<PostausgangZeile> Zeilen, int Gesamt)> SeiteAsync(Postausgangsabfrage frage, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(frage);
        (await DarfEinsehenAsync(abbruch)).Sicherstellen();
        var zeilen = Zeilen();
        foreach (var wort in (frage.Suche ?? "").ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            zeilen = zeilen.Where(z => (z.Empfaenger + " " + z.Adresse + " " + z.Betreff + " " + z.Anlass + " " + z.Bemerkung).ToLower().Contains(wort));
        }

        if (frage.Stand is { Count: > 0 } stand)
        {
            zeilen = zeilen.Where(z => stand.Contains(z.Stand));
        }

        if (frage.Anlass is { Count: > 0 } anlass)
        {
            zeilen = zeilen.Where(z => anlass.Contains(z.Anlass));
        }

        if (frage.Weg is { Count: > 0 } weg)
        {
            zeilen = zeilen.Where(z => weg.Contains(z.Weg));
        }

        if (frage.Nur is { } nur)
        {
            zeilen = zeilen.Where(z => nur.Contains(z.Id));
        }

        var gesamt = await zeilen.CountAsync(abbruch);
        var ausschnitt = await Sortieren(zeilen, frage.Sortierung ?? []).Skip(frage.Ab).Take(frage.Anzahl).ToListAsync(abbruch);
        return (ausschnitt.Select(z => new PostausgangZeile(z.Id, z.Eingestellt, z.Empfaenger ?? "?", z.Adresse ?? "?", z.Betreff, z.Anlass, z.Stand, z.Versuche,
            z.Unterdrueckt is { } grund ? $"{grund}: nicht verschickt, wird nicht nachgeholt" : z.Bemerkung, z.Weg)).ToList(), gesamt);
    }

    /// <summary>Stand wie <see cref="Zustellregel.Stand"/>, Empfänger je nach Art der Nachricht; alles als Teil der Abfrage.</summary>
    private IQueryable<Zeile> Zeilen()
    {
        var namen = db.Gueltig<Personenname>(Vereinszeit.Heute(zeit));
        return from e in db.Q<Postausgangseintrag>()
               join v in db.Q<Vorgang>() on e.VorgangId equals v.Id
               select new Zeile
               {
                   Id = e.Id, Eingestellt = v.Zeitpunkt, Betreff = e.Betreff, Anlass = e.Anlass, Weg = e.Weg, Unterdrueckt = e.Unterdrueckt, Versuche = db.Q<Zustellversuch>().Count(x => x.PostausgangseintragId == e.Id),
                   Adresse = e.Adresse ?? db.Q<Pushabo>().Where(a => a.Id == e.PushaboId).Select(a => a.Geraet).FirstOrDefault(),
                   Empfaenger = e.BestellungId != null ? (db.Q<Bestellung>().Where(b => b.Id == e.BestellungId).Select(b => b.Name).FirstOrDefault() ?? "gelöscht") + " (Gast)"
                       : e.MitgliedsantragId != null ? db.Q<Mitgliedsantrag>().Where(a => a.Id == e.MitgliedsantragId)
                           .Select(a => a.Mail == e.Adresse ? a.Vorname + " " + a.Nachname + " (Antrag)" : a.ErziehungsberechtigtName + " (Antrag " + a.Vorname + " " + a.Nachname + ")").FirstOrDefault()
                       : namen.Where(n => n.PersonId == (e.EmpfaengerPersonId ?? db.Q<Pushabo>().Where(a => a.Id == e.PushaboId).Select(a => (Guid?)a.PersonId).FirstOrDefault()))
                           .Select(n => (n.Rufname ?? n.Vorname) + " " + n.Nachname).FirstOrDefault(),
                   Stand = e.Unterdrueckt != null ? Zustellstand.Unterdrueckt : db.Q<Zustellversuch>().Any(x => x.PostausgangseintragId == e.Id && x.Erfolgreich) ? Zustellstand.Zugestellt
                       : db.Q<Zustellversuch>().Count(x => x.PostausgangseintragId == e.Id) >= Zustellregel.HoechstVersuche || db.Q<Zustellversuch>().Any(x => x.PostausgangseintragId == e.Id && x.Endgueltig) ? Zustellstand.Fehlgeschlagen : Zustellstand.Wartet,
                   Bemerkung = db.Q<Zustellversuch>().Where(x => x.PostausgangseintragId == e.Id).OrderByDescending(x => x.Zeitpunkt).Select(x => x.Bemerkung).FirstOrDefault(),
               };
    }

    private static IQueryable<Zeile> Sortieren(IQueryable<Zeile> zeilen, IReadOnlyList<(Postausgangsspalte Spalte, bool Absteigend)> sortierung)
    {
        IOrderedQueryable<Zeile>? geordnet = null;
        foreach (var (spalte, ab) in sortierung)
        {
            geordnet = spalte switch
            {
                Postausgangsspalte.Eingestellt => Nach(z => z.Eingestellt),
                Postausgangsspalte.Empfaenger => Nach(z => z.Empfaenger),
                Postausgangsspalte.Adresse => Nach(z => z.Adresse),
                Postausgangsspalte.Betreff => Nach(z => z.Betreff),
                Postausgangsspalte.Anlass => Nach(z => z.Anlass),
                Postausgangsspalte.Weg => Nach(z => z.Weg),
                Postausgangsspalte.Stand => Nach(z => z.Stand),
                _ => Nach(z => z.Bemerkung),
            };

            IOrderedQueryable<Zeile> Nach<T>(Expression<Func<Zeile, T>> wert) =>
                geordnet is null ? ab ? zeilen.OrderByDescending(wert) : zeilen.OrderBy(wert) : ab ? geordnet.ThenByDescending(wert) : geordnet.ThenBy(wert);
        }

        return (geordnet is null ? zeilen.OrderByDescending(z => z.Eingestellt) : geordnet.ThenByDescending(z => z.Eingestellt)).ThenBy(z => z.Id);
    }

    private sealed class Zeile
    {
        public Guid Id { get; init; }

        public DateTimeOffset Eingestellt { get; init; }

        public string? Empfaenger { get; init; }

        public string? Adresse { get; init; }

        public string Betreff { get; init; } = "";

        public string Anlass { get; init; } = "";

        public Zustellweg Weg { get; init; }

        public Unterdrueckungsgrund? Unterdrueckt { get; init; }

        public Zustellstand Stand { get; init; }

        public int Versuche { get; init; }

        public string? Bemerkung { get; init; }
    }
}
