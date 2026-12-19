using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Tests.Turniere;

public class LosentscheidTests
{
    [Fact]
    public void Losziehung_ist_wiederholbar_und_unabhaengig_von_der_Eingabereihenfolge()
    {
        var teams = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToList();

        var erste = Losziehung.Ziehen(teams, 42);

        Losziehung.Ziehen(teams.AsEnumerable().Reverse().ToList(), 42).ShouldBe(erste);
        erste.Order().ShouldBe(teams.Order());
    }

    [Fact]
    public void Los_loest_nur_den_passenden_Gleichstand_auf()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        // Alle drei 1:1 gegeneinander: Gleichstand nach allen Kriterien
        var zeilen = Tabelle.Berechnen([a, b, c], [new(a, b, 1, 1), new(b, c, 1, 1), new(a, c, 1, 1)], Tabellenregeln.Fussball);
        zeilen.ShouldAllBe(z => z.Gleichstand && z.Platz == 1);
        Tabelle.Gleichstaende(zeilen).Single().Count.ShouldBe(3);

        var gelost = Tabelle.LosAnwenden(zeilen, [[c, a, b]]);

        gelost.Select(z => (z.Teilnehmer, z.Platz, z.Gleichstand, z.PerLos)).ShouldBe([(c, 1, false, true), (a, 2, false, true), (b, 3, false, true)]);
        Tabelle.LosAnwenden(zeilen, [[c, a]]).ShouldBe(zeilen);   // Menge passt nicht (mehr): Gleichstand bleibt
    }

    [Fact]
    public void Varianten_fuer_Fussball_bieten_direkten_Vergleich_vor_Tordifferenz()
    {
        var v = Losziehung.Varianten(Regelwerk.Fussball);

        v[0].Reihenfolge.ShouldBe(Tabellenregeln.Fussball.Reihenfolge);
        v[1].Reihenfolge.ShouldBe([Kriterium.Punkte, Kriterium.DirekterVergleich, Kriterium.Differenz, Kriterium.ErzielteTore]);
    }
}
