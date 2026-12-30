using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Web.Sicherheit;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Urkunden (FA-2308) und Rechnungen als PDF, die Vorlage für Gruppen (UC-2303) und die Liste für die Zeitnahme (FA-2305).</summary>
public static class Laufdateien
{
    public const string Pfad = "/lauf";

    public static IEndpointRouteBuilder MapLaeufe(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/lauf/start/{code}/urkunde/{id:guid}", async (string code, Guid id, LaufergebnisDienst dienst, HttpContext kontext) =>
            await AntwortenAsync(kontext, $"~/lauf/start/{Uri.EscapeDataString(code)}", () => dienst.UrkundeAsync(code, id, kontext.RequestAborted))).AllowAnonymous();

        app.MapGet("/lauf/start/{code}/rechnung/{id:guid}", async (string code, Guid id, LaufrechnungDienst dienst, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            try
            {
                var (name, inhalt) = await dienst.RechnungAsync(code, id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            }
            catch (FachlicherFehler)
            {
                return Results.LocalRedirect($"~/lauf/start/{Uri.EscapeDataString(code)}?rechnung=keine");
            }
        }).AllowAnonymous();

        // Leere Tabelle für Gruppen, ohne Personendaten
        app.MapGet("/lauf/gruppe/{code}/vorlage", async (string code, LaufmeldeDienst dienst, HttpContext kontext) =>
            await dienst.GruppenvorlageAsync(code, kontext.RequestAborted) is { } vorlage
                ? Results.File(vorlage, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "gruppenanmeldung.xlsx") : Results.NotFound()).AllowAnonymous();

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
