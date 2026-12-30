using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VereinPerfekt.Web.Tests;

/// <summary>Umbenannte Seiten, z. B. <c>/training</c> in <c>/regeltermin</c>: Verschickte Links und offene Seiten müssen weiter ankommen.</summary>
public sealed class AlteAdressenTests : IAsyncLifetime
{
    private readonly HttpClient http = new(new SocketsHttpHandler { AllowAutoRedirect = false });
    private WebApplication? app;

    private static CancellationToken Abbruch => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var bauer = WebApplication.CreateSlimBuilder();
        bauer.Logging.ClearProviders();
        bauer.WebHost.UseUrls("http://127.0.0.1:0");
        app = bauer.Build();
        app.UsePathBase("/verein");
        app.UseAlteAdressen();
        app.UseRouting();
        app.MapPost("/regeltermin/termin/{schluessel}/nachtragen", async (string schluessel, HttpRequest anfrage) =>
            $"{schluessel}|{anfrage.QueryString}|{await new StreamReader(anfrage.Body).ReadToEndAsync(Abbruch)}");
        app.MapGet("/trainingslager", () => "eigene Seite");
        await app.StartAsync(Abbruch);
        http.BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
    }

    [Theory]
    [InlineData("/training", "/regeltermin")]
    [InlineData("/training?gruppe=1&t.enthaelt=a%20b", "/regeltermin?gruppe=1&t.enthaelt=a%20b")]
    [InlineData("/training/zusagen/1/v2?w=ja", "/regeltermin/zusagen/1/v2?w=ja")]
    [InlineData("/training/regeltermin/1", "/regeltermin/regeltermin/1")]
    [InlineData("/verein/training/belegung?raum=7", "/verein/regeltermin/belegung?raum=7")]
    [InlineData("/Training/termin/1", "/regeltermin/termin/1")]
    [InlineData("/Training/ferien?t.q=x", "/verwaltung/ferien?t.q=x")]
    [InlineData("/geburtstage", "/jahrestage?teil=geburtstage")]
    [InlineData("/verein/geburtstage/?t.x=1", "/verein/jahrestage?teil=geburtstage&t.x=1")]
    [InlineData("/mitglieder/ehrungen?v.stand=offen", "/jahrestage?teil=ehrungen&v.stand=offen")]
    [InlineData("/mitglieder/ehrungen/1/urkunde", "/jahrestage/ehrungen/1/urkunde")]
    // Kein fremdes Ziel: Der Anfang steht fest, der Rest bleibt Pfad
    [InlineData("/training//fremd.example.org", "/regeltermin//fremd.example.org")]
    [InlineData("/training/%0d%0aX-Fremd:1", "/regeltermin/%0D%0AX-Fremd:1")]
    [InlineData("/training?ziel=https://fremd.example.org", "/regeltermin?ziel=https://fremd.example.org")]
    public async Task Leitet_dauerhaft_auf_die_neue_Adresse(string alt, string neu)
    {
        using var antwort = await http.GetAsync(new Uri(http.BaseAddress + alt[1..]), Abbruch);
        antwort.StatusCode.ShouldBe(HttpStatusCode.PermanentRedirect);
        antwort.Headers.Location!.OriginalString.ShouldBe(neu);
        antwort.Headers.Contains("X-Fremd").ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("verein/")]
    public async Task Schreibende_Aufrufe_kommen_ohne_Umleitung_mit_Inhalt_an(string basis)
    {
        using var antwort = await http.PostAsync(new Uri($"{http.BaseAddress}{basis}training/termin/r1/nachtragen?x=1"), new StringContent("eintraege"), Abbruch);
        antwort.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await antwort.Content.ReadAsStringAsync(Abbruch)).ShouldBe("r1|?x=1|eintraege");
    }

    [Fact]
    public async Task Aehnliche_Adressen_bleiben() =>
        (await http.GetStringAsync(new Uri(http.BaseAddress + "trainingslager"), Abbruch)).ShouldBe("eigene Seite");

    [Fact]
    public void Kein_Verweis_nennt_noch_die_alte_Adresse()
    {
        var src = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(src!.FullName, "VereinPerfekt.slnx")))
        {
            src = src.Parent;
        }

        new[] { "*.razor", "*.cs", "*.js", "*.html" }.SelectMany(m => Directory.EnumerateFiles(Path.Combine(src.FullName, "src"), m, SearchOption.AllDirectories))
            .Where(d => !d.Split(Path.DirectorySeparatorChar).Any(o => o is "obj" or "bin") && Path.GetFileName(d) is not ("AlteAdressen.cs" or "sw.js"))
            .Where(d => Regex.IsMatch(File.ReadAllText(d), """["'`/ ](training|geburtstage|mitglieder/ehrungen)(/|\?|#|"(?! =>))[\w{$@]?""")).Select(Path.GetFileName).ShouldBeEmpty();
    }

    public async ValueTask DisposeAsync()
    {
        http.Dispose();
        if (app is not null)
        {
            await app.DisposeAsync();
        }
    }
}
