using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;

namespace VereinPerfekt.Application.Turniere;

/// <summary>Link zur Spielsteuerung eines Felds; Pfad relativ zur Basisadresse.</summary>
public sealed record Feldadresse(int Feld, string Pfad, DateTimeOffset Seit);

/// <summary>Feste Adressen eines Turniers. Ohne <paramref name="Monitorcode"/> sind sie nach dem Turnier aufgeräumt.</summary>
/// <param name="Bis">Letzter Tag, an dem die Adressen gelten.</param>
public sealed record Turnieradressen(string? Monitorcode, int Felder, IReadOnlyList<Feldadresse> Feldsteuerung, DateOnly Bis);

/// <summary>Turnier hinter einer Monitoradresse, öffentlich.</summary>
public sealed record Monitorziel(Guid TurnierId, string Name, DateOnly Datum, string Code, int Felder);

/// <summary>
/// Feste Adressen eines Turniers (FA-901, FA-804): Sie entstehen mit dem Turnier, bleiben für die Turnierleitung sichtbar und werden nach dem Turnier
/// aufgeräumt. Monitoradressen zeigen nur Öffentliches; Feld-Links schreiben und lassen sich einzeln erneuern.
/// </summary>
public sealed class AdressenDienst(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, TurnierDienst turniere, IFeldschutz schutz, Turnierereignisse ereignisse)
{
    /// <summary>So viele volle Tage nach dem Turniertag gelten die Adressen noch (Klaus, 21.12.2026: 24 bis 72 Stunden).</summary>
    public const int Nachlauftage = 2;

    private DateOnly Heute => Vereinszeit.Heute(zeit);

    public static string Monitorpfad(string code, int? feld = null) => feld is { } f ? $"m/{code}/{f}" : $"m/{code}";

