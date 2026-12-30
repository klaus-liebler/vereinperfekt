using System.Net;
using CorePerfect.Sicherheit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VereinPerfekt.Application.Tests;

namespace VereinPerfekt.Web.Tests;

/// <summary>Was fertige Seiten den Rollen der Demodaten zeigen: die ganze Anwendung hinter echtem Kestrel.</summary>
public sealed class SeitenTests(Testvorlage vorlage) : IAsyncLifetime
{
    private readonly string ordner = Directory.CreateTempSubdirectory("seiten").FullName;
    private readonly HttpClient http = new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false });
    private WebApplication? app;
    private string? datenbank;

    private static CancellationToken Abbruch => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (!vorlage.Verfuegbar)
        {
            return;
        }

        datenbank = vorlage.Kopie();
        var bauer = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = "VereinPerfekt.Web", ContentRootPath = Webordner(), EnvironmentName = "Production" });
        bauer.Logging.ClearProviders();
        bauer.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["urls"] = "http://127.0.0.1:0", ["ConnectionStrings:Verein"] = datenbank, ["Medien:Demomusik"] = "false", ["Sicherheit:RateLimitProMinute"] = "5000",
            ["Speicher:Schluessel"] = Path.Combine(ordner, "schluessel"), ["Speicher:Medien"] = Path.Combine(ordner, "medien"),
        });
        app = await Anwendung.AufbauenAsync(bauer);
        await app.StartAsync(Abbruch);
        http.BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
    }

    [Theory]
    [InlineData("derya.yilmaz")]   // Elternteil
    [InlineData("lena.kemper")]   // Übungsleitung
    public async Task Ohne_Leitung_gibt_es_auf_der_Seite_nur_Geburtstage(string kennung)
    {
        Assert.SkipUnless(vorlage.Verfuegbar, "PostgreSQL nicht erreichbar (VEREINPERFEKT_TEST_DB setzen).");
        foreach (var teil in new[] { "", "?teil=ehrungen", "?teil=jubilaeen", "?teil=geburtstage" })
        {
            var seite = await SeiteAsync("jahrestage" + teil, kennung);
            seite.ShouldContain("<h1>Geburtstage</h1>");
            seite.ShouldContain("Mein Geburtstag");
            foreach (var wort in new[] { "Ehrung", "ehren", "Jubil", "Jahrestage" })
            {
                seite.ShouldNotContain(wort, Case.Sensitive, $"{kennung}, {teil}");
            }
        }
    }

    [Fact]
    public async Task Die_Leitung_sieht_alle_drei_Teile()
    {
        Assert.SkipUnless(vorlage.Verfuegbar, "PostgreSQL nicht erreichbar (VEREINPERFEKT_TEST_DB setzen).");
        (await SeiteAsync("jahrestage", "ute.hoffmann")).ShouldSatisfyAllConditions(s => s.ShouldContain("<h1>Ehrungen und Jahrestage</h1>"), s => s.ShouldContain("Verliehene Ehrungen"));
        (await SeiteAsync("jahrestage?teil=jubilaeen", "ute.hoffmann")).ShouldContain("Wofür wir ehren");
        (await SeiteAsync("jahrestage?teil=geburtstage", "ute.hoffmann")).ShouldContain("Mein Geburtstag");
    }

    /// <summary>Die Adresse beginnt mit „verwaltung“, sperrt aber niemanden aus: Leitungen tragen für ihre Gruppen ein, Mitglieder lesen.</summary>
    [Theory]
    [InlineData("ute.hoffmann", true)]
    [InlineData("lena.kemper", true)]
    [InlineData("derya.yilmaz", false)]
    public async Task Ferien_oeffnen_sich_fuer_jede_Rolle(string kennung, bool traegtEin)
    {
        Assert.SkipUnless(vorlage.Verfuegbar, "PostgreSQL nicht erreichbar (VEREINPERFEKT_TEST_DB setzen).");
        var seite = await SeiteAsync("verwaltung/ferien", kennung);
        seite.ShouldContain("<h1>Ferien</h1>");
        seite.Contains("Ferien eintragen", StringComparison.Ordinal).ShouldBe(traegtEin);
        (await SeiteAsync("regeltermin", kennung)).ShouldContain("href=\"verwaltung/ferien\"");
        (await SeiteAsync("regeltermin/belegung", kennung)).ShouldContain("href=\"verwaltung/ferien\"");
    }

    /// <summary>Titel und Inhalt der Seite, ohne Menü.</summary>
    private async Task<string> SeiteAsync(string pfad, string kennung)
    {
        using var anfrage = new HttpRequestMessage(HttpMethod.Get, pfad);
        anfrage.Headers.Add("Cookie", await AnmeldecookieAsync(kennung));
        using var antwort = await http.SendAsync(anfrage, Abbruch);
        antwort.StatusCode.ShouldBe(HttpStatusCode.OK, $"{kennung}: {pfad} → {antwort.Headers.Location}");
        var html = WebUtility.HtmlDecode(await antwort.Content.ReadAsStringAsync(Abbruch));
        return html[html.IndexOf("<main", StringComparison.Ordinal)..html.IndexOf("</main>", StringComparison.Ordinal)];
    }

    /// <summary>Cookie, wie es die Anmeldung nach dem zweiten Faktor ausstellen würde.</summary>
    private async Task<string> AnmeldecookieAsync(string kennung)
    {
        await using var bereich = app!.Services.CreateAsyncScope();
        var s = bereich.ServiceProvider;
        var fachkonto = (await s.GetRequiredService<IAnmeldeBruecke>().KontoNachKennungAsync(kennung, Abbruch)).ShouldNotBeNull();
        await s.GetRequiredService<Zugaenge>().ZugangslinkAsync(fachkonto.Id);   // legt das Anmeldekonto an
        var konten = s.GetRequiredService<UserManager<Anmeldekonto>>();
        var konto = (await konten.FindByIdAsync(fachkonto.Id.ToString())).ShouldNotBeNull();
        await konten.SetTwoFactorEnabledAsync(konto, true);
        var identitaet = await s.GetRequiredService<IUserClaimsPrincipalFactory<Anmeldekonto>>().CreateAsync(konto);
        ((System.Security.Claims.ClaimsIdentity)identitaet.Identity!).AddClaim(new("amr", "mfa"));
        var optionen = s.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var jetzt = DateTimeOffset.UtcNow;
        return $"{optionen.Cookie.Name}={optionen.TicketDataFormat.Protect(new(identitaet, new() { IssuedUtc = jetzt, ExpiresUtc = jetzt.AddHours(1) }, IdentityConstants.ApplicationScheme))}";
    }

    private static string Webordner()
    {
        var o = new DirectoryInfo(AppContext.BaseDirectory);
        while (o is not null && !File.Exists(Path.Combine(o.FullName, "VereinPerfekt.slnx")))
        {
            o = o.Parent;
        }

        return Path.Combine(o.ShouldNotBeNull().FullName, "src", "VereinPerfekt.Web");
    }

    public async ValueTask DisposeAsync()
    {
        http.Dispose();
        if (app is not null)
        {
            await app.StopAsync(CancellationToken.None);
            await app.DisposeAsync();
        }

        if (datenbank is not null)
        {
            vorlage.Loeschen(datenbank);
        }

        Directory.Delete(ordner, recursive: true);
    }
}
