using CorePerfect.Mandanten;
using CorePerfect.Sicherheit;

using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Schutz;
using VereinPerfekt.Web.Oeffentlich;

namespace VereinPerfekt.Web;

/// <summary>
/// Befehle ohne Webserver: <c>--datenbankstand</c> (Vertrag mit dem Deploy-Kit aus coreperfect) und <c>--zugangslink &lt;Benutzername&gt;</c>, mit mehreren
/// Vereinen zusätzlich <c>--mandant &lt;Kennung&gt;</c>.
/// </summary>
public static class Befehlszeile
{
    private const string Datenbankstand = "--datenbankstand", Zugangslink = "--zugangslink", Nur = "--mandant";

    public static bool Gefragt(string[] args) => args.Contains(Datenbankstand) || args.Contains(Zugangslink);

    /// <returns>Exitcode.</returns>
    public static async Task<int> AusfuehrenAsync(WebApplicationBuilder builder, string[] args)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(args);
        var stand = args.Contains(Datenbankstand);
        if (!Mandantenverzeichnis.Eingerichtet(builder.Configuration))
        {
            await using var app = Anwendung.Bauen(builder);
            return stand ? await StandAsync(app, "haupt") : await ZugangslinkAsync(app, Wert(args, Zugangslink));
        }

        var verzeichnis = Mandantenverzeichnis.Laden(builder.Configuration, builder.Environment.ContentRootPath, Anwendung.Vorgaben);
        var umgebung = builder.Environment;
        await using var aussen = builder.Build();   // nur für das gemeinsame Protokoll, wird nicht gestartet
        var protokoll = aussen.Services.GetRequiredService<ILoggerFactory>();
        if (stand)
        {
            var schlechtester = 0;
            foreach (var mandant in verzeichnis.Mandanten)
            {
                schlechtester = Math.Max(schlechtester, await MandantenstandAsync(mandant, umgebung, protokoll));
            }

            return schlechtester;
        }

        if (verzeichnis.Mandanten.SingleOrDefault(m => m.Kennung == Wert(args, Nur)) is not { } gewaehlt)
        {
            await Console.Error.WriteLineAsync($"Bitte mit {Nur} einen Mandanten nennen: {string.Join(", ", verzeichnis.Mandanten.Select(m => m.Kennung))}.");
            return 2;
        }

        if (!gewaehlt.Startbar)
        {
            await Console.Error.WriteLineAsync($"[{gewaehlt.Kennung}] {string.Join(" ", gewaehlt.Fehler)}");
            return 2;
        }

        await using var innen = Anwendung.Bauen(Mandantenbetrieb.Bauer(gewaehlt, umgebung, protokoll));
        return await ZugangslinkAsync(innen, Wert(args, Zugangslink));
    }

    /// <summary>Ein Mandant, der so nicht starten würde, hält das Ausrollen auf (Exitcode 4), denn auch die neue Version würde nie gesund.</summary>
    private static async Task<int> MandantenstandAsync(Mandant mandant, IWebHostEnvironment umgebung, ILoggerFactory protokoll)
    {
        var grund = string.Join(" ", mandant.Fehler);
        if (mandant.Startbar)
        {
            try
            {
                await using var app = Anwendung.Bauen(Mandantenbetrieb.Bauer(mandant, umgebung, protokoll));
                return await StandAsync(app, mandant.Kennung);
            }
            catch (InvalidOperationException e)
            {
                grund = e.Message;   // z. B. eine unvollständige Mail-Einstellung; diese Meldungen nennen keine Werte
            }
        }

        Console.WriteLine($"DATENBANKSTAND|{mandant.Kennung}|-|NichtLesbar|-|-|Konfiguration: {grund.ReplaceLineEndings(" ").Replace('|', '/')}");
        return 4;
    }

    /// <summary>Was täte ein Start dieser Version mit der Datenbank? Ändert nichts.</summary>
    private static async Task<int> StandAsync(WebApplication app, string rolle)
    {
        await using var bereich = app.Services.CreateAsyncScope();
        var stand = await DatenbankInitialisierung.StandAsync(bereich.ServiceProvider.GetRequiredService<PostgresDatenbank>());
        if (stand.Stand == Standart.Aktuell && !await Schluesselprobe.PasstAsync(bereich.ServiceProvider.GetRequiredService<PostgresDatenbank>(), bereich.ServiceProvider.GetRequiredService<IFeldschutz>()))
        {
            stand = stand with { Hinweis = Schluesselprobe.Hinweis };
        }

        Console.WriteLine((stand with { Rolle = rolle }).Zeile);
        return stand.Exitcode;
    }

    /// <summary>Erster Zugang auf einem neuen Server: Link zum Setzen des Passworts für einen vorhandenen Benutzernamen.</summary>
    private static async Task<int> ZugangslinkAsync(WebApplication app, string kennung)
    {
        await Anwendung.DatenbankAsync(app);
        await using var bereich = app.Services.CreateAsyncScope();
        if (await bereich.ServiceProvider.GetRequiredService<IAnmeldeBruecke>().KontoNachKennungAsync(kennung) is not { Aktiv: true } konto)
        {
            await Console.Error.WriteLineAsync($"Kein aktiver Zugang mit dem Benutzernamen „{kennung}“.");
            return 2;
        }

        var link = await bereich.ServiceProvider.GetRequiredService<Zugaenge>().ZugangslinkAsync(konto.Id);
        Console.WriteLine($"{Antragslink.Server(app.Configuration)}/{link.TrimStart('/')}");
        return 0;
    }

    private static string Wert(string[] args, string name) => Array.IndexOf(args, name) is var stelle and >= 0 ? args.ElementAtOrDefault(stelle + 1) ?? "" : "";
}
