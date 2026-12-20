using VereinPerfekt.Domain.Sponsoring;

namespace VereinPerfekt.Domain.Tests.Sponsoring;

public class SponsoringregelnTests
{
    [Fact]
    public void Raten_ergeben_den_Jahresbetrag_und_angebrochene_Zeitraeume_anteilig()
    {
        var vierteljahr = Sponsoringregeln.Raten(new(2026, 1, 1), new(2027, 1, 1), 100001, Zahlungsrhythmus.Vierteljaehrlich);
        vierteljahr.Select(r => r.Ab).ShouldBe([new(2026, 1, 1), new(2026, 4, 1), new(2026, 7, 1), new(2026, 10, 1)]);
        vierteljahr.Sum(r => r.NettoCent).ShouldBe(100001);
        vierteljahr[^1].Bis.ShouldBe(new(2027, 1, 1));

        // 15 Monate jährlich: ein volles Jahr und drei Monate anteilig
        Sponsoringregeln.Raten(new(2026, 1, 1), new(2027, 4, 1), 120000, Zahlungsrhythmus.Jaehrlich).Select(r => r.NettoCent).ShouldBe([120000, 30000]);
        // Beginn am Monatsletzten: keine Lücke und keine Überschneidung
        var ultimo = Sponsoringregeln.Raten(new(2026, 1, 31), new(2027, 1, 31), 120000, Zahlungsrhythmus.Vierteljaehrlich);
        (ultimo.Sum(r => r.NettoCent), ultimo.Zip(ultimo.Skip(1)).All(p => p.First.Bis == p.Second.Ab)).ShouldBe((120000, true));
    }

    [Fact]
    public void Kontingent_zaehlt_nur_gleichzeitige_Vertraege()
    {
        (DateOnly, DateOnly?)[] vertraege = [(new(2026, 1, 1), new(2026, 7, 1)), (new(2026, 7, 1), new(2027, 1, 1)), (new(2026, 10, 1), null)];
        Sponsoringregeln.HoechstensGleichzeitig(vertraege, new(2026, 2, 1), new(2026, 9, 1)).ShouldBe(1);
        Sponsoringregeln.HoechstensGleichzeitig(vertraege, new(2026, 2, 1), new(2026, 11, 1)).ShouldBe(2);
        Sponsoringregeln.HoechstensGleichzeitig([], new(2026, 2, 1), new(2026, 11, 1)).ShouldBe(0);
    }

    [Fact]
    public void Umsatzsteuer_und_Kennwort()
    {
        Sponsoringregeln.Umsatzsteuer(60000, 19).ShouldBe(11400);
        Sponsoringregeln.Umsatzsteuer(50, 7).ShouldBe(4);
        new[] { "platten", "flutlicht-2027", "abc", "Platten", "fürs-licht" }.Select(Sponsoringregeln.KennwortGueltig).ShouldBe([true, true, false, false, false]);
    }
}
