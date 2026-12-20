using Shouldly;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Tests.Finanzen;

public class PflichtstundenrechnerTests
{
    private static readonly Pflichtstundensatz[] Saetze =
    [
        new() { Status = Mitgliedsstatus.Aktiv, AbAlter = 16, Minuten = 480 }, new() { Status = Mitgliedsstatus.Aktiv, AbAlter = 65, Minuten = 0 },
        new() { Status = Mitgliedsstatus.Passiv, AbAlter = 18, Minuten = 120 },
    ];

    private static List<Mitgliedsstatus?> Monate(int aktiv, int passiv = 0) =>
        [.. Enumerable.Repeat((Mitgliedsstatus?)Mitgliedsstatus.Aktiv, aktiv), .. Enumerable.Repeat((Mitgliedsstatus?)Mitgliedsstatus.Passiv, passiv), .. Enumerable.Repeat((Mitgliedsstatus?)null, 12 - aktiv - passiv)];

    [Theory]
    [InlineData(12, 0, 30, 480)]
    [InlineData(12, 0, 15, 0)]
    [InlineData(12, 0, 65, 0)]
    [InlineData(3, 0, 16, 120)]
    [InlineData(6, 6, 40, 300)]
    [InlineData(0, 1, 40, 10)]
    [InlineData(0, 0, 40, 0)]
    public void Soll_zaehlt_Monate_Status_und_Altersstufe(int aktiv, int passiv, int alter, int soll) =>
        Pflichtstundenrechner.Soll(Saetze, Monate(aktiv, passiv), alter).ShouldBe(soll);

    [Fact]
    public void Familie_gleicht_aus_aber_nur_im_Haushalt_und_nur_mit_dem_Ueberschuss()
    {
        var (haus, a, b, c, allein) = (Guid.NewGuid(), new Guid(1, 0, 0, new byte[8]), new Guid(2, 0, 0, new byte[8]), new Guid(3, 0, 0, new byte[8]), Guid.NewGuid());
        Stundenstand[] staende = [new(b, 480, 0, haus), new(a, 480, 240, haus), new(c, 0, 300, haus), new(allein, 480, 600, null)];
        var gemeinsam = Pflichtstundenrechner.Fehlend(staende, true);
        (gemeinsam[a], gemeinsam[b], gemeinsam[c], gemeinsam[allein]).ShouldBe((0, 420, 0, 0));
        var einzeln = Pflichtstundenrechner.Fehlend(staende, false);
        (einzeln[a], einzeln[b]).ShouldBe((240, 480));
    }

    [Theory]
    [InlineData(60, 1200, 1200)]
    [InlineData(50, 1250, 1042)]
    [InlineData(0, 1200, 0)]
    public void Ersatz_rundet_auf_Cent(int minuten, long satz, long cent) => Pflichtstundenrechner.Ersatz(minuten, satz).ShouldBe(cent);
}
