using Microsoft.AspNetCore.DataProtection;
using Radzen;

using VereinPerfekt.Application.Kern;
using VereinPerfekt.Infrastructure;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Schutz;
using VereinPerfekt.Infrastructure.Startdaten;
using VereinPerfekt.Infrastructure.Zahlung;
using VereinPerfekt.Infrastructure.Zustellung;
using VereinPerfekt.Web;
using VereinPerfekt.Web.Sicherheit;
using VereinPerfekt.Web.Startdaten;
using VereinPerfekt.Web.Components;
using VereinPerfekt.Web.Oeffentlich;

using CorePerfect.Oberflaeche;
using CorePerfect.Oberflaeche.Post;
using CorePerfect.Sicherheit;
using CorePerfect.Mandanten;

namespace VereinPerfekt.Web;

/// <summary>
/// Die Anwendung für genau einen Verein: Dienste, Datenbank, Pipeline. Ohne Mandantenordner gibt es sie einmal, sonst je Mandant einmal mit eigenem
/// Dienstcontainer und eigener Konfiguration (NFA-02). Nichts hier und in den Diensten darf deshalb veränderlichen <c>static</c>-Zustand haben (WK-818).
/// </summary>
public static class Anwendung
{
    /// <summary>Was sich Mandanten teilen. Ein neuer Abschnitt der Konfiguration gilt zunächst nur je Mandant, bis er hier ausdrücklich steht.</summary>
    public static readonly Mandantenvorgaben Vorgaben = new()
    {
        Verbindung = "Verein",
        OeffentlicheAdresse = "Verein:OeffentlicheAdresse",
        // Mail:Umleitung gehört dazu, damit der Testmodus für alle gilt; Absender und Mail:Echtbetrieb entscheidet jeder Verein selbst
        Gemeinsam = ["AllowedHosts", "Proxy", "Sicherheit", "Mail:Smtp", "Mail:Umleitung", "Postausgang", "Medien:Kennung", "Medien:Demomusik", "Katalog", "Sprachen", "Instanz", "Datenbank", "Betrieb"],
        NurGemeinsam = ["Sprachen"],   // Texte.Aktuell gilt für den ganzen Prozess
        Ordner = new Dictionary<string, string> { ["Speicher:Schluessel"] = Schluesselordner, ["Speicher:Medien"] = "data/medien" },
        EigeneDateien = ["Feldschutz:Schluesseldatei", "Saml:Zertifikat"],
        Gesund = async (dienste, abbruch) =>
        {
            await using var bereich = dienste.CreateAsyncScope();
            return await bereich.ServiceProvider.GetRequiredService<PostgresDatenbank>().Database.CanConnectAsync(abbruch);
        },
    };

    private const string Schluesselordner = "data/schluessel";

