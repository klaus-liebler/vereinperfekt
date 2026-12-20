using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Finanzen;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>SEPA-Datei zum Einreichen bei der Bank (FA-302). Sie enthält Bankverbindungen, deshalb nur per POST mit Fälschungsschutz.</summary>
public static class Finanzdateien
{
    public static IEndpointRouteBuilder MapFinanzen(this IEndpointRouteBuilder app)
    {
        app.MapPost("/finanzen/einzug/{id:guid}/datei", (Guid id, ZahlungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, async () =>
            {
                var (name, inhalt) = await dienst.DateiAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/xml", name);
            })).RequireAuthorization();
        return app;
    }
}
