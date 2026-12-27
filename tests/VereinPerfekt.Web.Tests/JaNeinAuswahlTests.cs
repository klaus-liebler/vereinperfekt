using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VereinPerfekt.Web.Components.Bausteine;

namespace VereinPerfekt.Web.Tests;

/// <summary>Blazor kann ein Auswahlfeld nicht an <c>bool</c> binden: Es zeigt nichts an, und die Wahl geht ohne Meldung verloren.</summary>
public partial class JaNeinAuswahlTests
{
    [Theory]
    [InlineData(true, "ja")]
    [InlineData(false, "nein")]
    [InlineData(null, "")]
    public async Task Zeigt_und_liest_den_Wert(bool? wert, string gewaehlt)
    {
        await using var dienste = new ServiceCollection().BuildServiceProvider();
        await using var ausgabe = new HtmlRenderer(dienste, NullLoggerFactory.Instance);
        var html = await ausgabe.Dispatcher.InvokeAsync(async () => (await ausgabe.RenderComponentAsync<JaNeinAuswahl>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(JaNeinAuswahl.Beschriftung)] = "Stufenlos", [nameof(JaNeinAuswahl.Wert)] = wert,
        }))).ToHtmlString());
        // Ohne Angabe ist nichts vorgemerkt, dann zeigt der Browser den ersten Eintrag
        string.Concat(Regex.Matches(html, "<option value=\"([a-z]+)\" selected").Select(m => m.Groups[1].Value)).ShouldBe(gewaehlt);
        html.ShouldContain("nicht bekannt");
        JaNeinAuswahl.Lesen(gewaehlt).ShouldBe(wert);
    }

    [Fact]
    public void Kein_Auswahlfeld_ist_direkt_an_bool_gebunden()
    {
        var ordner = new DirectoryInfo(AppContext.BaseDirectory);
        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "VereinPerfekt.slnx")))
        {
            ordner = ordner.Parent;
        }

        var dateien = Directory.GetFiles(Path.Combine(ordner.ShouldNotBeNull().FullName, "src", "VereinPerfekt.Web", "Components"), "*.razor", SearchOption.AllDirectories);
        dateien.Length.ShouldBeGreaterThan(50);
        dateien.SelectMany(d => Gebunden(File.ReadAllText(d)).Select(f => $"{Path.GetFileName(d)}: {f}")).ShouldBeEmpty();
        Gebunden("<select class=\"x\" @bind=\"wc\"> <select @bind=\"art\"> bool? stufenlos, wc; string art;").ShouldBe(["wc"]);
    }

    private static IEnumerable<string> Gebunden(string text)
    {
        var felder = Boolfelder().Matches(text).SelectMany(m => m.Groups[1].Value.Split(',')).Select(f => f.Split('=', '{')[0].Trim()).ToHashSet(StringComparer.Ordinal);
        return Auswahl().Matches(text).Select(m => m.Groups[1].Value).Where(felder.Contains);
    }

    [GeneratedRegex(@"\bbool\??\s+([^;(){}]+)")]
    private static partial Regex Boolfelder();

    [GeneratedRegex("<select[^>]*@bind=\"(\\w+)\"")]
    private static partial Regex Auswahl();
}
