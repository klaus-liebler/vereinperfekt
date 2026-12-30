using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Veranstaltungen;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>
/// Formulare der Seite „Helfen“ ohne Anmeldung (UC-1402). Der Code im Link weist aus, ein Fälschungsschutz wäre zwecklos; ein Abruf (GET) ändert nie etwas (WK-1122).
/// </summary>
public static class Helferschnittstelle
{
    public const string Pfad = "/" + SchichtDienst.Linkpfad;

    public static IEndpointRouteBuilder MapHelfen(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost(Pfad + "/{code}/{schicht:guid}/{person:guid}", (string code, Guid schicht, Guid person, SchichtDienst dienst, HttpContext kontext) =>
            TunAsync(code, "eingetragen", () => dienst.EintragenPerLinkAsync(code, schicht, person, kontext.RequestAborted))).AllowAnonymous().DisableAntiforgery();
        app.MapPost(Pfad + "/{code}/austragen/{zusage:guid}", (string code, Guid zusage, SchichtDienst dienst, HttpContext kontext) =>
            TunAsync(code, "ausgetragen", () => dienst.AustragenPerLinkAsync(code, zusage, kontext.RequestAborted))).AllowAnonymous().DisableAntiforgery();
        return app;
    }

    private static async Task<IResult> TunAsync(string code, string erfolg, Func<Task> aktion)
    {
        var ergebnis = erfolg;
        try
        {
            await aktion();
        }
        catch (FachlicherFehler f)
        {
            ergebnis = f.Grundcode;   // die Seite kennt die Sätze dazu; Text aus der Adresse zeigt sie nie
        }

        return Results.LocalRedirect($"~{Pfad}/{Uri.EscapeDataString(code)}?w={Uri.EscapeDataString(ergebnis ?? "fehler")}");
    }
}
