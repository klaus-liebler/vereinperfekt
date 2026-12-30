using CorePerfect.Mandanten;

using VereinPerfekt.Web;

// Ohne Mandanten:Ordner führt die Anwendung einen Verein, sonst je Mandantendatei einen (NFA-02).
var builder = WebApplication.CreateBuilder(args);
if (Befehlszeile.Gefragt(args))
{
    return await Befehlszeile.AusfuehrenAsync(builder, args);
}

if (Mandantenverzeichnis.Eingerichtet(builder.Configuration))
{
    var verzeichnis = Mandantenverzeichnis.Laden(builder.Configuration, builder.Environment.ContentRootPath, Anwendung.Vorgaben);
    builder.AddMandanten(verzeichnis, Anwendung.Vorgaben, (bauer, _) => Anwendung.AufbauenAsync(bauer));
    await builder.Build().RunAsync();
    return 0;
}

await using var app = await Anwendung.AufbauenAsync(builder);
await app.RunAsync();
return 0;

/// <summary>Für Tests mit WebApplicationFactory.</summary>
public partial class Program;