    public async Task<Turnieradressen> AdressenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var (t, v) = await turniere.LadenAsync(turnierId, abbruch: abbruch);
        var links = await Links(turnierId).AsNoTracking().Include(z => z.AngelegtDurch).Where(z => z.Art == Zugangslinkart.Feld).OrderBy(z => z.Feld).ToListAsync(abbruch);
        return new(t.Monitorcode, t.Felder, links.Select(z => new Feldadresse(z.Feld!.Value, $"feld/{Turniercodes.Klartext(schutz, z)}", z.AngelegtDurch.Zeitpunkt)).ToList(),
            v.Tag(t).AddDays(Nachlauftage));
    }

    /// <summary>Turnier zu einem Monitor-Code (Groß- und Kleinschreibung zählt nicht), sonst null.</summary>
    public async Task<Monitorziel?> MonitorAsync(string code, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(code);
        var c = code.Trim().ToUpperInvariant();
        return c.Length == Turniercodes.Monitorlaenge ? await Ziel(z => z.Turnier.Monitorcode == c).FirstOrDefaultAsync(abbruch) : null;
    }

    /// <summary>Monitore, die gerade in Frage kommen: Turniere von heute, sonst das nächste.</summary>
    public async Task<IReadOnlyList<Monitorziel>> AktuelleAsync(CancellationToken abbruch = default)
    {
        var heute = Heute;
        var liste = await Ziel(z => z.Turnier.Monitorcode != null && z.Veranstaltung.ErsterTag.AddDays(z.Turnier.Tagversatz) == heute).ToListAsync(abbruch);
        return liste.Count > 0 ? liste : await Ziel(z => z.Turnier.Monitorcode != null && z.Veranstaltung.ErsterTag.AddDays(z.Turnier.Tagversatz) > heute).Take(1).ToListAsync(abbruch);
    }

    /// <summary>Neuer Link für ein Feld; der alte gilt sofort nicht mehr (UC-805).</summary>
    public async Task<NaechsteSchritte> FeldErneuernAsync(Guid turnierId, int feld, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var (t, _) = await turniere.LadenAsync(turnierId, abbruch: abbruch);
        if (feld < 1 || feld > t.Felder || t.Monitorcode is null)
        {
            throw new FachlicherFehler("UNBEKANNT", $"Für Feld {feld} gibt es in diesem Turnier keinen Link.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Turnieradressen:{turnierId}", abbruch);
        var vorgang = db.NeuerVorgang("Feld-Link erneuert", ausfuehrung, zeit);
        (await Links(turnierId).Where(z => z.Art == Zugangslinkart.Feld && z.Feld == feld).ToListAsync(abbruch)).ForEach(z => z.SperrenVon(vorgang));
        await db.SaveChangesAsync(abbruch);   // erst sperren: höchstens ein gültiger Link je Feld
        db.Add(Turniercodes.Geraet(schutz, turnierId, Zugangslinkart.Feld, feld, vorgang));
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit($"Feld {feld} hat einen neuen Link; der alte gilt nicht mehr. Bitte an die Schiedsrichter weitergeben.");
    }

    /// <summary>Legt fehlende Adressen an, z. B. wenn ein Turnier nach dem Aufräumen auf einen neuen Tag verschoben wurde.</summary>
    public async Task<NaechsteSchritte> AnlegenAsync(Guid turnierId, CancellationToken abbruch = default)
    {
        (await turniere.DarfLeitenAsync(turnierId, abbruch)).Sicherstellen();
        var (t, v) = await turniere.LadenAsync(turnierId, true, abbruch);
        if (v.Tag(t).AddDays(Nachlauftage) < Heute)
        {
            throw new FachlicherFehler("TURNIER_VORBEI", "Das Turnier ist vorbei. Adressen für Monitore und Felder gibt es nur bis kurz danach.");
        }

        await using var transaktion = await db.Database.BeginTransactionAsync(abbruch);
        await db.SperrenAsync($"Turnieradressen:{turnierId}", abbruch);
        var vorgang = db.NeuerVorgang("Turnieradressen angelegt", ausfuehrung, zeit);
        await Turniercodes.ErgaenzenAsync(db, schutz, t, vorgang, abbruch);
        t.GeaendertVon(vorgang);
        await db.SaveChangesAsync(abbruch);
        await transaktion.CommitAsync(abbruch);
        ereignisse.Melden(turnierId);
        return NaechsteSchritte.Mit("Die Adressen für Monitore und Felder stehen bereit.");
    }

    /// <summary>Räumt nach dem Turnier auf (Automatik): Der Monitor-Code wird frei, Feld- und Pult-Links gelten nicht mehr.</summary>
    public async Task<int> AufraeumenAsync(CancellationToken abbruch = default)
    {
        var grenze = Heute.AddDays(-Nachlauftage);
        var vorbei = await (from t in db.Q<Turnier>() join v in db.Q<Veranstaltung>() on t.VeranstaltungId equals v.Id where v.ErsterTag.AddDays(t.Tagversatz) < grenze && t.Monitorcode != null select t).ToListAsync(abbruch);
        if (vorbei.Count == 0)
        {
            return 0;
        }

        var vorgang = Vorgang.Neu("Turnieradressen aufgeräumt", zeit.GetUtcNow(), Kanal.Automatik, regel: $"{Nachlauftage} Tage nach dem Turnier");
        db.Add(vorgang);
        var ids = vorbei.Select(t => t.Id).ToList();
        foreach (var t in vorbei)
        {
            t.Monitorcode = null;
            t.GeaendertVon(vorgang);
        }

        (await db.Q<Zugangslink>().Where(z => ids.Contains(z.TurnierId!.Value) && z.BeendetDurchId == null && (z.Art == Zugangslinkart.Feld || z.Art == Zugangslinkart.Regie)).ToListAsync(abbruch))
            .ForEach(z => z.SperrenVon(vorgang));
        await db.SaveChangesAsync(abbruch);
        ids.ForEach(ereignisse.Melden);
        return ids.Count;
    }

    private IQueryable<Zugangslink> Links(Guid turnierId) => db.Q<Zugangslink>().Where(z => z.TurnierId == turnierId && z.BeendetDurchId == null);

    private sealed class Paar   // Eigenschaften statt Konstruktor, damit EF Core die Bedingung übersetzen kann
    {
        public required Turnier Turnier { get; init; }

        public required Veranstaltung Veranstaltung { get; init; }
    }

    private IQueryable<Monitorziel> Ziel(System.Linq.Expressions.Expression<Func<Paar, bool>> bedingung) =>
        db.Q<Turnier>().AsNoTracking().Join(db.Q<Veranstaltung>(), t => t.VeranstaltungId, v => v.Id, (t, v) => new Paar { Turnier = t, Veranstaltung = v }).Where(bedingung)
            .OrderBy(z => z.Veranstaltung.ErsterTag.AddDays(z.Turnier.Tagversatz)).ThenBy(z => z.Turnier.Beginn).ThenBy(z => z.Turnier.Id)
            .Select(z => new Monitorziel(z.Turnier.Id, z.Turnier.Bezeichnung == null ? z.Veranstaltung.Name : z.Veranstaltung.Name + " (" + z.Turnier.Bezeichnung + ")", z.Veranstaltung.ErsterTag.AddDays(z.Turnier.Tagversatz), z.Turnier.Monitorcode!, z.Turnier.Felder));
}
