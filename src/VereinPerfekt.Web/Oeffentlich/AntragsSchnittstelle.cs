using System.Globalization;
using System.Net;
using VereinPerfekt.Application.Antraege;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using CorePerfect.Oberflaeche.Botschutz;

namespace VereinPerfekt.Web.Oeffentlich;

/// <summary>Was die Web-Komponente vom Server bekommt.</summary>
public sealed record FormularAntwort(string Verein, IReadOnlyList<AbteilungWahl> Abteilungen, string Fassung, int Volljaehrig, string Aufgabe, int Nullbits,
    string? Datenschutz, string? Satzung, string ZumSchnuppern);

/// <summary>Was die Web-Komponente schickt (alles Text, damit Fehler fachlich gemeldet werden statt als 400).</summary>
public sealed record AntragDaten(
    string? Vorname, string? Nachname, string? Geburtsdatum, string? Geschlecht, string? Mail, string? Telefon, string? Strasse, string? Postleitzahl,
    string? Ort, IReadOnlyList<string>? Abteilungen, bool Datenschutz, bool Satzung, bool Fotos, bool Veroeffentlichung, string? ErziehungsberechtigtName,
    string? ErziehungsberechtigtMail, bool ErziehungsberechtigteZustimmung, string? Unterstuetzung, bool Probetraining,
    string? Aufgabe, string? Loesung, string? Quelle, string? Website);

public sealed record AntragAntwort(bool Ok, string Text, string? Code = null);

/// <summary>
/// Öffentliche Schnittstelle des Mitgliedsantrags (FA-211) unter <c>/api/v1/oeffentlich</c> sowie die iframe-Seite <c>/einbetten/mitgliedsantrag</c>.
/// CORS und Einbettung im Rahmen nur für Websites, die die Geschäftsführung unter „Einbettung“ eingetragen hat.
/// </summary>
public static class AntragsSchnittstelle
{
    public const string Pfad = "/api/v1/oeffentlich";

    public const string EinbettenPfad = "/einbetten";

    private const string Freigabe = "vereinperfekt.einbettung";

    public static readonly string[] Quellen = ["direkt", "komponente", "iframe", "typo3", "wordpress"];

    /// <summary>
    /// Vor der Ausgabe: Ist der Aufrufer (Origin bzw. einbettende Seite) eingetragen? Ergebnis in <c>HttpContext.Items</c>, damit
    /// <see cref="Ergaenzen"/> die Header setzen kann; CORS-Vorabanfragen (OPTIONS) beantwortet die Middleware selbst.
    /// </summary>
    public static IApplicationBuilder UseAntragsFreigabe(this IApplicationBuilder app) => app.Use(async (kontext, weiter) =>
    {
        var pfad = kontext.Request.Path;
        if (pfad.StartsWithSegments(Pfad))
        {
            var origin = kontext.Request.Headers.Origin.ToString();
            if (!string.IsNullOrEmpty(origin) && !GleicherUrsprung(kontext, origin))
            {
                var dienst = kontext.RequestServices.GetRequiredService<AntragDienst>();
                if (await dienst.ErlaubteHerkunftAsync(origin, kontext.RequestAborted))
                {
                    kontext.Items[Freigabe] = Antragsregeln.Origin(origin);
                }
                else if (HttpMethods.IsPost(kontext.Request.Method) || HttpMethods.IsOptions(kontext.Request.Method))
                {
                    kontext.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await kontext.Response.WriteAsJsonAsync(new AntragAntwort(false,
                        "Diese Website ist für das Formular nicht freigeschaltet. Bitte die Geschäftsführung, sie unter „Einbettung“ einzutragen.", "HERKUNFT"));
                    return;
                }
            }

            if (HttpMethods.IsOptions(kontext.Request.Method))
            {
                kontext.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }
        }
        else if (pfad.StartsWithSegments(EinbettenPfad + "/mitgliedsantrag") || ((pfad.StartsWithSegments(Einlassschnittstelle.Kartenpfad) || pfad == Shopdateien.Pfad || pfad == Sicherheit.Sponsoringdateien.Websitepfad || pfad.StartsWithSegments(Sicherheit.Sponsoringdateien.Spendenpfad) || pfad.StartsWithSegments(Formularschnittstelle.Pfad)) && kontext.Request.Query.ContainsKey("rahmen")))
        {
            var dienst = kontext.RequestServices.GetRequiredService<AntragDienst>();
            kontext.Items[Freigabe] = string.Join(' ', (await dienst.SeitenAsync(kontext.RequestAborted)).Select(s => s.Adresse));
        }

        await weiter();
    });

