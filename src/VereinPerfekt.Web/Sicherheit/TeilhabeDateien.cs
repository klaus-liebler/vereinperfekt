using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Mvc;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>
/// Notfallpläne und das Offline-Paket für die Übungsleitung (FA-602). Nur per POST mit Fälschungsschutz, weil jeder Abruf im Protokoll der
/// Familie steht; Rechte prüft <see cref="TeilhabeDienst"/>.
/// </summary>
public static class TeilhabeDateien
{
    public static IEndpointRouteBuilder MapTeilhabe(this IEndpointRouteBuilder app)
    {
        app.MapPost("/teilhabe/plan/{id:guid}", (Guid id, TeilhabeDienst dienst, IAntiforgery schutz, HttpContext kontext) => AntwortenAsync(schutz, kontext, "Notfallplan aus dem Teilhabeprofil", async () =>
        {
            var plan = await dienst.PlanOeffnenAsync(id, kontext.RequestAborted);
            return Results.File(plan.Inhalt, Anzeige.Text(plan.Format));
        })).RequireAuthorization();

        app.MapPost("/teilhabe/gruppe/{id:guid}/offline", (Guid id, [FromForm] int stunden, TeilhabeDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            AntwortenAsync(schutz, kontext, "Teilhabehinweise der Gruppe für ohne Netz", async () =>
            {
                var paket = await dienst.OfflineAsync(id, stunden, kontext.RequestAborted);
                return Results.Json(new
                {
                    paket.FuerPersonId,
                    paket.Gruppe,
                    paket.Bis,
                    Personen = paket.Personen.Select(p => new
                    {
                        p.Auskunft.Hinweise.Name,
                        Angaben = p.Auskunft.Hinweise.Angaben.Select(a => new { Art = Anzeige.Text(a.Art), a.Text }),
                        Kontakte = p.Auskunft.Kontakte.Select(k => new { k.Name, k.Bezug, k.Nummern, k.OhneNummer, Sperren = k.Sperren.Select(s => Anzeige.Text(s)) }),
                        Plaene = p.Plaene.Select(d => new { d.Bezeichnung, Typ = Anzeige.Text(d.Format), d.Inhalt }),
                    }),
                });
            })).RequireAuthorization();
        return app.MapAnwesenheit();
    }

    /// <summary>
    /// Datei nur mit gültigem Fälschungsschutz und Anmeldung, nie im Zwischenspeicher; auch für <see cref="Finanzdateien"/>. Jeder Aufruf entscheidet
    /// mit <paramref name="personendaten"/>: Name der Ausgabe fürs Protokoll (FA-225) oder <c>null</c>, wenn die Datei keine Personendaten enthält.
    /// </summary>
    internal static async Task<IResult> AntwortenAsync(IAntiforgery schutz, HttpContext kontext, string? personendaten, Func<Task<IResult>> aktion)
    {
        kontext.Response.Headers.CacheControl = "no-store";
        if (!await schutz.IsRequestValidAsync(kontext))
        {
            return Results.BadRequest(new { text = "Bitte die Seite neu laden." });
        }

        return await AlsPersonAsync(kontext, personendaten, aktion);
    }

    /// <summary>Wie <see cref="AntwortenAsync"/>, für reine Abrufe per Link ohne Fälschungsschutz.</summary>
    internal static async Task<IResult> AlsPersonAsync(HttpContext kontext, string? personendaten, Func<Task<IResult>> aktion)
    {
        kontext.Response.Headers.CacheControl = "no-store";
        // Wie bei den Seiten: den geprüften Anmeldezustand der Anfrage übergeben, sonst handelt der Dienst ohne Person (AnmeldeAusfuehrung).
        if (kontext.RequestServices.GetRequiredService<AuthenticationStateProvider>() is IHostEnvironmentAuthenticationStateProvider anmeldung)
        {
            anmeldung.SetAuthenticationState(Task.FromResult(new AuthenticationState(kontext.User)));
        }

        try
        {
            var ergebnis = await aktion();
            if (personendaten is not null && ergebnis is Microsoft.AspNetCore.Http.HttpResults.FileContentHttpResult datei)
            {
                await kontext.RequestServices.GetRequiredService<Application.Datenschutz.Ausgabeprotokoll>()
                    .FesthaltenAsync(personendaten, $"Datei {datei.FileDownloadName ?? "ohne Namen"} ({datei.FileContents.Length:N0} Bytes)", kontext.RequestAborted);
            }

            return ergebnis;
        }
        catch (FachlicherFehler f)
        {
            return Results.Json(new { text = f.Message }, statusCode: f.Grundcode == "KEIN_ZUGRIFF" ? StatusCodes.Status403Forbidden : StatusCodes.Status422UnprocessableEntity);
        }
    }
}
