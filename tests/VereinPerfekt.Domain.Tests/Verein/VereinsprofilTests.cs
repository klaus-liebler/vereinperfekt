using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Tests.Verein;

public class VereinsprofilTests
{
    [Fact]
    public void Ohne_Einstellung_gilt_die_Sportvorlage()
    {
        var p = Vereinsprofil.Aus("SC26 Greven", null);
        p.Vorlage.Regeltermin.ShouldBe("Training");
        p.Turniere.ShouldBeTrue();
    }

    [Fact]
    public void Einstellung_ueberschreibt_die_Vorlage()
    {
        var p = Vereinsprofil.Aus("Musikverein Auental", new Vereinseinstellung { Art = Vereinsart.Musik, StimmrechtAb = 14, Turniere = true });
        p.Vorlage.Regeltermin.ShouldBe("Probe");
        p.Gliederung.ShouldBe("Register und Gruppen");
        p.StimmrechtAb.ShouldBe(14);
        p.SelbstbedienungAb.ShouldBe(16);
        p.Turniere.ShouldBeTrue();   // Wertungsspiele
    }

    [Fact]
    public void Zustellung_wartet_bis_zum_letzten_Versuch()
    {
        var versuche = Enumerable.Range(0, 4).Select(_ => new Zustellversuch { Erfolgreich = false }).ToList();
        Zustellregel.Stand(versuche).ShouldBe(Zustellstand.Wartet);
        versuche.Add(new Zustellversuch { Erfolgreich = false });
        Zustellregel.Stand(versuche).ShouldBe(Zustellstand.Fehlgeschlagen);
        Zustellregel.Stand([new Zustellversuch { Erfolgreich = false }, new Zustellversuch { Erfolgreich = true }]).ShouldBe(Zustellstand.Zugestellt);
    }
}
