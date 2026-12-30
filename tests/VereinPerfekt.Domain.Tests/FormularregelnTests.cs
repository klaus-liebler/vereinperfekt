using VereinPerfekt.Domain.Formulare;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Tests;

public class FormularregelnTests
{
    private static Formularfrage Frage(Feldart art, bool pflicht = false) => new(Guid.NewGuid(), "Frage", art, pflicht, Formularregeln.MitListe(art) ? ["Rot", "Blau"] : []);

    [Theory]
    [InlineData(Feldart.Text, " a\nb ", "a b", "a b")]
    [InlineData(Feldart.Langtext, "a\r\nb", "a\nb", "a\nb")]
    [InlineData(Feldart.Zahl, "2,50", "2.50", "2,5")]
    [InlineData(Feldart.Datum, "2026-04-03", "2026-04-03", "03.04.2026")]
    [InlineData(Feldart.JaNein, "ja", "ja", "Ja")]
    [InlineData(Feldart.Mehrfach, "Blau\nRot", "Rot\nBlau", "Rot, Blau")]
    [InlineData(Feldart.Auswahl, "", null, "")]
    public void Angaben_werden_geprueft_und_lesbar(Feldart art, string eingabe, string? gespeichert, string anzeige)
    {
        var wert = Formularregeln.Wert(Frage(art), eingabe);
        wert.ShouldBe(gespeichert);
        Formularregeln.Anzeige(art, wert).ShouldBe(anzeige);
    }

    [Theory]
    [InlineData(Feldart.Zahl, "viele")]
    [InlineData(Feldart.Datum, "03.04.2026")]
    [InlineData(Feldart.JaNein, "vielleicht")]
    [InlineData(Feldart.Auswahl, "Rot\nBlau")]
    [InlineData(Feldart.Mehrfach, "Grün")]
    public void Falsches_wird_abgelehnt(Feldart art, string eingabe) => Should.Throw<FachlicherFehler>(() => Formularregeln.Wert(Frage(art), eingabe)).Grundcode.ShouldBe("ANGABE_FEHLT");

    [Fact]
    public void Pflicht_Liste_und_Zusammenfassung()
    {
        Should.Throw<FachlicherFehler>(() => Formularregeln.Wert(Frage(Feldart.Text, true), "  ")).Grundcode.ShouldBe("ANGABE_FEHLT");
        Should.Throw<FachlicherFehler>(() => Formularregeln.Pruefen([Frage(Feldart.Auswahl) with { Auswahl = ["nur eine", " "] }])).Grundcode.ShouldBe("LISTE_FEHLT");
        Should.Throw<FachlicherFehler>(() => Formularregeln.Pruefen([])).Grundcode.ShouldBe("FRAGEN_FEHLEN");
        Formularregeln.Zusammenfassung(Frage(Feldart.Mehrfach), ["Rot", "Rot\nBlau"]).ShouldBe("Rot 2, Blau 1");
        Formularregeln.Zusammenfassung(Frage(Feldart.Zahl), ["2", "1.5"]).ShouldBe("zusammen 3,5");
        Formularregeln.Zusammenfassung(Frage(Feldart.Text), ["x"]).ShouldBeNull();
    }
}