    /// <summary>Fertig aufgebaut mit Datenbank und Pipeline, aber noch nicht gestartet.</summary>
    public static async Task<WebApplication> AufbauenAsync(WebApplicationBuilder builder)
    {
        var app = Bauen(builder);
        try
        {
            await DatenbankAsync(app);
            Pipeline(app);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>Nur die Dienste, ohne die Datenbank zu berühren: für Befehle wie <c>--datenbankstand</c>.</summary>
    public static WebApplication Bauen(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var kennung = builder.Configuration[Mandant.Kennungsschluessel];   // nur im Mandantenbetrieb
        builder.Services.AddRazorComponents(o => o.MaxFormMappingCollectionSize = 1000)   // Anwesenheit großer Ensembles
            .AddInteractiveServerComponents();
        builder.Services.AddRadzenComponents();
        builder.Services.AddBefehle(VereinPerfektBefehle.Registrieren);

        // Datenbank (PostgreSQL) und Fachdienste; gehandelt wird als angemeldete Person.
        builder.Services.AddVereinPerfekt(builder.Configuration);
        // Nur Entwicklung: „Entwicklung:Zeitpunkt“ stellt die Uhr für die Vorführung „Eine turbulente Woche“ (docs/praesentation).
        if (builder.Environment.IsDevelopment() && builder.Configuration.GetValue<DateTimeOffset?>("Entwicklung:Zeitpunkt") is { } zeitpunkt)
        {
            builder.Services.AddSingleton<TimeProvider>(new Vorfuehruhr(zeitpunkt));
            builder.Services.AddSingleton<Vorfuehrziele>();
        }

        builder.Services.AddScoped<IAusfuehrung, AnmeldeAusfuehrung>();
        builder.Services.AddSingleton<Terminbezeichnung>();   // wie der Verein seine regelmäßigen Termine nennt (FA-235)
        builder.Services.AddSingleton<VereinPerfekt.Web.Sicherheit.Einrichtungscode>();   // Ersteinrichtung einer leeren Datenbank (FA-228)
        // Postausgang: Versand im Hintergrund. Was keinen echten Adapter hat, stellt der Mock nur scheinbar zu (Demo-Schutz, Q-13).
        // Mails gehen erst mit Mail:Smtp:Host und Mail:Umleitung wirklich hinaus, ohne Umleitung nur in der Produktion mit Mail:Echtbetrieb.
        // Mitteilungen aufs Handy gehen erst mit Push:Art=WebPush wirklich hinaus.
        var schluesselOrdner = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Speicher:Schluessel"] ?? Schluesselordner);
        builder.Services.AddFeldschutz(builder.Configuration, schluesselOrdner);
        var nurScheinbar = new List<Zustellweg>();
        if (!builder.Services.AddMailversand(builder.Configuration, builder.Environment.IsProduction()))
        {
            nurScheinbar.Add(Zustellweg.Mail);
        }

        if (!builder.Services.AddWebPush(builder.Configuration, schluesselOrdner))
        {
            nurScheinbar.Add(Zustellweg.Push);
        }

        builder.Services.AddPostausgang<VereinPerfekt.Application.Kommunikation.Postausgang>(nurScheinbar);
        builder.Services.AddHostedService<VereinPerfekt.Infrastructure.Hintergrund.TaeglichesAufraeumen>();
        builder.Services.AddHostedService<VereinPerfekt.Infrastructure.Hintergrund.Zahlungsabgleich>();
        builder.Services.AddHostedService<VereinPerfekt.Infrastructure.Hintergrund.Erinnerungen>();
        builder.Services.AddHostedService<VereinPerfekt.Infrastructure.Hintergrund.Platzabgleich>();
        // Musik des Medienpults aus Musikliste und Serverordner (FA-2611)
        VereinPerfekt.Infrastructure.Medien.MusikErweiterungen.AddMusik(builder.Services, builder.Configuration, builder.Environment.ContentRootPath);
        // Online-Zahlung: Mollie, sobald ein Schlüssel konfiguriert ist (FA-316); der Testanbieter ohne Geld nur in der Entwicklung (FA-314).
        builder.Services.AddMollie(builder.Configuration, builder.Environment.IsProduction());
        if (builder.Environment.IsDevelopment())
        {
            builder.Services.AddSingleton<VereinPerfekt.Adapters.Mocks.MockZahlungsanbieter>();
            builder.Services.AddSingleton<VereinPerfekt.Application.Finanzen.IZahlungsanbieter>(s => s.GetRequiredService<VereinPerfekt.Adapters.Mocks.MockZahlungsanbieter>());
        }

        // Fremdergebnisse: Challonge, sobald ein Schlüssel konfiguriert ist (FA-1102); die Beispielquelle nur in der Entwicklung (FA-1101).
        if (!VereinPerfekt.Infrastructure.Ergebnisse.ChallongeRegistrierung.AddChallonge(builder.Services, builder.Configuration) && builder.Environment.IsDevelopment())
        {
            builder.Services.AddSingleton<VereinPerfekt.Application.Fremdergebnisse.IErgebnisquelle, VereinPerfekt.Adapters.Mocks.MockErgebnisquelle>();
        }

        // Katalog für Noten und Texte (FA-2714): die Nationalbibliothek nur mit Katalog:Dnb=true, sonst in der Entwicklung ein Beispielkatalog.
        if (!VereinPerfekt.Infrastructure.Repertoire.DnbRegistrierung.AddDnbKatalog(builder.Services, builder.Configuration) && builder.Environment.IsDevelopment())
        {
            builder.Services.AddSingleton<VereinPerfekt.Application.Repertoire.IWerkkatalog, VereinPerfekt.Adapters.Mocks.MockWerkkatalog>();
        }

        // Anmeldung: Baustein aus coreperfect (Passwort + TOTP, Passkey; SAML/OIDC je Instanz). Klick-Anmeldung nur in der Entwicklung.
        builder.Services.AddAnmeldeOberflaeche<VereinPerfekt.Web.Components.Layout.LeeresLayout, VereinPerfekt.Web.Components.Zugang.AnmeldeKopf>();
        builder.Services.AddAnmeldung<PostgresDatenbank, VereinPerfektBruecke>(builder.Configuration, schluesselOrdner, kennung is null ? "vereinperfekt" : $"vereinperfekt.{kennung}",
            builder.Configuration["Verein:OeffentlicheAdresse"] ?? "http://localhost:5310/");
        builder.Services.AddScoped<VereinPerfekt.Application.Identitaet.IZugangslinkgeber, Zugangslinkgeber>();   // Zugangslink per Mail (FA-228)
        CorePerfect.Oberflaeche.Sprache.SprachenErweiterungen.AddCorePerfectSprachen(builder.Services, builder.Configuration, typeof(App).Assembly);
        builder.Services.AddSingleton<CorePerfect.Oberflaeche.Components.Excelausgabe>(CorePerfect.Tabellen.Tabellenschreiber.Excel);   // Export der Datentabellen
        builder.Services.AddScoped<CorePerfect.Oberflaeche.Components.IAusgabeprotokoll, VereinPerfekt.Web.Sicherheit.Tabellenprotokoll>();   // jeder Export ins Protokoll (FA-225)
        builder.Services.AddAuthorization();
        builder.Services.AddCascadingAuthenticationState();
        // Webschutz aus coreperfect: Sicherheitsheader, CSP, Rate-Limit für öffentliche Pfade; eingebetteter Mitgliedsantrag nur für eingetragene Websites.
        builder.Services.AddWebschutz(builder.Configuration, o =>
        {
            Abrufgrenzen.Eintragen(o);
            o.OhneCache.Add(Shopdateien.Pfad + "/bestellung");
            o.OhneCache.Add(Shopdateien.Pfad + "/bestellungen");
            o.OhneCache.Add(Shopdateien.Pfad + "/ausgabe");
            o.OhneCache.Add(Einlassschnittstelle.Kartenpfad);
            o.OhneCache.Add(Einlassschnittstelle.Einlasspfad);
            o.OhneCache.Add("/veranstaltungen/karten");
            o.OhneCache.Add(Laufdateien.Pfad);
            o.OhneCache.Add("/veranstaltungen/laeufe");
            o.OhneCache.Add("/kalender");
            o.OhneCache.Add(Antwortschnittstelle.Pfad);
            o.OhneCache.Add("/mitteilungen");
            o.OhneCache.Add("/mitglieder");
            o.OhneCache.Add("/jahrestage");
            o.OhneCache.Add("/personen");
            o.OhneCache.Add("/finanzen");
            o.OhneCache.Add("/beitraege");
            o.OhneCache.Add("/nachrichten");
            o.OhneCache.Add("/teilhabe");
            o.OhneCache.Add("/regeltermin");
            o.OhneCache.Add("/verwaltung/ferien");
            o.OhneCache.Add("/raeume");
            o.OhneCache.Add("/maengel");
            o.Ergaenzen = VereinPerfekt.Web.Oeffentlich.AntragsSchnittstelle.Ergaenzen;
        });
        builder.Services.AddAbrufgrenzen(builder.Configuration);   // höhere Grenzen für Geräte und Zuschauende vor Ort
        CorePerfect.Oberflaeche.Botschutz.BotschutzErweiterungen.AddBotschutz(builder.Services);
        builder.Services.AddDataProtection().SetApplicationName(kennung is null ? "VereinPerfekt" : $"VereinPerfekt.{kennung}").PersistKeysToFileSystem(new DirectoryInfo(schluesselOrdner));
        return builder.Build();
    }

    /// <summary>Legt das Schema an oder prüft es, spielt gegebenenfalls Demodaten ein und öffnet die Ersteinrichtung. Betrifft nur die eigene Datenbank.</summary>
    public static async Task DatenbankAsync(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // Schema anlegen bzw. prüfen; bei neuer Datenbank Demodaten des erfundenen SC26 Greven einspielen (nur wenn eingeschaltet).
        using (var bereich = app.Services.CreateScope())
        {
            var db = bereich.ServiceProvider.GetRequiredService<PostgresDatenbank>();
            var neu = await DatenbankInitialisierung.InitialisierenAsync(db, app.Configuration.GetValue<bool>("Datenbank:BeiAbweichungNeuAnlegen"));
            if (neu && app.Configuration.GetValue<bool>("Demodaten:Anlegen"))
            {
                var tag = app.Services.GetRequiredService<TimeProvider>() is Vorfuehruhr ? Vereinswoche.Samstag : (DateOnly?)null;
                await Demodaten.EinspielenAsync(db, tag, feldschutz: bereich.ServiceProvider.GetRequiredService<VereinPerfekt.Application.Teilhabe.IFeldschutz>());
            }

            if (!await Schluesselprobe.PasstAsync(db, bereich.ServiceProvider.GetRequiredService<VereinPerfekt.Application.Teilhabe.IFeldschutz>()))
            {
                app.Logger.LogError("{Hinweis}", Schluesselprobe.Hinweis);
            }

            // Leere Datenbank ohne Demodaten: Ersteinrichtung mit Code aus diesem Protokoll (FA-228).
            var einrichtung = app.Services.GetRequiredService<Einrichtungscode>();
            einrichtung.Offen = await bereich.ServiceProvider.GetRequiredService<VereinPerfekt.Application.Verein.EinrichtungsDienst>().NoetigAsync();
            if (einrichtung.Offen)
            {
                Console.WriteLine($"{(app.Configuration[Mandant.Kennungsschluessel] is { } kennung ? $"[{kennung}] " : "")}Noch kein Verein eingerichtet. Unter …/einrichtung mit dem Einrichtungscode {einrichtung.Code} beginnen.");
            }
        }
    }

    private static void Pipeline(WebApplication app)
    {
        app.UseProxy(app.Configuration);
        // Betrieb unter einem Pfad (https://verein.example.org/vereinperfekt/): Links, Umleitungen und Cookies beziehen sich auf die Pfad-Basis.
        var pfadbasis = app.Configuration["PathBase"] is { Length: > 1 } basis ? basis : null;
        app.UsePathBase(pfadbasis);
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/fehler", createScopeForErrors: true);
            if (pfadbasis is null)
            {
                app.UseHsts();   // gilt für den ganzen Hostnamen: Teilt er sich mehrere Anwendungen, entscheidet darüber der Webserver
            }
        }

        app.UseAlteAdressen();
        app.UseRouting();   // ausdrücklich nach der Pfad-Basis, sonst sucht das Routing noch mit ihr
        app.Use(async (kontext, weiter) =>
        {
            // Leere Datenbank: Startseite und Anmeldung führen zur Einrichtung, sonst stünde man vor einer Anmeldung ohne Zugang.
            if (kontext.RequestServices.GetRequiredService<Einrichtungscode>().Offen && kontext.Request.Path.Value is "/" or "/anmelden")
            {
                kontext.Response.Redirect($"{kontext.Request.PathBase}/einrichtung");
                return;
            }

            await weiter(kontext);
        });

        app.UseSicherheitsheader();
        app.UseStatusCodePagesWithReExecute("/nicht-gefunden");
        app.UseRateLimiter();
        app.UseAntragsFreigabe();
        app.UseAnmeldung();
        app.UseAuthentication();
        CorePerfect.Oberflaeche.Sprache.SprachenErweiterungen.UseCorePerfectSprachen(app);
        app.UseAuthorization();
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapAnmeldung();
        app.MapGet("/gesund", async (PostgresDatenbank db, CancellationToken abbruch) =>
            await db.Database.CanConnectAsync(abbruch) ? Results.Text("gesund") : Results.StatusCode(StatusCodes.Status503ServiceUnavailable)).AllowAnonymous();
        app.MapAntragsSchnittstelle();
        app.MapEinbettungsSeiten();
        app.MapKalenderabo();
        app.MapAntworten();
        app.MapHelfen();
        app.MapTeilhabe();
        app.MapFinanzen();
        app.MapAblage();
        app.MapVersammlungen();
        app.MapFeld();
        app.MapStimmen();
        app.MapLive();
        app.MapRegie();
        app.MapLaeufe();
        app.MapZahlungsmeldung();
        app.MapKarten();
        app.MapSuche();
        app.MapShop();
        app.MapInventar();
        app.MapRepertoire();
        app.MapMaengel();
        app.MapSponsoring();
        app.MapRundschreiben();
        app.MapWappen();
        if (app.Environment.IsDevelopment() && app.Services.GetRequiredService<TimeProvider>() is Vorfuehruhr uhr)
        {
            app.MapPost("/entwicklung/uhr", (DateTimeOffset zeit) => { uhr.Stellen(zeit); return Results.Ok(zeit); }).AllowAnonymous().DisableAntiforgery();
            app.MapPost("/entwicklung/vereinswoche/{abschnitt}", async (string abschnitt) => Results.Text(await Vereinswoche.AbschnittAsync(app.Services, abschnitt))).AllowAnonymous().DisableAntiforgery();
            app.MapGet("/entwicklung/ziel/{name}", (string name) => app.Services.GetRequiredService<Vorfuehrziele>().Finden(name) is { } pfad ? Results.LocalRedirect("~" + pfad) : Results.NotFound()).AllowAnonymous();
        }

        CorePerfect.Oberflaeche.Sprache.SprachenErweiterungen.MapCorePerfectSprachen(app);
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies(AnmeldeOberflaeche.Seiten);
    }
}
