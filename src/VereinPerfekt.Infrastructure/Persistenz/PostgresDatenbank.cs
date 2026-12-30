using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Infrastructure.Persistenz;

/// <summary>
/// PostgreSQL-Umsetzung (Muster SchulPerfekt): ICU-Collation nach DIN 5007-2 für Namen, btree_gist für die Ausschlussbedingungen der
/// bitemporalen Tabellen (keine überlappenden gültigen Versionen eines Gegenstands).
/// </summary>
public sealed class PostgresDatenbank(DbContextOptions<PostgresDatenbank> optionen) : Application.Daten.Datenbank(optionen)
{
    public const string Collation = "din5007";

    /// <summary>Transaktionsgebundene Advisory-Lock von PostgreSQL.</summary>
    public override async Task SperrenAsync(string schluessel, CancellationToken abbruch = default) =>
        await Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext({0}))", [schluessel], abbruch);

    protected override void ModellErgaenzen(ModelBuilder modell)
    {
        modell.HasPostgresExtension("btree_gist");
        modell.HasCollation(Collation, locale: "de-DE-u-co-phonebk", provider: "icu", deterministic: true);
        modell.Entity<Domain.Personen.Personenname>().Property(n => n.Nachname).UseCollation(Collation);
        modell.Entity<Domain.Personen.Personenname>().Property(n => n.Vorname).UseCollation(Collation);
        modell.Entity<Domain.Personen.Personenname>().Property(n => n.Rufname).UseCollation(Collation);
        modell.Entity<Domain.Verein.Einheitsangaben>().Property(n => n.Name).UseCollation(Collation);
    }
}

/// <summary>SQL, das EF nicht aus dem Modell erzeugt: Ausschlussbedingungen und Schemaversion.</summary>
internal static class Zusatzschema
{
    public static IEnumerable<string> Anweisungen()
    {
        foreach (var typ in Application.Daten.Datenbank.Entitaetstypen.Where(t => typeof(BitemporaleVersion).IsAssignableFrom(t)))
        {
            var schluessel = typ.GetCustomAttribute<ZeitlichkeitAttribute>()!.Schluessel;
            if (schluessel.Count == 0)
            {
                continue;
            }

            var teile = schluessel.Select(s =>
            {
                var p = typ.GetProperty(s)!;
                var spalte = $"\"{s}\"";
                var basis = Nullable.GetUnderlyingType(p.PropertyType);
                if (basis == typeof(Guid))
                {
                    return $"coalesce({spalte}, '00000000-0000-0000-0000-000000000000'::uuid) WITH =";
                }

                if (basis is { IsEnum: true })
                {
                    return $"coalesce({spalte}, '') WITH =";
                }

                return basis == typeof(int) ? $"coalesce({spalte}, -1) WITH =" : $"{spalte} WITH =";
            });
            yield return $"""
                ALTER TABLE "{typ.Name}" ADD CONSTRAINT "{typ.Name}_keine_ueberlappung"
                EXCLUDE USING gist ({string.Join(", ", teile)}, daterange("GueltigVon", "GueltigBis", '[)') WITH &&)
                WHERE ("ErsetztDurchId" IS NULL) DEFERRABLE INITIALLY DEFERRED;
                """;
        }

        yield return """
            CREATE TABLE "Schemaversion" ("Pruefwert" text NOT NULL, "Angelegt" timestamptz NOT NULL DEFAULT now());
            """;
    }
}

