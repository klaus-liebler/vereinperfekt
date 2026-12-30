using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Tests.Turniere;

public class FolienplanTests
{
    [Fact]
    public void Bedingungen_greifen_und_Hinweise_werden_zu_je_einer_Folie()
    {
        var gruppe = Folienplan.Folgen(Folienplan.Vorgabe, Turnierphase.Gruppenphase, 2);
        gruppe.Select(f => (f.Art, f.HinweisIndex)).ShouldBe([(Folienart.Tabellen, null), (Folienart.AlsNaechstes, null), (Folienart.Hinweise, 0), (Folienart.Hinweise, 1)]);

        var endrunde = Folienplan.Folgen(Folienplan.Vorgabe, Turnierphase.Endrunde, 0);
        endrunde.Select(f => f.Art).ShouldBe([Folienart.AlsNaechstes, Folienart.Endrunde]);
    }

    [Fact]
    public void Leerer_Plan_zeigt_als_Naechstes_und_Dauer_wird_begrenzt()
    {
        Folienplan.Folgen([(Folienart.Hinweise, 5, Folienbedingung.Immer)], Turnierphase.Planung, 0).ShouldBe([new Folie(Folienart.AlsNaechstes, 10)]);
        Folienplan.Folgen([(Folienart.Tabellen, 1, Folienbedingung.Immer)], Turnierphase.Planung, 0).Single().DauerSekunden.ShouldBe(3);
    }

    [Fact]
    public void Fundsachen_erscheinen_nur_wenn_es_welche_gibt()
    {
        (Folienart, int, Folienbedingung)[] plan = [(Folienart.AlsNaechstes, 10, Folienbedingung.Immer), (Folienart.Fundsachen, 8, Folienbedingung.Immer)];
        Folienplan.Folgen(plan, Turnierphase.Gruppenphase, 0).Count.ShouldBe(1);
        Folienplan.Folgen(plan, Turnierphase.Gruppenphase, 0, fundsachen: true).Last().Art.ShouldBe(Folienart.Fundsachen);
        Folienplan.Folgen(Folienplan.Vorgabe, Turnierphase.Gruppenphase, 0, service: true).Last().Art.ShouldBe(Folienart.Service);
        Folienplan.Folgen(Folienplan.Vorgabe, Turnierphase.Beendet, 0, live: true).Last().Art.ShouldBe(Folienart.Live);
        (Lageplanfeld.Lesen(" j10 "), Lageplanfeld.Lesen("K1"), Lageplanfeld.Lesen("A0"), Lageplanfeld.Lesen("A11"), Lageplanfeld.Lesen("")).ShouldBe(("J10", null, null, null, null));
    }
}
