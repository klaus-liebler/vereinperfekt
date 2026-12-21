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
}
