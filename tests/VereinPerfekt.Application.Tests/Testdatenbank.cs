using Microsoft.EntityFrameworkCore;
using Npgsql;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;
using CorePerfect.Sicherheit;

[assembly: AssemblyFixture(typeof(VereinPerfekt.Application.Tests.Testvorlage))]

namespace VereinPerfekt.Application.Tests;

/// <summary>
/// Vorlage mit den Demodaten von SC26 Greven, einmal je Testlauf angelegt. Verbindung aus <c>VEREINPERFEKT_TEST_DB</c>, sonst die lokale
/// Entwicklungsdatenbank (Benutzer „vereinperfekt“). Ohne erreichbaren Server werden die Tests übersprungen.
/// </summary>
public sealed class Testvorlage : IAsyncLifetime
{
    private readonly NpgsqlConnectionStringBuilder basis = new(Testdatenbank.Grundverbindung) { Database = Name("vorlage") };

    public bool Verfuegbar { get; private set; }

    private static string Name(string art) => $"vereinperfekt_test_{art}_{Guid.NewGuid():N}"[..48];

    public async ValueTask InitializeAsync()
    {
        try
        {
            // Ohne Pool: Solange jemand mit der Vorlage verbunden ist, lässt sie sich nicht kopieren.
            await using var db = Testdatenbank.Neu(new NpgsqlConnectionStringBuilder(basis.ConnectionString) { Pooling = false }.ConnectionString);
            await DatenbankInitialisierung.InitialisierenAsync(db, beiAbweichungNeuAnlegen: true);
            await Demodaten.EinspielenAsync(db, Testdatenbank.Turniertag, Testdatenbank.Feldschutz, vollstaendig: false);
            Verfuegbar = true;
        }
        catch (NpgsqlException)
        {
            Verfuegbar = false;
        }
    }

    public string Kopie()
    {
        var ziel = new NpgsqlConnectionStringBuilder(basis.ConnectionString) { Database = Name("kopie"), MaxPoolSize = 20 };
        Ausfuehren($"""CREATE DATABASE "{ziel.Database}" TEMPLATE "{basis.Database}" """);
        return ziel.ConnectionString;
    }

    public void Loeschen(string verbindung)
    {
        using (var verbunden = new NpgsqlConnection(verbindung))
        {
            NpgsqlConnection.ClearPool(verbunden);
        }

        Ausfuehren($"""DROP DATABASE IF EXISTS "{new NpgsqlConnectionStringBuilder(verbindung).Database}" WITH (FORCE)""");
    }

    public ValueTask DisposeAsync()
    {
        if (Verfuegbar)
        {
            Loeschen(basis.ConnectionString);
        }

        return ValueTask.CompletedTask;
    }

    private void Ausfuehren(string sql)
    {
        using var verbindung = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(basis.ConnectionString) { Database = "postgres", Pooling = false }.ConnectionString);
        verbindung.Open();
        using var befehl = new NpgsqlCommand(sql, verbindung);
        befehl.ExecuteNonQuery();
    }
}

/// <summary>
/// Jeder Test beginnt mit <see cref="SicherstellenOderUeberspringen"/> und bekommt dort eine frische Kopie der Vorlage. So hängt kein Ergebnis davon ab,
/// welche Tests vorher liefen.
/// </summary>
public sealed class Testdatenbank(Testvorlage vorlage) : IDisposable
{
    private string? verbindung;

