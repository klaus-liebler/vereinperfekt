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
                var wer = (await kontext.Request.ReadFormAsync(kontext.RequestAborted))["wer"].OfType<string>().ToHashSet(StringComparer.Ordinal);
                var (inhalt, name) = await dienst.HeftAsync(id, wer, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/veranstaltungen/programm/{id:guid}/musikfolge", (Guid id, MusikfolgeDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, null, async () =>
            {
                var formular = await kontext.Request.ReadFormAsync(kontext.RequestAborted);
                int? anzahl = formular["mitwirkende"].ToString() is { Length: > 0 } text ? int.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : -1 : null;   // Unlesbares lehnt der Dienst ab
                var (inhalt, art, name) = await dienst.DateiAsync(id, anzahl, formular["format"] == "csv", kontext.RequestAborted);
                return Results.File(inhalt, art, name);
            })).RequireAuthorization();
        return app;
    }
}
