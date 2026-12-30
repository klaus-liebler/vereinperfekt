using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Tests.Verein;

public class TerminbegriffeTests
{
    private static readonly DateOnly Tag = new(2026, 12, 19);
    private static readonly Terminbegriff Training = Profilvorlage.Fuer(Vereinsart.Sport).Termin;
    private static readonly Terminbegriff Probe = Profilvorlage.Fuer(Vereinsart.Musik).Termin;
    private static readonly Terminbegriff Abend = new("Übungsabend", "Übungsabende", Wortartikel.Der);
    private static readonly (Guid Verein, Guid Musik, Guid Orchester, Guid Blech, Guid Sport, Guid Vorstand) Id = (Ids.Neu(), Ids.Neu(), Ids.Neu(), Ids.Neu(), Ids.Neu(), Ids.Neu());

    private static Einheitsangaben E(Guid id, Guid? ueber, Einheitsart art = Einheitsart.Gruppe, Terminbegriff? termin = null, DateOnly? von = null, DateOnly? bis = null) =>
        new() { EinheitId = id, UebergeordneteEinheitId = ueber, Art = art, Termin = termin, GueltigVon = von ?? new(2000, 1, 1), GueltigBis = bis };

    private static Terminbegriffe Baum(Terminbegriff? verein, params Einheitsangaben[] weitere) => new(
        [E(Id.Verein, null, Einheitsart.Verein, verein), E(Id.Orchester, Id.Musik), E(Id.Blech, Id.Orchester), E(Id.Sport, Id.Verein, Einheitsart.Abteilung), E(Id.Vorstand, Id.Verein, Einheitsart.Gremium), .. weitere], []);

    [Fact]
    public void Erbt_ueber_mehrere_Ebenen_bis_zur_Vorgabe_der_Vereinsart()
    {
        var b = Baum(null, E(Id.Musik, Id.Verein, Einheitsart.Abteilung, Probe));
        (b.Fuer(Id.Blech, Tag), b.Fuer(Id.Musik, Tag), b.Fuer(Id.Sport, Tag), b.Verein(Tag)).ShouldBe((Probe, Probe, Training, Training));
        Baum(Abend, E(Id.Musik, Id.Verein)).Fuer(Id.Blech, Tag).ShouldBe(Abend);
        new Terminbegriffe([E(Id.Verein, null, Einheitsart.Verein), E(Id.Sport, Id.Verein)], [new() { Art = Vereinsart.Partei }]).Fuer(Id.Sport, Tag).Einzahl.ShouldBe("Sitzung");
        b.Fuer(Ids.Neu(), Tag).ShouldBe(Training);
    }

    [Fact]
    public void Gilt_ab_dem_Tag_der_Aenderung_auch_nach_einer_Umgliederung()
    {
        var b = Baum(null, E(Id.Musik, Id.Verein, Einheitsart.Abteilung, null, bis: Tag), E(Id.Musik, Id.Verein, Einheitsart.Abteilung, Probe, Tag));
        (b.Fuer(Id.Blech, Tag.AddDays(-1)), b.Fuer(Id.Blech, Tag)).ShouldBe((Training, Probe));

        // Die Gruppe beginnt erst und heißt vorher schon so; der Kreis im Baum endet
        var neu = Ids.Neu();
        Baum(null, E(Id.Musik, Id.Verein), E(neu, Id.Musik, termin: Abend, von: Tag.AddDays(9))).Fuer(neu, Tag).ShouldBe(Abend);
        Baum(null, E(Id.Musik, Id.Blech)).Fuer(Id.Blech, Tag).ShouldBe(Training);
    }

    [Fact]
    public void Mehrere_Einheiten_teilen_eine_Bezeichnung_oder_es_gilt_die_des_Vereins()
    {
        var b = Baum(Abend, E(Id.Musik, Id.Verein, Einheitsart.Abteilung, Probe));
        b.Gemeinsam([Id.Verein, Id.Orchester, Id.Blech, Id.Vorstand], Tag).ShouldBe(Probe);
        b.Gemeinsam([Id.Orchester, Id.Sport], Tag).ShouldBe(Abend);
        b.Gemeinsam([], Tag).ShouldBe(Abend);
        b.Alle(Tag).ShouldBe([Abend, Probe]);
    }
}
