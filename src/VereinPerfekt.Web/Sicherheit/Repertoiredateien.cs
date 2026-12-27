using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Repertoire;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Programmheft (UC-2707); nur für die Leitung der Veranstaltung.</summary>
public static class Repertoiredateien
{
    public static IEndpointRouteBuilder MapRepertoire(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost("/veranstaltungen/programm/{id:guid}/heft", (Guid id, ProgrammheftDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Programmheft mit ausgewählten Mitwirkenden", async () =>
            {
                var wer = (await kontext.Request.ReadFormAsync(kontext.RequestAborted))["wer"].OfType<string>().ToHashSet(StringComparer.Ordinal);
                var (inhalt, name) = await dienst.HeftAsync(id, wer, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        return app;
    }
}
