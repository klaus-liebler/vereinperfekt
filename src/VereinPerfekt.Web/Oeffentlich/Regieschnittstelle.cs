using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Regie;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Regie;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>
/// Medienpult (Modul 26) ohne Anmeldung: Der Code im Link weist aus, Cookies gelten nicht. Die Seite kommt fertig gebaut aus <c>web/</c>; ein Meldekanal sagt,
/// wann sich etwas getan hat, dann holt das Pult den Stand.
/// </summary>
public static class Regieschnittstelle
{
    public const string Pfad = "/regie";

    private static readonly TimeSpan Puls = TimeSpan.FromSeconds(20);

    public sealed record Durchsageauftrag(string? Text);

    public sealed record Einsatz(Guid KlangId);

    public static IEndpointRouteBuilder MapRegie(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var gruppe = app.MapGroup(Pfad + "/{code}").AllowAnonymous().DisableAntiforgery();
        gruppe.MapGet("", (IWebHostEnvironment umgebung, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-cache";
            return Results.Stream(umgebung.WebRootFileProvider.GetFileInfo("regie/index.html").CreateReadStream(), "text/html; charset=utf-8");
        });
        gruppe.MapGet("/stand", (string code, RegieDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () => Results.Json(Stand(await dienst.PultAsync(code, kontext.RequestAborted)))));
        gruppe.MapGet("/klang/{id:guid}", (string code, Guid id, RegieDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            var (format, inhalt, pfad) = await dienst.DateiAsync(code, id, kontext.RequestAborted);
            kontext.Response.Headers.CacheControl = "private, max-age=604800, immutable";   // eine Datei ändert sich nie, die Regie läuft auch bei schlechtem Netz
            return pfad is null ? Results.Bytes(inhalt!, Anzeige.Text(format)) : Results.File(pfad, Anzeige.Text(format), enableRangeProcessing: true);
        }));
        gruppe.MapPost("/durchsage", (string code, Durchsageauftrag d, RegieDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            await dienst.DurchsagenAsync(code, d.Text, kontext.RequestAborted);
            return Results.NoContent();
        }));
        gruppe.MapPost("/einsatz", (string code, Einsatz e, RegieDienst dienst, HttpContext kontext) => AntwortenAsync(kontext, async () =>
        {
            await dienst.GespieltAsync(code, e.KlangId, kontext.RequestAborted);
            return Results.NoContent();
        }));
        gruppe.MapGet("/meldungen", async (string code, IServiceScopeFactory bereiche, Turnierereignisse ereignisse, IHostApplicationLifetime laufzeit, HttpContext kontext) =>
        {
            Guid? turnier;
            await using (var bereich = bereiche.CreateAsyncScope())   // die Datenbankverbindung nicht stundenlang halten
            {
                turnier = await bereich.ServiceProvider.GetRequiredService<RegieDienst>().TurnierAsync(code, kontext.RequestAborted);
            }

            if (turnier is not { } id)
            {
                return Results.NotFound();
            }

            kontext.Response.Headers["X-Accel-Buffering"] = "no";
            return TypedResults.ServerSentEvents(MeldungenAsync(ereignisse, id, kontext.RequestAborted, laufzeit.ApplicationStopping));
        });
        return app;
    }

    /// <summary>„neu“ nach jeder Änderung am Turnier, dazwischen „puls“. Mehrere Änderungen auf einmal ergeben eine Meldung.</summary>
    private static async IAsyncEnumerable<SseItem<string>> MeldungenAsync(Turnierereignisse ereignisse, Guid turnier, CancellationToken getrennt, [EnumeratorCancellation] CancellationToken ende = default)
    {
        using var schluss = CancellationTokenSource.CreateLinkedTokenSource(getrennt, ende);
        var kanal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        void Geaendert(Guid id)
        {
            if (id == turnier)
            {
                kanal.Writer.TryWrite(true);
            }
        }

        ereignisse.Geaendert += Geaendert;
        try
        {
            yield return new("", "neu");
            while (!schluss.IsCancellationRequested)
            {
                bool neu;
                try
                {
                    using var warten = CancellationTokenSource.CreateLinkedTokenSource(schluss.Token);
                    warten.CancelAfter(Puls);
                    neu = await kanal.Reader.ReadAsync(warten.Token);
                }
                catch (OperationCanceledException)
                {
                    neu = false;
                }

                if (!schluss.IsCancellationRequested)
                {
                    yield return new("", neu ? "neu" : "puls");
                }
            }
        }
        finally
        {
            ereignisse.Geaendert -= Geaendert;
        }
    }

    private static object Stand(Pultstand s) => new
    {
        s.Name, s.Musikhinweis,
        jetzt = s.Jetzt.ToUnixTimeMilliseconds(),
        einstellung = new
        {
            s.Einstellung.AbsenkungDb, blende = s.Einstellung.BlendeMillisekunden, hoechst = s.Einstellung.HoechstlautstaerkeProzent, ausloesung = s.Einstellung.Ausloesung.ToString(),
            ruheVon = s.RuheVon?.ToUnixTimeMilliseconds(), ruheBis = s.RuheBis?.ToUnixTimeMilliseconds(),
        },
        klaenge = s.Klaenge.Select(k => new { k.Id, name = k.Bezeichnung, art = k.Art.ToString(), k.Urheber, strom = k.Serverdatei, lizenz = Anzeige.Text(k.Lizenz) + (k.Quelle is null ? "" : $" · {k.Quelle}") }),
        jingles = s.Jingles.Select(j => new { ereignis = j.Ereignis.ToString(), mannschaft = j.MannschaftId, klang = j.KlangId, muster = j.Muster?.ToString() }),
        ereignisse = s.Ereignisse.Select(e => new
        {
            e.Ereignis.Id, art = e.Ereignis.Art.ToString(), e.Feld, e.Heim, e.Gast, stand = $"{e.Ereignis.ToreHeim}:{e.Ereignis.ToreGast}", e.Mannschaft, mannschaftId = e.MannschaftId, ruf = e.Schlachtruf,
        }),
        ansagen = s.Naechste.Where(n => n.Besetzt).Select(n => $"{(n.Laeuft ? "Jetzt" : "Nächstes Spiel")} auf Feld {n.Feld}: {n.HeimText} gegen {n.GastText}.")
            .Concat(s.Hinweise.Select(h => $"{h.Titel}{(char.IsPunctuation(h.Titel[^1]) ? "" : ":")} {h.Text}{(h.Ort is { } ort ? $" ({ort})" : "")}")),
    };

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
