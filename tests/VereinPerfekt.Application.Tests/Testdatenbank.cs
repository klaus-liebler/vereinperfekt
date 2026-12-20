using Microsoft.EntityFrameworkCore;
using Npgsql;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;
using Webkern.Sicherheit;

[assembly: AssemblyFixture(typeof(VereinPerfekt.Application.Tests.Testdatenbank))]

namespace VereinPerfekt.Application.Tests;

/// <summary>
/// Eine frische Datenbank je Testlauf mit den Demodaten von SC26 Greven. Verbindung aus <c>VEREINPERFEKT_TEST_DB</c>, sonst die lokale
/// Entwicklungsdatenbank (Benutzer „vereinperfekt“). Ohne erreichbaren Server werden die Tests übersprungen.
/// </summary>
public sealed class Testdatenbank : IAsyncLifetime
{
    private readonly string verbindung;

    public Testdatenbank()
    {
        var basis = Environment.GetEnvironmentVariable("VEREINPERFEKT_TEST_DB")
                    ?? "Host=127.0.0.1;Port=5432;Username=vereinperfekt;Password=entwicklung";
        verbindung = new NpgsqlConnectionStringBuilder(basis) { Database = $"vereinperfekt_test_{Guid.NewGuid():N}"[..40] }.ConnectionString;
    }

    /// <summary>Feldschutz mit einem Schlüssel nur für diesen Testlauf.</summary>
    public static readonly Application.Teilhabe.IFeldschutz Feldschutz =
        new Infrastructure.Schutz.Feldschutz([System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)]);

    /// <summary>Tag des Vorführturniers in den Testdaten.</summary>
    public static readonly DateOnly Turniertag = new(2026, 5, 23);

    public bool Verfuegbar { get; private set; }

    public PostgresDatenbank Neu() =>
        new(new DbContextOptionsBuilder<PostgresDatenbank>().UseNpgsql(verbindung).MitAnmeldeSchema().Options);

    public MitgliederDienst Dienst(PostgresDatenbank db, Guid? person, DateOnly heute)
    {
        var ausfuehrung = new FesteAusfuehrung(person);
        var zeit = new FesteZeit(new DateTimeOffset(heute.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        return new(db, ausfuehrung, zeit, new Application.Kommunikation.Postausgang(db, ausfuehrung, zeit));
    }

    /// <summary>Weitere Einladung zu einem Auswärtsturnier des FC Wiesenau für die Mannschaft des Auental-Cups der Demodaten (20 Tage nach dem Turniertag).</summary>
    public static async Task<Guid> EinladungAsync(PostgresDatenbank db, string name, CancellationToken abbruch)
    {
        ArgumentNullException.ThrowIfNull(db);
        var einheit = await db.Q<Domain.Veranstaltungen.Veranstaltung>().Where(v => v.Name == "Auental-Cup E-Jugend").Select(v => v.EinheitId).SingleAsync(abbruch);
        var wiesenau = await db.Q<Domain.Verein.Organisation>().Where(o => o.Name == "FC Wiesenau").Select(o => o.Id).SingleAsync(abbruch);
        var vorgang = Vorgang.Neu("Testdaten", new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(8, 0)), TimeSpan.Zero), Kanal.Startdaten);
        var veranstaltung = new Domain.Veranstaltungen.Veranstaltung
        {
            EinheitId = einheit, OrganisationId = wiesenau, Name = name, Ort = "Wiesenau", Datum = Turniertag.AddDays(20), Beginn = new(10, 0),
        };
        var teilnahme = new Domain.Auswaerts.Auswaertsteilnahme { VeranstaltungId = veranstaltung.Id };
        veranstaltung.AngelegtVon(vorgang);
        teilnahme.AngelegtVon(vorgang);
        db.AddRange(vorgang, veranstaltung, teilnahme);
        await db.SaveChangesAsync(abbruch);
        return teilnahme.Id;
    }

    public Application.Turniere.TurnierDienst Turniere(PostgresDatenbank db, Guid? person, Application.Turniere.Turnierereignisse? ereignisse = null)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        return new(db, new FesteAusfuehrung(person), zeit, ereignisse ?? new Application.Turniere.Turnierereignisse());
    }

    public Application.Turniere.MonitorDienst Monitore(PostgresDatenbank db, Guid? person)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var ereignisse = new Application.Turniere.Turnierereignisse();
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, new(db, ausfuehrung, zeit, ereignisse), ausfuehrung, zeit, ereignisse);
    }

    public Application.Turniere.MeldeDienst Meldungen(PostgresDatenbank db, Guid? person)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var ereignisse = new Application.Turniere.Turnierereignisse();
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, new(db, ausfuehrung, zeit, ereignisse), ausfuehrung, zeit, ereignisse);
    }

    public Application.Auswaerts.AuswaertsDienst Auswaerts(PostgresDatenbank db, Guid? person, DateTimeOffset? jetzt = null)
    {
        var zeit = new FesteZeit(jetzt ?? new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, ausfuehrung, zeit, new(db, ausfuehrung, zeit, new Application.Turniere.Turnierereignisse()),
            new Application.Kommunikation.Postausgang(db, ausfuehrung, zeit));
    }

    public void SicherstellenOderUeberspringen() => Assert.SkipUnless(Verfuegbar, "PostgreSQL nicht erreichbar (VEREINPERFEKT_TEST_DB setzen).");

    public async ValueTask InitializeAsync()
    {
        try
        {
            await using var db = Neu();
            await DatenbankInitialisierung.InitialisierenAsync(db, beiAbweichungNeuAnlegen: true);
            await Demodaten.EinspielenAsync(db, Turniertag, Feldschutz);
            Verfuegbar = true;
        }
        catch (NpgsqlException)
        {
            Verfuegbar = false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Verfuegbar)
        {
            await using var db = Neu();
            await db.Database.EnsureDeletedAsync();
        }
    }
}

/// <summary>Jede Abfrage ist eine Sekunde später als die vorige, auch bei gleichzeitigen Zugriffen.</summary>
public sealed class LaufendeZeit(DateTimeOffset? beginn = null) : TimeProvider
{
    private int sekunden;

    public override DateTimeOffset GetUtcNow() =>
        (beginn ?? new DateTimeOffset(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero)).AddSeconds(Interlocked.Increment(ref sekunden));
}

public sealed class FesteZeit(DateTimeOffset jetzt) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => jetzt;
}
