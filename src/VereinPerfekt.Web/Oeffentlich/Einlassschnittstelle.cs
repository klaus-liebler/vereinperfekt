using VereinPerfekt.Application.Karten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Web.Sicherheit;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Gescannte Karte vom Gerät am Einlass; <paramref name="Id"/> bleibt beim Nachsenden gleich.</summary>
public sealed record Einlassmeldung(Guid Id, string? Karte, double AlterSekunden);

/// <summary>
/// Daten der Einlass-Seite (UC-1505) ohne Anmeldung: Der Code im Link weist aus, Cookies gelten nicht. Fachliche Ablehnungen kommen mit 422. Dazu die
/// Karten als PDF für Gäste und Kasse.
/// </summary>
public static class Einlassschnittstelle
{
    public const string Einlasspfad = "/einlass";

    public const string Kartenpfad = "/karten";

    public static IEndpointRouteBuilder MapKarten(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var gruppe = app.MapGroup(Einlasspfad + "/{code}").AllowAnonymous().DisableAntiforgery();
        gruppe.MapGet("/stand", (string code, EinlassDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            var l = await dienst.ListeAsync(code, kontext.RequestAborted) ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Einlass-Link gilt nicht mehr. Bitte die Veranstaltungsleitung nach dem neuen fragen.");
            return Results.Json(new { l.Name, datum = l.Datum.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), beginn = l.Beginn.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), l.Karten });
        }));
        gruppe.MapPost("/karte", (string code, Einlassmeldung m, EinlassDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            var a = await dienst.EinlassenAsync(code, m.Karte, Sendung(m), kontext.RequestAborted);
            return Results.Json(new
            {
                ok = a.Ergebnis == Einlassergebnis.Eingelassen, ergebnis = a.Ergebnis.ToString(), text = Anzeige.Text(a.Ergebnis), a.Platz, a.Art,
                um = a.Um is { } um ? Vereinszeit.Lokal(um).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : null,
            });
        }));

        gruppe.MapPost("/zurueck", (string code, Einlassmeldung m, EinlassDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            await dienst.ZuruecknehmenAsync(code, Sendung(m), kontext.RequestAborted);
            return Results.Json(new { ok = true });
        }));

        app.MapGet(Kartenpfad + "/bestellung/{code}/pdf", async (string code, KartenkaufDienst dienst, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            try
            {
                return Results.File(await dienst.PdfAsync(code, kontext.RequestAborted), "application/pdf", "karten.pdf");
            }
            catch (FachlicherFehler)
            {
                return Results.LocalRedirect($"~{Kartenpfad}/bestellung/{Uri.EscapeDataString(code)}");
            }
        }).AllowAnonymous();
        app.MapGet("/vorverkauf/{code}/pdf/{verkauf:guid}", (string code, Guid verkauf, VorverkaufDienst dienst, HttpContext kontext) =>
            TeilhabeDateien.AlsPersonAsync(kontext, null, async () => Results.File(await dienst.PdfAsync(code, verkauf, kontext.RequestAborted), "application/pdf"))).AllowAnonymous();
        app.MapGet("/veranstaltungen/karten/{id:guid}/pdf/{bestellung:guid}", (Guid id, Guid bestellung, AbendkasseDienst dienst, HttpContext kontext) =>
            TeilhabeDateien.AlsPersonAsync(kontext, null, async () => Results.File(await dienst.PdfAsync(id, bestellung, kontext.RequestAborted), "application/pdf"))).RequireAuthorization();
        return app;
    }

    private static Geraetesendung Sendung(Einlassmeldung m) => new(m.Id, TimeSpan.FromSeconds(Math.Clamp(m.AlterSekunden, 0, TimeSpan.FromDays(30).TotalSeconds)));

    private static async Task<IResult> AntwortenAsync(HttpContext kontext, Func<Task<IResult>> aktion)
    {
        kontext.Response.Headers.CacheControl = "no-store";
        try
        {
            return await aktion();
        }
        catch (FachlicherFehler f)
        {
            return Results.Json(new { code = f.Grundcode, text = f.Message }, statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    }
}
