using System.Text.RegularExpressions;

namespace VereinPerfekt.Web.Tests;

/// <summary>
/// Klebt ein <c>@</c> direkt an einem Wort („Uhr@if (…)“), hält Razor es für eine E-Mail-Adresse und zeigt den Code auf der Seite an. Der Build merkt das nicht.
/// Nach einem Ausdruck (<c>@p.Name@if</c>) ist es erlaubt, ebenso <c>Wort@(…)</c>.
/// </summary>
public sealed partial class RazorTextTests
{
    [Fact]
    public void Kein_Razor_Code_klebt_an_einem_Wort()
    {
        var wurzel = Wurzel();
        var dateien = new[] { Path.Combine(wurzel, "src"), Path.Combine(wurzel, "extern", "coreperfect", "src") }
            .SelectMany(o => Directory.EnumerateFiles(o, "*.razor", SearchOption.AllDirectories)).ToList();
        dateien.Count.ShouldBeGreaterThan(100);
        dateien.SelectMany(d => File.ReadLines(d).Select((zeile, i) => (zeile, Ort: $"{Path.GetRelativePath(wurzel, d)}:{i + 1}")))
            .Where(z => Geklebt().IsMatch(z.zeile)).Select(z => $"{z.Ort} {Geklebt().Match(z.zeile).Value}")
            .ShouldBeEmpty("Leerzeichen vor das @ setzen oder @(…) schreiben");
    }

    [Theory]
    [InlineData("bis 18:00 Uhr@if (offen) { }", true)]
    [InlineData("Platz 3@foreach (var x in y) { }", true)]
    [InlineData("""@r.Bis.ToString("HH:mm") Uhr@r.Raum""", true)]
    [InlineData("bis 18:00 Uhr @if (offen) { }", false)]
    [InlineData("@p.Name@if (p.Aushilfe) { }", false)]
    [InlineData("""Startunterlagen@(lauf is null ? "" : lauf)""", false)]
    [InlineData("kasse@verein.example.org", false)]
    public void Erkennt_das_Muster(string zeile, bool geklebt) => Geklebt().IsMatch(zeile).ShouldBe(geklebt);

    /// <summary>Wort, das nicht zu einem Ausdruck gehört, dann <c>@</c> und ein Name; Beispieladressen ausgenommen.</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}_.@])[\p{L}\p{N}_]+@(?!([\w-]+\.)*example\.(org|com))[\p{L}_]\w*")]
    private static partial Regex Geklebt();

    private static string Wurzel()
    {
        var ordner = new DirectoryInfo(AppContext.BaseDirectory);
        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "VereinPerfekt.slnx")))
        {
            ordner = ordner.Parent;
        }

        return ordner?.FullName ?? throw new InvalidOperationException("Projektordner nicht gefunden");
    }
}
