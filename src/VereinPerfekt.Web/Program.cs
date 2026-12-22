using Microsoft.AspNetCore.DataProtection;
using Radzen;

using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Kommunikation;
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

using Webkern.Oberflaeche;
using Webkern.Sicherheit;

var builder = WebApplication.CreateBuilder(args);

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
}

builder.Services.AddScoped<IAusfuehrung, AnmeldeAusfuehrung>();
builder.Services.AddSingleton<VereinPerfekt.Web.Sicherheit.Einrichtungscode>();   // Ersteinrichtung einer leeren Datenbank (FA-228)
// Postausgang: Versand im Hintergrund. Was keinen echten Adapter hat, stellt der Mock nur scheinbar zu (Demo-Schutz, Q-13).
// Mails gehen erst mit Mail:Smtp:Host und Mail:Umleitung wirklich hinaus, ohne Umleitung nur in der Produktion mit Mail:Echtbetrieb.
// Mitteilungen aufs Handy gehen erst mit Push:Art=WebPush wirklich hinaus.
var schluesselOrdner = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Speicher:Schluessel"] ?? "data/schluessel");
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

builder.Services.AddSingleton<VereinPerfekt.Application.Kommunikation.IZustellung>(s =>
    new VereinPerfekt.Adapters.Mocks.MockZustellung(s.GetRequiredService<ILogger<VereinPerfekt.Adapters.Mocks.MockZustellung>>(), nurScheinbar));
builder.Services.AddHostedService<VereinPerfekt.Infrastructure.Hintergrund.PostausgangVersand>();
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

// Anmeldung: Baustein aus webkern (Passwort + TOTP, Passkey; SAML/OIDC je Instanz). Klick-Anmeldung nur in der Entwicklung.
builder.Services.AddAnmeldeOberflaeche<VereinPerfekt.Web.Components.Layout.LeeresLayout, VereinPerfekt.Web.Components.Zugang.AnmeldeKopf>();
builder.Services.AddAnmeldung<PostgresDatenbank, VereinPerfektBruecke>(builder.Configuration, schluesselOrdner, "vereinperfekt",
    builder.Configuration["Verein:OeffentlicheAdresse"] ?? "http://localhost:5310/");
Webkern.Oberflaeche.Sprache.SprachenErweiterungen.AddWebkernSprachen(builder.Services, builder.Configuration, typeof(App).Assembly);
builder.Services.AddSingleton<Webkern.Oberflaeche.Components.Excelausgabe>(Webkern.Tabellen.Tabellenschreiber.Excel);   // Export der Datentabellen
builder.Services.AddScoped<Webkern.Oberflaeche.Components.IAusgabeprotokoll, VereinPerfekt.Web.Sicherheit.Tabellenprotokoll>();   // jeder Export ins Protokoll (FA-225)
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
// Webschutz aus webkern: Sicherheitsheader, CSP, Rate-Limit für öffentliche Pfade; eingebetteter Mitgliedsantrag nur für eingetragene Websites.
builder.Services.AddWebschutz(builder.Configuration, o =>
{
    o.OeffentlichePfade.Add(VereinPerfekt.Web.Oeffentlich.AntragsSchnittstelle.Pfad);
    o.OeffentlichePfade.Add("/fundbuero/verlust");
    o.OeffentlichePfade.Add("/o");   // Mangel melden über den QR-Code
    o.OeffentlichePfade.Add("/m");   // kurze Monitor-Codes nicht durchprobieren lassen
    o.OeffentlichePfade.Add(Kalenderdateien.Pfad);
    o.OeffentlichePfade.Add(Laufdateien.Pfad);
    o.OeffentlichePfade.Add(MollieAnbieter.Meldepfad);
    o.OeffentlichePfade.Add(Einlassschnittstelle.Kartenpfad);
    o.OeffentlichePfade.Add(Shopdateien.Pfad);
    o.OhneCache.Add(Shopdateien.Pfad + "/bestellung");
    o.OhneCache.Add(Shopdateien.Pfad + "/bestellungen");
    o.OhneCache.Add(Shopdateien.Pfad + "/ausgabe");
    o.OhneCache.Add(Einlassschnittstelle.Kartenpfad);
    o.OhneCache.Add(Einlassschnittstelle.Einlasspfad);
    o.OhneCache.Add("/veranstaltungen/karten");
    o.OhneCache.Add(Laufdateien.Pfad);
    o.OhneCache.Add("/veranstaltungen/laeufe");
    o.OhneCache.Add("/kalender");
    o.OhneCache.Add("/mitteilungen");
    o.OhneCache.Add("/mitglieder");
    o.OhneCache.Add("/personen");
    o.OhneCache.Add("/finanzen");
    o.OhneCache.Add("/beitraege");
    o.OhneCache.Add("/nachrichten");
    o.OhneCache.Add("/teilhabe");
    o.OhneCache.Add("/training");
    o.OhneCache.Add("/raeume");
    o.OhneCache.Add("/maengel");
    o.Ergaenzen = VereinPerfekt.Web.Oeffentlich.AntragsSchnittstelle.Ergaenzen;
});
Webkern.Oberflaeche.Botschutz.BotschutzErweiterungen.AddBotschutz(builder.Services);
builder.Services.AddDataProtection().SetApplicationName("VereinPerfekt").PersistKeysToFileSystem(new DirectoryInfo(schluesselOrdner));

