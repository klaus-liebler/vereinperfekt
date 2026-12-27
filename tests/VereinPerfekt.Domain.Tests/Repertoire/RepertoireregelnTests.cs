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
    public void Aufführungsrecht_deckt_nach_Zeitraum_und_Zahl()
    {
        DateOnly Tag(int t) => new(2026, 5, t);
        Vorstellung Am(int t, int stunde = 19) => new(Guid.NewGuid(), Tag(t), new(stunde, 0));
        var zwei = new Auffuehrungsrecht { Von = Tag(5), Bis = Tag(20), HoechstensVorstellungen = 2 };
        var spaet = new Auffuehrungsrecht { Von = Tag(10) };
        Vorstellung[] alle = [Am(12), Am(1), Am(8), Am(8, 15), Am(9)];
        var d = Rechteregeln.Decken([(zwei, Rechtestand.Erteilt), (spaet, Rechtestand.Erteilt)], alle);
        d.Select(x => (x.Vorstellung.Datum.Day, x.RechtId)).ShouldBe([(1, null), (8, zwei.Id), (8, zwei.Id), (9, null), (12, spaet.Id)]);
        d[1].Vorstellung.Beginn.ShouldBe(new(15, 0));
        d[0].Grund!.ShouldContain("Zeitraum");
        d[3].Grund!.ShouldContain("Zahl");
        Rechteregeln.Decken([(zwei, Rechtestand.Angefragt)], alle).ShouldAllBe(x => x.RechtId == null && x.Grund!.Contains("noch nicht erteilt"));
        Rechteregeln.Decken([], alle)[0].Grund!.ShouldContain("noch kein");
    }

    [Theory]
    [InlineData(10, 8000, 123_456, 12_346)]
    [InlineData(10, 8000, 50_000, 8000)]
    [InlineData(null, 8000, 50_000, 8000)]
    [InlineData(12, null, 0, 0)]
    [InlineData(null, null, 50_000, null)]
    public void Abgabe_ist_Anteil_mit_Mindestbetrag(int? satz, int? mindest, long brutto, int? abgabe) => Rechteregeln.Abgabe(satz, mindest, brutto).ShouldBe(abgabe);

    [Fact]
    public void Ein_Recht_braucht_Theater_oder_was_der_Verein_einträgt()
    {
        Rechteregeln.Benoetigt(new() { Art = Werkart.Theater }, false).ShouldBeTrue();
        Rechteregeln.Benoetigt(new() { Art = Werkart.Theater, Schutz = Werkschutz.Gemeinfrei }, false).ShouldBeFalse();
        Rechteregeln.Benoetigt(new() { Art = Werkart.Musik, Schutz = Werkschutz.Geschuetzt }, false).ShouldBeFalse();
        Rechteregeln.Benoetigt(new() { Art = Werkart.Tanz }, true).ShouldBeTrue();
        Enum.GetValues<Rechtestand>().ShouldAllBe(s => Rechteregeln.Naechste(s).Count > 0 && !Rechteregeln.Naechste(s).Contains(s));
    }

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