    /// <summary>Für <c>WebschutzOptionen.Ergaenzen</c>: CORS für eingetragene Origins, Rahmen nur in eingetragenen Websites, Kamera nur am Einlass und bei den Startunterlagen.</summary>
    public static void Ergaenzen(HttpContext kontext, IHeaderDictionary h)
    {
        if (kontext.Request.Path.StartsWithSegments(Einlassschnittstelle.Einlasspfad) || kontext.Request.Path.StartsWithSegments("/startunterlagen"))
        {
            h["Permissions-Policy"] = h["Permissions-Policy"].ToString().Replace("camera=()", "camera=(self)", StringComparison.Ordinal);   // QR-Codes lesen
        }

        if (kontext.Items[Freigabe] is not string freigabe)
        {
            return;
        }

        if (kontext.Request.Path.StartsWithSegments(Pfad))
        {
            h.AccessControlAllowOrigin = freigabe;
            h.AccessControlAllowMethods = "GET, POST";
            h.AccessControlAllowHeaders = "Content-Type";
            h.AccessControlMaxAge = "600";
            h.Vary = "Origin";
        }
        else
        {
            h.Remove("X-Frame-Options");
            h.ContentSecurityPolicy = h.ContentSecurityPolicy.ToString()
                .Replace("frame-ancestors 'none'", $"frame-ancestors 'self' {freigabe}".TrimEnd(), StringComparison.Ordinal);
        }
    }

    public static IEndpointRouteBuilder MapAntragsSchnittstelle(this IEndpointRouteBuilder app)
    {
        var gruppe = app.MapGroup(Pfad).AllowAnonymous().DisableAntiforgery();
        gruppe.MapGet("/antrag", async (AntragDienst dienst, Rechenaufgaben aufgaben, IConfiguration konfiguration, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            var f = await dienst.FormularAsync(kontext.RequestAborted);
            return Results.Ok(new FormularAntwort(f.Verein, f.Abteilungen, f.Fassung, f.Volljaehrig, aufgaben.Stellen(), Rechenaufgabe.Nullbits,
                konfiguration["Verein:Datenschutzhinweis"], konfiguration["Verein:Satzung"], f.Termin.ZumSchnuppern));
        });
        // Nur das Alter, nie das Geburtsdatum: Adressen landen in Protokollen.
        gruppe.MapGet("/beitrag", async (int alter, Guid[]? abteilung, BeitragsDienst dienst, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            return await dienst.AuskunftAsync(alter, abteilung ?? [], kontext.RequestAborted) is { } a ? Results.Ok(a) : Results.NoContent();
        });
        gruppe.MapPost("/mitgliedsantrag", async (AntragDaten d, AntragDienst dienst, Rechenaufgaben aufgaben, HttpContext kontext) =>
        {
            const string Danke = "Danke! Ihr Antrag ist angekommen. Die Geschäftsführung meldet sich per E-Mail.";
            if (!string.IsNullOrEmpty(d.Website))
            {
                // Honigtopf: Menschen sehen das Feld nicht. Keine Fehlermeldung, damit Automaten nichts lernen.
                return Results.Ok(new AntragAntwort(true, Danke));
            }

            if (aufgaben.Pruefen(d.Aufgabe, d.Loesung) is { } grund)
            {
                return Results.UnprocessableEntity(new AntragAntwort(false, grund.Text, grund.Code));
            }

            try
            {
                var entwurf = Entwurf(d);
                var quelle = Quellen.Contains(d.Quelle?.Trim().ToLowerInvariant()) ? d.Quelle!.Trim().ToLowerInvariant() : "komponente";
                var herkunft = kontext.Request.Headers.Origin.ToString() is { Length: > 0 } o ? o : kontext.Request.Headers.Referer.ToString();
                var ergebnis = await dienst.EinreichenAsync(entwurf, quelle, herkunft, kontext.RequestAborted);
                return Results.Ok(new AntragAntwort(true, ergebnis.Folgeschritte.Meldung));
            }
            catch (FachlicherFehler f)
            {
                aufgaben.Freigeben(d.Aufgabe!);
                return Results.UnprocessableEntity(new AntragAntwort(false, f.Message, f.Grundcode));
            }
        });
        return app;
    }

