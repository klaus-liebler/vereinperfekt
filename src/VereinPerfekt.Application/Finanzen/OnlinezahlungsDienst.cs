using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Finanzen;

/// <param name="Schluessel">Idempotenzschlüssel: Derselbe Schlüssel legt beim Anbieter nie eine zweite Zahlung an.</param>
/// <param name="BetragCent">Betrag in Cent, immer Euro.</param>
/// <param name="Verwendungszweck">Steht auf der Seite des Anbieters; keine Namen und Gründe.</param>
/// <param name="Zahlart">Gewählte Zahlart.</param>
/// <param name="Rueckkehr">Dorthin schickt der Anbieter die zahlende Person zurück.</param>
public sealed record Zahlungsauftrag(Guid Schluessel, long BetragCent, string Verwendungszweck, Onlinezahlart Zahlart, Uri Rueckkehr);

public enum Anbieterstand
{
    Offen,
    Bezahlt,
    Abgebrochen,
}

/// <summary>Was der Anbieter über eine Zahlung sagt.</summary>
/// <param name="Referenz">Nummer beim Anbieter.</param>
/// <param name="Stand">Offen, bezahlt oder abgebrochen; eine Erstattung ändert daran nichts.</param>
/// <param name="BetragCent">Gezahlter Betrag, ohne Abzug von Erstattungen.</param>
/// <param name="Weiterleitung">Seite zum Bezahlen, solange die Zahlung offen ist.</param>
/// <param name="ErstattetCent">Beauftragte und ausgeführte Erstattungen zusammen, ohne gescheiterte.</param>
/// <param name="ZurueckgebuchtCent">Von der Bank oder Karte der zahlenden Person zurückgeholt, ohne aufgehobene Rückbuchungen.</param>
public sealed record Anbieterzahlung(string Referenz, Anbieterstand Stand, long BetragCent, Uri? Weiterleitung, long ErstattetCent = 0, long ZurueckgebuchtCent = 0);

/// <summary>Bezahlte Online-Zahlung, von der noch etwas erstattet werden kann.</summary>
/// <param name="RestCent">Gezahlt, abzüglich Erstattungen und Rückbuchungen.</param>
public sealed record Erstattbar(Guid Id, Guid ForderungId, Onlinezahlart Zahlart, string Anbieter, long RestCent);

/// <summary>
/// Port zu einem Zahlungsdienstleister (FA-312). Alles Anbietereigene steckt im Adapter. Kartendaten sieht VereinPerfekt nie. Antwortet der
/// Anbieter nicht, wirft der Adapter; alle Aufrufe dürfen wiederholt werden.
/// </summary>
public interface IZahlungsanbieter
{
    string Name { get; }

    /// <summary>Auskunft, welche Zahlart der Adapter für welchen Zweck kann.</summary>
    IReadOnlySet<(Zahlungszweck Zweck, Onlinezahlart Zahlart)> Moeglich { get; }

    Task<Anbieterzahlung> AnlegenAsync(Zahlungsauftrag auftrag, CancellationToken abbruch = default);

    Task<Anbieterzahlung> StandAsync(string referenz, CancellationToken abbruch = default);

    /// <param name="referenz">Nummer der Zahlung beim Anbieter.</param>
    /// <param name="betragCent">Ganz oder ein Teil.</param>
    /// <param name="schluessel">Idempotenzschlüssel der Erstattung.</param>
    /// <param name="abbruch">Abbruch.</param>
    Task ErstattenAsync(string referenz, long betragCent, string schluessel, CancellationToken abbruch = default);
}

/// <summary>Zeile der Freischaltung: was ein Adapter kann und ob es eingeschaltet ist.</summary>
public sealed record Zahlartzeile(Zahlungszweck Zweck, Onlinezahlart Zahlart, string Anbieter, bool Eingeschaltet);

/// <summary>
/// Online-Zahlung einer Forderung (FA-312 bis FA-314). Betrag und Stand holt der Dienst immer selbst beim Anbieter; die Rückkehr auf die Seite ist
/// nur ein Anlass nachzusehen. Gebucht wird genau einmal. Während eines Aufrufs beim Anbieter ist nie eine Sperre oder Transaktion offen.
/// </summary>
public sealed class OnlinezahlungsDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, IEnumerable<IZahlungsanbieter> anbieter)
{
    /// <summary>So lange wird täglich nach Rückbuchungen gesehen, falls eine Meldung verloren ging. Fristen je Zahlart ⚑ prüfen.</summary>
    public const int NachschauTage = 180;

