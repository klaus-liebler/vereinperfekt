using Radzen;

using VereinPerfekt.Web;
using VereinPerfekt.Web.Components;
using VereinPerfekt.Web.Turniere;

using Webkern.Oberflaeche;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddRadzenComponents();
builder.Services.AddBefehle(VereinPerfektBefehle.Registrieren);

// Vorführturnier im Speicher (Iteration I0). Ab I1 liegen Turniere in PostgreSQL und der Dienst in VereinPerfekt.Application.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<VorfuehrTurnier>();

var app = builder.Build();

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
