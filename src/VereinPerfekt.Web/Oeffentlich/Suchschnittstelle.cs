using Microsoft.AspNetCore.Mvc;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Suche;
using VereinPerfekt.Web.Sicherheit;
using CorePerfect.Oberflaeche.Suche;

namespace VereinPerfekt.Web.Oeffentlich;

/// <param name="Art">Nur diese Art („mehr Treffer“).</param>
public sealed record Suchanfrage(string? Text, Suchart? Art = null);

/// <summary>
/// Treffer der Alles-Suche für das Feld im Kopf (<c>wwwroot/suche.js</c>). Als POST, damit gesuchte Namen nicht in Adressen und Protokollen landen;
/// geändert wird nichts. Eigene Anfrage mit eigener Datenbankverbindung, weil das Feld neben jeder Seite steht.
/// </summary>
public static class Suchschnittstelle
{
    private const int Ansichten = 4;

    /// <summary>Diese Ansicht heißt, wie der Verein seine regelmäßigen Termine nennt (FA-235).</summary>
    private const string Regeltermine = "regeltermin";

    public static IEndpointRouteBuilder MapSuche(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost("/suche/treffer", ([FromBody] Suchanfrage anfrage, Allessuche suche, BefehlsSuche befehle, Terminbezeichnung bezeichnung, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (kontext.User.Identity?.IsAuthenticated != true)
            {
                return Results.Json(new { text = "Bitte neu anmelden." }, statusCode: StatusCodes.Status401Unauthorized);   // mit Inhalt, sonst käme die Fehlerseite
            }

            var text = anfrage.Text?.Trim() ?? string.Empty;
            if (text.Length > Allessuche.Hoechstlaenge)
            {
                return Results.Json(Array.Empty<object>());
            }

            var daten = (await suche.SuchenAsync(text, anfrage.Art, kontext.RequestAborted)).Select(g => new
            {
                Art = (int?)g.Art,
                Name = Anzeige.Text(g.Art),
                g.Anzahl,
                Treffer = g.Treffer.Select(t => new { t.Titel, t.Zusatz, t.Ziel }).ToList(),
            });
            if (anfrage.Art is not null)
            {
                return Results.Json(daten);
            }

            var begriff = await bezeichnung.UebersichtAsync(Anspruch.Person(kontext.User), kontext.RequestAborted);
            var begriffe = await bezeichnung.AlleAsync(kontext.RequestAborted);
            var ansichten = (await befehle.SuchenAsync(text, kontext.User, Ansichten * 2, kontext.RequestAborted)).Where(b => b.Befehl.Ziel is not null).Take(Ansichten)
                .Select(b => new { Titel = b.Befehl.Ziel == Regeltermine ? begriff.Ueberschrift : b.Befehl.Titel, Zusatz = (string?)b.Befehl.Bereich, Ziel = b.Befehl.Ziel! }).ToList();
            // Die eigenen Wörter des Vereins und seiner Gruppen stehen nicht in den Stichwörtern des Registers
            if (text.Length >= 3 && ansichten.All(a => a.Ziel != Regeltermine) && begriffe.SelectMany(b => new[] { b.Einzahl, b.Mehrzahl }).Any(w => w.StartsWith(text, StringComparison.CurrentCultureIgnoreCase)))
            {
                ansichten.Insert(0, new { Titel = begriff.Ueberschrift, Zusatz = (string?)"Termine und Ressourcen", Ziel = Regeltermine });
            }

            return Results.Json(ansichten.Count == 0 ? daten : daten.Prepend(new { Art = (int?)null, Name = "Seiten", Anzahl = ansichten.Count, Treffer = ansichten! }));
        })).AllowAnonymous().DisableAntiforgery();
        return app;
    }
}
