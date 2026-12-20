using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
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

/// <summary>Was der Anbieter über eine Zahlung sagt. <paramref name="Weiterleitung"/>: Seite zum Bezahlen, solange sie offen ist.</summary>
public sealed record Anbieterzahlung(string Referenz, Anbieterstand Stand, long BetragCent, Uri? Weiterleitung);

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

    /// <summary>Erstattet eine Online-Zahlung ganz oder teilweise über den Anbieter.</summary>
    public async Task<NaechsteSchritte> ErstattenAsync(Guid onlinezahlungId, long betragCent, CancellationToken abbruch = default)
    {
        (await Kassenrechte.FuehrenAsync(db, ausfuehrung, Heute, abbruch)).Sicherstellen();
        var o = await db.Q<Onlinezahlung>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == onlinezahlungId, abbruch)
                ?? throw new FachlicherFehler("ZAHLUNG_UNBEKANNT", "Diese Zahlung gibt es nicht.");
        var gebucht = await db.Q<Zahlung>().Where(z => z.OnlinezahlungId == o.Id).Select(z => z.BetragCent).ToListAsync(abbruch);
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
        await db.Q<Forderungsposition>().Where(p => p.ForderungId == forderungId).Select(p => p.Art).FirstAsync(abbruch) switch
        {
            Positionsart.Startgeld => Zahlungszweck.Startgeld,
            Positionsart.Eintritt => Zahlungszweck.Ticket,
            Positionsart.Ware => Zahlungszweck.Shop,
            _ => Zahlungszweck.Beitrag,
        };

    /// <summary>Meldung des Anbieters: nur ein Anlass nachzusehen (FA-313). Unbekannte Nummern bleiben ohne Folge und ohne Auskunft.</summary>
    public async Task MeldungAsync(string name, string referenz, CancellationToken abbruch = default)
    {
        if (await db.Q<Onlinezahlung>().Where(o => o.Anbieter == name && o.Referenz == referenz).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(abbruch) is { } id)
        {
            await AbgleichenAsync(id, abbruch);
        }
    }

    private IQueryable<Onlinezahlung> Laufende() => Laufende(db);

    /// <summary>Begonnen, aber weder bezahlt noch abgebrochen.</summary>
    internal static IQueryable<Onlinezahlung> Laufende(Datenbank db) =>
        db.Q<Onlinezahlung>().Where(o => o.BeendetDurchId == null && !db.Q<Zahlung>().Any(z => z.OnlinezahlungId == o.Id));

    private IZahlungsanbieter Adapter(string name) => adapter.FirstOrDefault(a => a.Name == name)
        ?? throw new FachlicherFehler("ANBIETER_FEHLT", "Die Online-Zahlung ist gerade nicht erreichbar. Bitte überweisen Sie oder versuchen Sie es später.");
}
