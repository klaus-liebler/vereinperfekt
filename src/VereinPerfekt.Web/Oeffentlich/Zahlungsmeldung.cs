using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Infrastructure.Zahlung;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>
/// Meldungen von Mollie (FA-313). Sie sind nicht unterschrieben und deshalb nur ein Anlass, selbst beim Anbieter nachzusehen. Die Antwort ist immer 200
/// und verrät nicht, ob es die Nummer gibt; was dabei schiefgeht, holt der regelmäßige Abgleich nach.
/// </summary>
public static partial class Zahlungsmeldung
{
    public static IEndpointRouteBuilder MapZahlungsmeldung(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost(MollieAnbieter.Meldepfad, async (HttpContext kontext, OnlinezahlungsDienst dienst, IEnumerable<IZahlungsanbieter> anbieter, ILogger<MollieAnbieter> log) =>
        {
            if (kontext.Request.HasFormContentType && kontext.Request.ContentLength is > 0 and < 1000 && anbieter.OfType<MollieAnbieter>().FirstOrDefault() is { } mollie)
            {
                var nummer = (await kontext.Request.ReadFormAsync(kontext.RequestAborted))["id"].ToString();
                if (MollieAnbieter.IstNummer(nummer))
                {
                    try
                    {
                        await dienst.MeldungAsync(mollie.Name, nummer, kontext.RequestAborted);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        Fehler(log, e);
                    }
                }
            }

            return Results.Ok();
        }).AllowAnonymous().DisableAntiforgery();
        return app;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Meldung von Mollie nicht verarbeitet; der Abgleich holt es nach")]
    private static partial void Fehler(ILogger log, Exception e);
}
