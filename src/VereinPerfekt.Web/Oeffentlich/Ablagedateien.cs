using VereinPerfekt.Application.Ablage;
using VereinPerfekt.Web.Sicherheit;
using CorePerfect.Ablage;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Dateien der Ablage öffnen (UC-1803). Rechte prüft <see cref="AblageDienst"/>; jede Ausgabe steht im Protokoll, weil Listen Personendaten enthalten können.</summary>
public static class Ablagedateien
{
    public static IEndpointRouteBuilder MapAblage(this IEndpointRouteBuilder app)
    {
        app.MapGet("/ablage/datei/{id:guid}", (Guid id, int? version, AblageDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, "Datei aus der Ablage", async () =>
        {
            var d = await dienst.OeffnenAsync(id, version, kontext.RequestAborted);
            if (Ablageregeln.ImBrowser(d.Medientyp))
            {
                // Name bleibt für das Speichern erhalten, geöffnet wird aber im Browser
                kontext.Response.OnStarting(() =>
                {
                    kontext.Response.Headers.ContentDisposition = kontext.Response.Headers.ContentDisposition.ToString().Replace("attachment", "inline", StringComparison.Ordinal);
                    return Task.CompletedTask;
                });
            }

            return Results.File(d.Inhalt, d.Medientyp, d.Name);
        })).RequireAuthorization();
        return app;
    }
}
