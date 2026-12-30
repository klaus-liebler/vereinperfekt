using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Tests.Verein;

public class VereinsprofilTests
{
    [Fact]
    public void Ohne_Einstellung_gilt_die_Sportvorlage()
    {
        var p = Vereinsprofil.Aus("SC26 Greven", null);
        p.Vorlage.Termin.Einzahl.ShouldBe("Training");
        p.Turniere.ShouldBeTrue();
    }

    [Fact]
    public void Einstellung_ueberschreibt_die_Vorlage()
    {
        var p = Vereinsprofil.Aus("Musikverein Auental", new Vereinseinstellung { Art = Vereinsart.Musik, StimmrechtAb = 14, Turniere = true });
        p.Vorlage.Termin.Einzahl.ShouldBe("Probe");
        p.Gliederung.ShouldBe("Register und Gruppen");
        p.StimmrechtAb.ShouldBe(14);
        p.SelbstbedienungAb.ShouldBe(16);
        p.Turniere.ShouldBeTrue();   // Wertungsspiele
    }

    [Theory]
    [InlineData(Vereinsart.Sport, "Training", "zum Training", "beim Training", "zum nächsten Training", "jedem Training", "zum Probetraining", "Trainingsplan")]
    [InlineData(Vereinsart.Musik, "Proben", "zur Probe", "bei der Probe", "zur nächsten Probe", "jeder Probe", "zur Schnupperprobe", "Probenplan")]
    [InlineData(Vereinsart.Theater, "Proben", "zur Probe", "bei der Probe", "zur nächsten Probe", "jeder Probe", "zur Schnupperprobe", "Probenplan")]
    [InlineData(Vereinsart.Partei, "Sitzungen", "zur Sitzung", "bei der Sitzung", "zur nächsten Sitzung", "jeder Sitzung", "zur Schnuppersitzung", "Ablaufplan")]
    public void Vorgabe_je_Grundart_beugt_richtig(Vereinsart art, string ueberschrift, string zu, string bei, string naechste, string jedem, string schnuppern, string plan)
    {
        var t = Vereinsprofil.Aus("Verein", new Vereinseinstellung { Art = art }).Termin;
        (t.Ueberschrift, t.Zu(), t.Bei, t.Zu("nächsten"), t.Jedem, t.ZumSchnuppern, t.Plan).ShouldBe((ueberschrift, zu, bei, naechste, jedem, schnuppern, plan));
    }

    [Fact]
    public void Eigene_Bezeichnung_geht_vor()
    {
        var p = Vereinsprofil.Aus("Verein", new Vereinseinstellung { Art = Vereinsart.Sport, Terminname = "Übungsabend", Terminmehrzahl = "Übungsabende", Terminartikel = Wortartikel.Der });
        (p.Termin.Ueberschrift, p.Termin.Werfall, p.Termin.Wemfall("ersten"), p.Termin.EinSchnuppern).ShouldBe(("Übungsabende", "der Übungsabend", "dem ersten Übungsabend", "ein Schnupperübungsabend"));
        new Terminbegriff("Offene Runde", "Offene Runden", Wortartikel.Die).ZumSchnuppern.ShouldBe("zum Schnuppertermin");
    }
}
