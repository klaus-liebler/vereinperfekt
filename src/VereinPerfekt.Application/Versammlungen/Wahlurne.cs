using System.Security.Cryptography;
using CorePerfect.Stimmgeheimnis;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Application.Versammlungen;

/// <param name="Ausgegeben">Ausgegebene Stimmzettel.</param>
/// <param name="Abgegeben">Eingeworfene Stimmzettel.</param>
/// <param name="JeAntwort">Kreuze je Antwort; Antworten ohne Kreuz fehlen.</param>
public sealed record Urnenstand(int Ausgegeben, int Abgegeben, IReadOnlyDictionary<Guid, int> JeAntwort);

/// <summary>
/// Gemeinsamer Teil geheimer Abstimmungen und anonymer Umfragen (WK-1121): Stimmzettel verdeckt unterschreiben, einwerfen, auszählen. Rechte prüfen die Fachdienste.
/// Nichts darf Person und Stimme verbinden, auch nicht Transaktionsnummer, Speicherort oder Reihenfolge: Vermerke werden bei jeder Ausgabe alle neu geschrieben,
/// Nachweise und Stimmzettel beim Auszählen, jeweils gemischt. Alle Methoden brauchen eine laufende Transaktion.
/// </summary>
public sealed class Wahlurne(Datenbank db, IFeldschutz schutz)
{
    private Task SperrenAsync(Guid urne, CancellationToken abbruch) => db.Database.CurrentTransaction is null
        ? throw new InvalidOperationException("Die Urne braucht eine laufende Transaktion.") : db.SperrenAsync($"Stimmurne {urne}", abbruch);

    /// <summary>Neue Urne für eine Abstimmung oder Umfrage, zum Speichern vorgemerkt.</summary>
    public void Aufstellen(Vorgang vorgang, Guid? abstimmung = null, Guid? umfrage = null)
    {
        var schluessel = VerdeckteUnterschrift.Erzeugen();
        var neu = new Stimmurne { AbstimmungId = abstimmung, UmfrageId = umfrage, OeffentlicherSchluessel = schluessel.Oeffentlich };
        neu.GeheimerSchluessel = schutz.Verschluesseln(schluessel.Geheim, neu.Bindung);
        neu.AngelegtVon(vorgang);
        db.Add(neu);
    }

    /// <summary>
    /// Gibt der Person ihren einen Stimmzettel: unterschreibt den verdeckten Wert. Für denselben Wert gibt es dieselbe Unterschrift noch einmal, falls die Antwort
    /// verloren ging; für einen anderen nicht.
    /// </summary>
    public async Task<byte[]> AusgebenAsync(Guid urneId, Guid person, byte[] verdeckt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(verdeckt);
        await SperrenAsync(urneId, abbruch);
        var urne = await db.Q<Stimmurne>().AsNoTracking().SingleAsync(u => u.Id == urneId, abbruch);
        if (urne.GeheimerSchluessel is not { } geheim)
        {
            throw Beendet();
        }

        var vermerke = await db.Q<Stimmvermerk>().AsNoTracking().Where(v => v.StimmurneId == urneId).ToListAsync(abbruch);
        if (vermerke.FirstOrDefault(v => v.PersonId == person) is { } schon)
        {
            return schon.Verdeckt is { } alt && CryptographicOperations.FixedTimeEquals(alt, verdeckt) ? schon.Unterschrift!
                : throw new FachlicherFehler("SCHON_AUSGEGEBEN", "Dieser Stimmzettel ist schon ausgegeben, an ein anderes Gerät oder einen anderen Browser. Abstimmen geht nur dort, und nur einmal.");
        }

        byte[] unterschrift;
        try
        {
            unterschrift = VerdeckteUnterschrift.Unterschreiben(schutz.Entschluesseln(geheim, urne.Bindung), verdeckt);
        }
        catch (ArgumentException)
        {
            throw new FachlicherFehler("STIMMZETTEL_UNGUELTIG", "Der Stimmzettel passt nicht zu dieser Abstimmung. Bitte die Seite neu laden.");
        }

        vermerke.Add(new() { StimmurneId = urneId, PersonId = person, Verdeckt = verdeckt, Unterschrift = unterschrift });
        await VermerkeNeuAsync(urneId, vermerke, true, abbruch);
        return unterschrift;
    }

    /// <summary>Alle Vermerke in zufälliger Reihenfolge neu: Keiner fällt als der jüngste auf.</summary>
    private async Task VermerkeNeuAsync(Guid urneId, List<Stimmvermerk> vermerke, bool mitUnterschrift, CancellationToken abbruch)
    {
        await db.Q<Stimmvermerk>().Where(v => v.StimmurneId == urneId).ExecuteDeleteAsync(abbruch);
        await NeuAsync([.. Gemischt(vermerke).Select(v => new Stimmvermerk
        {
            StimmurneId = urneId, PersonId = v.PersonId, Verdeckt = mitUnterschrift ? v.Verdeckt : null, Unterschrift = mitUnterschrift ? v.Unterschrift : null,
        })], abbruch);
    }

