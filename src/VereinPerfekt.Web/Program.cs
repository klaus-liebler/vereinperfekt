using Microsoft.AspNetCore.DataProtection;
using Radzen;

using VereinPerfekt.Application.Kern;
using VereinPerfekt.Infrastructure;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;
using VereinPerfekt.Web;
using VereinPerfekt.Web.Sicherheit;
using VereinPerfekt.Web.Components;
using VereinPerfekt.Web.Turniere;

using Webkern.Oberflaeche;
using Webkern.Sicherheit;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddRadzenComponents();
builder.Services.AddBefehle(VereinPerfektBefehle.Registrieren);

// Datenbank (PostgreSQL) und Fachdienste; gehandelt wird als angemeldete Person.
builder.Services.AddVereinPerfekt(builder.Configuration);
builder.Services.AddScoped<IAusfuehrung, AnmeldeAusfuehrung>();
// Postausgang: Versand im Hintergrund; bis ein echter Adapter geprüft ist, stellt der Mock nur scheinbar zu (Demo-Schutz, Q-13).
builder.Services.AddSingleton<VereinPerfekt.Application.Kommunikation.IZustellung, VereinPerfekt.Adapters.Mocks.MockZustellung>();
builder.Services.AddHostedService<VereinPerfekt.Infrastructure.Hintergrund.PostausgangVersand>();

// Anmeldung: Baustein aus webkern (Passwort + TOTP, Passkey; SAML/OIDC je Instanz). Klick-Anmeldung nur in der Entwicklung.
var schluesselOrdner = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Speicher:Schluessel"] ?? "data/schluessel");
builder.Services.AddAnmeldeOberflaeche<VereinPerfekt.Web.Components.Layout.LeeresLayout, VereinPerfekt.Web.Components.Zugang.AnmeldeKopf>();
builder.Services.AddAnmeldung<PostgresDatenbank, VereinPerfektBruecke>(builder.Configuration, schluesselOrdner, "vereinperfekt",
    builder.Configuration["Verein:OeffentlicheAdresse"] ?? "http://localhost:5310/");
Webkern.Oberflaeche.Sprache.SprachenErweiterungen.AddWebkernSprachen(builder.Services, builder.Configuration, typeof(App).Assembly);
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddDataProtection().SetApplicationName("VereinPerfekt").PersistKeysToFileSystem(new DirectoryInfo(schluesselOrdner));

// Vorführturnier im Speicher (Iteration I0); Turniere kommen in I2 in die Datenbank.
builder.Services.AddSingleton<VorfuehrTurnier>();

var app = builder.Build();

// Schema anlegen bzw. prüfen; bei neuer Datenbank Demodaten des erfundenen SC26 Greven einspielen (nur wenn eingeschaltet).
using (var bereich = app.Services.CreateScope())
{
    var db = bereich.ServiceProvider.GetRequiredService<PostgresDatenbank>();
    var neu = await DatenbankInitialisierung.InitialisierenAsync(db, app.Configuration.GetValue<bool>("Datenbank:BeiAbweichungNeuAnlegen"));
    if (neu && app.Configuration.GetValue<bool>("Datenbank:Demodaten"))
    {
        await Demodaten.EinspielenAsync(db);
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/fehler", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/nicht-gefunden");
app.UseAnmeldung();
app.UseAuthentication();
Webkern.Oberflaeche.Sprache.SprachenErweiterungen.UseWebkernSprachen(app);
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapAnmeldung();
Webkern.Oberflaeche.Sprache.SprachenErweiterungen.MapWebkernSprachen(app);
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies(AnmeldeOberflaeche.Seiten);

await app.RunAsync();

/// <summary>Für Tests mit WebApplicationFactory.</summary>
public partial class Program;
