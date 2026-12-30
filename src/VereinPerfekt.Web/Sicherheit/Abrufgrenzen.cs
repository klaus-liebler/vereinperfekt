using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using VereinPerfekt.Infrastructure.Zahlung;
using VereinPerfekt.Web.Oeffentlich;
using CorePerfect.Sicherheit;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>
/// Abrufe je Minute, IP-Adresse und Pfad für alles, was ohne Anmeldung erreichbar ist (WK-203). Formulare und Seiten für einzelne Gäste haben die enge
/// Grenze aus coreperfect (<c>Sicherheit:RateLimitProMinute</c>). In der Halle teilen sich viele Geräte ein WLAN und damit eine Adresse; dort gelten
/// höhere Grenzen, die Dauerabrufe bremsen, ohne einen Turniertag zu stören.
/// </summary>
public static class Abrufgrenzen
{
    /// <summary>Enge Grenze: Formulare, Codes und Dateien für einzelne Gäste.</summary>
    public static readonly IReadOnlyList<string> Einzeln =
    [
        "/antrag", "/einbetten", "/einrichtung", "/meldung", "/spenden", "/urkunde", "/fundbuero/verlust",
        "/signin-oidc", "/Saml2",   // Rücksprung vom Identitätsdienst
        "/o",   // Mangel melden über den QR-Code
        "/m",   // kurze Monitor-Codes nicht durchprobieren lassen
        AntragsSchnittstelle.Pfad, Kalenderdateien.Pfad, Laufdateien.Pfad, MollieAnbieter.Meldepfad, Einlassschnittstelle.Kartenpfad, Shopdateien.Pfad, Formularschnittstelle.Pfad, Ablagedateien.Freigabepfad,
    ];

    /// <summary>Geräte und Gäste vor Ort: Feld, Einlass, Startunterlagen, Vorverkaufsstelle, Medienpult, Monitor, Service, geheime Stimmen (<c>Sicherheit:RateLimitVorOrt</c>, Vorgabe 600).</summary>
    public static readonly IReadOnlyList<string> VorOrt =
    [
        "/belegung", "/feld", "/einlass", "/startunterlagen", "/vorverkauf", "/regie", "/monitor", "/service", "/turniere", "/suche", Helferschnittstelle.Pfad, Stimmschnittstelle.Pfad,
        Antwortschnittstelle.Pfad,   // nach der Probe antworten viele aus demselben WLAN; der lange Code lässt sich nicht erraten
    ];

    /// <summary>Live-Seiten und Wappen für viele Zuschauende (<c>Sicherheit:RateLimitZuschauer</c>, Vorgabe 20.000: 1.000 Handys in einem WLAN, NFA-04).</summary>
    public static readonly IReadOnlyList<string> Zuschauer = ["/live", "/wappen", "/folienbild", "/sponsor", Sponsoringdateien.Websitepfad];

    /// <summary>Nach <c>AddWebschutz</c> aufrufen: ergänzt dessen Grenze um die beiden höheren.</summary>
    public static IServiceCollection AddAbrufgrenzen(this IServiceCollection dienste, IConfiguration konfiguration)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        var grenze = Grenze(konfiguration.GetValue("Sicherheit:RateLimitVorOrt", 600), konfiguration.GetValue("Sicherheit:RateLimitZuschauer", 20_000));
        return dienste.PostConfigure<RateLimiterOptions>(o =>
            o.GlobalLimiter = o.GlobalLimiter is { } bisher ? PartitionedRateLimiter.CreateChained(bisher, grenze) : grenze);
    }

    private static PartitionedRateLimiter<HttpContext> Grenze(int vorOrt, int zuschauer) => PartitionedRateLimiter.Create<HttpContext, string>(k =>
    {
        var (pfad, proMinute) = VorOrt.FirstOrDefault(p => k.Request.Path.StartsWithSegments(p)) is { } nah ? (nah, vorOrt)
            : (Zuschauer.FirstOrDefault(p => k.Request.Path.StartsWithSegments(p)), zuschauer);
        return pfad is null
            ? RateLimitPartition.GetNoLimiter("frei")
            : RateLimitPartition.GetFixedWindowLimiter($"{pfad}|{k.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = proMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    });

    internal static void Eintragen(WebschutzOptionen o)
    {
        foreach (var pfad in Einzeln)
        {
            o.OeffentlichePfade.Add(pfad);
        }
    }
}
