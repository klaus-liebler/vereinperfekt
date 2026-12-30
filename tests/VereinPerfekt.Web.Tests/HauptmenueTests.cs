using System.Security.Claims;
using Shouldly;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Web.Components.Layout;
using Xunit;

namespace VereinPerfekt.Web.Tests;

public sealed class HauptmenueTests
{
    private static ClaimsPrincipal Person(params Rolle[] rollen) => new(new ClaimsIdentity(rollen.Select(r => new Claim(ClaimTypes.Role, r.ToString())), "Test"));

    [Fact]
    public void Ohne_Funktion_gibt_es_die_kurze_Leiste()
    {
        Hauptmenue.Verwaltet(Person()).ShouldBeFalse();
        Hauptmenue.Fuer(Person()).Count(p => p.Gruppe.Length == 0).ShouldBe(4);
        Hauptmenue.Fuer(Person()).ShouldNotContain(p => p.Ziel == "finanzen");
    }

    [Fact]
    public void Jede_Rolle_sieht_nur_ihre_Punkte()
    {
        Hauptmenue.Fuer(Person(Rolle.Uebungsleitung)).ShouldNotContain(p => p.Ziel == "finanzen" || p.Ziel == "postausgang");
        Hauptmenue.Fuer(Person(Rolle.Kassenwart)).ShouldContain(p => p.Ziel == "finanzen");
        Hauptmenue.Fuer(Person(Rolle.Kassenpruefung)).ShouldContain(p => p.Ziel == "finanzen/pruefung");
        Hauptmenue.Fuer(Person(Rolle.Geschaeftsfuehrung)).ShouldContain(p => p.Ziel == "postausgang");
        Hauptmenue.Fuer(Person(Rolle.Abteilungsleitung)).ShouldContain(p => p.Ziel == "rundschreiben");
    }

    [Fact]
    public void Gesperrtes_nennt_die_zustaendigen_Rollen_und_steht_nicht_zugleich_im_Menue()
    {
        var trainerin = Person(Rolle.Uebungsleitung);
        var gesperrt = Hauptmenue.Gesperrt(trainerin);
        gesperrt.Single(g => g.Titel == "Finanzen").Grund.ShouldBe("nur für Vorstand, Geschäftsführung, Kassenwart");
        gesperrt.Select(g => g.Titel).Intersect(Hauptmenue.Fuer(trainerin).Select(p => p.Titel)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("finanzen/offen?x=1", "finanzen/offen")]
    [InlineData("finanzen/jahr", "finanzen")]
    [InlineData("finanzen/kasse", "finanzen/kasse")]
    [InlineData("personen/4711", "mitglieder")]
    [InlineData("hilfe", null)]
    public void Hervorgehoben_ist_genau_der_passendste_Punkt(string pfad, string? ziel) =>
        Hauptmenue.Aktiv(Hauptmenue.Fuer(Person(Rolle.Geschaeftsfuehrung)), pfad)?.Ziel.ShouldBe(ziel);
}