var app = builder.Build();
if (args.Contains("--datenbankstand"))
{
    // Vorabprüfung beim Ausrollen: Was täte ein Start dieser Version mit der Datenbank? Ändert nichts.
    await using var pruefung = app.Services.CreateAsyncScope();
    var stand = await DatenbankInitialisierung.StandAsync(pruefung.ServiceProvider.GetRequiredService<PostgresDatenbank>());
    Console.WriteLine(stand.Zeile);
    return stand.Exitcode;
}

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

    // Leere Datenbank ohne Demodaten: Ersteinrichtung mit Code aus diesem Protokoll (FA-228).
    var einrichtung = app.Services.GetRequiredService<Einrichtungscode>();
    einrichtung.Offen = await bereich.ServiceProvider.GetRequiredService<VereinPerfekt.Application.Verein.EinrichtungsDienst>().NoetigAsync();
    if (einrichtung.Offen)
    {
        Console.WriteLine($"Noch kein Verein eingerichtet. Unter …/einrichtung mit dem Einrichtungscode {einrichtung.Code} beginnen.");
    }
}

if (Array.IndexOf(args, "--zugangslink") is var stelle and >= 0)
{
    // Erster Zugang auf einem neuen Server: Link zum Setzen des Passworts für einen vorhandenen Benutzernamen
    await using var bereich = app.Services.CreateAsyncScope();
    var kennung = args.ElementAtOrDefault(stelle + 1) ?? "";
    if (await bereich.ServiceProvider.GetRequiredService<IAnmeldeBruecke>().KontoNachKennungAsync(kennung) is not { Aktiv: true } konto)
    {
        await Console.Error.WriteLineAsync($"Kein aktiver Zugang mit dem Benutzernamen „{kennung}“.");
        return 2;
    }

    var link = await bereich.ServiceProvider.GetRequiredService<Zugaenge>().ZugangslinkAsync(konto.Id);
    Console.WriteLine($"{Antragslink.Server(app.Configuration)}/{link.TrimStart('/')}");
    return 0;
}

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
Webkern.Oberflaeche.Sprache.SprachenErweiterungen.UseWebkernSprachen(app);
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapAnmeldung();
app.MapGet("/gesund", async (PostgresDatenbank db, CancellationToken abbruch) =>
    await db.Database.CanConnectAsync(abbruch) ? Results.Text("gesund") : Results.StatusCode(StatusCodes.Status503ServiceUnavailable)).AllowAnonymous();
app.MapAntragsSchnittstelle();
app.MapEinbettungsSeiten();
app.MapKalenderabo();
app.MapTeilhabe();
app.MapFinanzen();
app.MapVersammlungen();
app.MapFeld();
app.MapLive();
app.MapRegie();
app.MapLaeufe();
app.MapZahlungsmeldung();
app.MapKarten();
app.MapSuche();
app.MapShop();
app.MapInventar();
app.MapMaengel();
app.MapSponsoring();
app.MapWappen();
if (app.Environment.IsDevelopment() && app.Services.GetRequiredService<TimeProvider>() is Vorfuehruhr uhr)
{
    app.MapPost("/entwicklung/uhr", (DateTimeOffset zeit) => { uhr.Stellen(zeit); return Results.Ok(zeit); }).AllowAnonymous().DisableAntiforgery();
    app.MapPost("/entwicklung/vereinswoche/{abschnitt}", async (string abschnitt) => Results.Text(await Vereinswoche.AbschnittAsync(app.Services, abschnitt))).AllowAnonymous().DisableAntiforgery();
    app.MapGet("/entwicklung/ziel/{name}", (string name) => Vereinswoche.Ziel(name) is { } pfad ? Results.LocalRedirect("~" + pfad) : Results.NotFound()).AllowAnonymous();
}

Webkern.Oberflaeche.Sprache.SprachenErweiterungen.MapWebkernSprachen(app);
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies(AnmeldeOberflaeche.Seiten);

await app.RunAsync();
return 0;

/// <summary>Für Tests mit WebApplicationFactory.</summary>
public partial class Program;
