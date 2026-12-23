using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VereinPerfekt.Web.Components;
using VereinPerfekt.Web.Sicherheit;
using CorePerfect.Sicherheit;

namespace VereinPerfekt.Web.Tests;

/// <summary>Abrufbegrenzung für alles ohne Anmeldung (WK-203).</summary>
public sealed partial class AbrufgrenzenTests
{
    private static readonly string[] OhneGrenze = ["/entwicklung", "/fehler", "/nicht-gefunden"];   // nur Entwicklung bzw. ohne Datenabruf

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Platzhalter();

    private static Func<string, string, bool> Begrenzer()
    {
        var konfiguration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sicherheit:RateLimitProMinute"] = "2", ["Sicherheit:RateLimitVorOrt"] = "4", ["Sicherheit:RateLimitZuschauer"] = "6",
        }).Build();
        var dienste = new ServiceCollection();
        dienste.AddWebschutz(konfiguration, Abrufgrenzen.Eintragen);
        dienste.AddAbrufgrenzen(konfiguration);
        var grenze = dienste.BuildServiceProvider().GetRequiredService<IOptions<RateLimiterOptions>>().Value.GlobalLimiter.ShouldNotBeNull();
        return (pfad, ip) =>
        {
            var kontext = new DefaultHttpContext();
            kontext.Request.Path = pfad;
            kontext.Connection.RemoteIpAddress = IPAddress.Parse(ip);
            using var erlaubnis = grenze.AttemptAcquire(kontext);
            return erlaubnis.IsAcquired;
        };
    }

    [Theory]
    [InlineData("/meldung/ABC", 2)]
    [InlineData("/m/HALLE", 2)]
    [InlineData("/feld/ABC/stand", 4)]
    [InlineData("/stimme/0193f0a0-0000-7000-8000-000000000000", 4)]
    [InlineData("/live/abc/verzeichnis", 6)]
    public void Je_Adresse_gilt_die_passende_Grenze(string pfad, int erlaubt)
    {
        var frei = Begrenzer();
        Enumerable.Range(0, erlaubt + 2).Count(_ => frei(pfad, "192.0.2.1")).ShouldBe(erlaubt);
        frei(pfad, "192.0.2.2").ShouldBeTrue("andere Adresse, eigenes Kontingent");
    }

    [Fact]
    public void Seiten_der_Verwaltung_bleiben_frei()
    {
        var frei = Begrenzer();
        Enumerable.Range(0, 20).ShouldAllBe(_ => frei("/mitglieder", "192.0.2.1"));
    }

    [Fact]
    public void Jede_Seite_ohne_Anmeldung_ist_begrenzt()
    {
        var seiten = typeof(App).Assembly.GetTypes().Where(t => t.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
            .SelectMany(t => t.GetCustomAttributes<RouteAttribute>()).Select(r => Platzhalter().Replace(r.Template, "x"))
            .Where(p => !OhneGrenze.Any(o => new PathString(p).StartsWithSegments(o))).ToList();
        seiten.ShouldNotBeEmpty();
        seiten.Where(p =>
        {
            var frei = Begrenzer();
            return Enumerable.Range(0, 10).All(_ => frei(p, "192.0.2.1"));
        }).ShouldBeEmpty("Neue Seite ohne Anmeldung: in Abrufgrenzen eintragen.");
    }
}
