using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Web.Sicherheit;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Fotos und Bestandsliste des Inventars, nur angemeldet.</summary>
public static class Inventardateien
{
    public static IEndpointRouteBuilder MapInventar(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/inventar/bild/{id:guid}", (Guid id, InventarDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (await dienst.BildAsync(id, kontext.RequestAborted) is not { } bild)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers.CacheControl = "private, max-age=86400";   // ein neues Bild bekommt eine neue Adresse
            return Results.File(bild.Inhalt, bild.Format == Dateiformat.Png ? "image/png" : "image/jpeg");
        })).RequireAuthorization();
        app.MapPost("/inventar/liste", (InventarDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Inventarliste mit Werten", async () => Results.File(await dienst.ListeAsync(kontext.RequestAborted), "text/csv", "inventar.csv"))).RequireAuthorization();
        return app;
    }
}
