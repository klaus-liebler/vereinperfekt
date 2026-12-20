using VereinPerfekt.Domain.Personen;

namespace VereinPerfekt.Domain.Tests.Personen;

public class BefugnisregelTests
{
    private static readonly Dictionary<Befugnis, bool> Keine = [];

    [Fact]
    public void Gemeinsames_Sorgerecht_hat_alle_Befugnisse() =>
        Befugnisregel.Wirksam(Sorgeart.GemeinsamesSorgerecht, Keine, volljaehrig: false, sperren: []).Count.ShouldBe(Enum.GetValues<Befugnis>().Length);

    [Fact]
    public void Elternteil_ohne_Sorgerecht_hat_nur_Abweichungen()
    {
        var w = Befugnisregel.Wirksam(Sorgeart.ElternteilOhneSorgerecht, new Dictionary<Befugnis, bool> { [Befugnis.Abholung] = true }, false, []);
        w.ShouldBe([Befugnis.Abholung]);
    }

    [Fact]
    public void Volljaehrigkeit_beendet_Auskunft_aber_nicht_bei_rechtlicher_Betreuung()
    {
        Befugnisregel.Wirksam(Sorgeart.GemeinsamesSorgerecht, Keine, volljaehrig: true, sperren: []).ShouldNotContain(Befugnis.Auskunft);
        Befugnisregel.Wirksam(Sorgeart.RechtlicheBetreuung, Keine, volljaehrig: true, sperren: []).ShouldContain(Befugnis.Auskunft);
    }

    [Fact]
    public void Sperre_geht_allem_vor() =>
        Befugnisregel.Wirksam(Sorgeart.AlleinigesSorgerecht, new Dictionary<Befugnis, bool> { [Befugnis.Abholung] = true }, false, sperren: [Sperrart.Kontaktsperre])
            .ShouldBeEmpty();

    [Fact]
    public void Abweichung_entzieht_Standardbefugnis() =>
        Befugnisregel.Wirksam(Sorgeart.GemeinsamesSorgerecht, new Dictionary<Befugnis, bool> { [Befugnis.Abholung] = false }, false, [])
            .ShouldNotContain(Befugnis.Abholung);

    [Theory]
    [InlineData("2008-12-19", "2026-12-19", 18)]
    [InlineData("2008-12-20", "2026-12-19", 17)]
    [InlineData("2008-02-29", "2026-02-28", 17)]
    [InlineData("2008-02-29", "2026-03-01", 18)]
    [InlineData("2008-02-29", "2028-02-29", 20)]
    public void Alter_zum_Stichtag(string geburt, string stichtag, int alter) =>
        Lebensalter.Alter(DateOnly.Parse(geburt, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(stichtag, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(alter);

    [Fact]
    public void Abholverbot_nimmt_nur_das_Abholen_jede_andere_Sperre_alles()
    {
        var erlaubt = new Dictionary<Befugnis, bool> { [Befugnis.Abholung] = true };
        Befugnisregel.Wirksam(Sorgeart.GemeinsamesSorgerecht, erlaubt, false, [Sperrart.Abholverbot])
            .ShouldBe(Enum.GetValues<Befugnis>().Where(b => b != Befugnis.Abholung));
        Befugnisregel.Wirksam(Sorgeart.GemeinsamesSorgerecht, erlaubt, false, [Sperrart.Abholverbot, Sperrart.Auskunftssperre]).ShouldBeEmpty();
    }
}
