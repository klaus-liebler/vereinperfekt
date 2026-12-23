using VereinPerfekt.Domain.Finanzen;

namespace VereinPerfekt.Domain.Tests.Finanzen;

public class TerminbeitragsrechnerTests
{
    private static readonly DateOnly[] Tage = [new(2026, 11, 6), new(2026, 10, 2), new(2026, 10, 9), new(2026, 10, 16)];

    [Theory]
    [InlineData(null, null, 0, 800)]
    [InlineData(500, null, 0, 700)]    // Oktober gedeckelt, November nicht
    [InlineData(null, 1000, 400, 600)] // im Jahr sind nur noch 6 € frei
    [InlineData(null, 1000, 1200, 0)]  // Höchstbetrag später gesenkt: nie negativ
    [InlineData(500, 650, 0, 650)]
    public void Betrag_mit_Hoechstbetraegen(int? monat, int? jahr, long schon, long erwartet) =>
        Terminbeitragsrechner.Betrag(new() { BetragCent = 200, MonatHoechstensCent = monat, JahrHoechstensCent = jahr }, Tage, schon).ShouldBe(erwartet);

    [Fact]
    public void Text_nennt_alle_Tage_und_bleibt_kurz_genug()
    {
        var satz = new Terminbeitrag { BetragCent = 200 };
        Terminbeitragsrechner.Text("Orchester", satz, Tage, 800).ShouldBe("Orchester: 4 Termine je 2,00 € (2., 9., 16. Okt; 6. Nov)");
        Terminbeitragsrechner.Text("Orchester", satz, [Tage[0]], 100).ShouldBe("Orchester: 1 Termin je 2,00 € (6. Nov), Höchstbetrag erreicht");
        var viele = Enumerable.Range(0, 92).Select(new DateOnly(2026, 10, 1).AddDays).SelectMany(t => new[] { t, t }).ToList();
        Terminbeitragsrechner.Text("Orchester", satz, viele, 36800).ShouldBe("Orchester: 184 Termine je 2,00 €");
        Terminbeitragsrechner.Text(new string('x', 400), satz, viele, 36800).Length.ShouldBe(Terminbeitragsrechner.TextHoechstens);
    }
}
