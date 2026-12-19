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

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddRadzenComponents();
builder.Services.AddBefehle(VereinPerfektBefehle.Registrieren);

// Datenbank (PostgreSQL) und Fachdienste; bis zur Anmeldung handelt in der Entwicklung die Vorführperson.
builder.Services.AddVereinPerfekt(builder.Configuration);
builder.Services.AddScoped<IAusfuehrung, VorfuehrAusfuehrung>();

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
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync();

/// <summary>Für Tests mit WebApplicationFactory.</summary>
public partial class Program;
