using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Versammlungen;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Einladungsbriefe und Unterlagen zu Versammlungen (FA-1203); wie die Finanzdateien nur per POST mit Fälschungsschutz.</summary>
public static class Versammlungsdateien
{
    public static IEndpointRouteBuilder MapVersammlungen(this IEndpointRouteBuilder app)
    {
        // Versammlungen sind Programmpunkte von Veranstaltungen (FA-1419); alte Lesezeichen führen dorthin.
        app.MapGet("/versammlungen", () => Results.LocalRedirect("~/veranstaltungen?t.enthaelt=Versammlung")).RequireAuthorization();
        app.MapGet("/versammlungen/neu", () => Results.LocalRedirect("~/veranstaltungen/neu?vorlage=versammlung")).RequireAuthorization();
        app.MapPost("/versammlungen/{id:guid}/briefe", (Guid id, VersammlungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Einladungsbriefe zur Versammlung", async () =>
            {
                var (name, inhalt) = await dienst.BriefeAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/versammlungen/unterlage/{id:guid}", (Guid id, VersammlungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, null, async () =>
            {
                var u = await dienst.UnterlageAsync(id, kontext.RequestAborted);
                return Results.File(u.Inhalt, Anzeige.Text(u.Format));
            })).RequireAuthorization();
        app.MapPost("/versammlungen/{id:guid}/protokoll", (Guid id, ProtokollDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Versammlungsprotokoll", async () =>
            {
                var (name, inhalt) = await dienst.DateiAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/versammlungen/{id:guid}/anwesenheit", (Guid id, ProtokollDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Anwesenheitsliste der Versammlung", async () =>
            {
                var (name, inhalt) = await dienst.AnwesenheitslisteAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/versammlungen/abstimmung/{id:guid}/stimmen", (Guid id, SitzungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Stimmzettel einer geheimen Abstimmung", async () =>
            {
                var (name, inhalt) = await dienst.StimmenDateiAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/json", name);
            })).RequireAuthorization();
        app.MapPost("/ordnungen/fassung/{id:guid}/pdf", (Guid id, OrdnungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, null, async () =>
            {
                var (name, inhalt) = await dienst.PdfAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        return app;
    }
}
