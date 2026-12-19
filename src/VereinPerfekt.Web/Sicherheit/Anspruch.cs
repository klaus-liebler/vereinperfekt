using System.Security.Claims;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Claims der Sitzung, die VereinPerfekt liest.</summary>
public static class Anspruch
{
    public const string PersonId = "verein:person";

    public static Guid? Person(ClaimsPrincipal? benutzer) =>
        benutzer?.FindFirst(PersonId)?.Value is { } wert && Guid.TryParse(wert, out var id) ? id : null;
}
