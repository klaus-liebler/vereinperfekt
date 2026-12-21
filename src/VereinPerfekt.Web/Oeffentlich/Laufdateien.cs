using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Web.Sicherheit;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Urkunden als PDF (FA-2308) und die Liste für die Zeitnahme (FA-2305).</summary>
public static class Laufdateien
{
    public const string Pfad = "/lauf";

    public static IEndpointRouteBuilder MapLaeufe(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/lauf/start/{code}/urkunde/{id:guid}", async (string code, Guid id, LaufergebnisDienst dienst, HttpContext kontext) =>
            await AntwortenAsync(kontext, $"~/lauf/start/{Uri.EscapeDataString(code)}", () => dienst.UrkundeAsync(code, id, kontext.RequestAborted))).AllowAnonymous();

        // Geburtsjahr und Nummer stehen im Formular und nicht in der Adresse, damit sie nicht in Protokollen und im Verlauf landen.
        app.MapPost("/lauf/{code}/urkunde", async (string code, [FromForm] int nummer, [FromForm] int jahr, LaufergebnisDienst dienst, HttpContext kontext) =>
            await AntwortenAsync(kontext, $"~/lauf/{Uri.EscapeDataString(code)}?urkunde=keine", () => dienst.UrkundeAsync(code, nummer, jahr, kontext.RequestAborted))).AllowAnonymous();

        app.MapPost("/veranstaltungen/laeufe/{id:guid}/zeitnahme", (Guid id, LaufDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Startliste für die Zeitnahme", async () => Results.File(await dienst.ZeitnahmelisteAsync(id, kontext.RequestAborted), "text/csv", "startliste.csv"))).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> AntwortenAsync(HttpContext kontext, string zurueck, Func<Task<byte[]>> urkunde)
    {
        kontext.Response.Headers.CacheControl = "no-store";
        try
        {
            return Results.File(await urkunde(), "application/pdf", "urkunde.pdf");
        }
        catch (FachlicherFehler)
        {
            return Results.LocalRedirect(zurueck);
        }
    }
}