    /// <summary>Minimale Seite für das iframe: nur die Web-Komponente, keine Blazor-Verbindung; meldet ihre Höhe an die einbettende Seite.</summary>
    public static IEndpointRouteBuilder MapEinbettungsSeiten(this IEndpointRouteBuilder app)
    {
        app.MapGet(EinbettenPfad + "/mitgliedsantrag", (string? abteilung, string? farbe, HttpContext kontext) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            var ordner = kontext.Request.PathBase.ToUriComponent() + EinbettenPfad;
            var html = $"""
                <!DOCTYPE html>
                <html lang="de">
                <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <title>Mitgliedsantrag</title>
                <link rel="stylesheet" href="{ordner}/rahmen.css" />
                <script src="{ordner}/verein.js" defer></script>
                <script src="{ordner}/rahmen.js" defer></script>
                </head>
                <body>
                <verein-mitgliedsantrag quelle="iframe"{Attribut("abteilung", abteilung)}{Attribut("farbe", Farbe(farbe))}></verein-mitgliedsantrag>
                </body>
                </html>
                """;
            return Results.Content(html, "text/html; charset=utf-8");
        }).AllowAnonymous();
        return app;
    }

    /// <summary>Nur Hex-Farben (#rgb, #rrggbb), damit über den Link nichts in die Seite gelangt.</summary>
    public static string? Farbe(string? farbe) =>
        farbe is { Length: 4 or 7 } && farbe[0] == '#' && farbe[1..].All(Uri.IsHexDigit) ? farbe : null;

    internal static AntragEntwurf Entwurf(AntragDaten d)
    {
        if (!DateOnly.TryParseExact(d.Geburtsdatum, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var geburt))
        {
            throw new FachlicherFehler("GEBURTSDATUM", "Bitte das Geburtsdatum angeben.");
        }

        var geschlecht = Enum.TryParse<Geschlecht>(d.Geschlecht, true, out var g) && Enum.IsDefined(g) ? g : Geschlecht.OhneAngabe;
        return new AntragEntwurf(d.Vorname ?? "", d.Nachname ?? "", geburt, geschlecht, d.Mail ?? "", d.Telefon, d.Strasse ?? "", d.Postleitzahl ?? "",
            d.Ort ?? "", d.Abteilungen ?? [], d.Datenschutz, d.Satzung, d.Fotos, d.Veroeffentlichung, d.ErziehungsberechtigtName, d.ErziehungsberechtigtMail,
            d.ErziehungsberechtigteZustimmung, Kurz(d.Unterstuetzung, 1000), d.Probetraining);
    }

    private static string? Kurz(string? s, int laenge) => s is null || s.Length <= laenge ? s : s[..laenge];

    private static string Attribut(string name, string? wert) =>
        string.IsNullOrWhiteSpace(wert) ? "" : $" {name}=\"{WebUtility.HtmlEncode(wert.Length > 80 ? wert[..80] : wert)}\"";

    private static bool GleicherUrsprung(HttpContext kontext, string origin) =>
        string.Equals(origin, $"{kontext.Request.Scheme}://{kontext.Request.Host}", StringComparison.OrdinalIgnoreCase);
}