/// <summary>Datenbank anlegen bzw. Schema gegen den Prüfwert des Modells prüfen (Entwicklungsphase ohne Migrationen, wie VhsPerfekt).</summary>
public static class DatenbankInitialisierung
{
    public static string SchemaPruefwert(DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        var skript = db.Database.GenerateCreateScript() + string.Join("\n", Zusatzschema.Anweisungen());
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(skript)))[..16];
    }

    /// <summary>
    /// Legt Datenbank und Schema an; liefert <c>true</c>, wenn neu angelegt (dann Start- und Demodaten einspielen). Weicht das Schema ab,
    /// wird nur bei <paramref name="beiAbweichungNeuAnlegen"/> neu angelegt, sonst gibt es eine klare Meldung.
    /// </summary>
    public static async Task<bool> InitialisierenAsync(PostgresDatenbank db, bool beiAbweichungNeuAnlegen, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var pruefwert = SchemaPruefwert(db);
        var verbindung = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());
        if (await DatenbankVorhandenAsync(verbindung, abbruch))
        {
            var gespeichert = await GespeicherterPruefwertAsync(db, abbruch);
            if (gespeichert == pruefwert)
            {
                return false;
            }

            if (gespeichert is not null || !await LeerAsync(db, abbruch))
            {
                if (!beiAbweichungNeuAnlegen)
                {
                    throw new DatenbankschemaVeraltetException(
                        $"Das Schema der Datenbank „{verbindung.Database}“ ({gespeichert ?? "unbekannt"}) passt nicht zum Modell ({pruefwert}). " +
                        "In der Entwicklungsphase ohne Migrationen: Datenbank löschen oder Datenbank:BeiAbweichungNeuAnlegen=true setzen.");
                }

                await db.Database.EnsureDeletedAsync(abbruch);
            }
        }

        await db.Database.EnsureCreatedAsync(abbruch);
        foreach (var sql in Zusatzschema.Anweisungen())
        {
            await db.Database.ExecuteSqlRawAsync(sql, abbruch);
        }

        await db.Database.ExecuteSqlRawAsync("INSERT INTO \"Schemaversion\" (\"Pruefwert\") VALUES ({0})", [pruefwert], abbruch);
        return true;
    }

    /// <summary>
    /// Was ein Start dieser Version mit der vorhandenen Datenbank täte, ohne etwas zu ändern (<c>--datenbankstand</c>, Vertrag mit dem
    /// Deploy-Kit aus coreperfect). Es gibt noch keine Migrationen: Weicht das Schema ab, hilft nur ein Neuaufbau.
    /// </summary>
    public static async Task<Datenbankzustand> StandAsync(PostgresDatenbank db, CancellationToken abbruch = default)
    {
        var soll = SchemaPruefwert(db);
        var verbindung = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());
        var name = verbindung.Database ?? "?";
        try
        {
            if (!await DatenbankVorhandenAsync(verbindung, abbruch))
            {
                return new(name, Standart.Neu, null, soll, "fehlt, wird beim Start angelegt");
            }

            var ist = await GespeicherterPruefwertAsync(db, abbruch);
            return ist == soll ? new(name, Standart.Aktuell, ist, soll, "passt")
                : ist is null && await LeerAsync(db, abbruch) ? new(name, Standart.Neu, null, soll, "leer, Schema wird beim Start angelegt")
                : new(name, Standart.Neuaufbau, ist, soll, "Schema weicht ab, nur ein Neuaufbau (-DbNeu) hilft");
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            return new(name, Standart.KeineVerbindung, null, soll, e.Message);
        }
    }

    private static async Task<bool> LeerAsync(DbContext db, CancellationToken abbruch) =>
        await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_tables WHERE schemaname = 'public'").SingleAsync(abbruch) == 0;

    private static async Task<bool> DatenbankVorhandenAsync(NpgsqlConnectionStringBuilder verbindung, CancellationToken abbruch)
    {
        var admin = new NpgsqlConnectionStringBuilder(verbindung.ConnectionString) { Database = "postgres", Pooling = false };
        await using var con = new NpgsqlConnection(admin.ConnectionString);
        await con.OpenAsync(abbruch);
        await using var cmd = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @n", con);
        cmd.Parameters.AddWithValue("n", verbindung.Database!);
        return await cmd.ExecuteScalarAsync(abbruch) is not null;
    }

    private static async Task<string?> GespeicherterPruefwertAsync(DbContext db, CancellationToken abbruch)
    {
        var vorhanden = await db.Database.SqlQueryRaw<bool>("SELECT to_regclass('\"Schemaversion\"') IS NOT NULL AS \"Value\"").SingleAsync(abbruch);
        return vorhanden
            ? await db.Database.SqlQueryRaw<string>("SELECT \"Pruefwert\" AS \"Value\" FROM \"Schemaversion\" LIMIT 1").FirstOrDefaultAsync(abbruch)
            : null;
    }
}

public sealed class DatenbankschemaVeraltetException(string meldung) : Exception(meldung);

/// <summary>Was ein Start dieser Version mit der Datenbank täte; die Namen wertet das Deploy-Kit aus.</summary>
public enum Standart
{
    Neu,
    Aktuell,
    Neuaufbau,
    KeineVerbindung,
}

public sealed record Datenbankzustand(string Datenbank, Standart Stand, string? Ist, string Soll, string Hinweis)
{
    /// <summary>0 = startbereit, 3 = Neuaufbau nötig, 5 = keine Verbindung.</summary>
    public int Exitcode => Stand switch { Standart.KeineVerbindung => 5, Standart.Neuaufbau => 3, _ => 0 };

    /// <summary>„haupt“, mit mehreren Vereinen die Kennung des Mandanten.</summary>
    public string Rolle { get; init; } = "haupt";

    /// <summary>„DATENBANKSTAND|Rolle|Datenbank|Stand|ist|soll|Hinweis“.</summary>
    public string Zeile => $"DATENBANKSTAND|{Rolle}|{Datenbank}|{Stand}|{Ist ?? "-"}|{Soll}|{Hinweis.ReplaceLineEndings(" ")}";
}
