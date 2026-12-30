using CorePerfect.Oberflaeche.Botschutz;
using CorePerfect.Oberflaeche.Ressourcen;
using VereinPerfekt.Application.Formulare;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Nimmt Antworten auf öffentliche Formulare an (FA-408): Bot-Schutz und Honigtopf wie bei der Mangelmeldung, Grenze je Adresse in <c>Abrufgrenzen</c>.</summary>
public static class Formularschnittstelle
{
    /// <summary>Öffentliche Seite; die Verwaltung liegt unter <c>/formulare</c>.</summary>
    public const string Pfad = "/formular";

    private const int HoechstensBytes = 100_000;

    public static IEndpointRouteBuilder MapFormulare(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost(Pfad + "/{code}/senden", async (string code, FormularDienst dienst, Rechenaufgaben aufgaben, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            var antwort = await AnnehmenAsync(code, dienst, aufgaben, kontext);
            return Results.Json(antwort, statusCode: antwort.Ok ? StatusCodes.Status200OK : StatusCodes.Status422UnprocessableEntity);
        }).AllowAnonymous().DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(HoechstensBytes));
        return app;
    }

    private static async Task<Meldeantwort> AnnehmenAsync(string code, FormularDienst dienst, Rechenaufgaben aufgaben, HttpContext kontext)
    {
        if (kontext.Request.Headers["Sec-Fetch-Site"].ToString() is not ("" or "same-origin" or "none"))
        {
            return new(false, "Diese Antwort kam von einer fremden Website.");
        }

        IFormCollection f;
        try
        {
            f = await kontext.Request.ReadFormAsync(kontext.RequestAborted);
        }
        catch (Exception e) when (e is BadHttpRequestException or InvalidDataException or InvalidOperationException)
        {
            return new(false, "Die Antwort ist zu groß oder unvollständig angekommen.");
        }

        if (!string.IsNullOrEmpty(f["website"]))
        {
            return new(true, "Danke!");   // Honigtopf: Menschen sehen das Feld nicht, Automaten sollen nichts lernen
        }

        var aufgabe = f["aufgabe"].ToString();
        if (aufgaben.Pruefen(aufgabe, f["loesung"]) is { } grund)
        {
            return new(false, grund.Text, grund.Code == "ZU_SCHNELL" ? null : aufgaben.Stellen());
        }

        try
        {
            var angaben = f.Where(x => x.Key.StartsWith("f-", StringComparison.Ordinal) && Guid.TryParseExact(x.Key[2..], "N", out _))
                .ToDictionary(x => Guid.ParseExact(x.Key[2..], "N"), x => string.Join('\n', x.Value.OfType<string>()));
            return new(true, await dienst.OeffentlichAntwortenAsync(code, angaben, kontext.RequestAborted), aufgaben.Stellen());
        }
        catch (FachlicherFehler e)
        {
            aufgaben.Freigeben(aufgabe);
            return new(false, e.Message);
        }
    }
}
