using System.Text;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Domain.Tests.Termine;

public class KalenderdateiTests
{
    private static readonly DateTimeOffset Jetzt = new(2026, 5, 23, 9, 0, 0, TimeSpan.Zero);

    private static string Datei(params Kalendereintrag[] e) => Kalenderdatei.Erzeugen("Verein", e, Jetzt);

    [Fact]
    public void Beginn_wird_mit_Sommer_und_Winterzeit_nach_UTC_umgerechnet()
    {
        Datei(new Kalendereintrag(Guid.NewGuid(), "A", new(2026, 6, 6), new(10, 0), null, null)).ShouldContain("DTSTART:20260606T080000Z\r\nDTEND:20260606T110000Z\r\n");
        Datei(new Kalendereintrag(Guid.NewGuid(), "A", new(2026, 12, 6), new(22, 0), null, null, new(1, 0))).ShouldContain("DTEND:20261207T000000Z");   // über Mitternacht
        Datei(new Kalendereintrag(Guid.NewGuid(), "A", new(2026, 12, 6), new(10, 0), null, null)).ShouldContain("DTSTART:20261206T090000Z\r\n");
    }

    [Fact]
    public void Ohne_Beginn_ist_der_Termin_ganztaegig() =>
        Datei(new Kalendereintrag(Guid.NewGuid(), "A", new(2026, 12, 31), null, null, null))
            .ShouldContain("DTSTART;VALUE=DATE:20261231\r\nDTEND;VALUE=DATE:20270101\r\n");

    [Fact]
    public void Sonderzeichen_werden_maskiert_und_lange_Zeilen_nach_Oktetten_gefaltet()
    {
        var titel = "Cup; Halle, Süd\\Nord " + string.Concat(Enumerable.Repeat("ÄÖ😀", 40));
        var text = Datei(new Kalendereintrag(Guid.NewGuid(), titel, new(2026, 6, 6), null, "Ort", "eins\nEND:VCALENDAR"));
        text.Split("\r\n").ShouldAllBe(z => Encoding.UTF8.GetByteCount(z) <= 75);
        text.ShouldContain("SUMMARY:Cup\\; Halle\\, Süd\\\\Nord ");
        text.Replace("\r\n ", "", StringComparison.Ordinal).ShouldContain(string.Concat(Enumerable.Repeat("ÄÖ😀", 40)) + "\r\n");
        text.ShouldContain("DESCRIPTION:eins\\nEND:VCALENDAR\r\n");
        text.Split("\r\n").Count(z => z == "END:VCALENDAR").ShouldBe(1);
    }
}
