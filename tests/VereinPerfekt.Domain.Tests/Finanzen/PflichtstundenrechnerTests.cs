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

    private static readonly Guid Verein = new(1, 0, 0, new byte[8]), Tennis = new(2, 0, 0, new byte[8]), Reha = new(3, 0, 0, new byte[8]);

    private static Monatssoll? Monat(int alter, params (Guid, Mitgliedsstatus)[] dabei) => Pflichtstundenrechner.Monat(new Dictionary<Guid, IReadOnlyList<Pflichtstundensatz>>
    {
        [Verein] = Saetze, [Tennis] = [new() { Status = Mitgliedsstatus.Aktiv, AbAlter = 18, Minuten = 960 }], [Reha] = [],
    }, Verein, dabei, alter);

    private static IEnumerable<Monatssoll?> Monate(int alter, int aktiv, int passiv = 0) =>
        [.. Enumerable.Repeat(Monat(alter, (Verein, Mitgliedsstatus.Aktiv)), aktiv), .. Enumerable.Repeat(Monat(alter, (Verein, Mitgliedsstatus.Passiv)), passiv)];

    [Fact]
    public void Eigene_Regel_der_Abteilung_gilt_statt_der_des_Vereins()
    {
        var aktiv = Mitgliedsstatus.Aktiv;
        Monat(30, (Verein, aktiv), (Tennis, aktiv)).ShouldBe(new Monatssoll(960, Tennis));
        Monat(30, (Verein, aktiv), (Reha, aktiv)).ShouldBe(new Monatssoll(0, Reha));               // verlangt nichts, auch wenn der Verein es täte
        Monat(30, (Verein, aktiv), (Reha, aktiv), (Tennis, aktiv)).ShouldBe(new Monatssoll(960, Tennis));
        Monat(17, (Verein, aktiv), (Tennis, aktiv)).ShouldBe(new Monatssoll(0, Tennis));
        Monat(30, (Verein, aktiv), (Guid.NewGuid(), aktiv)).ShouldBe(new Monatssoll(480, Verein));
        Monat(30, (Tennis, aktiv)).ShouldBeNull();                                                  // nicht mehr im Verein

        // Halbes Jahr Verein (12 €), halbes Jahr Tennis (20 €): Satz nach Anteil am Soll
        Monatssoll?[] jahr = [.. Enumerable.Repeat(Monat(30, (Verein, aktiv)), 6), .. Enumerable.Repeat(Monat(30, (Verein, aktiv), (Tennis, aktiv)), 6)];
        Pflichtstundenrechner.Soll(jahr).ShouldBe(720);
        Math.Round(Pflichtstundenrechner.Satz(jahr, e => e == Verein ? 1200 : 2000), 2).ShouldBe(1733.33m);
    }

    [Theory]
    [InlineData(12, 0, 30, 480)]
    [InlineData(12, 0, 15, 0)]
    [InlineData(12, 0, 65, 0)]
    [InlineData(3, 0, 16, 120)]
    [InlineData(6, 6, 40, 300)]
    [InlineData(0, 1, 40, 10)]
    [InlineData(0, 0, 40, 0)]
    public void Soll_zaehlt_Monate_Status_und_Altersstufe(int aktiv, int passiv, int alter, int soll) =>
        Pflichtstundenrechner.Soll(Monate(alter, aktiv, passiv)).ShouldBe(soll);

    [Fact]
    public void Familie_gleicht_aus_aber_nur_im_Haushalt_und_nur_mit_dem_Ueberschuss()
    {
        var (haus, a, b, c, allein) = (Guid.NewGuid(), new Guid(1, 0, 0, new byte[8]), new Guid(2, 0, 0, new byte[8]), new Guid(3, 0, 0, new byte[8]), Guid.NewGuid());
        Stundenstand[] staende = [new(b, 480, 0, haus), new(a, 480, 240, haus), new(c, 0, 300, haus), new(allein, 480, 600, null)];
        var gemeinsam = Pflichtstundenrechner.Fehlend(staende);
        (gemeinsam[a], gemeinsam[b], gemeinsam[c], gemeinsam[allein]).ShouldBe((0, 420, 0, 0));
        var einzeln = Pflichtstundenrechner.Fehlend(staende.Select(s => s with { HaushaltId = null }));
        (einzeln[a], einzeln[b]).ShouldBe((240, 480));
    }

    [Theory]
    [InlineData(60, 1200, 1200)]
    [InlineData(50, 1250, 1042)]
    [InlineData(0, 1200, 0)]
    public void Ersatz_rundet_auf_Cent(int minuten, long satz, long cent) => Pflichtstundenrechner.Ersatz(minuten, satz).ShouldBe(cent);
}
