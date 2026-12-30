using VereinPerfekt.Application.Finanzen;
using CorePerfect.Oberflaeche.Components;
using CorePerfect.Planung;

namespace VereinPerfekt.Web.Components.Pages.Finanzen;

/// <summary>Filter von Finanzcockpit und Bewegungen in der Adresse; „-“ steht für „ohne Zuordnung“.</summary>
internal static class Planadresse
{
    private const string OhneZuordnung = "-";

    private static readonly string[] merkmale = [PlanungsDienst.Abteilung, PlanungsDienst.Kategorie, PlanungsDienst.Bereich, PlanungsDienst.Veranstaltung];

    internal sealed record Ziel(Geldart Art, Geldseite? Seite, IReadOnlyDictionary<string, string> Filter);

    public static string Bilden(string pfad, int jahr, Geldseite? seite, IReadOnlyDictionary<string, string> filter, params (string Name, string? Wert)[] weitere) =>
        Listenadresse.Bilden(pfad, [("jahr", $"{jahr}"), ("seite", seite?.ToString().ToLowerInvariant()), .. merkmale.Select(m => (m, filter.TryGetValue(m, out var w) ? w.Length == 0 ? OhneZuordnung : w : null)), .. weitere]);

    public static string Bewegungen(int jahr, Ziel z) => Bilden("finanzen/bewegungen", jahr, z.Seite, z.Filter, ("art", z.Art.ToString().ToLowerInvariant()));

    public static Geldseite? Seite(string? text) => Enum.TryParse<Geldseite>(text, true, out var s) && Enum.IsDefined(s) ? s : null;

    public static Geldart Art(string? text) => Enum.TryParse<Geldart>(text, true, out var a) && a == Geldart.Vorgemerkt ? a : Geldart.Ist;

    public static IReadOnlyDictionary<string, string> Filter(params string?[] werte) =>
        merkmale.Zip(werte).Where(x => !string.IsNullOrEmpty(x.Second)).ToDictionary(x => x.First, x => x.Second == OhneZuordnung ? "" : x.Second!);
}
