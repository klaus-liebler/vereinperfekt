using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Web.Oeffentlich;

namespace VereinPerfekt.Web.Tests;

public class AntragsSchnittstelleTests
{
    [Theory]
    [InlineData("#0b6e4f", "#0b6e4f")]
    [InlineData("#abc", "#abc")]
    [InlineData("red", null)]
    [InlineData("#12345g", null)]
    [InlineData("\"><script>", null)]
    public void Farbe_laesst_nur_Hexwerte_durch(string farbe, string? erwartet) => AntragsSchnittstelle.Farbe(farbe).ShouldBe(erwartet);

    [Fact]
    public void Entwurf_meldet_fehlendes_Geburtsdatum_fachlich_und_setzt_unbekanntes_Geschlecht_auf_ohne_Angabe()
    {
        var d = new AntragDaten("A", "B", "", "x", "a@verein.example.org", null, "S", "48268", "O", null, true, true, false, false, null, null, false, null, false,
            null, null, null, null);
        Should.Throw<FachlicherFehler>(() => AntragsSchnittstelle.Entwurf(d)).Grundcode.ShouldBe("GEBURTSDATUM");
        AntragsSchnittstelle.Entwurf(d with { Geburtsdatum = "2001-02-03" }).Geschlecht.ShouldBe(Domain.Personen.Geschlecht.OhneAngabe);
    }
}
