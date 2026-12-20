using VereinPerfekt.Domain.Fundbuero;

namespace VereinPerfekt.Domain.Tests.Fundbuero;

public class FundabgleichTests
{
    private static readonly DateTimeOffset Tag = new(2026, 5, 23, 10, 0, 0, TimeSpan.Zero);

    private static Fundsache F(Fundkategorie k, string beschreibung, double tageNachVerlust, Guid? turnier = null) =>
        new() { Kategorie = k, Beschreibung = beschreibung, Fundort = "Halle", GefundenAm = Tag.AddDays(tageNachVerlust), VeranstaltungId = turnier };

    [Fact]
    public void Gleiche_Kategorie_gemeinsame_Woerter_Naehe_und_Turnier_ergeben_die_Reihenfolge()
    {
        var turnier = Guid.NewGuid();
        var verlust = new Verlustmeldung { Kategorie = Fundkategorie.Kleidung, Beschreibung = "Schwarze Trainingsjacke Größe 140", VerlorenAm = Tag, VeranstaltungId = turnier };
        var passend = F(Fundkategorie.Kleidung, "Trainingsjacke schwarz, Größe 140", 0.5, turnier);
        var aehnlich = F(Fundkategorie.Kleidung, "Rote Mütze", 1);
        var spaet = F(Fundkategorie.Kleidung, "Trainingsjacke", 40);
        var frueher = F(Fundkategorie.Kleidung, "Trainingsjacke", -3);
        var andereKategorie = F(Fundkategorie.Trinkflasche, "Schwarze Trainingsjacke", 0);

        var treffer = Fundabgleich.Treffer(verlust, [aehnlich, spaet, frueher, andereKategorie, passend]);

        treffer.Select(t => t.FundsacheId).ShouldBe([passend.Id, aehnlich.Id]);
        treffer[0].Punkte.ShouldBe(10 + 3 * 5 + 5 + 10); // trainingsjacke, größe, 140 (nicht „schwarze“ ↔ „schwarz“)
        treffer[0].Grund.ShouldContain("gleiche Veranstaltung");
        treffer[1].Punkte.ShouldBe(15);
    }

    [Fact]
    public void Fuellwoerter_zaehlen_nicht_und_Hilfsmittel_sind_dringende_Wertsachen()
    {
        var verlust = new Verlustmeldung { Kategorie = Fundkategorie.Sonstiges, Beschreibung = "eine Tasche mit dem Logo", VerlorenAm = Tag };
        var fund = F(Fundkategorie.Sonstiges, "Eine Tasche mit Aufdruck", 5);

        Fundabgleich.Treffer(verlust, [fund]).Single().Punkte.ShouldBe(15); // nur „tasche“

        Fundregeln.Wertsache(Fundkategorie.Hilfsmittel).ShouldBeTrue();
        Fundregeln.Dringend(Fundkategorie.Hilfsmittel).ShouldBeTrue();
        Fundregeln.Wertsache(Fundkategorie.Trinkflasche).ShouldBeFalse();
    }
}
