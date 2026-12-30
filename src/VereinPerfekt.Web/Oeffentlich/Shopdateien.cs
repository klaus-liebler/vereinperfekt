using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Shop;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Web.Sicherheit;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Bilder der Artikel und die Liste für den Lieferanten (FA-2505).</summary>
public static class Shopdateien
{
    public const string Pfad = "/shop";

    private static IResult Pdf(byte[] inhalt) => Results.File(inhalt, "application/pdf");

    public static IEndpointRouteBuilder MapShop(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(Pfad + "/bild/{id:guid}", (Guid id, ShopDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (await dienst.BildAsync(id, kontext.RequestAborted) is not { } bild)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers.CacheControl = "private, max-age=86400";   // ein neues Bild bekommt eine neue Adresse
            return Results.File(bild.Inhalt, bild.Format == Dateiformat.Png ? "image/png" : "image/jpeg");
        })).AllowAnonymous();
        app.MapPost(Pfad + "/verwaltung/{id:guid}/liste", (Guid id, ShopDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Lieferantenliste des Shops", async () => Results.File(await dienst.LieferantenlisteAsync(id, kontext.RequestAborted), "text/csv", "sammelbestellung.csv"))).RequireAuthorization();
        // Der lange Code des persönlichen Links weist aus (Abrufgrenze der Pfade unter /shop, WK-203).
        app.MapGet(Pfad + "/bestellung/{code}/gutscheine", (string code, ShopkaufDienst dienst, HttpContext kontext) =>
            TeilhabeDateien.AlsPersonAsync(kontext, null, async () => Pdf(await dienst.GutscheinPdfAsync(code, kontext.RequestAborted)))).AllowAnonymous();
        app.MapGet(Pfad + "/bestellungen/{id:guid}/gutscheine", (Guid id, ShopkaufDienst dienst, HttpContext kontext) =>
            TeilhabeDateien.AlsPersonAsync(kontext, null, async () => Pdf(await dienst.GutscheinPdfAsync(id, kontext.RequestAborted)))).RequireAuthorization();
        app.MapGet(GutscheinDienst.Seite + "/pdf/{id:guid}", (Guid id, GutscheinDienst dienst, HttpContext kontext) =>
            TeilhabeDateien.AlsPersonAsync(kontext, "Gutscheine zum Ausdrucken", async () => Pdf(await dienst.PdfAsync(id, kontext.RequestAborted)))).RequireAuthorization();
        return app;
    }
}
