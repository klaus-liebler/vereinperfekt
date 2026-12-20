using Shouldly;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Domain.Tests.Versammlungen;

public class AbstimmungsregelnTests
{
    private static readonly Guid[] P = [.. Enumerable.Range(0, 4).Select(_ => Guid.NewGuid())];

    [Theory]
    [InlineData(Mehrheit.Einfach, 5, 5, false)]
    [InlineData(Mehrheit.Einfach, 6, 5, true)]
    [InlineData(Mehrheit.Einfach, 0, 0, false)]
    [InlineData(Mehrheit.ZweiDrittel, 2, 1, true)]
    [InlineData(Mehrheit.ZweiDrittel, 65, 34, false)]
    [InlineData(Mehrheit.DreiViertel, 3, 1, true)]
    [InlineData(Mehrheit.DreiViertel, 74, 26, false)]
    [InlineData(Mehrheit.Einstimmig, 9, 0, true)]
    [InlineData(Mehrheit.Einstimmig, 9, 1, false)]
    public void Mehrheiten(Mehrheit m, int ja, int nein, bool erreicht) => Abstimmungsregeln.Erreicht(m, ja, nein).ShouldBe(erreicht);

    private static Abstimmungsergebnis Wahl(int sitze, bool relativ, params int[] stimmen) =>
        Abstimmungsregeln.Auswerten([.. stimmen.Select((s, i) => new Stimmenzahl(P[i], Optionsart.Person, s)), new(Guid.NewGuid(), Optionsart.Enthaltung, 50)], Mehrheit.Einfach, sitze, relativ);

    [Fact]
    public void Ein_Sitz_braucht_mehr_als_die_Haelfte_sonst_Stichwahl()
    {
        Wahl(1, false, 6, 3, 2).Gewaehlt.ShouldBe([P[0]]);
        var e = Wahl(1, false, 5, 3, 2);
        (e.Angenommen, e.Offen).ShouldBe((false, 1));
        e.Stichwahl.ShouldBe([P[0], P[1]]);
        Wahl(1, false, 4, 3, 3).Stichwahl.ShouldBe([P[0], P[1], P[2]]);
        Wahl(1, true, 5, 3, 2).Gewaehlt.ShouldBe([P[0]]);
        Wahl(1, true, 5, 5, 2).Stichwahl.ShouldBe([P[0], P[1]]);
    }

    [Fact]
    public void Mehrere_Sitze_gehen_an_die_meisten_Stimmen_Gleichstand_nur_um_den_Rest()
    {
        Wahl(2, false, 9, 4, 7).Gewaehlt.ShouldBe([P[0], P[2]]);
        var e = Wahl(2, false, 9, 4, 4, 1);
        e.Gewaehlt.ShouldBe([P[0]]);
        e.Stichwahl.ShouldBe([P[1], P[2]]);
        e.Offen.ShouldBe(1);
        Wahl(2, false, 9, 0, 0).ShouldSatisfyAllConditions(x => x.Gewaehlt.ShouldBe([P[0]]), x => x.Offen.ShouldBe(1), x => x.Angenommen.ShouldBeFalse());
    }

    [Fact]
    public void Blockwahl_mit_Ja_und_Nein()
    {
        Stimmenzahl[] Block(int ja, int nein) => [new(Guid.NewGuid(), Optionsart.Ja, ja), new(Guid.NewGuid(), Optionsart.Nein, nein), new(P[0], Optionsart.Person, 0), new(P[1], Optionsart.Person, 0)];
        Abstimmungsregeln.Auswerten(Block(3, 2), Mehrheit.Einfach, 2, false).Gewaehlt.ShouldBe([P[0], P[1]]);
        Abstimmungsregeln.Auswerten(Block(2, 2), Mehrheit.Einfach, 3, false).Gewaehlt.ShouldBeEmpty();
    }
}
