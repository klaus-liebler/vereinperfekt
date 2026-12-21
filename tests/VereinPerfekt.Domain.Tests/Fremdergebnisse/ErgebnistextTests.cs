using VereinPerfekt.Domain.Fremdergebnisse;

namespace VereinPerfekt.Domain.Tests.Fremdergebnisse;

public class ErgebnistextTests
{
    [Fact]
    public void Spielplan_aus_einer_Webtabelle()
    {
        var g = Ergebnistext.Spiele("Sa.\t14.02.2027\t18:30\tSC26 Greven II\tTV Emsauen 08\t9:4\nSo.\t21.02.27\t10:00\tTTC Aue\tSC26 Greven II\t\n\t\t12:00\tSV Au\tTTC Aue\t-:-\r\nDatum\tZeit\tHeim", 2027, false);
        g.Zeilen.ShouldBe([
            new(new(2027, 2, 14), new(18, 30), "SC26 Greven II", "TV Emsauen 08", 9, 4),
            new(new(2027, 2, 21), new(10, 0), "TTC Aue", "SC26 Greven II", null, null),
            new(new(2027, 2, 21), new(12, 0), "SV Au", "TTC Aue", null, null)]);
        g.Unklar.ShouldBe(["Datum\tZeit\tHeim"]);
    }

    [Fact]
    public void Spielplan_als_Fliesstext_mit_Spieltag_als_Ueberschrift()
    {
        var g = Ergebnistext.Spiele("Samstag, 14.02.2027\n18:30 Uhr SC26 Greven - TV Emsauen 25:21\n20:00 HSG Au-Weide – SC26 Greven\n31.2. Quatsch", 2027, false);
        g.Zeilen.ShouldBe([new(new(2027, 2, 14), new(18, 30), "SC26 Greven", "TV Emsauen", 25, 21), new(new(2027, 2, 14), new(20, 0), "HSG Au-Weide", "SC26 Greven", null, null)]);
        g.Unklar.Count.ShouldBe(1);
        Ergebnistext.Spiele("A-Team gegen B-Team 2:1", 2027, false).Unklar.Count.ShouldBe(1);
        Ergebnistext.Spiele("A-Team gegen B-Team 2:1", 2027, true).Zeilen.Single().ShouldBe(new(null, null, "A-Team", "B-Team", 2, 1));
    }

    [Fact]
    public void Tabelle_mit_und_ohne_Spalten()
    {
        Ergebnistext.Tabelle("\t1\tSC Au 09\t10\t8\t1\t1\t80:32\t+48\t17:3\n2.\tSC26 Greven II\t10\t7\t0\t3\t14:6").Zeilen
            .ShouldBe([new(1, "SC Au 09", 10, "17:3"), new(2, "SC26 Greven II", 10, "14:6")]);
        var g = Ergebnistext.Tabelle("Platz Mannschaft Punkte\n1. Mia Brinkmann 5,5\n2 Jona von der Aue 6 4\n3. Ohne Wertung");
        g.Zeilen.ShouldBe([new(1, "Mia Brinkmann", null, "5,5"), new(2, "Jona von der Aue", 6, "4"), new(3, "Ohne Wertung", null, null)]);
        g.Unklar.ShouldBe(["Platz Mannschaft Punkte"]);
    }

    [Fact]
    public void Abgleich_findet_verlegte_Spiele_und_verwechselt_Wiederholungen_nicht()
    {
        Fremdspiel S(int tag, int? punkte) => new() { Tag = new(2027, 2, tag), Heim = "A", Gast = "B", PunkteHeim = punkte, PunkteGast = punkte };
        var (gespielt, offen) = (S(1, 2), S(8, null));
        Gelesenesspiel N(int tag) => new(new(2027, 2, tag), null, "A", "B", 1, 0);
        Ergebnistext.Abgleichen([N(1), N(9)], [gespielt, offen]).Select(x => x.Bekannt).ShouldBe([gespielt, offen]);
        Ergebnistext.Abgleichen([N(9), N(8)], [gespielt, offen]).Select(x => x.Bekannt).ShouldBe([null, offen]);
        Ergebnistext.Abgleichen([N(20)], [gespielt]).Single().Bekannt.ShouldBeNull();
    }
}
