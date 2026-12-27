using VereinPerfekt.Domain.Repertoire;

namespace VereinPerfekt.Domain.Tests.Repertoire;

public class RepertoireregelnTests
{
    [Theory]
    [InlineData("3:45", 225)]
    [InlineData("1:15:00", 4500)]
    [InlineData("4", 240)]
    [InlineData("4,5 min", 270)]
    [InlineData("90 Minuten", 5400)]
    [InlineData("3:75", null)]
    [InlineData("1:15 h", null)]
    [InlineData("0", null)]
    [InlineData("lang", null)]
    [InlineData("", null)]
    public void Dauer_wird_gelesen(string text, int? sekunden) => Repertoireregeln.DauerLesen(text).ShouldBe(sekunden);

    [Fact]
    public void Teilliste_mit_Registern_und_verzichtbaren_Stimmen()
    {
        Teilliste.Lesen("Flöte\nBlech:\n1. Trompete\r\nHorn (darf fehlen)\n1. trompete\n:\nPauke", "Holz")
            .ShouldBe([new("Flöte", "Holz", false), new("1. Trompete", "Blech", false), new("Horn", "Blech", true), new("Pauke", null, false)]);
        Teilliste.Vorlagen.ShouldAllBe(v => Teilliste.Lesen(v.Text, null).Count > 3);
    }

    [Theory]
    [InlineData("1. Trompete in B", "Trompete", true)]
    [InlineData("1. Trompete in B", "Trompete 1", true)]
    [InlineData("1. Trompete", "2. Trompete", false)]
    [InlineData("Tuba", "2. Tuba", true)]
    [InlineData("Altsaxofon", "Altsaxophon", true)]
    [InlineData("Bass", "Bassklarinette", false)]
    [InlineData("Räuberhauptmann", "räuberhauptmann", true)]
    public void Posten_werden_ueber_den_Namen_gefunden(string teil, string posten, bool passt) =>
        (Teilzuordnung.Vorschlagen([(Guid.NewGuid(), teil)], [(Guid.NewGuid(), posten)]).Count == 1).ShouldBe(passt);

    [Fact]
    public void Der_genaue_Posten_geht_vor()
    {
        var (teil, genau, allgemein) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Teilzuordnung.Vorschlagen([(teil, "1. Horn in F")], [(allgemein, "Horn"), (genau, "Horn 1")]).ShouldBe([(teil, genau)]);
    }

    [Fact]
    public void Jede_Person_zaehlt_nur_einmal_ausser_im_Theater()
    {
        var (anna, bert, cleo) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Teilzuordnung.GehtAuf([[anna, bert], [anna], [bert, cleo]], false).ShouldBeTrue();   // Anna weicht nicht aus, aber Bert
        Teilzuordnung.GehtAuf([[anna, bert], [anna], [bert]], false).ShouldBeFalse();
        Teilzuordnung.GehtAuf([[anna, bert], [anna], [bert]], true).ShouldBeTrue();
        Teilzuordnung.GehtAuf([[anna], []], true).ShouldBeFalse();
    }
}
