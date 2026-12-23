using Microsoft.AspNetCore.Mvc;
using VereinPerfekt.Application.Versammlungen;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Eine geheime Stimme vom Handy; <paramref name="Nummer"/> und <paramref name="Unterschrift"/> weisen sie aus.</summary>
public sealed record Stimme(byte[]? Nummer, byte[]? Unterschrift, IReadOnlyList<Guid>? Optionen);

/// <summary>
/// Nimmt geheime Stimmen ohne Anmeldung an (FA-1202, FA-408, WK-1121): Das Handy schickt kein Cookie mit, und hier wird weder Person noch Internetadresse
/// gelesen oder protokolliert. Auch der Webserver davor darf für diese Adresse kein Zugriffsprotokoll führen (<c>deploy/server/nginx/locations.conf</c>).
/// </summary>
public static class Stimmschnittstelle
{
    public const string Pfad = "/stimme";

    public static IEndpointRouteBuilder MapStimmen(this IEndpointRouteBuilder app)
    {
        app.MapPost(Pfad + "/{urne:guid}", async (Guid urne, Stimme stimme, StimmabgabeDienst dienst, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            try
            {
                await dienst.EinwerfenAsync(urne, stimme.Nummer ?? [], stimme.Unterschrift ?? [], stimme.Optionen ?? [], kontext.RequestAborted);
                return Results.NoContent();
            }
            catch (FachlicherFehler f)
            {
                return Results.Json(new { code = f.Grundcode, text = f.Message }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        }).AllowAnonymous().DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(16_384));
        return app;
    }
}