    /// <summary>Wirft eine Stimme ein. Kennt keine Person. Dieselbe Nummer noch einmal ist kein Fehler (Antwort verloren), zählt aber nicht.</summary>
    /// <param name="urneId">Urne.</param>
    /// <param name="nummer">Zufällige Nummer vom Handy.</param>
    /// <param name="unterschrift">Aufgedeckte Unterschrift.</param>
    /// <param name="pruefen">Prüft die Auswahl fachlich und liefert die Kreuze; wirft bei einem ungültigen Stimmzettel.</param>
    /// <param name="abbruch">Abbruch.</param>
    public async Task EinwerfenAsync(Guid urneId, byte[] nummer, byte[] unterschrift, Func<Stimmurne, Task<IReadOnlyList<Stimmkreuz>>> pruefen, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(pruefen);
        await SperrenAsync(urneId, abbruch);
        var urne = await db.Q<Stimmurne>().AsNoTracking().FirstOrDefaultAsync(u => u.Id == urneId, abbruch) ?? throw Beendet();
        if (!VerdeckteUnterschrift.Gueltig(urne.OeffentlicherSchluessel, nummer, unterschrift))
        {
            throw new FachlicherFehler("NICHT_BERECHTIGT", "Dieser Stimmzettel gilt hier nicht. Bitte die Seite neu laden.");
        }

        if (await db.Q<Stimmnachweis>().AnyAsync(n => n.StimmurneId == urneId && n.Nummer == nummer, abbruch))
        {
            return;
        }

        if (urne.GeheimerSchluessel is null)
        {
            throw Beendet();
        }

        var kreuze = await pruefen(urne);
        var zettel = new Stimmzettel { StimmurneId = urneId };
        foreach (var k in kreuze)
        {
            k.StimmzettelId = zettel.Id;
        }

        await NeuAsync([new Stimmnachweis { StimmurneId = urneId, Nummer = nummer, Unterschrift = unterschrift }, zettel], abbruch);
        await NeuAsync([.. kreuze], abbruch);
    }

    /// <summary>
    /// Schließt die Urne und zählt. Danach ist der geheime Schlüssel weg, Vermerke, Nachweise und Stimmzettel stehen gemischt neu in der Datenbank.
    /// Ob genug Stimmen da sind, prüft der Aufrufer (<see cref="AnzahlAsync"/>).
    /// </summary>
    public async Task<Urnenstand> AuszaehlenAsync(Guid urneId, Vorgang vorgang, CancellationToken abbruch = default)
    {
        await SperrenAsync(urneId, abbruch);
        var urne = await db.Q<Stimmurne>().SingleAsync(u => u.Id == urneId, abbruch);
        urne.GeheimerSchluessel = null;
        urne.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);

        var vermerke = await db.Q<Stimmvermerk>().AsNoTracking().Where(v => v.StimmurneId == urneId).ToListAsync(abbruch);
        await VermerkeNeuAsync(urneId, vermerke, false, abbruch);

