using Microsoft.AspNetCore.Antiforgery;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>SEPA-Dateien (FA-302, UC-1903), Minijobliste (FA-1905), Bestandsmeldung (UC-1701), Belege (FA-303) und Briefe an Spender (FA-2102, FA-2104), Prüfbericht (FA-2206) und Datenauskunft (FA-220). Sie enthalten Bankverbindungen und Namen, deshalb nur per POST mit Fälschungsschutz.</summary>
public static class Finanzdateien
{
    public static IEndpointRouteBuilder MapFinanzen(this IEndpointRouteBuilder app)
    {
        app.MapPost("/personen/{id:guid}/auskunft", (Guid id, Application.Datenschutz.DatenschutzDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Datenauskunft nach Art. 15", async () =>
            {
                var (name, inhalt) = await dienst.PdfAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/finanzen/einzug/{id:guid}/datei", (Guid id, ZahlungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "SEPA-Lastschriftdatei", async () =>
            {
                var (name, inhalt) = await dienst.DateiAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/xml", name);
            })).RequireAuthorization();
        app.MapPost("/finanzen/verguetung/auszahlung/{id:guid}/datei", (Guid id, AbrechnungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "SEPA-Überweisungsdatei für Vergütung und Auslagen", async () =>
            {
                var (name, inhalt) = await dienst.DateiAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/xml", name);
            })).RequireAuthorization();
        app.MapPost("/finanzen/verguetung/minijobs/{monat:datetime}", (DateTime monat, AbrechnungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Minijob-Lohnliste", async () =>
                Results.File(await dienst.LohnlisteAsync(DateOnly.FromDateTime(monat), kontext.RequestAborted), "text/csv", $"minijobs-{monat:yyyy-MM}.csv"))).RequireAuthorization();
        app.MapPost("/mitglieder/verbaende/{id:guid}/{stichtag:datetime}/xml", (Guid id, DateTime stichtag, Application.Verbaende.VerbandsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Bestandsmeldung an den Verband", async () =>
            {
                var tag = DateOnly.FromDateTime(stichtag);
                var (name, inhalt) = await dienst.XmlAsync(id, tag, kontext.RequestAborted);
                return Results.File(inhalt, "application/xml", name);
            })).RequireAuthorization();
        app.MapPost("/finanzen/beleg/{id:guid}", (Guid id, BuchhaltungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Beleg", async () =>
            {
                var beleg = await dienst.BelegAsync(id, kontext.RequestAborted);
                return Results.File(beleg.Inhalt, Anzeige.Text(beleg.Format));
            })).RequireAuthorization();
        app.MapGet("/auswaerts/ausschreibung/{id:guid}", (Guid id, Application.Auswaerts.AusschreibungsDienst dienst, HttpContext kontext) => TeilhabeDateien.AlsPersonAsync(kontext, null, async () =>
        {
            var a = await dienst.OeffnenAsync(id, kontext.RequestAborted);
            return Results.File(a.Inhalt, Anzeige.Text(a.Format));
        })).RequireAuthorization();
        app.MapPost("/auslagen/beleg/{id:guid}", (Guid id, AuslagenDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Beleg einer Auslage", async () =>
            {
                var beleg = await dienst.BelegAsync(id, kontext.RequestAborted);
                return Results.File(beleg.Inhalt, Anzeige.Text(beleg.Format));
            })).RequireAuthorization();
        app.MapPost("/finanzen/zuwendung/{id:guid}", (Guid id, SpendenDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Zuwendungsbestätigung", async () =>
            {
                var (name, inhalt) = await dienst.DateiAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        app.MapPost("/finanzen/zuwendungen", (SpendenDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Zuwendungsbestätigungen (Sammeldruck)", async () =>
            {
                var ids = (await kontext.Request.ReadFormAsync(kontext.RequestAborted))["id"].Select(x => Guid.TryParse(x, out var id) ? id : Guid.Empty).ToHashSet();
                return Results.File(await dienst.SammeldateiAsync(ids, kontext.RequestAborted), "application/pdf", "zuwendungsbestaetigungen.pdf");
            })).RequireAuthorization();
        app.MapPost("/finanzen/spenden/sachbeleg/{id:guid}", (Guid id, SpendenDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Nachweis zu einer Sachspende", async () =>
            {
                var beleg = await dienst.SachbelegAsync(id, kontext.RequestAborted);
                return Results.File(beleg.Inhalt, Anzeige.Text(beleg.Format));
            })).RequireAuthorization();
        app.MapPost("/finanzen/spenden/sach/{id:guid}/dankbrief", (Guid id, SpendenDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Dankesbrief an Spender", async () =>
                Results.File(await dienst.SachdankbriefAsync(id, kontext.RequestAborted), "application/pdf", "dankesbrief.pdf"))).RequireAuthorization();
        app.MapPost("/finanzen/spenden/{id:guid}/dankbrief", (Guid id, SpendenDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Dankesbrief an Spender", async () =>
                Results.File(await dienst.DankbriefAsync(id, kontext.RequestAborted), "application/pdf", "dankesbrief.pdf"))).RequireAuthorization();
        app.MapPost("/finanzen/pruefung/{id:guid}/bericht", (Guid id, PruefungsDienst dienst, IAntiforgery schutz, HttpContext kontext) =>
            TeilhabeDateien.AntwortenAsync(schutz, kontext, "Prüfbericht der Kassenprüfung", async () =>
            {
                var (name, inhalt) = await dienst.BerichtAsync(id, kontext.RequestAborted);
                return Results.File(inhalt, "application/pdf", name);
            })).RequireAuthorization();
        return app;
    }
}
