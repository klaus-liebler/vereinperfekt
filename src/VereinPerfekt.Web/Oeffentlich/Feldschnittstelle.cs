using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Eine Meldung vom Gerät am Feld; <paramref name="Id"/> bleibt beim Nachsenden gleich.</summary>
public sealed record Feldmeldung(Guid Id, Guid SpielId, int Heim, int Gast, bool Endstand, double AlterSekunden);

/// <summary>
/// Daten der Feld-Seite (FA-804), ohne Anmeldung: Der Code im Link weist aus. Kein Fälschungsschutz nötig, weil keine Cookies gelten.
/// Fachliche Ablehnungen kommen mit 422 und <c>{ code, text }</c>; nur bei Netz- und Serverfehlern sendet das Gerät später noch einmal.
/// </summary>
public static class Feldschnittstelle
{
    public static IEndpointRouteBuilder MapFeld(this IEndpointRouteBuilder app)
    {
        var gruppe = app.MapGroup("/feld/{code}").AllowAnonymous().DisableAntiforgery();
        gruppe.MapGet("/stand", (string code, TurnierDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            var link = await dienst.GeraetAsync(code, Zugangslinkart.Feld, kontext.RequestAborted)
                       ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Feld-Link gilt nicht (mehr). Bitte bei der Turnierleitung einen neuen holen.");
            var a = await dienst.AnsichtAsync(link.TurnierId.GetValueOrDefault(), kontext.RequestAborted);   // Feld-Links nennen immer ein Turnier
            return Results.Json(new
            {
                turnier = a.Name,
                feld = link.Feld,
                spiele = a.Spiele.Where(s => s.Feld == link.Feld).Select(s => new
                {
                    s.Id, s.Nummer, beginn = Vereinszeit.Lokal(s.Beginn).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), s.Runde, s.HeimText, s.GastText,
                    s.Besetzt, s.Gespielt, s.ToreHeim, s.ToreGast, s.Korrigiert, s.LaufendHeim, s.LaufendGast, brauchtSieger = s.Stufe == Spielstufe.Endrunde,
                }),
            });
        }));
        gruppe.MapPost("/meldung", (string code, Feldmeldung m, TurnierDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            var sendung = new Geraetesendung(m.Id, TimeSpan.FromSeconds(Math.Clamp(m.AlterSekunden, 0, TimeSpan.FromDays(30).TotalSeconds)));
            if (m.Endstand)
            {
                return Results.Json(new { text = (await dienst.EintragenPerFeldAsync(code, m.SpielId, m.Heim, m.Gast, sendung, kontext.RequestAborted)).Meldung });
            }

            await dienst.ZwischenstandPerFeldAsync(code, m.SpielId, m.Heim, m.Gast, sendung, kontext.RequestAborted);
            return Results.Json(new { text = "" });
        }));
        return app;
    }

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
