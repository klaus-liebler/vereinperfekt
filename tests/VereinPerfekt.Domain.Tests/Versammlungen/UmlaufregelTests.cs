using Shouldly;
using VereinPerfekt.Domain.Versammlungen;
using Xunit;

namespace VereinPerfekt.Domain.Tests.Versammlungen;

public class UmlaufregelTests
{
    [Theory]
    [InlineData(5, 0, 5, false, true)]
    [InlineData(4, 0, 5, false, false)]
    [InlineData(3, 2, 5, true, true)]
    [InlineData(2, 0, 4, true, false)]
    [InlineData(0, 0, 0, false, false)]
    public void Umlauf_braucht_alle_oder_die_Haelfte_aller_Stimmberechtigten(int ja, int nein, int alle, bool mitMehrheit, bool gefasst) =>
        Umlaufregel.Gefasst(ja, nein, alle, mitMehrheit).ShouldBe(gefasst);
}
