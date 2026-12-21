using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Vorabprüfung beim Ausrollen (<c>--datenbankstand</c>): sagt, was ein Start täte, und ändert nichts.</summary>
public sealed class DatenbankstandTests(Testvorlage vorlage) : IDisposable
{
    private readonly Testdatenbank datenbank = new(vorlage);

    public void Dispose() => datenbank.Dispose();

    [Fact]
    public async Task Erkennt_passende_fehlende_leere_und_abweichende_Datenbank()
    {
        datenbank.SicherstellenOderUeberspringen();
        var abbruch = TestContext.Current.CancellationToken;
        await using var db = datenbank.Neu();
        var passt = await DatenbankInitialisierung.StandAsync(db, abbruch);
        (passt.Stand, passt.Exitcode).ShouldBe((Standart.Aktuell, 0));
        passt.Zeile.ShouldStartWith($"DATENBANKSTAND|haupt|{passt.Datenbank}|Aktuell|{passt.Soll}|{passt.Soll}|");

        await db.Database.ExecuteSqlRawAsync("UPDATE \"Schemaversion\" SET \"Pruefwert\" = 'alt'", abbruch);
        var alt = await DatenbankInitialisierung.StandAsync(db, abbruch);
        (alt.Stand, alt.Ist, alt.Exitcode).ShouldBe((Standart.Neuaufbau, "alt", 3));

        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"Schemaversion\"", abbruch);
        (await DatenbankInitialisierung.StandAsync(db, abbruch)).Stand.ShouldBe(Standart.Neuaufbau, "Tabellen ohne Prüfwert sind nicht leer");

        await db.Database.ExecuteSqlRawAsync("DROP SCHEMA public CASCADE; CREATE SCHEMA public", abbruch);
        (await DatenbankInitialisierung.StandAsync(db, abbruch)).Stand.ShouldBe(Standart.Neu);

        var fehlt = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()) { Database = "vereinperfekt_test_gibt_es_nicht" };
        await using var ohne = Testdatenbank.Neu(fehlt.ConnectionString);
        (await DatenbankInitialisierung.StandAsync(ohne, abbruch)).Stand.ShouldBe(Standart.Neu);
        await using var falsch = Testdatenbank.Neu(new NpgsqlConnectionStringBuilder(fehlt.ConnectionString) { Port = 1, Timeout = 2 }.ConnectionString);
        (await DatenbankInitialisierung.StandAsync(falsch, abbruch)).Exitcode.ShouldBe(5);
    }
}
