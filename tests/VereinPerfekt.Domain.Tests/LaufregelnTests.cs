using VereinPerfekt.Domain.Laeufe;

namespace VereinPerfekt.Domain.Tests;

public class LaufregelnTests
{
    [Theory]
    [InlineData(Laufwertung.Frauen, 2020, "WU8")]
    [InlineData(Laufwertung.Maenner, 2018, "MU10")]
    [InlineData(Laufwertung.Frauen, 2007, "WU20")]
    [InlineData(Laufwertung.Maenner, 2006, "MHK")]
    [InlineData(Laufwertung.Offen, 1997, "XHK")]
    [InlineData(Laufwertung.Frauen, 1996, "W30")]
    [InlineData(Laufwertung.Maenner, 1982, "M40")]
    [InlineData(Laufwertung.Frauen, 1930, "W85")]
    public void Altersklasse_zaehlt_das_Alter_im_Jahr(Laufwertung wertung, int jahrgang, string klasse) =>
        Laufregeln.Klasse(wertung, Startart.ZuFuss, jahrgang, 2026).ShouldBe(klasse);

    [Fact]
    public void Gleiche_Zeit_gleicher_Platz_und_jede_Wertung_fuer_sich()
    {
        static Wertungszeile Z(int? ms, Laufwertung w = Laufwertung.Frauen, Startart a = Startart.ZuFuss, Zielstand s = Zielstand.ImZiel, int jahr = 1990) => new(Guid.NewGuid(), w, a, jahr, s, ms);
        Wertungszeile[] zeilen = [Z(100), Z(100), Z(120, jahr: 1980), Z(90, Laufwertung.Maenner), Z(50, a: Startart.Rollstuhl), Z(null, s: Zielstand.Aufgegeben), Z(null)];
        var p = Laufregeln.Plaetze(zeilen, 2026);
        zeilen.Select(z => p.GetValueOrDefault(z.StartId)).ShouldBe([new(1, 1), new(1, 1), new(3, 1), new(1, 1), new(1, 1), null, null]);
    }

    [Fact]
    public void Guenstigster_passender_Preis()
    {
        Startpreis[] preise = [new() { BetragCent = 1200 }, new() { BetragCent = 1000, Bis = new(2026, 5, 1) }, new() { BetragCent = 600, BisAlter = 17 }];
        Laufregeln.Preis(preise, new(2026, 5, 1), 1990, 2026).ShouldBe(1000);
        Laufregeln.Preis(preise, new(2026, 5, 2), 1990, 2026).ShouldBe(1200);
        Laufregeln.Preis(preise, new(2026, 4, 1), 2009, 2026).ShouldBe(600);
        Laufregeln.Preis([], new(2026, 4, 1), 2009, 2026).ShouldBe(0);
        Laufregeln.Preis([preise[1]], new(2026, 6, 1), 1990, 2026).ShouldBeNull();
    }

    [Theory]
    [InlineData("42:07", "42:07")]
    [InlineData("1:02:33", "1:02:33")]
    [InlineData("42:07,4", "42:08")]
    [InlineData("62:33", "1:02:33")]
    [InlineData("42:60", null)]
    [InlineData("1:60:00", null)]
    [InlineData("-1:00", null)]
    [InlineData("4207", null)]
    [InlineData("0:00", null)]
    public void Zeiten_lesen_und_schreiben(string text, string? erwartet) => (Laufregeln.ZeitLesen(text) is { } ms ? Laufregeln.Zeit(ms) : null).ShouldBe(erwartet);

    [Fact]
    public void Kinder_bleiben_oeffentlich_ohne_Platz()
    {
        Laufregeln.PlatzOeffentlich(true, 2015, 2026).ShouldBeFalse();
        Laufregeln.PlatzOeffentlich(true, 2014, 2026).ShouldBeTrue();
        Laufregeln.PlatzOeffentlich(false, 1990, 2026).ShouldBeFalse();
        Laufregeln.KannMinderjaehrigSein(2008, 2026).ShouldBeTrue();
    }
}
