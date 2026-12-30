namespace VereinPerfekt.Web;

/// <summary>
/// Umbenannte Seiten: Lesezeichen, verschickte Mails und Mitteilungen werden dauerhaft umgeleitet. Schreibende Aufrufe noch offener Seiten bedient die
/// Anwendung ohne Umleitung: <c>anwesenheit.js</c> bricht bei Umleitungen ab, damit nichts verloren geht.
/// </summary>
public static class AlteAdressen
{
    /// <summary>Bis 30.12.2026 gültige Anfänge. Der erste passende gilt, deshalb steht der genauere vorn.</summary>
    /// <param name="Neu">Für alles unterhalb von <paramref name="Alt"/>; hängt den Rest an.</param>
    /// <param name="Seite">Nur für <paramref name="Alt"/> selbst, wenn die Seite in einer anderen aufgegangen ist.</param>
    private sealed record Umzug(string Alt, string Neu, string? Seite = null, string Abfrage = "");

    private static readonly Umzug[] umzuege =
    [
        new("/training/ferien", "/verwaltung/ferien"),
        new("/training", "/regeltermin"),
        new("/mitglieder/ehrungen", "/jahrestage/ehrungen", "/jahrestage", "?teil=ehrungen"),
        new("/geburtstage", "/jahrestage", "/jahrestage", "?teil=geburtstage"),
    ];

    /// <summary>Muss nach der Pfad-Basis und vor dem Routing stehen.</summary>
    public static IApplicationBuilder UseAlteAdressen(this IApplicationBuilder app) => app.Use((kontext, weiter) =>
    {
        var anfrage = kontext.Request;
        foreach (var u in umzuege)
        {
            if (!anfrage.Path.StartsWithSegments(u.Alt, out var rest))
            {
                continue;
            }

            var (ziel, abfrage) = u.Seite is { } seite && rest.Value is null or "" or "/"
                ? (new PathString(seite), new QueryString(u.Abfrage).Add(anfrage.QueryString))
                : (new PathString(u.Neu).Add(rest), anfrage.QueryString);
            if (!HttpMethods.IsGet(anfrage.Method) && !HttpMethods.IsHead(anfrage.Method))
            {
                (anfrage.Path, anfrage.QueryString) = (ziel, abfrage);
                break;
            }

            // Pfad-Basis und fester Anfang: Das Ziel liegt immer in dieser Anwendung
            kontext.Response.Redirect(anfrage.PathBase.Add(ziel).ToUriComponent() + abfrage.ToUriComponent(), permanent: true, preserveMethod: true);
            return Task.CompletedTask;
        }

        return weiter(kontext);
    });
}
