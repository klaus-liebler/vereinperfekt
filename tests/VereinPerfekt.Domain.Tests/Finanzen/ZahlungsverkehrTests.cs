using Shouldly;
using VereinPerfekt.Domain.Finanzen;
using Xunit;

namespace VereinPerfekt.Domain.Tests.Finanzen;

public class ZahlungsverkehrTests
{
    [Theory]
    [InlineData("DE89 3704 0044 0532 0130 00", true)]
    [InlineData("de89370400440532013000", true)]
    [InlineData("GB82 WEST 1234 5698 7654 32", true)]
    [InlineData("DE89370400440532013001", false)]
    [InlineData("DE8937040044053201300", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Iban_mit_Pruefziffer(string? iban, bool gueltig) => Iban.Gueltig(iban).ShouldBe(gueltig);

    [Theory]
    [InlineData("DE98ZZZ09999999999", true)]
    [InlineData("DE98ABC09999999999", true)]   // Geschäftsbereich zählt nicht mit
    [InlineData("DE98ZZZ09999999998", false)]
    [InlineData("DE98", false)]
    public void Glaeubiger_ID_mit_Pruefziffer(string id, bool gueltig) => Iban.GlaeubigerIdGueltig(id).ShouldBe(gueltig);

    [Fact]
    public void Bankgeschaeftstage()
    {
        // Karfreitag bis Ostermontag 2027: 26. bis 29. März
        Bankkalender.Ab(new(2027, 3, 26)).ShouldBe(new(2027, 3, 30));
        Bankkalender.Ab(new(2026, 12, 25)).ShouldBe(new(2026, 12, 28));
        Bankkalender.Geschaeftstag(new(2026, 10, 3)).ShouldBeFalse();    // Samstag
        Bankkalender.Geschaeftstag(new(2028, 10, 3)).ShouldBeTrue();     // nationaler Feiertag, Banken im Euroraum buchen
    }
}
