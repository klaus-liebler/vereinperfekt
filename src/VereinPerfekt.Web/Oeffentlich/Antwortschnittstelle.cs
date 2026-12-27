using System.Text;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>
/// Antwort auf eine Einladung ohne Anmeldung (UC-711): Formulare der Antwortseite, Schaltflächen in Mitteilungen und die Kalenderdatei. Der Code im Link weist aus; ein Fälschungsschutz
/// wäre zwecklos, denn wer den Code nicht kennt, kann nichts absenden. Ein Abruf (GET) ändert nie etwas (FA-714).
/// </summary>
public static class Antwortschnittstelle
{
    public const string Pfad = "/antwort";

    /// <summary>Kennzeichnet Aufrufe aus einer Mitteilung; sie bekommen einen Status statt einer Seite.</summary>
    public const string Mitteilungskopf = "X-Mitteilung";

    public static IEndpointRouteBuilder MapAntworten(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost(Pfad + "/{code}/{einladung:guid}/{wahl:regex(^(zusage|absage)$)}", async (string code, Guid einladung, string wahl, AntwortDienst dienst, HttpContext kontext) =>
        {
            var formular = kontext.Request.HasFormContentType ? await kontext.Request.ReadFormAsync(kontext.RequestAborted) : null;
            // „direkt“ steht im Formular, das sich selbst absendet; wer dort die Schaltfläche drückt, schickt zusätzlich „gedrueckt“
            var direkt = formular?.ContainsKey("direkt") == true && !formular.ContainsKey("gedrueckt");
            var kalender = formular?.ContainsKey("kalender") == true && wahl == "zusage";
            return await AntwortenAsync(kontext, code, async () =>
            {
                await dienst.AntwortenAsync(code, einladung, wahl == "zusage" ? Antwort.Zusage : Antwort.Absage, direkt, kontext.RequestAborted);
                return $"?w={wahl}&t={einladung:N}{(kalender ? "&k=1" : "")}";
            });
        }).AllowAnonymous().DisableAntiforgery();

        app.MapPost(Pfad + "/{code}/alle", (string code, AntwortDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, code, async () =>
        {
            await dienst.AllenZusagenAsync(code, kontext.RequestAborted);
            return "?w=alle";
        })).AllowAnonymous().DisableAntiforgery();

        app.MapPost(Pfad + "/{code}/{einladung:guid}/hinweis", async (string code, Guid einladung, AntwortDienst dienst, HttpContext kontext) =>
        {
            var formular = kontext.Request.HasFormContentType ? await kontext.Request.ReadFormAsync(kontext.RequestAborted) : null;
            return await AntwortenAsync(kontext, code, async () =>
            {
                await dienst.HinweisAsync(code, einladung, formular?["hinweis"].ToString(), kontext.RequestAborted);
                return $"?w=hinweis&t={einladung:N}";
            });
        }).AllowAnonymous().DisableAntiforgery();

        app.MapGet(Pfad + "/{code}/{einladung:guid}/termin.ics", async (string code, Guid einladung, AntwortDienst dienst, HttpContext kontext) =>
        {
            try
            {
                return Results.File(Encoding.UTF8.GetBytes(await dienst.KalenderAsync(code, einladung, kontext.RequestAborted)), "text/calendar; charset=utf-8", "termin.ics");
            }
            catch (FachlicherFehler)
            {
                return Results.LocalRedirect($"~{Pfad}/{Uri.EscapeDataString(code)}");   // dort steht, warum es nicht geht
            }
        }).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> AntwortenAsync(HttpContext kontext, string code, Func<Task<string>> aktion)
    {
        var mitteilung = kontext.Request.Headers.ContainsKey(Mitteilungskopf);
        try
        {
            var danach = await aktion();
            return mitteilung ? Results.Text("eingetragen") : Results.LocalRedirect($"~{Pfad}/{Uri.EscapeDataString(code)}{danach}");
        }
        catch (FachlicherFehler f)
        {
            return mitteilung ? Results.Text(f.Message, statusCode: StatusCodes.Status409Conflict) : Results.LocalRedirect($"~{Pfad}/{Uri.EscapeDataString(code)}?w=fehler");
        }
    }
}
