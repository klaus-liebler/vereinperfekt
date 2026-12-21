using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Eine Meldung vom Gerät am Feld; <paramref name="Id"/> bleibt beim Nachsenden gleich.</summary>
public sealed record Feldmeldung(Guid Id, Guid SpielId, int Heim, int Gast, bool Endstand, double AlterSekunden);

/// <summary>Anpfiff, Unterbrechung oder Fortsetzung vom Gerät am Feld (FA-816).</summary>
public sealed record Feldablauf(Guid Id, Guid SpielId, string Art, double AlterSekunden);

/// <summary>
/// Daten der Feld-Seite (FA-804), ohne Anmeldung: Der Code im Link weist aus. Kein Fälschungsschutz nötig, weil keine Cookies gelten.
/// Fachliche Ablehnungen kommen mit 422 und <c>{ code, text }</c>; nur bei Netz- und Serverfehlern sendet das Gerät später noch einmal.
/// </summary>
public static class Feldschnittstelle
{
    public static IEndpointRouteBuilder MapFeld(this IEndpointRouteBuilder app)
    {
        var gruppe = app.MapGroup("/feld/{code}").AllowAnonymous().DisableAntiforgery();
        gruppe.MapGet("/stand", (string code, TurnierDienst dienst, TimeProvider zeit, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            var link = await dienst.GeraetAsync(code, Zugangslinkart.Feld, kontext.RequestAborted)
                       ?? throw new FachlicherFehler("LINK_UNGUELTIG", "Dieser Feld-Link gilt nicht (mehr). Bitte bei der Turnierleitung einen neuen holen.");
            var a = await dienst.AnsichtAsync(link.TurnierId.GetValueOrDefault(), kontext.RequestAborted);   // Feld-Links nennen immer ein Turnier
            return Results.Json(new
            {
                turnier = a.Name,
                feld = link.Feld,
                dauer = a.SpieldauerMinuten,
                spiele = a.Spiele.Where(s => s.Feld == link.Feld).Select(s => new
                {
                    s.Id, s.Nummer, beginn = Vereinszeit.Lokal(s.Beginn).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), s.Runde, s.HeimText, s.GastText,
                    s.Besetzt, s.Gespielt, s.ToreHeim, s.ToreGast, s.Korrigiert, s.LaufendHeim, s.LaufendGast, brauchtSieger = s.Stufe == Spielstufe.Endrunde,
                    angepfiffen = s.Laeuft, uhrLaeuft = s.Laeuft && !s.Unterbrochen, spielzeit = s.Verlauf.Spielzeit(zeit.GetUtcNow()).TotalSeconds,
                    spaeter = s.Voraussichtlich is { } v ? Vereinszeit.Lokal(v).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : null,
                }),
            });
        }));
        gruppe.MapPost("/meldung", (string code, Feldmeldung m, TurnierDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            var sendung = Sendung(m.Id, m.AlterSekunden);
            if (m.Endstand)
            {
                return Results.Json(new { text = (await dienst.EintragenPerFeldAsync(code, m.SpielId, m.Heim, m.Gast, sendung, kontext.RequestAborted)).Meldung });
            }

            await dienst.ZwischenstandPerFeldAsync(code, m.SpielId, m.Heim, m.Gast, sendung, kontext.RequestAborted);
            return Results.Json(new { text = "" });
        }));
        gruppe.MapPost("/ablauf", (string code, Feldablauf m, TurnierDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
            Results.Json(new { text = (await dienst.AblaufPerFeldAsync(code, m.SpielId, Enum.TryParse<Ablaufart>(m.Art, out var art) ? art : throw new FachlicherFehler("ART_UNGUELTIG", "Diese Meldung ist unbekannt. Bitte die Seite neu laden."),
                Sendung(m.Id, m.AlterSekunden), kontext.RequestAborted)).Meldung })));
        return app;
    }

    private static Geraetesendung Sendung(Guid id, double alterSekunden) => new(id, TimeSpan.FromSeconds(Math.Clamp(alterSekunden, 0, TimeSpan.FromDays(30).TotalSeconds)));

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
