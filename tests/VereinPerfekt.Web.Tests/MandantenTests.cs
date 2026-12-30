using System.Collections.Concurrent;
using System.Net;
using CorePerfect.Mandanten;
using CorePerfect.Sicherheit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Application.Tests;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Web.Tests;

/// <summary>Zwei Vereine in einem Prozess mit zwei PostgreSQL-Datenbanken (NFA-02, WK-818): die ganze Anwendung hinter echtem Kestrel.</summary>
public sealed class MandantenTests(Testvorlage vorlage) : IAsyncLifetime
{
    private const string A = "a.example.org", B = "b.example.org", NeueAdresse = "nur.hier@example.org";

    private readonly string ordner = Directory.CreateTempSubdirectory("vereine").FullName;
    private readonly ConcurrentDictionary<string, WebApplication> vereine = new();
    private readonly HttpClient http = new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, MaxConnectionsPerServer = 1 });
    private readonly List<string> datenbanken = [];
    private WebApplication? aussen;

    private static CancellationToken Abbruch => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (!vorlage.Verfuegbar)
        {
            return;
        }

        var mandanten = Directory.CreateDirectory(Path.Combine(ordner, "mandanten")).FullName;
        foreach (var (kennung, host) in new[] { ("sport", A), ("musik", B) })
        {
            datenbanken.Add(vorlage.Kopie());
            await File.WriteAllTextAsync(Path.Combine(mandanten, kennung + ".json"),
                System.Text.Json.JsonSerializer.Serialize(new { Verein = new { OeffentlicheAdresse = $"https://{host}/" }, ConnectionStrings = new { Verein = datenbanken[^1] } }), Abbruch);
        }

        var bauer = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = "VereinPerfekt.Web", ContentRootPath = Webordner(), EnvironmentName = "Production" });
        bauer.Logging.ClearProviders();
        bauer.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["urls"] = "http://127.0.0.1:0", ["Mandanten:Ordner"] = mandanten, ["Medien:Demomusik"] = "false",
            ["Speicher:Schluessel"] = Path.Combine(ordner, "schluessel"), ["Speicher:Medien"] = Path.Combine(ordner, "medien"),
        });
        var verzeichnis = Mandantenverzeichnis.Laden(bauer.Configuration, bauer.Environment.ContentRootPath, Anwendung.Vorgaben);
        verzeichnis.Mandanten.SelectMany(m => m.Fehler).ShouldBeEmpty();
        bauer.AddMandanten(verzeichnis, Anwendung.Vorgaben, async (b, m) => vereine[m.Kennung] = await Anwendung.AufbauenAsync(b));
        aussen = bauer.Build();
        await aussen.StartAsync(Abbruch);
        http.BaseAddress = new(aussen.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
        for (var i = 0; (await AbrufAsync("127.0.0.1", "/gesund")).Status != HttpStatusCode.OK; i++)
        {
            i.ShouldBeLessThan(300, "Die Vereine starten nicht.");
            await Task.Delay(200, Abbruch);
        }
    }

    [Fact]
    public async Task Zwei_Vereine_teilen_weder_Personen_noch_Anmeldung_noch_Post_noch_Schluessel()
    {
        Assert.SkipUnless(vorlage.Verfuegbar, "PostgreSQL nicht erreichbar (VEREINPERFEKT_TEST_DB setzen).");
        var (sport, musik) = (vereine["sport"].Services, vereine["musik"].Services);

        // Personen und Postausgang. Gezählt wird nur die neue Person: Die Erinnerungen jedes Vereins laufen schon und schreiben selbst Mails.
        await AufnehmenAsync(sport);
        (await StandAsync(sport)).ShouldBe((1, 1));
        (await StandAsync(musik)).ShouldBe((0, 0));

        // Anmeldung: Das Cookie von A öffnet bei A die Mitgliederliste, bei B nicht, auch nicht unter dem dortigen Namen
        var (name, wert) = await AnmeldecookieAsync(sport);
        var (nameB, wertB) = await AnmeldecookieAsync(musik);
        (name, nameB).ShouldBe(("vereinperfekt.sport.anmeldung", "vereinperfekt.musik.anmeldung"));
        (await AbrufAsync(A, "/meine-daten", $"{name}={wert}")).Status.ShouldBe(HttpStatusCode.OK);
        (await AbrufAsync(B, "/meine-daten", $"{nameB}={wertB}")).Status.ShouldBe(HttpStatusCode.OK);
        foreach (var cookie in new[] { $"{name}={wert}", $"{nameB}={wert}" })
        {
            var fremd = await AbrufAsync(B, "/meine-daten", cookie);
            fremd.Status.ShouldBe(HttpStatusCode.Redirect);
            fremd.Ziel.ShouldNotBeNull().ShouldContain("/anmelden");
        }

        // Live-Seiten, Schlüssel und Ordner
        sport.GetRequiredService<LiveVerteiler>().ShouldNotBeSameAs(musik.GetRequiredService<LiveVerteiler>());
        var geheim = sport.GetRequiredService<IFeldschutz>().Verschluesseln("Notfallplan", "x");
        Should.Throw<FachlicherFehler>(() => musik.GetRequiredService<IFeldschutz>().Entschluesseln(geheim, "x"));
        File.Exists(Path.Combine(ordner, "schluessel", "sport", "feldschutz.json")).ShouldBeTrue();
        File.Exists(Path.Combine(ordner, "schluessel", "musik", "feldschutz.json")).ShouldBeTrue();
        (await AbrufAsync("fremd.example.org", "/")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Datenbankstand_nennt_jeden_Verein_und_meldet_den_schlechtesten()
    {
        Assert.SkipUnless(vorlage.Verfuegbar, "PostgreSQL nicht erreichbar (VEREINPERFEKT_TEST_DB setzen).");
        var mandanten = Path.Combine(ordner, "mandanten");
        (await StandlaufAsync()).ShouldSatisfyAllConditions(
            s => s.Code.ShouldBe(0),
            s => s.Zeilen.Select(z => (z[1], z[3])).ShouldBe([("musik", "Aktuell"), ("sport", "Aktuell")], ignoreOrder: true),
            // Die Kopien der Vorlage sind mit einem anderen Schlüssel verschlüsselt, wie bei einer Umstellung mit vergessenem Schlüsselordner
            s => s.Zeilen.ShouldAllBe(z => z[6].StartsWith("ACHTUNG: Die Schlüssel passen nicht", StringComparison.Ordinal)));

        await File.WriteAllTextAsync(Path.Combine(mandanten, "neuling.json"), "{ kaputt", Abbruch);
        var (code, zeilen) = await StandlaufAsync();
        code.ShouldBe(4);   // hält das Ausrollen auf, bevor sich etwas ändert
        zeilen.Single(z => z[1] == "neuling")[3].ShouldBe("NichtLesbar");
        zeilen.Count(z => z[3] == "Aktuell").ShouldBe(2);

        async Task<(int Code, List<string[]> Zeilen)> StandlaufAsync()
        {
            var bauer = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = "VereinPerfekt.Web", ContentRootPath = Webordner(), EnvironmentName = "Production" });
            bauer.Logging.ClearProviders();
            bauer.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mandanten:Ordner"] = mandanten, ["Speicher:Schluessel"] = Path.Combine(ordner, "schluessel"), ["Speicher:Medien"] = Path.Combine(ordner, "medien"),
            });
            var (bisher, ausgabe) = (Console.Out, new StringWriter());
            Console.SetOut(ausgabe);
            try
            {
                var code = await Befehlszeile.AusfuehrenAsync(bauer, ["--datenbankstand"]);
                return (code, [.. ausgabe.ToString().Split('\n').Where(z => z.StartsWith("DATENBANKSTAND|", StringComparison.Ordinal)).Select(z => z.TrimEnd().Split('|'))]);
            }
            finally
            {
                Console.SetOut(bisher);
            }
        }
    }

    [Fact]
    public void Viele_Vereine_in_einem_Prozess_stoeren_EF_Core_nicht()
    {
        // EF Core meldet ab 20 eigenen Dienstcontainern ManyServiceProvidersCreatedWarning als Fehler
        using var protokoll = LoggerFactory.Create(_ => { });
        for (var i = 0; i < 25; i++)
        {
            var dienste = new ServiceCollection();
            dienste.AddSingleton<ILoggerFactory>(new Eigenes(protokoll));
            dienste.AddLogging();
            dienste.AddMemoryCache();
            Infrastructure.Registrierung.AddVereinPerfekt(dienste, new ConfigurationBuilder()
                .AddInMemoryCollection([new("ConnectionStrings:Verein", $"Host=127.0.0.1;Port=1;Database=verein{i}")]).Build());
            using var anbieter = dienste.BuildServiceProvider();
            using var bereich = anbieter.CreateScope();
            bereich.ServiceProvider.GetRequiredService<PostgresDatenbank>().Model.GetEntityTypes().ShouldNotBeEmpty();
        }
    }

    private sealed class Eigenes(ILoggerFactory innen) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => innen.CreateLogger(categoryName);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }

    private static async Task AufnehmenAsync(IServiceProvider dienste)
    {
        await using var bereich = dienste.CreateAsyncScope();
        var (db, wer, zeit) = (bereich.ServiceProvider.GetRequiredService<PostgresDatenbank>(), new FesteAusfuehrung(Demodaten.Vorfuehrperson), TimeProvider.System);
        await new MitgliederDienst(db, wer, zeit, new Postausgang(db, wer, zeit)).AufnehmenAsync(
            new("Nur", "Hier", new(1990, 5, 1), Geschlecht.Weiblich, Vereinszeit.Heute(zeit), Mitgliedsstatus.Aktiv, [], Wohnen.Unbekannt, NeueAdresse), Abbruch);
    }

    private static async Task<(int Personen, int Post)> StandAsync(IServiceProvider dienste)
    {
        await using var bereich = dienste.CreateAsyncScope();
        var db = bereich.ServiceProvider.GetRequiredService<PostgresDatenbank>();
        return (await db.Q<Personenname>().CountAsync(p => p.Nachname == "Hier", Abbruch), await db.Q<Postausgangseintrag>().CountAsync(e => e.Adresse == NeueAdresse, Abbruch));
    }

    /// <summary>Cookie, wie es die Anmeldung als Elternteil (ohne Pflicht zum zweiten Faktor) ausstellen würde.</summary>
    private static async Task<(string Name, string Wert)> AnmeldecookieAsync(IServiceProvider dienste)
    {
        await using var bereich = dienste.CreateAsyncScope();
        var s = bereich.ServiceProvider;
        var fachkonto = (await s.GetRequiredService<IAnmeldeBruecke>().KontoNachKennungAsync("derya.yilmaz", Abbruch)).ShouldNotBeNull();
        await s.GetRequiredService<Zugaenge>().ZugangslinkAsync(fachkonto.Id);   // legt das Anmeldekonto an
        var konto = (await s.GetRequiredService<UserManager<Anmeldekonto>>().FindByIdAsync(fachkonto.Id.ToString())).ShouldNotBeNull();
        var identitaet = await s.GetRequiredService<IUserClaimsPrincipalFactory<Anmeldekonto>>().CreateAsync(konto);
        var optionen = s.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var jetzt = DateTimeOffset.UtcNow;
        return (optionen.Cookie.Name!, optionen.TicketDataFormat.Protect(new(identitaet, new() { IssuedUtc = jetzt, ExpiresUtc = jetzt.AddHours(1) }, IdentityConstants.ApplicationScheme)));
    }

    private async Task<(HttpStatusCode Status, string? Ziel)> AbrufAsync(string host, string pfad, string? cookie = null)
    {
        using var anfrage = new HttpRequestMessage(HttpMethod.Get, pfad) { Headers = { Host = host } };
        if (cookie is not null)
        {
            anfrage.Headers.Add("Cookie", cookie);
        }

        using var antwort = await http.SendAsync(anfrage, Abbruch);
        return (antwort.StatusCode, antwort.Headers.Location?.ToString());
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
        if (aussen is not null)
        {
            await aussen.StopAsync(CancellationToken.None);
            await aussen.DisposeAsync();
        }

        datenbanken.ForEach(vorlage.Loeschen);
        Directory.Delete(ordner, recursive: true);
    }
}
