using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Sponsoring;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Rechnungen, Nachweisfotos und Verwendungsnachweis für das Sponsoringteam; öffentlich nur Logos, deren Vertrag das vorsieht.</summary>
public static class Sponsoringdateien
{
    /// <summary>Öffentliche Seiten der Spendenaktionen.</summary>
    public const string Spendenpfad = "/spenden";

    /// <summary>Sponsoren auf der Vereinswebsite.</summary>
    public const string Websitepfad = "/unsere-sponsoren";

    public static IEndpointRouteBuilder MapSponsoring(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/sponsor/{id:guid}/logo", (Guid id, SponsoringDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
            Bild(kontext, await dienst.LogoAsync(id, kontext.RequestAborted), 600))).AllowAnonymous();   // gleiche Adresse nach einem Logowechsel
        app.MapGet("/sponsoren/bild/{id:guid}", (Guid id, SponsoringDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
            Bild(kontext, await dienst.BildAsync(id, kontext.RequestAborted), 86400))).RequireAuthorization();
        app.MapPost("/sponsoren/rechnung/{id:guid}", (Guid id, SponsoringDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Rechnung an einen Sponsor", async () =>
            {
                var (name, inhalt) = await dienst.RechnungLadenAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/foerderung/{id:guid}/nachweis", (Guid id, FoerderDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Verwendungsnachweis der Förderung", async () => Results.File(await dienst.NachweisAsync(id, kontext.RequestAborted), "text/csv", "verwendungsnachweis.csv"))).RequireAuthorization();
        return app;
    }

    private static IResult Bild(HttpContext kontext, (Dateiformat Format, byte[] Inhalt)? bild, int sekunden)
    {
        if (bild is not { } b)
        {
            return Results.NotFound();
        }

        kontext.Response.Headers.CacheControl = $"private, max-age={sekunden}";
        return Results.File(b.Inhalt, b.Format == Dateiformat.Png ? "image/png" : "image/jpeg");
    }
}
