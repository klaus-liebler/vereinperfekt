using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Tests;

public class ZahlwortTests
{
    [Theory]
    [InlineData(100, "ein Euro")]
    [InlineData(50, "null Euro und fünfzig Cent")]
    [InlineData(2101, "einundzwanzig Euro und ein Cent")]
    [InlineData(10100, "einhunderteins Euro")]
    [InlineData(1700, "siebzehn Euro")]
    [InlineData(17150, "einhunderteinundsiebzig Euro und fünfzig Cent")]
    [InlineData(100_000, "eintausend Euro")]
    [InlineData(2_130_100, "einundzwanzigtausenddreihunderteins Euro")]
    [InlineData(10_100_000, "einhunderteintausend Euro")]
    [InlineData(99_999_900, "neunhundertneunundneunzigtausendneunhundertneunundneunzig Euro")]
    public void Betrag_in_Worten(long cent, string wort) => Zahlwort.Euro(cent).ShouldBe(wort);

    [Fact]
    public void Null_und_zu_hohe_Betraege_gehen_nicht()
    {
        Should.Throw<FachlicherFehler>(() => Zahlwort.Euro(0));
        Should.Throw<FachlicherFehler>(() => Zahlwort.Euro(100_000_000));
    }
}
