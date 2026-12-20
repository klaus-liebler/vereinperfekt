using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using VereinPerfekt.Application.Live;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>
/// Live-Seite für Teilnehmende und Zuschauer (FA-906 bis FA-911), ohne Anmeldung: die gebaute Seite aus <c>web/</c>, fertige Datenpakete per
/// HTTP und ein Meldekanal (Server-Sent Events), der nur Versionsnummern nennt.
/// </summary>
public static partial class Liveschnittstelle
{
    public static string Pfad(Guid turnierId) => $"live/{LiveVerteiler.Code(turnierId)}";

    public static IEndpointRouteBuilder MapLive(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var verteiler = app.ServiceProvider.GetRequiredService<LiveVerteiler>();
        var log = app.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LiveVerteiler));
        verteiler.Fehler += f => Fehlgeschlagen(log, f);

        var gruppe = app.MapGroup("/live/{code}").AllowAnonymous();
        gruppe.MapGet("", async (string code, IWebHostEnvironment umgebung, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-cache";
            return await verteiler.OeffnenAsync(code, kontext.RequestAborted) is null
                ? Results.NotFound()
                : Results.Stream(umgebung.WebRootFileProvider.GetFileInfo("live/index.html").CreateReadStream(), "text/html; charset=utf-8");
        });
        gruppe.MapGet("/verzeichnis", async (string code, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-cache";
            return await verteiler.OeffnenAsync(code, kontext.RequestAborted) is { } stand
                ? Results.Json(new { takt = stand.Takt, pakete = stand.Versionen() })
                : Results.NotFound();
        });
        gruppe.MapGet("/daten/{paket}", async (string code, string paket, string? v, HttpContext kontext) =>
        {
            if (await verteiler.OeffnenAsync(code, kontext.RequestAborted) is not { } stand || !stand.Pakete.TryGetValue(paket, out var p))
            {
                return Results.NotFound();
            }

            return Antwort(kontext, p, v);
        });
        gruppe.MapGet("/meldungen", async (string code, string[] p, IHostApplicationLifetime laufzeit, HttpContext kontext) =>
        {
            if (p.Length is 0 or > 20)
            {
                return Results.BadRequest();
            }

            if (await verteiler.OeffnenAsync(code, kontext.RequestAborted) is not { } stand)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers["X-Accel-Buffering"] = "no";   // nginx soll Meldungen nicht sammeln
            return TypedResults.ServerSentEvents(MeldungenAsync(verteiler, stand, p, kontext.RequestAborted, laufzeit.ApplicationStopping));
        });
        return app;
    }

    /// <summary>Mit passender Version ist die Antwort unveränderlich und darf lange im Zwischenspeicher bleiben, sonst wird immer nachgefragt.</summary>
    private static IResult Antwort(HttpContext kontext, Livepaket p, string? version)
    {
        var (anfrage, kopf) = (kontext.Request.Headers, kontext.Response.Headers);
        kopf.CacheControl = version == p.Version ? "public, max-age=86400, immutable" : "no-cache";
        kopf.ETag = $"\"{p.Version}\"";
        kopf.Vary = "Accept-Encoding";
        kopf["X-Version"] = p.Version;
        if (anfrage.IfNoneMatch.Any(e => e?.Contains(p.Version, StringComparison.Ordinal) == true))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        var erlaubt = anfrage.AcceptEncoding.ToString();
        var (art, inhalt) = erlaubt.Contains("br", StringComparison.Ordinal) ? ("br", p.Brotli) : erlaubt.Contains("gzip", StringComparison.Ordinal) ? ("gzip", p.Gzip) : ("", p.Inhalt);
        if (art.Length > 0)
        {
            kopf.ContentEncoding = art;
        }

        return Results.Bytes(inhalt, "application/json; charset=utf-8");
    }

    private static async IAsyncEnumerable<SseItem<IReadOnlyDictionary<string, string>>> MeldungenAsync(LiveVerteiler verteiler, Livestand stand, string[] pakete,
        CancellationToken getrennt, [EnumeratorCancellation] CancellationToken ende = default)
    {
        using var schluss = CancellationTokenSource.CreateLinkedTokenSource(getrennt, ende);   // beim Herunterfahren nicht auf Zuschauer warten
        await using var meldungen = verteiler.MeldungenAsync(stand, pakete, schluss.Token).GetAsyncEnumerator(schluss.Token);
        while (true)
        {
            try
            {
                if (!await meldungen.MoveNextAsync())
                {
                    yield break;
                }
            }
            catch (OperationCanceledException)
            {
                yield break;
            }

            yield return meldungen.Current is { } versionen ? new(versionen, "stand") : new(new Dictionary<string, string>(), "puls");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live-Seite: Datenpakete ließen sich nicht erzeugen")]
    private static partial void Fehlgeschlagen(ILogger log, Exception e);
}
