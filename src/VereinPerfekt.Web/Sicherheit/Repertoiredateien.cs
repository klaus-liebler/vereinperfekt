using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Repertoire;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Programmheft (UC-2707) und Musikfolge (UC-2708); nur für die Leitung der Veranstaltung.</summary>
public static class Repertoiredateien
{
    public static IEndpointRouteBuilder MapRepertoire(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost("/veranstaltungen/programm/{id:guid}/heft", (Guid id, ProgrammheftDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Programmheft mit ausgewählten Mitwirkenden", async () =>
            {
                var formular = await kontext.Request.ReadFormAsync(kontext.RequestAborted);
                var wer = formular["wer"].OfType<string>().ToHashSet(StringComparer.Ordinal);
                var (inhalt, name) = await dienst.HeftAsync(id, wer, formular["druck"] == "falten", kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/veranstaltungen/programm/{id:guid}/musikfolge", (Guid id, MusikfolgeDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, null, async () =>
            {
                var formular = await kontext.Request.ReadFormAsync(kontext.RequestAborted);
                var (inhalt, art, name) = await dienst.DateiAsync(id, Format(formular), kontext.RequestAborted);
                return Results.File(inhalt, art, name);
            })).RequireAuthorization();
        app.MapPost("/turniere/{id:guid}/regie/musikfolge", (Guid id, Application.Regie.RegieDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, null, async () =>
            {
                var (inhalt, art, name) = await dienst.MusikfolgeAsync(id, Format(await kontext.Request.ReadFormAsync(kontext.RequestAborted)), kontext.RequestAborted);
                return Results.File(inhalt, art, name);
            })).RequireAuthorization();
        return app;
    }

    private static Musikfolgenformat Format(IFormCollection formular) => formular["format"].ToString() switch { "gema" => Musikfolgenformat.Gema, "csv" => Musikfolgenformat.Csv, _ => Musikfolgenformat.Excel };
}
