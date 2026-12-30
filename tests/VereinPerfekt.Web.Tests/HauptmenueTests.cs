using System.Security.Claims;
using Shouldly;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Web.Components.Layout;
using Xunit;

namespace VereinPerfekt.Web.Tests;

public sealed class HauptmenueTests
{
    private static readonly Terminbegriff Training = Profilvorlage.Fuer(Vereinsart.Sport).Termin;

    private static ClaimsPrincipal Person(params Rolle[] rollen) => new(new ClaimsIdentity(rollen.Select(r => new Claim(ClaimTypes.Role, r.ToString())), "Test"));

    [Fact]
    public void Ohne_Funktion_gibt_es_die_kurze_Leiste()
    {
        Hauptmenue.Verwaltet(Person()).ShouldBeFalse();
        Hauptmenue.Fuer(Person(), Training).Count(p => p.Gruppe.Length == 0).ShouldBe(4);
        Hauptmenue.Fuer(Person(), Training).ShouldNotContain(p => p.Ziel == "finanzen");
    }

    [Fact]
    public void Der_Verein_nennt_seine_Termine_selbst()
    {
        var probe = Profilvorlage.Fuer(Vereinsart.Musik).Termin;
        Hauptmenue.Fuer(Person(Rolle.Uebungsleitung), probe).Single(p => p.Ziel == "regeltermin").ShouldSatisfyAllConditions(p => p.Titel.ShouldBe("Proben"), p => p.Gruppe.ShouldBe("Termine und Ressourcen"));
        Hauptmenue.Fuer(Person(), probe).Single(p => p.Ziel == "regeltermin").Titel.ShouldBe("Proben");
        Hauptmenue.Fuer(Person(), Training).Single(p => p.Ziel == "regeltermin").Titel.ShouldBe("Training");
        Hauptmenue.Fuer(Person(), new("Übungsabend", "Übungsabende", Wortartikel.Der)).Single(p => p.Ziel == "regeltermin").Titel.ShouldBe("Übungsabende");
    }

    [Fact]
    public void Turniere_und_Auswaerts_gehoeren_zu_den_Veranstaltungen()
    {
        string[] ziele = ["veranstaltungen", "turniere", "auswaerts", "ergebnisse"];
        var leitung = Hauptmenue.Fuer(Person(Rolle.Geschaeftsfuehrung), Training);
        leitung.Where(p => p.Gruppe == "Veranstaltungen").Select(p => p.Ziel).ShouldBe(ziele);
        leitung.Select(p => p.Gruppe).Distinct().ShouldBe(["Übersicht", "Mitglieder", "Termine und Ressourcen", "Veranstaltungen", "Vereinsleben", "Geld", "Material", "Verwaltung", "Für mich"]);
        Hauptmenue.Fuer(Person(), Training).Select(p => p.Ziel).SkipWhile(z => z != ziele[0]).Take(4).ShouldBe(ziele);
    }

    [Fact]
    public void Eine_Seite_fuer_Jahrestage_heisst_wie_das_was_man_dort_sieht()
    {
        string[] Titel(params Rolle[] rollen) => [.. Hauptmenue.Fuer(Person(rollen), Training).Where(p => p.Ziel == "jahrestage").Select(p => p.Titel)];
        Titel(Rolle.Geschaeftsfuehrung, Rolle.Uebungsleitung).ShouldBe(["Ehrungen und Jahrestage"]);
        Titel(Rolle.Uebungsleitung).ShouldBe(["Geburtstage"]);
        Titel().ShouldBe(["Geburtstage"]);
        Hauptmenue.Gesperrt(Person(Rolle.Uebungsleitung)).ShouldNotContain(g => g.Titel.Contains("Ehrungen"));
        Titel(Rolle.Kassenwart).ShouldBeEmpty();
    }

    [Fact]
    public void Ferien_stehen_in_der_Verwaltung_bei_allen_die_sie_eintragen()
    {
        foreach (var rolle in new[] { Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung })
        {
            Hauptmenue.Fuer(Person(rolle), Training).Single(p => p.Ziel == "verwaltung/ferien").Gruppe.ShouldBe("Verwaltung");
        }

        Hauptmenue.Fuer(Person(), Training).ShouldNotContain(p => p.Titel == "Ferien");
    }

    [Fact]
    public void Jede_Rolle_sieht_nur_ihre_Punkte()
    {
        Hauptmenue.Fuer(Person(Rolle.Uebungsleitung), Training).ShouldNotContain(p => p.Ziel == "finanzen" || p.Ziel == "postausgang");
        Hauptmenue.Fuer(Person(Rolle.Kassenwart), Training).ShouldContain(p => p.Ziel == "finanzen");
        Hauptmenue.Fuer(Person(Rolle.Kassenpruefung), Training).ShouldContain(p => p.Ziel == "finanzen/pruefung");
        Hauptmenue.Fuer(Person(Rolle.Geschaeftsfuehrung), Training).ShouldContain(p => p.Ziel == "postausgang");
        Hauptmenue.Fuer(Person(Rolle.Abteilungsleitung), Training).ShouldContain(p => p.Ziel == "rundschreiben");
    }

    [Fact]
    public void Gesperrtes_nennt_die_zustaendigen_Rollen_und_steht_nicht_zugleich_im_Menue()
    {
        var trainerin = Person(Rolle.Uebungsleitung);
        var gesperrt = Hauptmenue.Gesperrt(trainerin);
        gesperrt.Single(g => g.Titel == "Finanzen").Grund.ShouldBe("nur für Vorstand, Geschäftsführung, Kassenwart");
        gesperrt.Select(g => g.Titel).Intersect(Hauptmenue.Fuer(trainerin, Training).Select(p => p.Titel)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("finanzen/offen?x=1", "finanzen/offen")]
    [InlineData("finanzen/jahr", "finanzen")]
    [InlineData("finanzen/kasse", "finanzen/kasse")]
    [InlineData("personen/4711", "mitglieder")]
    [InlineData("hilfe", null)]
    public void Hervorgehoben_ist_genau_der_passendste_Punkt(string pfad, string? ziel) =>
        Hauptmenue.Aktiv(Hauptmenue.Fuer(Person(Rolle.Geschaeftsfuehrung), Training), pfad)?.Ziel.ShouldBe(ziel);
}
