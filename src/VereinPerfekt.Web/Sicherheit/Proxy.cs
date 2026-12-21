using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>
/// Betrieb hinter nginx: X-Forwarded-For und X-Forwarded-Proto gelten nur aus den Netzen in <c>Proxy:Netze</c> (z. B. 127.0.0.0/8). Ohne Eintrag
/// gilt keinem Kopf etwas, sonst könnte jeder die Adresse für das Rate-Limit fälschen.
/// </summary>
public static class Proxy
{
    public static IApplicationBuilder UseProxy(this IApplicationBuilder app, IConfiguration konfiguration)
    {
        ArgumentNullException.ThrowIfNull(konfiguration);
        var netze = (konfiguration["Proxy:Netze"] ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(IPNetwork.Parse).ToList();
        if (netze.Count == 0)
        {
            return app;
        }

        var o = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, ForwardLimit = 1 };
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
        netze.ForEach(o.KnownIPNetworks.Add);
        return app.UseForwardedHeaders(o);
    }
}
