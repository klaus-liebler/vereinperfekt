using System.Text;
using VereinPerfekt.Application.Termine;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Abruf des persönlichen Kalender-Abos durch Kalender-Apps (FA-403), ohne Anmeldung: Der Code im Link weist aus.</summary>
public static class Kalenderdateien
{
    public const string Pfad = "/kalender/abo";

    public static IEndpointRouteBuilder MapKalenderabo(this IEndpointRouteBuilder app)
    {
        app.MapGet(Pfad + "/{code}.ics", async (string code, KalenderaboDienst dienst, IConfiguration konfiguration, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            return await dienst.DateiAsync(code, Antragslink.Server(konfiguration), kontext.RequestAborted) is { } inhalt
                ? Results.File(Encoding.UTF8.GetBytes(inhalt), "text/calendar; charset=utf-8", "verein.ics")
                : Results.NotFound();
        }).AllowAnonymous();
        return app;
    }
}
