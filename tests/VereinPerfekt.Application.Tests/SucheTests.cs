using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Sponsoring;
using VereinPerfekt.Application.Suche;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Alles-Suche (Q-05): Jede Person findet genau, was sie auch in den Listen läse. Eigene Suchwörter je Test, damit andere Tests nicht stören.</summary>
public class SucheTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    /// <summary>Alle Dienste wie im Betrieb, nur Datenbank, Person und Uhr fest.</summary>
    private async Task<ServiceProvider> AlsAsync(PostgresDatenbank db, string? kennung)
    {
        var person = kennung is null ? (Guid?)null : await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var dienste = new ServiceCollection();
        dienste.AddVereinPerfekt(new ConfigurationBuilder().AddInMemoryCollection([new("ConnectionStrings:Verein", "Host=unbenutzt")]).Build());
        dienste.AddSingleton<Datenbank>(db);
        dienste.AddSingleton<IAusfuehrung>(new FesteAusfuehrung(person));
        dienste.AddSingleton<TimeProvider>(new FesteZeit(new DateTimeOffset(Testdatenbank.Turniertag.ToDateTime(new(9, 0)), TimeSpan.Zero)));
        dienste.AddSingleton(Testdatenbank.Feldschutz);
        return dienste.BuildServiceProvider();
    }

    private async Task<IReadOnlyList<Suchgruppe>> SucheAsync(PostgresDatenbank db, string kennung, string text, Suchart? nur = null)
    {
        await using var d = await AlsAsync(db, kennung);
        return await d.GetRequiredService<Allessuche>().SuchenAsync(text, nur, A);
    }

    private async Task<bool> FindetAsync(PostgresDatenbank db, string kennung, string text, Suchart art) => (await SucheAsync(db, kennung, text)).Any(g => g.Art == art);

    [Fact]
    public async Task Personen_nur_fuer_Funktionen_mit_Anschrift_und_Tippfehler()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var treffer = (await SucheAsync(db, "ute.hoffmann", "brinkmann")).Single(g => g.Art == Suchart.Person);
        treffer.Anzahl.ShouldBeGreaterThan(1);
        treffer.Treffer.ShouldAllBe(x => x.Titel.Contains("Brinkmann") && x.Ziel.StartsWith("personen/"));
        treffer.Treffer.ShouldContain(x => x.Zusatz!.Contains("Nr. ") && x.Zusatz.Contains(", "));
        (await SucheAsync(db, "ute.hoffmann", "Brinkman Jona")).Single(g => g.Art == Suchart.Person).Treffer[0].Titel.ShouldBe("Jonas Brinkmann");
        (await FindetAsync(db, "lena.kemper", "brinkmann", Suchart.Person)).ShouldBeTrue();   // Trainerin liest die Mitgliederliste

        // Mitglieder und Eltern ohne Funktion finden niemanden, auch nicht das eigene oder ein fremdes Kind
        foreach (var kennung in new[] { "anna.brinkmann", "kerstin.overbeck", "derya.yilmaz" })
        {
            foreach (var name in new[] { "brinkmann", "overbeck", "yilmaz", "emir" })
            {
                (await SucheAsync(db, kennung, name)).ShouldNotContain(g => g.Art == Suchart.Person || g.Art == Suchart.Rechnung, $"{kennung} sucht {name}");
            }
        }
    }

    [Fact]
    public async Task Vertrauliche_Beschluesse_nur_fuer_Berechtigte_auch_nicht_als_Anzahl()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var vorstand = await db.Gueltig<Einheitsangaben>(Testdatenbank.Turniertag).Where(e => e.Art == Einheitsart.Gremium && e.Name.Contains("Vorstand")).Select(e => e.EinheitId).FirstAsync(A);
        await using (var ute = await AlsAsync(db, "ute.hoffmann"))
        {
            var dienst = ute.GetRequiredService<BeschlussDienst>();
            await dienst.NachtragenAsync(vorstand, Testdatenbank.Turniertag.AddDays(-3), "Zitronenfalter offen", null, A);
            await dienst.NachtragenAsync(vorstand, Testdatenbank.Turniertag.AddDays(-2), "Zitronenfalter geheim", new(Vertraulichkeitsthema.Mahnung, null, null), A);
        }

        (await SucheAsync(db, "ute.hoffmann", "zitronenfalter")).ShouldHaveSingleItem().Anzahl.ShouldBe(2);
        var anna = (await SucheAsync(db, "anna.brinkmann", "zitronenfalter")).ShouldHaveSingleItem();
        (anna.Anzahl, anna.Treffer.Single().Titel).ShouldBe((1, "Zitronenfalter offen"));
        (await SucheAsync(db, "anna.brinkmann", "geheim")).ShouldBeEmpty();
        (await SucheAsync(db, "anna.brinkmann", "geheim", Suchart.Beschluss)).ShouldBeEmpty();
        (await SucheAsync(db, "kerstin.overbeck", "zitronenfalter")).ShouldHaveSingleItem().Treffer.Single().Titel.ShouldBe("Zitronenfalter offen");   // wie in der Beschlussliste: Eltern lesen mit
    }

    [Fact]
    public async Task Sponsoren_und_Aufgaben_nur_fuer_Zustaendige_Inventar_fuer_alle()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using (var ute = await AlsAsync(db, "ute.hoffmann"))
        {
            await ute.GetRequiredService<SponsorDienst>().AufnehmenAsync("Quittenhof Auental", A);
            await ute.GetRequiredService<AufgabenDienst>().AnlegenAsync(new Aufgabenentwurf(null, null, null, "Quitten einkochen", null, null, null, await PersonAsync("ute.hoffmann")), A);
            await ute.GetRequiredService<InventarDienst>().SpeichernAsync(null, new("Quittenpresse", Inventarkategorie.Sonstiges, 1, null, null, null, null, null, null, false, null, null, null), A);
        }

        (await SucheAsync(db, "ute.hoffmann", "quitten")).Select(g => g.Art).ShouldBe([Suchart.Aufgabe, Suchart.Inventar, Suchart.Sponsor], ignoreOrder: true);
        (await SucheAsync(db, "anna.brinkmann", "quitten")).Select(g => g.Art).ShouldBe([Suchart.Inventar]);

        async Task<Guid> PersonAsync(string kennung) => (await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A))!;
    }

    [Fact]
    public async Task Teilhabeangaben_findet_niemand()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        foreach (var kennung in new[] { "derya.yilmaz", "petra.lohmann", "nina.rolfes", "ute.hoffmann" })
        {
            foreach (var wort in new[] { "bezugsperson", "pfiffe", "gedraenge", "notfallset", "rucksack" })
            {
                (await SucheAsync(db, kennung, wort)).ShouldBeEmpty($"{kennung} sucht {wort}");
            }
        }
    }

    [Fact]
    public async Task Gruppiert_begrenzt_und_nur_angemeldet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        (await SucheAsync(db, "ute.hoffmann", "x")).ShouldBeEmpty();
        (await SucheAsync(db, "ute.hoffmann", "  ., ")).ShouldBeEmpty();
        (await SucheAsync(db, "ute.hoffmann", new string('a', Allessuche.Hoechstlaenge + 1))).ShouldBeEmpty();
        (await FindetAsync(db, "kerstin.overbeck", "e-jugend", Suchart.Gruppe)).ShouldBeTrue();
        var kurz = (await SucheAsync(db, "ute.hoffmann", "nr")).Single(g => g.Art == Suchart.Person);
        kurz.Treffer.Count.ShouldBe(Allessuche.JeGruppe);
        var alle = (await SucheAsync(db, "ute.hoffmann", "nr", Suchart.Person)).ShouldHaveSingleItem();
        (alle.Anzahl, alle.Treffer.Count).ShouldBe((kurz.Anzahl, Math.Min(kurz.Anzahl, Allessuche.Hoechstens)));
        await using var gast = await AlsAsync(db, null);
        (await Should.ThrowAsync<FachlicherFehler>(() => gast.GetRequiredService<Allessuche>().SuchenAsync("brinkmann", abbruch: A))).Grundcode.ShouldBe("NICHT_ANGEMELDET");
    }

    /// <summary>Beschwerde von Klaus: Die Suche verzieh keine Tippfehler (FA-205).</summary>
    [Theory]
    [InlineData("Brinkman", Suchart.Person, "Brinkmann")]
    [InlineData("Hofman", Suchart.Person, "Hoffmann")]
    [InlineData("hoffmän", Suchart.Person, "Hoffmann")]
    [InlineData("Turneir", Suchart.Turnier, null)]
    [InlineData("jareshauptversamlung", Suchart.Veranstaltung, "Jahreshauptversammlung")]
    public async Task Tippfehler_finden_trotzdem(string suche, Suchart art, string? titel)
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppen = await SucheAsync(db, "ute.hoffmann", suche);
        if (titel is null)
        {
            gruppen.ShouldNotBeEmpty();
        }
        else
        {
            gruppen.Single(g => g.Art == art).Treffer[0].Titel.ShouldContain(titel);
        }
    }
}