        var nachweise = await db.Q<Stimmnachweis>().AsNoTracking().Where(n => n.StimmurneId == urneId).ToListAsync(abbruch);
        var zettel = await db.Q<Stimmzettel>().AsNoTracking().Where(z => z.StimmurneId == urneId).ToListAsync(abbruch);
        var kreuze = (await Kreuze(urneId).AsNoTracking().ToListAsync(abbruch)).ToLookup(k => k.StimmzettelId);
        await StimmenLoeschenAsync(urneId, abbruch);
        await db.Q<Stimmnachweis>().Where(n => n.StimmurneId == urneId).ExecuteDeleteAsync(abbruch);
        await NeuAsync([.. Gemischt(nachweise).Select(n => new Stimmnachweis { StimmurneId = urneId, Nummer = n.Nummer, Unterschrift = n.Unterschrift })], abbruch);
        var neu = Gemischt(zettel).Select(z => (Zettel: new Stimmzettel { StimmurneId = urneId }, Kreuze: kreuze[z.Id])).ToList();
        await NeuAsync([.. neu.Select(z => z.Zettel)], abbruch);
        await NeuAsync([.. Gemischt(neu.SelectMany(z => z.Kreuze.Select(k => new Stimmkreuz { StimmzettelId = z.Zettel.Id, AbstimmungsoptionId = k.AbstimmungsoptionId, UmfragepunktId = k.UmfragepunktId })))], abbruch);
        return await StandAsync(urneId, abbruch);
    }

    /// <summary>Ausgegebene und eingeworfene Stimmzettel; ab hier kommt bis zum Ende der Transaktion nichts mehr dazu.</summary>
    public async Task<(int Ausgegeben, int Abgegeben)> AnzahlAsync(Guid urneId, CancellationToken abbruch = default)
    {
        await SperrenAsync(urneId, abbruch);
        return (await db.Q<Stimmvermerk>().CountAsync(v => v.StimmurneId == urneId, abbruch), await db.Q<Stimmnachweis>().CountAsync(n => n.StimmurneId == urneId, abbruch));
    }

    /// <summary>Zählt, was in der Urne liegt. Nur nach dem Ende aufrufen.</summary>
    public async Task<Urnenstand> StandAsync(Guid urneId, CancellationToken abbruch = default) => new(
        await db.Q<Stimmvermerk>().CountAsync(v => v.StimmurneId == urneId, abbruch),
        await db.Q<Stimmnachweis>().CountAsync(n => n.StimmurneId == urneId, abbruch),
        await Kreuze(urneId).GroupBy(k => (k.AbstimmungsoptionId ?? k.UmfragepunktId)!.Value).Select(g => new { g.Key, Zahl = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Zahl, abbruch));

    /// <summary>Löscht Stimmzettel und Kreuze; Nachweise und Vermerke bleiben als bloße Zahl der Antworten (Umfragen).</summary>
    public async Task StimmenLoeschenAsync(Guid urneId, CancellationToken abbruch = default)
    {
        await Kreuze(urneId).ExecuteDeleteAsync(abbruch);
        await db.Q<Stimmzettel>().Where(z => z.StimmurneId == urneId).ExecuteDeleteAsync(abbruch);
    }

    /// <summary>Löscht die Urne mit allem darin: verworfen, zu wenige Stimmen oder Frist abgelaufen.</summary>
    public async Task LeerenAsync(Guid urneId, CancellationToken abbruch = default)
    {
        await SperrenAsync(urneId, abbruch);
        await StimmenLoeschenAsync(urneId, abbruch);
        await db.Q<Stimmnachweis>().Where(n => n.StimmurneId == urneId).ExecuteDeleteAsync(abbruch);
        await db.Q<Stimmvermerk>().Where(v => v.StimmurneId == urneId).ExecuteDeleteAsync(abbruch);
        await db.Q<Stimmurne>().Where(u => u.Id == urneId).ExecuteDeleteAsync(abbruch);
        foreach (var e in db.ChangeTracker.Entries<Stimmurne>().Where(e => e.Entity.Id == urneId).ToList())
        {
            e.State = EntityState.Detached;
        }
    }

    internal IQueryable<Stimmkreuz> Kreuze(Guid urneId) => db.Q<Stimmkreuz>().Where(k => db.Q<Stimmzettel>().Any(z => z.Id == k.StimmzettelId && z.StimmurneId == urneId));

    internal static FachlicherFehler Beendet() => new("ABSTIMMUNG_BEENDET", "Diese Abstimmung ist beendet.");

    private static List<T> Gemischt<T>(IEnumerable<T> zeilen)
    {
        var liste = zeilen.ToArray();
        RandomNumberGenerator.Shuffle(liste.AsSpan());
        return [.. liste];
    }

    /// <summary>Speichert und vergisst: Der Datenbankkontext einer offenen Seite soll keine Stimmen im Speicher behalten.</summary>
    private async Task NeuAsync(IReadOnlyList<object> zeilen, CancellationToken abbruch)
    {
        db.AddRange(zeilen);
        await db.SaveChangesAsync(abbruch);
        foreach (var z in zeilen)
        {
            db.Entry(z).State = EntityState.Detached;
        }
    }
}

/// <summary>
/// Nimmt Stimmen ohne Anmeldung an (WK-1121). Bewusst ohne <see cref="IAusfuehrung"/>: Dieser Dienst kann gar nicht wissen, wer abstimmt, und schreibt keinen Vorgang.
/// </summary>
public sealed class StimmabgabeDienst(Datenbank db, TimeProvider zeit, Wahlurne wahlurne)
{
    public async Task EinwerfenAsync(Guid urneId, byte[] nummer, byte[] unterschrift, IReadOnlyCollection<Guid> optionen, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(optionen);
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        await wahlurne.EinwerfenAsync(urneId, nummer, unterschrift, async u => u.AbstimmungId is { } a ? await SitzungsDienst.KreuzeAsync(db, a, optionen, abbruch)
            : await Umfragen.UmfrageDienst.KreuzeAsync(db, u.UmfrageId!.Value, optionen, Vereinszeit.Heute(zeit), abbruch), abbruch);
        if (transaktion is not null)
        {
            await transaktion.CommitAsync(abbruch);
        }
    }
}
