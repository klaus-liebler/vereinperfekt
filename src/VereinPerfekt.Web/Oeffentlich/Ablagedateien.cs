using VereinPerfekt.Application.Ablage;
using VereinPerfekt.Web.Sicherheit;
using CorePerfect.Ablage;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Dateien der Ablage öffnen (UC-1803). Rechte prüft <see cref="AblageDienst"/>; jede Ausgabe steht im Protokoll, weil Listen Personendaten enthalten können.</summary>
public static class Ablagedateien
{
    /// <summary>Links nach außen.</summary>
    public const string Freigabepfad = "/freigabe";

    public static IEndpointRouteBuilder MapAblage(this IEndpointRouteBuilder app)
    {
        app.MapGet("/ablage/datei/{id:guid}", (Guid id, int? version, AblageDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, "Datei aus der Ablage", async () =>
        {
            var d = await dienst.OeffnenAsync(id, version, kontext.RequestAborted);
            ImBrowser(kontext, d);
            return Results.File(d.Inhalt, d.Medientyp, d.Name);
        })).RequireAuthorization();

        // Über den Link nach außen: Der lange Code weist aus, der Dienst protokolliert den Abruf selbst (Abrufgrenze, WK-203)
        app.MapGet(Freigabepfad + "/{code}/datei", (string code, AblageDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (await dienst.FreigabeOeffnenAsync(code, kontext.RequestAborted) is not { } d)
            {
                return Results.LocalRedirect($"~{Freigabepfad}/{Uri.EscapeDataString(code)}");
            }

            ImBrowser(kontext, d);
            return Results.File(d.Inhalt, d.Medientyp, d.Name);
        })).AllowAnonymous();
        return app;
    }

    /// <summary>Name bleibt für das Speichern erhalten, geöffnet werden PDF und Bilder aber im Browser.</summary>
    private static void ImBrowser(HttpContext kontext, Ablageinhalt d)
    {
        if (Ablageregeln.ImBrowser(d.Medientyp))
        {
            kontext.Response.OnStarting(() =>
            {
                kontext.Response.Headers.ContentDisposition = kontext.Response.Headers.ContentDisposition.ToString().Replace("attachment", "inline", StringComparison.Ordinal);
                return Task.CompletedTask;
            });
        }
    }
}
