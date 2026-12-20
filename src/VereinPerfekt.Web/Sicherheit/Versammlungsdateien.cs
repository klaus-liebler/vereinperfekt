using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Einladungsbriefe und Unterlagen zu Versammlungen (FA-1203); wie die Finanzdateien nur per POST mit Fälschungsschutz.</summary>
public static class Versammlungsdateien
{
    public static IEndpointRouteBuilder MapVersammlungen(this IEndpointRouteBuilder app)
    {
        app.MapPost("/versammlungen/{id:guid}/briefe", (Guid id, VersammlungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, async () =>
            {
                var (name, inhalt) = await dienst.BriefeAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/versammlungen/unterlage/{id:guid}", (Guid id, VersammlungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, async () =>
            {
                var u = await dienst.UnterlageAsync(id, kontext.RequestAborted);
                return Results.File(u.Inhalt, Anzeige.Text(u.Format));
            })).RequireAuthorization();
        app.MapPost("/versammlungen/{id:guid}/protokoll", (Guid id, ProtokollDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, async () =>
            {
                var (name, inhalt) = await dienst.DateiAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/versammlungen/{id:guid}/anwesenheit", (Guid id, ProtokollDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, async () =>
            {
                var (name, inhalt) = await dienst.AnwesenheitslisteAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/ordnungen/fassung/{id:guid}/pdf", (Guid id, OrdnungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, async () =>
            {
                var (name, inhalt) = await dienst.PdfAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        return app;
    }
}
