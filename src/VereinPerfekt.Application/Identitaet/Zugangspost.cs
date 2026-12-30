using System.Text.RegularExpressions;
using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Application.Identitaet;

/// <summary>Erzeugt den Zugangslink zum Passwortsetzen; die Anmeldung selbst gehört dem Baustein aus coreperfect.</summary>
public interface IZugangslinkgeber
{
    /// <summary>Ganze Adresse mit Einmalcode, leer bei unbekanntem oder gesperrtem Zugang.</summary>
    Task<string?> LinkAsync(Guid zugangId, CancellationToken abbruch = default);
}

/// <summary>
/// Mail mit dem Zugangslink (FA-228). Im Postausgang steht nur ein Platzhalter: Der Link entsteht erst beim Versand und wird nirgends gespeichert,
/// auch nicht verschlüsselt. Seine Frist beginnt damit erst, wenn die Mail wirklich hinausgeht.
/// </summary>
internal static partial class Zugangspost
{
    public const string Anlass = "Zugangslink";

    public static string Marke(Guid zugang) => $"{{zugangslink:{zugang:N}}}";

    public static Guid? In(Postausgangseintrag e) => e.Anlass == Anlass && Muster().Match(e.Text) is { Success: true } m ? Guid.ParseExact(m.Groups[1].Value, "N") : null;

    public static string Einsetzen(string text, string link) => Muster().Replace(text, _ => link);

    public static string Geschwaerzt(string text) => Muster().Replace(text, "… (persönlicher Zugangslink)");

    [GeneratedRegex(@"\{zugangslink:([0-9a-f]{32})\}")]
    private static partial Regex Muster();
}
