using VereinPerfekt.Application.Fundbuero;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Bilder der Monitorfolien, Fotos von Fundsachen und Wappen für Monitor, Live-Seite und Tabellen (FA-815). Ein neues Wappen bekommt eine neue Adresse; die kurze Frist sorgt dafür, dass ein entferntes bald verschwindet.</summary>
public static class Wappendateien
{
    public static IEndpointRouteBuilder MapWappen(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/wappen/{id:guid}", (Guid id, ZeichenDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (await dienst.BildAsync(id, kontext.RequestAborted) is not { } b)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers.CacheControl = "public, max-age=3600";
            return Results.File(b.Inhalt, b.Format == Dateiformat.Png ? "image/png" : "image/jpeg");
        })).AllowAnonymous();
        app.MapGet("/folienbild/{id:guid}", (Guid id, MonitorDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (await dienst.BildAsync(id, kontext.RequestAborted) is not { } b)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers.CacheControl = "public, max-age=3600";
            return Results.File(b.Inhalt, b.Format == Dateiformat.Png ? "image/png" : "image/jpeg");
        })).AllowAnonymous();
        app.MapGet("/fundbuero/bild/{id:guid}", (Guid id, FundbueroDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (await dienst.BildAsync(id, kontext.RequestAborted) is not { } b)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers.CacheControl = "private, no-store";
            return Results.File(b.Inhalt, b.Format == Dateiformat.Png ? "image/png" : "image/jpeg");
        })).RequireAuthorization();
        return app;
    }
}
