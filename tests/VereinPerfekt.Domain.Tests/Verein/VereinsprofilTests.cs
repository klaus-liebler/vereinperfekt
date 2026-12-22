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
}
