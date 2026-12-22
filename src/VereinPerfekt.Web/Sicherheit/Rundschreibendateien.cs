using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Bilder in Rundschreiben, für die Verwaltung und die Empfänger.</summary>
public static class Rundschreibendateien
{
    public static IEndpointRouteBuilder MapRundschreiben(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet($"/{Rundschreiben.Bildpfad}{{id:guid}}", (Guid id, RundschreibenDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (await dienst.BildAsync(id, kontext.RequestAborted) is not { } b)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(b.Inhalt, b.Format == Dateiformat.Png ? "image/png" : "image/jpeg");
        })).RequireAuthorization();
        return app;
    }
}
