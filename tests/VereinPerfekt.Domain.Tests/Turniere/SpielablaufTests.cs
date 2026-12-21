using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Tests.Turniere;

public class SpielablaufTests
{
    private static readonly DateTimeOffset Zehn = new(2026, 5, 23, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Dauer = TimeSpan.FromMinutes(12), Wechsel = TimeSpan.FromMinutes(3);

    private static DateTimeOffset M(double minuten) => Zehn.AddMinutes(minuten);

    private static Spielverlauf V(params (Ablaufart, double)[] e) => Spielverlauf.Berechnen(e.Select(x => (x.Item1, M(x.Item2))));

    [Fact]
    public void Unterbrechungen_zaehlen_nicht_zur_Spielzeit()
    {
        var v = V((Ablaufart.Anpfiff, 1), (Ablaufart.Unterbrechung, 5), (Ablaufart.Fortsetzung, 9));
        (v.Unterbrochen, v.Uhr(M(10.5))).ShouldBe((false, "5:30"));
        V((Ablaufart.Anpfiff, 1), (Ablaufart.Unterbrechung, 5)).Uhr(M(30)).ShouldBe("4:00");
        var ende = V((Ablaufart.Anpfiff, 1), (Ablaufart.Unterbrechung, 5), (Ablaufart.Fortsetzung, 9), (Ablaufart.Abpfiff, 17));
        (ende.Angepfiffen, ende.Beendet, ende.Spielzeit(M(99))).ShouldBe((M(1), M(17), TimeSpan.FromMinutes(12)));
    }

    [Fact]
    public void Zuruecknehmen_und_doppelte_Meldungen()
    {
        V((Ablaufart.Anpfiff, 1), (Ablaufart.Ruecknahme, 2)).ShouldBe(Spielverlauf.Leer);
        V((Ablaufart.Anpfiff, 1), (Ablaufart.Ruecknahme, 2), (Ablaufart.Anpfiff, 4)).Angepfiffen.ShouldBe(M(4));
        V((Ablaufart.Anpfiff, 1), (Ablaufart.Anpfiff, 3)).Angepfiffen.ShouldBe(M(1));
        V((Ablaufart.Fortsetzung, 1)).ShouldBe(Spielverlauf.Leer);
    }

    [Fact]
    public void Verzug_schiebt_die_folgenden_Spiele_bis_eine_Pause_ihn_aufholt()
    {
        var spiele = new[] { (0d, V((Ablaufart.Anpfiff, 8))), (15, Spielverlauf.Leer), (30, Spielverlauf.Leer), (60, Spielverlauf.Leer) }
            .Select(x => new Feldspiel(Guid.NewGuid(), M(x.Item1), false, x.Item2)).ToList();
        var v = Spielverzug.Berechnen(spiele, Dauer, Wechsel, M(10));   // noch 10 Minuten zu spielen, frei ab 23
        v.GetValueOrDefault(spiele[1].Id).ShouldBe(M(25));
        v.GetValueOrDefault(spiele[2].Id).ShouldBe(M(40));   // 38 aufgerundet
        v.ShouldNotContainKey(spiele[3].Id);
        v.ShouldNotContainKey(spiele[0].Id);
    }

    [Fact]
    public void Im_Plan_und_bei_liegen_gebliebenem_Turnier_gibt_es_keine_Vorhersage()
    {
        var spiele = new[] { new Feldspiel(Guid.NewGuid(), M(0), false, Spielverlauf.Leer) };
        Spielverzug.Berechnen(spiele, Dauer, Wechsel, M(-30)).ShouldBeEmpty();
        Spielverzug.Berechnen(spiele, Dauer, Wechsel, M(2)).ShouldBeEmpty();
        Spielverzug.Berechnen(spiele, Dauer, Wechsel, M(7)).Values.ShouldBe([M(10)]);
        Spielverzug.Berechnen(spiele, Dauer, Wechsel, M(24 * 60)).ShouldBeEmpty();
        Spielverzug.Berechnen([], Dauer, Wechsel, M(0)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("SV Auental", "SVA")]
    [InlineData("SC26 Greven II", "SCG")]
    [InlineData("SG Brückenhain", "SGB")]
    [InlineData("Übungsgruppe 3", "Ü")]
    [InlineData("09", "?")]
    public void Kuerzel_aus_dem_Vereinsnamen(string name, string kuerzel) => Zeichenregeln.Kuerzel(name).ShouldBe(kuerzel);

    [Fact]
    public void Schrift_ist_auf_jeder_Vorgabefarbe_lesbar()
    {
        Zeichenregeln.HelleSchrift("#ffc940").ShouldBeFalse();
        Zeichenregeln.HelleSchrift("#1f4e8c").ShouldBeTrue();
        foreach (var name in Enumerable.Range(0, 50).Select(i => $"Verein {i}"))
        {
            var farbe = Zeichenregeln.Vorgabe(name);
            (Zeichenregeln.Gueltig(farbe), Zeichenregeln.HelleSchrift(farbe)).ShouldBe((true, true));
        }

        Zeichenregeln.Gueltig("#12345g").ShouldBeFalse();
    }
}
