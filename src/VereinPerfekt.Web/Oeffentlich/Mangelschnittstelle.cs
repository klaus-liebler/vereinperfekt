using VereinPerfekt.Application.Instandhaltung;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Web.Sicherheit;
using CorePerfect.Oberflaeche.Ressourcen;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Mangel melden über den Code auf dem Etikett, auch ohne Anmeldung (UC-1607), und Fotos dazu nur für Zuständige und wer gemeldet hat.</summary>
public static class Mangelschnittstelle
{
    public const string Pfad = "/o";

    /// <summary>Adresse zum Melden, ohne führenden Schrägstrich.</summary>
    public static string Meldeadresse(string code) => $"o/{code}/mangel";

    public static IEndpointRouteBuilder MapMaengel(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapFormulare();
        app.MapMangelmeldung(Pfad + "/{code}/mangel", async (code, e, kontext) =>
        {
            try
            {
                var schritte = await kontext.RequestServices.GetRequiredService<InstandhaltungsDienst>()
                    .MeldenAsync(code, e.Text, e.Dringlichkeit, e.NichtBenutzen, e.Fotos, e.Kontakt, kontext.RequestAborted);
                return new(true, schritte.Meldung);
            }
            catch (FachlicherFehler f)
            {
                return new(false, f.Message);
            }
        });
        app.MapGet("/maengel/bild/{id:guid}", (Guid id, InstandhaltungsDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            if (await dienst.BildAsync(id, kontext.RequestAborted) is not { } bild)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers.CacheControl = "private, no-store";
            return Results.File(bild.Inhalt, bild.Format == Dateiformat.Png ? "image/png" : "image/jpeg");
        })).RequireAuthorization();
        return app;
    }
}