    /// <summary>Feldschutz mit einem Schlüssel nur für diesen Testlauf.</summary>
    public static readonly Application.Teilhabe.IFeldschutz Feldschutz =
        new Infrastructure.Schutz.Feldschutz([System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)]);

    public static string Grundverbindung => Environment.GetEnvironmentVariable("VEREINPERFEKT_TEST_DB") ?? "Host=127.0.0.1;Port=5432;Username=vereinperfekt;Password=entwicklung";

    /// <summary>Tag des Vorführturniers in den Testdaten.</summary>
    public static readonly DateOnly Turniertag = new(2026, 5, 23);

    public bool Verfuegbar => vorlage.Verfuegbar;

    public PostgresDatenbank Neu() => Neu(verbindung ?? throw new InvalidOperationException("Zuerst SicherstellenOderUeberspringen aufrufen."));

    internal static PostgresDatenbank Neu(string verbindung) =>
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
            EinheitId = einheit, OrganisationId = wiesenau, Name = name, Ort = "Wiesenau", ErsterTag = Turniertag.AddDays(20), Beginn = new(10, 0),
        };
        var teilnahme = new Domain.Auswaerts.Auswaertsteilnahme { VeranstaltungId = veranstaltung.Id };
        var einladung = new Domain.Termine.Einladung { EinheitId = einheit, AuswaertsteilnahmeId = teilnahme.Id, AntwortBis = Turniertag.AddDays(15) };
        einladung.Durch(vorgang);
        veranstaltung.AngelegtVon(vorgang);
        teilnahme.AngelegtVon(vorgang);
        db.AddRange(vorgang, veranstaltung, teilnahme, einladung);
        await db.SaveChangesAsync(abbruch);
        return teilnahme.Id;
    }

    public Application.Turniere.TurnierDienst Turniere(PostgresDatenbank db, Guid? person, Application.Turniere.Turnierereignisse? ereignisse = null)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        return new(db, new FesteAusfuehrung(person), zeit, ereignisse ?? new Application.Turniere.Turnierereignisse(), Feldschutz);
    }

    public Application.Turniere.MonitorDienst Monitore(PostgresDatenbank db, Guid? person)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var ereignisse = new Application.Turniere.Turnierereignisse();
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, new(db, ausfuehrung, zeit, ereignisse, Feldschutz), ausfuehrung, zeit, ereignisse);
    }

    /// <summary>Adressen der Turniere, wahlweise einige Tage nach dem Turniertag.</summary>
    public Application.Turniere.AdressenDienst Adressen(PostgresDatenbank db, Guid? person, int tageDanach = 0)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Turniertag.AddDays(tageDanach).ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var (ausfuehrung, ereignisse) = (new FesteAusfuehrung(person), new Application.Turniere.Turnierereignisse());
        return new(db, ausfuehrung, zeit, new(db, ausfuehrung, zeit, ereignisse, Feldschutz), Feldschutz, ereignisse);
    }

    /// <summary>Code des Links zur Spielsteuerung eines Felds.</summary>
    public async Task<string> FeldcodeAsync(PostgresDatenbank db, Guid turnier, int feld, Guid person, CancellationToken abbruch) =>
        (await Adressen(db, person).AdressenAsync(turnier, abbruch)).Feldsteuerung.Single(f => f.Feld == feld).Pfad["feld/".Length..];

    public Application.Turniere.MeldeDienst Meldungen(PostgresDatenbank db, Guid? person)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var ereignisse = new Application.Turniere.Turnierereignisse();
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, new(db, ausfuehrung, zeit, ereignisse, Feldschutz), ausfuehrung, zeit, ereignisse);
    }

    public Application.Auswaerts.AuswaertsDienst Auswaerts(PostgresDatenbank db, Guid? person, DateTimeOffset? jetzt = null)
    {
        var zeit = new FesteZeit(jetzt ?? new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, ausfuehrung, zeit, new(db, ausfuehrung, zeit, new Application.Turniere.Turnierereignisse(), Feldschutz),
            new Application.Kommunikation.Postausgang(db, ausfuehrung, zeit));
    }

    /// <summary>Antworten auf Einladungen, für Angemeldete.</summary>
    public Application.Termine.AntwortDienst Antworten(PostgresDatenbank db, Guid? person, DateTimeOffset? jetzt = null)
    {
        var (wer, zeit, auswaerts, turniere) = (new FesteAusfuehrung(person), new LaufendeZeit(jetzt ?? new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero)), Auswaerts(db, person, jetzt), Turniere(db, person));
        var post = new Application.Kommunikation.Postausgang(db, wer, zeit, Feldschutz);
        return new(db, wer, zeit, auswaerts, new(db, wer, zeit, turniere, auswaerts, post), turniere, post);
    }

    public Application.Auswaerts.FahrteinwilligungsDienst Einwilligungen(PostgresDatenbank db, Guid? person, DateTimeOffset? jetzt = null)
    {
        var (wer, uhr) = (new FesteAusfuehrung(person), new FesteZeit(jetzt ?? new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero)));
        return new(db, wer, uhr, Auswaerts(db, person, jetzt), new(db, wer, uhr, new(db, wer, uhr, Feldschutz)), new(db, wer, uhr, Feldschutz));
    }

    /// <summary>Einladen, Vorabanfrage und Kaderprüfung für die Leitung.</summary>
    public Application.Termine.ZusagenDienst Zusagen(PostgresDatenbank db, Guid? person, DateTimeOffset? jetzt = null)
    {
        var (wer, zeit) = (new FesteAusfuehrung(person), new LaufendeZeit(jetzt ?? new DateTimeOffset(Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero)));
        return new(db, wer, zeit, Turniere(db, person), new(db, wer, zeit, Feldschutz), Feldschutz, new("https://verein.example.org"));
    }

    public void SicherstellenOderUeberspringen()
    {
        Assert.SkipUnless(Verfuegbar, "PostgreSQL nicht erreichbar (VEREINPERFEKT_TEST_DB setzen).");
        Dispose();
        verbindung = vorlage.Kopie();
    }

    public void Dispose()
    {
        if (verbindung is not null)
        {
            vorlage.Loeschen(verbindung);
            verbindung = null;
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
