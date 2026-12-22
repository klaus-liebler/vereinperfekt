using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using VereinPerfekt.Application.Tests;
using VereinPerfekt.Web.Sicherheit;

[assembly: AssemblyFixture(typeof(VereinPerfekt.Application.Tests.Testvorlage))]

namespace VereinPerfekt.Web.Tests;

public sealed class BrueckeTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private VereinPerfektBruecke Bruecke(Infrastructure.Persistenz.PostgresDatenbank db) =>
        new(db, new FesteZeit(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero)), new ConfigurationBuilder().Build(), new Produktion(), Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection()));

    [Fact]
    public async Task Geschaeftsfuehrung_braucht_zweiten_Faktor_und_hat_alle_Rollen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var konto = (await Bruecke(db).KontoNachKennungAsync(" Jonas.Brinkmann ", A)).ShouldNotBeNull();
        konto.Aktiv.ShouldBeTrue();
        konto.ZweiterFaktorPflicht.ShouldBeTrue();
        konto.Rollen.ShouldBe(["Geschäftsführung", "Übungsleitung/Trainer", "Mitglied", "Elternteil/Sorgeberechtigt"], ignoreOrder: true);
        var claims = Bruecke(db).Claims(konto).ToList();
        Anspruch.Person(new ClaimsPrincipal(new ClaimsIdentity(claims))).ShouldBe(Infrastructure.Startdaten.Demodaten.Vorfuehrperson);
        Bruecke(db).IstVerwaltung(new ClaimsPrincipal(new ClaimsIdentity(claims))).ShouldBeTrue();
    }

    [Fact]
    public async Task Elternteil_ohne_eigene_Mitgliedschaft_ist_aktiv_ohne_zweiten_Faktor()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var konto = (await Bruecke(db).KontoNachKennungAsync("derya.yilmaz", A)).ShouldNotBeNull();
        konto.Aktiv.ShouldBeTrue();
        konto.ZweiterFaktorPflicht.ShouldBeFalse();
    }

    [Fact]
    public async Task Ausgetretene_Person_ohne_Rolle_ist_nicht_aktiv()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        (await Bruecke(db).KontoNachKennungAsync("olaf.kortmann", A)).ShouldNotBeNull().Aktiv.ShouldBeFalse();
    }

    [Fact]
    public void Testanmeldung_nur_in_der_Entwicklung()
    {
        t.SicherstellenOderUeberspringen();
        using var db = t.Neu();
        Bruecke(db).TestanmeldungErlaubt.ShouldBeFalse();
    }

    private sealed class Produktion : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "VereinPerfekt";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = Environments.Production;
    }
}
