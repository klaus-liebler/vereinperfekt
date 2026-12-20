using VereinPerfekt.Domain.Finanzen;

namespace VereinPerfekt.Domain.Tests;

public class PruefregelnTests
{
    private static Pruefbuchung B(int nummer, long cent, bool bar = false, bool umbuchung = false, bool istStorno = false, bool storniert = false, bool beleg = true) =>
        new(Guid.NewGuid(), nummer, cent, bar, umbuchung, istStorno, storniert, beleg);

    [Fact]
    public void Regeln_schlagen_genau_an_der_Schwelle_an()
    {
        Pruefbuchung[] liste =
        [
            B(1, -100, beleg: false), B(2, 100, beleg: false),                              // nur Ausgaben brauchen einen Beleg
            B(3, 50_000, bar: true), B(4, 49_999, bar: true), B(5, -50_000, bar: true),
            B(6, -100_000), B(7, -100_001), B(8, 100_000), B(9, -90_000),
            B(10, -300_000, bar: true, umbuchung: true, beleg: false),                      // Bargeld vom Konto ist keine Ausgabe
            B(11, -100_000, beleg: false, storniert: true), B(12, 100_000, istStorno: true, beleg: false),
        ];
        Pruefregeln.Auswerten(liste, [13], 50_000, 100_000).Select(a => (a.Art, a.Nummer)).ShouldBe(
        [
            (Auffaelligkeitsart.OhneBeleg, 1), (Auffaelligkeitsart.Storno, 12), (Auffaelligkeitsart.HoherBarbetrag, 3), (Auffaelligkeitsart.HoherBarbetrag, 5),
            (Auffaelligkeitsart.GlatterBetrag, 6), (Auffaelligkeitsart.Nummernluecke, 13),
        ]);
    }

    [Fact]
    public void Stichprobe_laesst_sich_nachrechnen()
    {
        var nummern = Enumerable.Range(1, 500).ToList();
        var gezogen = Pruefregeln.Ziehen(nummern, 4711, 20);
        gezogen.Distinct().Count().ShouldBe(20);
        Pruefregeln.Ziehen(Enumerable.Reverse(nummern), 4711, 20).ShouldBe(gezogen);
        Pruefregeln.Ziehen(nummern, 4712, 20).ShouldNotBe(gezogen);
    }
}