    private readonly List<IZahlungsanbieter> adapter = [.. anbieter];

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    // ---- Freischaltung ----

    public async Task<IReadOnlyList<Zahlartzeile>> FreischaltungAsync(CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var ein = await AktiveAsync(abbruch);
        return adapter.SelectMany(a => a.Moeglich.Select(m => new Zahlartzeile(m.Zweck, m.Zahlart, a.Name, ein.Any(f => (f.Zweck, f.Zahlart, f.Anbieter) == (m.Zweck, m.Zahlart, a.Name)))))
            .OrderBy(z => z.Zweck).ThenBy(z => z.Zahlart).ThenBy(z => z.Anbieter, StringComparer.Ordinal).ToList();
    }

    /// <summary>Je Zweck und Zahlart gilt ein Anbieter; Einschalten löst einen anderen ab.</summary>
    public async Task SchaltenAsync(Zahlungszweck zweck, Onlinezahlart zahlart, string name, bool ein, CancellationToken abbruch = default)
    {
        (await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        if (!adapter.Any(a => a.Name == name && a.Moeglich.Contains((zweck, zahlart))))
        {
            throw new FachlicherFehler("ZAHLART_UNMOEGLICH", "Diese Zahlart ist dafür nicht eingerichtet.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        var bisher = await db.Q<Zahlartfreigabe>().FirstOrDefaultAsync(f => f.Zweck == zweck && f.Zahlart == zahlart && f.BeendetDurchId == null, abbruch);
        if (ein ? bisher?.Anbieter == name : bisher?.Anbieter != name)
        {
            return;
        }

        var vorgang = db.NeuerVorgang(ein ? "Zahlart eingeschaltet" : "Zahlart ausgeschaltet", ausfuehrung, zeit);
        if (bisher is not null)
        {
            bisher.BeendetVon(vorgang);
            await db.SaveChangesAsync(abbruch);
        }

        if (ein)
        {
            var neu = new Zahlartfreigabe { Zweck = zweck, Zahlart = zahlart, Anbieter = name };
            neu.AngelegtVon(vorgang);
            db.Add(neu);
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
    }

    /// <summary>Was jetzt angeboten wird: eingeschaltet und vom Adapter dieses Servers noch unterstützt.</summary>
    public async Task<IReadOnlyList<Onlinezahlart>> ZahlartenAsync(Zahlungszweck zweck, CancellationToken abbruch = default) =>
        (await AktiveAsync(abbruch)).Where(f => f.Zweck == zweck && adapter.Any(a => a.Name == f.Anbieter && a.Moeglich.Contains((zweck, f.Zahlart))))
        .Select(f => f.Zahlart).Order().ToList();

    private Task<List<Zahlartfreigabe>> AktiveAsync(CancellationToken abbruch) => db.Q<Zahlartfreigabe>().AsNoTracking().Where(f => f.BeendetDurchId == null).ToListAsync(abbruch);

    // ---- Zahlen ----

    /// <summary>Beginnt die Zahlung der eigenen Beitragsforderung oder setzt eine begonnene fort; liefert die Seite des Anbieters.</summary>
    /// <param name="forderungId">Offene Forderung der angemeldeten Person.</param>
    /// <param name="zahlart">Gewählte Zahlart.</param>
    /// <param name="rueckkehr">Baut aus der Id der Online-Zahlung die Rückkehradresse.</param>
    /// <param name="abbruch">Abbruch.</param>
    public Task<Uri> BeginnenAsync(Guid forderungId, Onlinezahlart zahlart, Func<Guid, Uri> rueckkehr, CancellationToken abbruch = default) =>
        BeginnenAsync(forderungId, ausfuehrung.PersonId is { } ich ? f => f.ZahlerPersonId == ich : f => false, zahlart, rueckkehr, abbruch);

    /// <summary>Dasselbe für einen Gast; dass ihm die Bestellung gehört, hat der rufende Dienst am Link geprüft.</summary>
    internal Task<Uri> BeginnenAsync(Bestellung bestellung, Guid forderungId, Onlinezahlart zahlart, Func<Guid, Uri> rueckkehr, CancellationToken abbruch) =>
        BeginnenAsync(forderungId, f => f.BestellungId == bestellung.Id, zahlart, rueckkehr, abbruch);

    private async Task<Uri> BeginnenAsync(Guid forderungId, Expression<Func<Forderung, bool>> eigene, Onlinezahlart zahlart, Func<Guid, Uri> rueckkehr, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(rueckkehr);
        var laufend = await Laufende().Where(o => o.ForderungId == forderungId).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(abbruch);
        if (laufend is { } alt)
        {
            await AbgleichenAsync(alt, abbruch);
        }

        Onlinezahlung o;
        await using (var transaktion = await db.Database.BeginTransactionAsync(abbruch))
        {
            await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
            if (!await db.Q<Forderung>().Where(eigene).AnyAsync(f => f.Id == forderungId, abbruch))
            {
                throw new FachlicherFehler("FORDERUNG_UNBEKANNT", "Diese Forderung gibt es nicht.");
            }

            if (await db.Q<Forderungsstorno>().AnyAsync(s => s.ForderungId == forderungId, abbruch))
            {
                throw new FachlicherFehler("STORNIERT", "Diese Forderung ist storniert.");
            }

            if (await ZahlungsDienst.OffeneLastschriften(db).AnyAsync(l => l.ForderungId == forderungId, abbruch))
            {
                throw new FachlicherFehler("IM_EINZUG", "Der Betrag wird gerade von Ihrem Konto abgebucht. Sie müssen nichts tun.");
            }

            var offen = await db.Q<Forderungsposition>().Where(p => p.ForderungId == forderungId).SumAsync(p => p.BetragCent, abbruch)
                        - await db.Q<Zahlung>().Where(z => z.ForderungId == forderungId).SumAsync(z => z.BetragCent, abbruch);
            if (offen <= 0)
            {
                throw new FachlicherFehler("SCHON_BEZAHLT", "Diese Forderung ist schon bezahlt. Danke!");
            }

            var vorhanden = await Laufende().FirstOrDefaultAsync(x => x.ForderungId == forderungId, abbruch);
            if (vorhanden is null)
            {
                var zweck = await ZweckAsync(db, forderungId, abbruch);
                var name = (await AktiveAsync(abbruch)).FirstOrDefault(f => f.Zweck == zweck && f.Zahlart == zahlart)?.Anbieter;
                if (name is null || !adapter.Any(a => a.Name == name))
                {
                    throw new FachlicherFehler("ZAHLART_UNMOEGLICH", "Diese Zahlart ist gerade nicht eingeschaltet.");
                }

                vorhanden = new Onlinezahlung { ForderungId = forderungId, Zahlart = zahlart, Anbieter = name, BetragCent = offen };
                vorhanden.AngelegtVon(db.NeuerVorgang("Online-Zahlung begonnen", ausfuehrung, zeit));
                db.Add(vorhanden);
                await db.SaveChangesAsync(abbruch);
            }

            o = vorhanden;
            await transaktion.CommitAsync(abbruch);
        }

        var a = Adapter(o.Anbieter);
        Anbieterzahlung stand;
        if (o.Referenz is null)
        {
            var f = await db.Q<Forderung>().AsNoTracking().SingleAsync(x => x.Id == forderungId, abbruch);
            stand = await a.AnlegenAsync(new(o.Id, o.BetragCent, ZahlungsDienst.Verwendungszweck(f.Nummer, f.BestellungId is not null), o.Zahlart, rueckkehr(o.Id)), abbruch);
            o.Referenz = stand.Referenz;
            o.GeaendertVon(db.NeuerVorgang("Online-Zahlung beim Anbieter angelegt", ausfuehrung, zeit));
            await db.SaveChangesAsync(abbruch);
        }
        else
        {
            stand = await a.StandAsync(o.Referenz, abbruch);
        }

        return stand.Weiterleitung ?? rueckkehr(o.Id);
    }

    /// <summary>
    /// Fragt den Anbieter und bucht, was dort bezahlt ist. Darf beliebig oft und gleichzeitig laufen (Rückkehr, Meldung, Abgleich). Es verrät nichts und
    /// braucht deshalb kein Recht.
    /// </summary>
    public async Task<Anbieterstand> AbgleichenAsync(Guid onlinezahlungId, CancellationToken abbruch = default)
    {
        var o = await db.Q<Onlinezahlung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == onlinezahlungId, abbruch)
                ?? throw new FachlicherFehler("ZAHLUNG_UNBEKANNT", "Diese Zahlung gibt es nicht.");
        if (o.Beendet)
        {
            return Anbieterstand.Abgebrochen;
        }

        if (o.Referenz is null || await db.Q<Zahlung>().AnyAsync(z => z.OnlinezahlungId == o.Id, abbruch))
        {
            return o.Referenz is null ? Anbieterstand.Offen : Anbieterstand.Bezahlt;
        }

        var stand = await Adapter(o.Anbieter).StandAsync(o.Referenz, abbruch);
        if (stand.Stand == Anbieterstand.Offen)
        {
            return stand.Stand;
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (await Laufende().FirstOrDefaultAsync(x => x.Id == o.Id, abbruch) is not { } offen)
        {
            return stand.Stand;   // inzwischen von anderer Stelle erledigt
        }

        if (stand.Stand == Anbieterstand.Bezahlt)
        {
            // Gebucht wird, was wirklich gezahlt ist; der Rest bliebe offen.
            var z = new Zahlung { ForderungId = o.ForderungId, Art = Zahlungsart.Online, BetragCent = stand.BetragCent, Buchungstag = Heute, OnlinezahlungId = o.Id };
            z.Durch(db.NeuerVorgang("Online-Zahlung eingegangen", ausfuehrung, zeit));
            db.Add(z);
        }
        else
        {
            offen.BeendetVon(db.NeuerVorgang("Online-Zahlung abgebrochen", ausfuehrung, zeit));
        }

        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return stand.Stand;
    }

    /// <summary>Regelmäßiger Abgleich: findet Zahlungen, bei denen niemand auf die Seite zurückgekehrt ist.</summary>
    public async Task<int> AlleAbgleichenAsync(CancellationToken abbruch = default)
    {
        var namen = adapter.Select(a => a.Name).ToList();
        var erledigt = 0;
        var fehler = new List<Exception>();
        // Der Anbieter hat nie geantwortet und niemand hat es noch einmal versucht: freigeben, sonst bliebe die Forderung gesperrt.
        var gestern = zeit.GetUtcNow().AddDays(-1);
        var verwaist = await db.Q<Onlinezahlung>().Where(o => o.BeendetDurchId == null && o.Referenz == null && o.AngelegtDurch.Zeitpunkt < gestern).ToListAsync(abbruch);
        if (verwaist.Count > 0)
        {
            var vorgang = db.NeuerVorgang("Online-Zahlung ohne Antwort des Anbieters beendet", ausfuehrung, zeit);
            verwaist.ForEach(o => o.BeendetVon(vorgang));
            await db.SaveChangesAsync(abbruch);
            erledigt += verwaist.Count;
        }

        foreach (var id in await Laufende().Where(o => o.Referenz != null && namen.Contains(o.Anbieter)).Select(o => o.Id).ToListAsync(abbruch))
        {
            try
            {
                erledigt += await AbgleichenAsync(id, abbruch) == Anbieterstand.Offen ? 0 : 1;
            }
            catch (Exception e) when (!abbruch.IsCancellationRequested)
            {
                fehler.Add(e);   // eine unklare Zahlung hält die anderen nicht auf
                db.NeuBeginnen();
            }
        }

        return fehler.Count == 0 ? erledigt : throw new AggregateException("Online-Zahlungen ohne klare Auskunft", fehler);
    }

    /// <summary>Sieht bei den bezahlten Zahlungen der letzten Monate nach, ob beim Anbieter etwas erstattet oder zurückgebucht wurde.</summary>
    /// <returns>Anzahl der übernommenen Änderungen.</returns>
    public async Task<int> BezahlteAbgleichenAsync(CancellationToken abbruch = default)
    {
        var (namen, ab) = (adapter.Select(a => a.Name).ToList(), Heute.AddDays(-NachschauTage));
        var uebernommen = 0;
        var fehler = new List<Exception>();
        foreach (var o in await db.Q<Onlinezahlung>().AsNoTracking().Where(o => namen.Contains(o.Anbieter) && db.Q<Zahlung>().Any(z => z.OnlinezahlungId == o.Id && z.Buchungstag >= ab)).ToListAsync(abbruch))
        {
            try
            {
                uebernommen += await NachziehenAsync(o, abbruch) ? 1 : 0;
            }
            catch (Exception e) when (!abbruch.IsCancellationRequested)
            {
                fehler.Add(e);
                db.NeuBeginnen();
            }
        }

        return fehler.Count == 0 ? uebernommen : throw new AggregateException("Bezahlte Online-Zahlungen ohne klare Auskunft", fehler);
    }

    /// <summary>Übernimmt Erstattungen und Rückbuchungen, die beim Anbieter entstanden sind, und nimmt gescheiterte zurück: Danach stimmt unser Betrag mit seinem überein.</summary>
    /// <returns><c>true</c>, wenn etwas gebucht wurde.</returns>
    private async Task<bool> NachziehenAsync(Onlinezahlung o, CancellationToken abbruch)
    {
        var gebucht = await GebuchtAsync(o.Id, abbruch);
        if (o.Referenz is null || gebucht.Count == 0)
        {
            return false;
        }

        var stand = await Adapter(o.Anbieter).StandAsync(o.Referenz, abbruch);
        var fehlt = stand.BetragCent - stand.ErstattetCent - stand.ZurueckgebuchtCent - gebucht.Sum();
        if (stand.Stand != Anbieterstand.Bezahlt || fehlt == 0)
        {
            return false;
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if ((await GebuchtAsync(o.Id, abbruch)).Count != gebucht.Count)
        {
            return false;   // Inzwischen wurde gebucht, die Auskunft ist veraltet. Das nächste Nachsehen klärt es.
        }

        var z = new Zahlung { ForderungId = o.ForderungId, Art = Zahlungsart.Online, BetragCent = fehlt, Buchungstag = Heute, OnlinezahlungId = o.Id };
        z.Durch(db.NeuerVorgang(fehlt > 0 ? "Erstattung oder Rückbuchung beim Anbieter aufgehoben" : stand.ZurueckgebuchtCent > 0 ? "Online-Zahlung zurückgebucht" : "Online-Zahlung beim Anbieter erstattet", ausfuehrung, zeit));
        db.Add(z);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        return true;
    }

    private Task<List<long>> GebuchtAsync(Guid onlinezahlungId, CancellationToken abbruch) => db.Q<Zahlung>().Where(z => z.OnlinezahlungId == onlinezahlungId).Select(z => z.BetragCent).ToListAsync(abbruch);

    /// <summary>
    /// Forderungen, die durch eine Rückbuchung oder Erstattung beim Anbieter wieder offen sind und um die sich die Kasse noch nicht gekümmert hat: weder
    /// erinnert noch storniert noch bezahlt. Was die Kasse selbst erstattet, weiß sie schon.
    /// </summary>
    internal static async Task<IReadOnlyList<ZuTun>> ZuTunAsync(Datenbank db, IAusfuehrung ausfuehrung, DateOnly heute, CancellationToken abbruch)
    {
        if (!(await Kassenrechte.FuehrenAsync(db, ausfuehrung, heute, abbruch)).Erlaubt)
        {
            return [];
        }

        var nummern = await (from f in db.Q<Forderung>()
                             where !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id)
                                 && db.Q<Zahlung>().Any(z => z.ForderungId == f.Id && z.OnlinezahlungId != null && z.BetragCent < 0 && z.Vorgang.HandelndePersonId == null
                                     && !db.Q<Zahlungserinnerung>().Any(e => e.ForderungId == f.Id && e.Vorgang.Zeitpunkt > z.Vorgang.Zeitpunkt))
                                 && db.Q<Zahlung>().Where(z => z.ForderungId == f.Id).Sum(z => z.BetragCent) < db.Q<Forderungsposition>().Where(p => p.ForderungId == f.Id).Sum(p => p.BetragCent)
                             orderby f.Nummer
                             select f.Nummer).ToListAsync(abbruch);
        return nummern.Count == 0 ? [] : [new($"Online-Zahlung zurückgeholt, wieder offen: {string.Join(", ", nummern.Take(3).Select(n => $"RE{n}"))}{(nummern.Count > 3 ? $" und {nummern.Count - 3} weitere" : "")}", "finanzen/offen")];
    }

    // ---- Erstatten ----

    /// <summary>Was sich noch online erstatten lässt; Zahlungen eines nicht mehr eingerichteten Anbieters fehlen.</summary>
    public async Task<IReadOnlyList<Erstattbar>> ErstattbareAsync(CancellationToken abbruch = default)
    {
        (await Kassenrechte.LesenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var namen = adapter.Select(a => a.Name).ToList();
        return await db.Q<Onlinezahlung>().Where(o => o.Referenz != null && namen.Contains(o.Anbieter) && db.Q<Zahlung>().Where(z => z.OnlinezahlungId == o.Id).Sum(z => z.BetragCent) > 0).OrderBy(o => o.Id)
            .Select(o => new Erstattbar(o.Id, o.ForderungId, o.Zahlart, o.Anbieter, db.Q<Zahlung>().Where(z => z.OnlinezahlungId == o.Id).Sum(z => z.BetragCent))).ToListAsync(abbruch);
    }

    /// <summary>Erstattet eine Online-Zahlung ganz oder teilweise über den Anbieter.</summary>
    public async Task<NaechsteSchritte> ErstattenAsync(Guid onlinezahlungId, long betragCent, CancellationToken abbruch = default)
    {
        (await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var o = await db.Q<Onlinezahlung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == onlinezahlungId, abbruch)
                ?? throw new FachlicherFehler("ZAHLUNG_UNBEKANNT", "Diese Zahlung gibt es nicht.");
        // Der Schlüssel schützt beim Anbieter nur kurze Zeit (Mollie: eine Stunde). Was dort schon erstattet ist, wird deshalb zuerst übernommen.
        if (await NachziehenAsync(o, abbruch))
        {
            throw new FachlicherFehler("STAND_GEAENDERT", "Beim Zahlungsanbieter hatte sich etwas geändert, z. B. durch eine frühere Erstattung. Das ist jetzt gebucht. Bitte den Betrag prüfen und bei Bedarf noch einmal erstatten.");
        }

        var gebucht = await GebuchtAsync(o.Id, abbruch);
        if (betragCent <= 0 || betragCent > gebucht.Sum())
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", $"Erstattet werden können höchstens {Geld.Text(gebucht.Sum())}.");
        }

        // Der Schlüssel zählt die bisherigen Buchungen: Ein zweiter Klick oder ein Versuch nach einem Abbruch erstattet nicht doppelt.
        await Adapter(o.Anbieter).ErstattenAsync(o.Referenz!, betragCent, $"{o.Id:N}-{gebucht.Count}", abbruch);
        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync(ZahlungsDienst.Sperre, abbruch);
        if (await db.Q<Zahlung>().CountAsync(z => z.OnlinezahlungId == o.Id, abbruch) == gebucht.Count)
        {
            var z = new Zahlung { ForderungId = o.ForderungId, Art = Zahlungsart.Online, BetragCent = -betragCent, Buchungstag = Heute, OnlinezahlungId = o.Id };
            z.Durch(db.NeuerVorgang("Online-Zahlung erstattet", ausfuehrung, zeit));
            db.Add(z);
            await db.SaveChangesAsync(abbruch);
        }

        await transaktion.CommitAsync(abbruch);
        return NaechsteSchritte.Mit($"{Geld.Text(betragCent)} werden erstattet.", new Folgeschritt("Offene Forderungen", "/finanzen/offen", true));
    }

    /// <summary>Zweck nach den Positionen; je Forderung gibt es heute nur eine Art.</summary>
    internal static async Task<Zahlungszweck> ZweckAsync(Datenbank db, Guid forderungId, CancellationToken abbruch) =>
        await db.Q<Forderungsposition>().Where(p => p.ForderungId == forderungId).Select(p => p.Art).Distinct().ToListAsync(abbruch) switch
        {
            var a when a.Contains(Positionsart.Startgeld) || a.Contains(Positionsart.Spendenaufschlag) => Zahlungszweck.Startgeld,
            var a when a.Contains(Positionsart.Eintritt) => Zahlungszweck.Ticket,   // auch mit Ware zusammen
            var a when a.Contains(Positionsart.Ware) => Zahlungszweck.Shop,
            _ => Zahlungszweck.Beitrag,
        };

    /// <summary>Meldung des Anbieters: nur ein Anlass nachzusehen (FA-313). Unbekannte Nummern bleiben ohne Folge und ohne Auskunft.</summary>
    public async Task MeldungAsync(string name, string referenz, CancellationToken abbruch = default)
    {
        if (await db.Q<Onlinezahlung>().AsNoTracking().FirstOrDefaultAsync(o => o.Anbieter == name && o.Referenz == referenz, abbruch) is { } o && await AbgleichenAsync(o.Id, abbruch) == Anbieterstand.Bezahlt)
        {
            await NachziehenAsync(o, abbruch);
        }
    }

    private IQueryable<Onlinezahlung> Laufende() => Laufende(db);

    /// <summary>Begonnen, aber weder bezahlt noch abgebrochen.</summary>
    internal static IQueryable<Onlinezahlung> Laufende(Datenbank db) =>
        db.Q<Onlinezahlung>().Where(o => o.BeendetDurchId == null && !db.Q<Zahlung>().Any(z => z.OnlinezahlungId == o.Id));

    private IZahlungsanbieter Adapter(string name) => adapter.FirstOrDefault(a => a.Name == name)
        ?? throw new FachlicherFehler("ANBIETER_FEHLT", "Die Online-Zahlung ist gerade nicht erreichbar. Bitte überweisen Sie oder versuchen Sie es später.");
}
