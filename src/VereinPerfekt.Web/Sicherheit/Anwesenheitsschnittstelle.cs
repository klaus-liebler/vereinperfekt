using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Anwesenheit ohne Netz (UC-703, FA-729): Liste mitnehmen und später nachtragen, Gegenstück zu <c>wwwroot/anwesenheit.js</c>. Rechte prüft <see cref="AnwesenheitDienst"/>.</summary>
public static class Anwesenheitsschnittstelle
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private const int HoechstensZeichen = 100_000;

    public static IEndpointRouteBuilder MapAnwesenheit(this IEndpointRouteBuilder app)
    {
        app.MapPost("/regeltermin/termin/{schluessel}/mitnehmen", (string schluessel, AnwesenheitDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Anwesenheitsliste für ohne Netz", async () =>
                Results.File(JsonSerializer.SerializeToUtf8Bytes(await dienst.MitnehmenAsync(Lesen(schluessel), kontext.RequestAborted), Json), "application/json"))).RequireAuthorization();

        app.MapPost("/regeltermin/termin/{schluessel}/nachtragen", async (string schluessel, AnwesenheitDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            await TeilhabeDateien.AntwortenAsync(schutz, kontext, null, async () =>
            {
                var formular = await kontext.Request.ReadFormAsync(kontext.RequestAborted);
                try
                {
                    var schritte = await dienst.NachtragenAsync(Lesen(schluessel), Eintraege(formular["eintraege"].ToString()), formular["trotzdem"] == "true", kontext.RequestAborted);
                    return Results.Json(new { text = schritte.Meldung });
                }
                catch (FachlicherFehler f) when (f.Grundcode == AnwesenheitDienst.InzwischenEingetragen)
                {
                    return Results.Json(new { text = f.Message }, statusCode: StatusCodes.Status409Conflict);
                }
            })).RequireAuthorization();
        return app;
    }

    private static Terminschluessel Lesen(string text) => Terminschluessel.Lesen(text) ?? throw new FachlicherFehler("TERMIN_UNBEKANNT", "Diesen Termin gibt es nicht.");

    private static List<Nachtrag> Eintraege(string text)
    {
        try
        {
            return text.Length <= HoechstensZeichen && JsonSerializer.Deserialize<List<Nachtrag>>(text, Json) is { Count: > 0 } liste && !liste.Contains(null!) ? liste : throw new JsonException();
        }
        catch (JsonException)
        {
            throw new FachlicherFehler("EINGABE_UNGUELTIG", "Die gespeicherte Eingabe ist nicht lesbar. Bitte die Anwesenheit am Termin neu eintragen.");
        }
    }
}
