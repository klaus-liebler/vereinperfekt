using Shouldly;
using VereinPerfekt.Domain.Versammlungen;
using Xunit;

namespace VereinPerfekt.Domain.Tests.Versammlungen;

public class OrdnungstextTests
{
    [Fact]
    public void Paragraphen_werden_Abschnitte() =>
        Ordnungstext.Abschnitte("Präambel\r\n§ 1 Name\r\nDer Verein heißt so.\r\nMehr.\r\n\r\n# Anhang\r\n§ 2 Sitz").ShouldBe(
            [new("", "Präambel"), new("§ 1 Name", "Der Verein heißt so.\nMehr."), new("Anhang", ""), new("§ 2 Sitz", "")]);

    [Fact]
    public void Vergleich_zeigt_geaenderte_Woerter_und_ganze_neue_Zeilen()
    {
        var z = Ordnungstext.Vergleichen("§ 1\nDer Vorstand hat drei Mitglieder.\nEnde", "§ 1\nDer Vorstand hat vier oder fünf Mitglieder.\nEnde\nNeu");
        z.Count.ShouldBe(4);
        z[1].ShouldBe([new(Aenderungsart.Gleich, "Der Vorstand hat"), new(Aenderungsart.Entfallen, "drei"), new(Aenderungsart.Neu, "vier oder fünf"), new(Aenderungsart.Gleich, "Mitglieder.")]);
        z[3].ShouldBe([new(Aenderungsart.Neu, "Neu")]);
        Ordnungstext.Vergleichen("a\nb", "a\n\n b ").ShouldAllBe(x => x.All(s => s.Art == Aenderungsart.Gleich));
        Ordnungstext.Vergleichen("", "").ShouldBeEmpty();
    }
}
