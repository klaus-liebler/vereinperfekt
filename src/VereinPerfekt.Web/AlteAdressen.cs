namespace VereinPerfekt.Web;

/// <summary>
/// Was bis zum 30.12.2026 unter <c>/training</c> stand, heißt <c>/regeltermin</c>. Lesezeichen, verschickte Mails und Mitteilungen werden dauerhaft umgeleitet.
/// Schreibende Aufrufe noch offener Seiten bedient die Anwendung ohne Umleitung: <c>anwesenheit.js</c> bricht bei Umleitungen ab, damit nichts verloren geht.
/// </summary>
public static class AlteAdressen
{
    private const string Alt = "/training", Neu = "/regeltermin";

    /// <summary>Muss nach der Pfad-Basis und vor dem Routing stehen.</summary>
    public static IApplicationBuilder UseAlteAdressen(this IApplicationBuilder app) => app.Use((kontext, weiter) =>
    {
        var anfrage = kontext.Request;
        if (!anfrage.Path.StartsWithSegments(Alt, out var rest))
        {
            return weiter(kontext);
        }

        var ziel = new PathString(Neu).Add(rest);
        if (!HttpMethods.IsGet(anfrage.Method) && !HttpMethods.IsHead(anfrage.Method))
        {
            anfrage.Path = ziel;
            return weiter(kontext);
        }

        // Pfad-Basis und fester Anfang: Das Ziel liegt immer in dieser Anwendung
        kontext.Response.Redirect(anfrage.PathBase.Add(ziel).ToUriComponent() + anfrage.QueryString.ToUriComponent(), permanent: true, preserveMethod: true);
        return Task.CompletedTask;
    });
}
