using System.Text;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Domain.Tests.Termine;

public class FerienkalenderTests
{
    private static Ferienkalenderinhalt Lesen(params string[] ereignisse) =>
        Ferienkalender.Lesen("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + string.Concat(ereignisse.Select(e => $"BEGIN:VEVENT\r\n{e}\r\nEND:VEVENT\r\n")) + "END:VCALENDAR\r\n");

    private static Ferienzeit Eine(string ereignis) => Lesen(ereignis).Zeiten.ShouldHaveSingleItem();

    [Fact]
    public void Ganztaegiges_Ende_zaehlt_nicht_mit() =>
        Eine("DTSTART;VALUE=DATE:20270705\r\nDTEND;VALUE=DATE:20270818\r\nSUMMARY:Sommerferien")
            .ShouldBe(new("Sommerferien", new(2027, 7, 5), new(2027, 8, 17)));

    [Theory]
    [InlineData("DTSTART;VALUE=DATE:20270705", 5)]   // ohne Ende: ein Tag
    [InlineData("DTSTART;VALUE=DATE:20270705\r\nDTEND;VALUE=DATE:20270705", 5)]   // falsch, aber häufig: Ende gleich Beginn
    [InlineData("DTSTART;VALUE=DATE:20270705\r\nDURATION:P3D", 7)]
    [InlineData("DTSTART;VALUE=DATE:20270705\r\nDURATION:P1W", 11)]
    [InlineData("DTSTART;TZID=Europe/Berlin:20270705T000000\r\nDTEND;TZID=Europe/Berlin:20270708T000000", 7)]
    [InlineData("DTSTART:20270704T220000Z\r\nDTEND:20270707T215900Z", 7)]   // UTC, deutsche Sommerzeit
    public void Schreibweisen_fuer_das_Ende(string zeit, int letzterTag)
    {
        var z = Eine(zeit + "\r\nSUMMARY:X");
        (z.Von, z.Bis).ShouldBe((new DateOnly(2027, 7, 5), new DateOnly(2027, 7, letzterTag)));
    }

    [Fact]
    public void Gefaltete_und_maskierte_Titel_Alarme_und_Latin1()
    {
        Eine("DTSTART;VALUE=DATE:20270705\r\nSUMMARY;LANGUAGE=de:Ferien\\, Nord\r\n rhein\\nWestfalen\r\nBEGIN:VALARM\r\nSUMMARY:Alarm\r\nEND:VALARM")
            .Bezeichnung.ShouldBe("Ferien, Nordrhein Westfalen");
        Ferienkalender.Lesen(Encoding.Latin1.GetBytes("BEGIN:VCALENDAR\nBEGIN:VEVENT\nDTSTART:20270705\nSUMMARY:Frühjahr\nEND:VEVENT\nEND:VCALENDAR"))
            .Zeiten.Single().Bezeichnung.ShouldBe("Frühjahr");
        Eine($"DTSTART;VALUE=DATE:20270705\r\nSUMMARY:{new string('x', 300)}").Bezeichnung.Length.ShouldBe(Ferienkalender.HoechstlaengeBezeichnung);
    }

    [Fact]
    public void Serien_Unlesbares_und_Abgesagtes_werden_nicht_uebernommen_Dubletten_nur_einmal()
    {
        var gut = "DTSTART;VALUE=DATE:20270705\r\nSUMMARY:Gut";
        var i = Lesen(gut, gut, "DTSTART;VALUE=DATE:20270101\r\nRRULE:FREQ=YEARLY\r\nSUMMARY:Neujahr", "DTSTART:unsinn\r\nSUMMARY:Kaputt",
            "DTSTART;VALUE=DATE:20270705\r\nDTEND;VALUE=DATE:20270601\r\nSUMMARY:Rückwärts", "DTSTART;VALUE=DATE:20270705\r\nSTATUS:CANCELLED\r\nSUMMARY:Abgesagt");
        i.Zeiten.ShouldHaveSingleItem().Bezeichnung.ShouldBe("Gut");
        i.Uebersprungen.ShouldBe(["Neujahr: wiederholter Termin", "Kaputt: Beginn nicht lesbar", "Rückwärts: Ende nicht lesbar"]);
    }

    [Fact]
    public void Falsche_und_zu_grosse_Dateien_werden_abgelehnt()
    {
        Should.Throw<FachlicherFehler>(() => Ferienkalender.Lesen("<html>")).Grundcode.ShouldBe("KEINE_KALENDERDATEI");
        Should.Throw<FachlicherFehler>(() => Ferienkalender.Lesen(new byte[Ferienkalender.HoechstensBytes + 1])).Grundcode.ShouldBe("DATEI_ZU_GROSS");
        Should.Throw<FachlicherFehler>(() => Lesen(Enumerable.Repeat("DTSTART:20270705", Ferienkalender.HoechstensEintraege + 1).ToArray())).Grundcode.ShouldBe("ZU_VIELE_EINTRAEGE");
    }
}
