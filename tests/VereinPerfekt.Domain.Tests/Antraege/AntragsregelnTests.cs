using VereinPerfekt.Domain.Antraege;

namespace VereinPerfekt.Domain.Tests.Antraege;

public class AntragsregelnTests
{
    [Theory]
    [InlineData("https://www.verein.example.org/mitmachen?x=1", "https://www.verein.example.org")]
    [InlineData("WWW.Verein.Example.org", "https://www.verein.example.org")]
    [InlineData("http://localhost:8090/", "http://localhost:8090")]
    [InlineData("ftp://verein.example.org", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("  ", null)]
    public void Origin_normalisiert_auf_Schema_Host_und_Port(string adresse, string? erwartet) =>
        Antragsregeln.Origin(adresse).ShouldBe(erwartet);

    [Fact]
    public void Rechenaufgabe_gilt_nur_mit_passender_Loesung()
    {
        var loesung = Rechenaufgabe.Loesen("aufgabe-1", 8);
        Rechenaufgabe.Geloest("aufgabe-1", loesung, 8).ShouldBeTrue();
        Rechenaufgabe.Geloest("aufgabe-1", "", 8).ShouldBeFalse();
        Rechenaufgabe.Geloest("aufgabe-1", new string('1', 21), 8).ShouldBeFalse();
        // Mit 16 Bits findet der Browser die Lösung im Mittel nach 65 536 Versuchen; ein Zufallstreffer ist selten.
        Enumerable.Range(0, 50).Count(i => Rechenaufgabe.Geloest("aufgabe-1", i.ToString(System.Globalization.CultureInfo.InvariantCulture))).ShouldBeLessThan(2);
    }
}
