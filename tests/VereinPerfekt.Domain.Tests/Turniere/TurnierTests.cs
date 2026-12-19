using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Tests.Turniere;

public class RundenturnierTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(9)]
    public void Jedes_Paar_trifft_genau_einmal_und_niemand_spielt_zweimal_je_Runde(int anzahl)
    {
        var teams = Ids(anzahl);

        var plan = Rundenturnier.Spielplan(teams);

        plan.Count.ShouldBe(anzahl * (anzahl - 1) / 2);
        plan.Select(b => Paar(b.Heim, b.Gast)).Distinct().Count().ShouldBe(plan.Count);
        foreach (var runde in plan.GroupBy(b => b.Runde))
        {
            var spieler = runde.SelectMany(b => new[] { b.Heim, b.Gast }).ToList();
            spieler.Distinct().Count().ShouldBe(spieler.Count);
        }

        plan.Max(b => b.Runde).ShouldBe(anzahl % 2 == 0 ? anzahl - 1 : anzahl);
    }

    [Fact]
    public void Heimrecht_ist_annaehernd_ausgeglichen()
    {
        var teams = Ids(6);

        var plan = Rundenturnier.Spielplan(teams);

        foreach (var t in teams)
        {
            var heim = plan.Count(b => b.Heim == t);
            heim.ShouldBeInRange(2, 3);
        }
    }

    [Fact]
    public void Rueckrunde_tauscht_das_Heimrecht()
    {
        var teams = Ids(4);

        var plan = Rundenturnier.Spielplan(teams, rueckrunde: true);

        plan.Count.ShouldBe(12);
        foreach (var hin in plan.Where(b => b.Runde <= 3))
        {
            plan.ShouldContain(b => b.Runde == hin.Runde + 3 && b.Heim == hin.Gast && b.Gast == hin.Heim);
        }
    }

    [Fact]
    public void Doppelte_Meldung_wird_abgelehnt()
    {
        var a = Guid.NewGuid();
        Should.Throw<ArgumentException>(() => Rundenturnier.Spielplan([a, Guid.NewGuid(), a]));
    }

    internal static List<Guid> Ids(int anzahl) => Enumerable.Range(0, anzahl).Select(_ => Guid.NewGuid()).ToList();

    private static (Guid, Guid) Paar(Guid a, Guid b) => a.CompareTo(b) < 0 ? (a, b) : (b, a);
}

public class TabelleTests
{
    [Fact]
    public void Fussball_sortiert_nach_Punkten_Differenz_und_Toren()
    {
        var (a, b, c, d) = Vier();
        var ergebnisse = new[]
        {
            new Spielergebnis(a, b, 2, 0),
            new Spielergebnis(c, d, 1, 1),
            new Spielergebnis(a, c, 0, 1),
            new Spielergebnis(b, d, 3, 0),
            new Spielergebnis(a, d, 1, 1),
            new Spielergebnis(b, c, 2, 2),
        };

        var tabelle = Tabelle.Berechnen([a, b, c, d], ergebnisse, Tabellenregeln.Fussball);

        // c: 1+3+1 = 5 Punkte; a: 3+0+1 = 4 (3:2); b: 0+3+1 = 4 (5:4); d: 1+0+1 = 2
        tabelle.Select(z => z.Teilnehmer).ShouldBe([c, b, a, d]);
        tabelle[0].Punkte.ShouldBe(5);
        tabelle[1].Differenz.ShouldBe(1);
        tabelle[2].Differenz.ShouldBe(1);
        tabelle.ShouldAllBe(z => !z.Gleichstand);
    }

    [Fact]
    public void Direkter_Vergleich_entscheidet_bei_gleichen_Werten()
    {
        var (a, b, c, d) = Vier();
        var ergebnisse = new[]
        {
            new Spielergebnis(a, b, 0, 1),   // b gewinnt direkt
            new Spielergebnis(a, c, 2, 0),
            new Spielergebnis(b, d, 0, 2),
            new Spielergebnis(c, d, 1, 1),
        };

        var tabelle = Tabelle.Berechnen([a, b, c, d], ergebnisse, Tabellenregeln.Fussball);

        // a: 3 Punkte, 2:1; b: 3 Punkte, 1:2 → Differenz trennt bereits
        tabelle.Select(z => z.Teilnehmer).Take(2).ShouldBe([d, a]);

        var handball = Tabelle.Berechnen([a, b, c, d], ergebnisse, Tabellenregeln.Handball);
        // Handball: nach Punkten zuerst der direkte Vergleich → b vor a, obwohl a die bessere Differenz hat
        var platzA = handball.Single(z => z.Teilnehmer == a).Platz;
        var platzB = handball.Single(z => z.Teilnehmer == b).Platz;
        platzB.ShouldBeLessThan(platzA);
    }

    [Fact]
    public void Unaufloesbarer_Gleichstand_wird_gemeldet_statt_geraten()
    {
        var (a, b, _, _) = Vier();

        var tabelle = Tabelle.Berechnen([a, b], [new Spielergebnis(a, b, 1, 1)], Tabellenregeln.Fussball);

        tabelle.ShouldAllBe(z => z.Platz == 1 && z.Gleichstand);
    }

    [Fact]
    public void Schach_rechnet_Buchholz_und_Sonneborn_Berger()
    {
        var (a, b, c, d) = Vier();
        // Schach: 2:0 Sieg, 1:1 Remis
        var ergebnisse = new[]
        {
            new Spielergebnis(a, b, 2, 0),
            new Spielergebnis(c, d, 1, 1),
            new Spielergebnis(a, c, 1, 1),
            new Spielergebnis(b, d, 2, 0),
        };

        var tabelle = Tabelle.Berechnen([a, b, c, d], ergebnisse, Tabellenregeln.Schach);

        var zeileA = tabelle.Single(z => z.Teilnehmer == a);
        zeileA.Punkte.ShouldBe(1.5m);
        // Gegner b (1) und c (1) → Buchholz 2; SB: Sieg gegen b (1) + halbes Remis gegen c (0,5) = 1,5
        zeileA.Buchholz.ShouldBe(2m);
        zeileA.SonnebornBerger.ShouldBe(1.5m);
        tabelle[0].Teilnehmer.ShouldBe(a);
    }

    [Fact]
    public void Ergebnis_mit_fremdem_Teilnehmer_wird_abgelehnt()
    {
        var (a, b, c, _) = Vier();
        Should.Throw<ArgumentException>(() =>
            Tabelle.Berechnen([a, b], [new Spielergebnis(a, c, 1, 0)], Tabellenregeln.Fussball));
    }

    private static (Guid, Guid, Guid, Guid) Vier() => (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
}

public class KoBaumTests
{
    [Fact]
    public void Setzreihenfolge_fuer_acht()
    {
        KoBaum.Setzreihenfolge(8).ShouldBe([1, 8, 4, 5, 2, 7, 3, 6]);
    }

    [Fact]
    public void Bestgesetzte_bekommen_Freilose()
    {
        var setzliste = RundenturnierTests.Ids(6);

        var runde = KoBaum.ErsteRunde(setzliste);

        runde.Count.ShouldBe(4);
        runde.Count(p => p.Freilos).ShouldBe(2);
        runde.Where(p => p.Freilos).Select(p => p.KampflosWeiter).ShouldBe([setzliste[0], setzliste[1]], ignoreOrder: true);
        runde[0].ShouldBe(new KoPaarung(setzliste[0], null));
    }

    [Fact]
    public void Ueber_Kreuz_trennt_Gruppen()
    {
        var gruppen = Enumerable.Range(0, 4).Select(_ => (IReadOnlyList<Guid>)RundenturnierTests.Ids(2)).ToList();
        var herkunft = gruppen.SelectMany((g, i) => g.Select(t => (t, i))).ToDictionary(x => x.t, x => x.i);

        var runde = KoBaum.UeberKreuz(gruppen);

        runde.Count.ShouldBe(4);
        runde.ShouldAllBe(p => herkunft[p.A!.Value] != herkunft[p.B!.Value]);
        // Sieger und Zweiter derselben Gruppe landen in verschiedenen Baumhälften
        var obereHaelfte = runde.Take(2).SelectMany(p => new[] { p.A!.Value, p.B!.Value }).Select(t => herkunft[t]).ToList();
        obereHaelfte.Distinct().Count().ShouldBe(4);
    }

    [Fact]
    public void Ueber_Kreuz_mit_zwei_Gruppen()
    {
        IReadOnlyList<Guid> a = RundenturnierTests.Ids(3);
        IReadOnlyList<Guid> b = RundenturnierTests.Ids(3);

        var runde = KoBaum.UeberKreuz([a, b]);

        runde.ShouldBe([new KoPaarung(a[0], b[1]), new KoPaarung(b[0], a[1])]);
    }

    [Theory]
    [InlineData(1, "Finale")]
    [InlineData(2, "Halbfinale")]
    [InlineData(4, "Viertelfinale")]
    [InlineData(8, "Achtelfinale")]
    [InlineData(16, "1/16-Finale")]
    public void Rundennamen(int paarungen, string name) => KoBaum.Rundenname(paarungen).ShouldBe(name);
}

public class AuslosungTests
{
    [Fact]
    public void Gleicher_Startwert_gleiche_Gruppen()
    {
        var teams = Teams(16);

        var erste = Auslosung.InGruppen(teams, 4, 4711);
        var zweite = Auslosung.InGruppen(teams, 4, 4711);

        erste.Select(g => g.Select(t => t.Id)).ShouldBe(zweite.Select(g => g.Select(t => t.Id)));
    }

    [Fact]
    public void Jede_Gruppe_bekommt_einen_aus_jedem_Topf()
    {
        var teams = Teams(12);

        var gruppen = Auslosung.InGruppen(teams, 4, 1);

        gruppen.ShouldAllBe(g => g.Count == 3);
        for (var topf = 0; topf < 3; topf++)
        {
            var topfTeams = teams.Skip(topf * 4).Take(4).ToHashSet();
            gruppen.ShouldAllBe(g => g.Count(topfTeams.Contains) == 1);
        }
    }

    [Fact]
    public void Vereinskollegen_werden_getrennt_wenn_moeglich()
    {
        var teams = new List<Teilnehmer>
        {
            new(Guid.NewGuid(), "Lindenbrück I", "TuS Lindenbrück"),
            new(Guid.NewGuid(), "Auental I", "SV Auental"),
            new(Guid.NewGuid(), "Lindenbrück II", "TuS Lindenbrück"),
            new(Guid.NewGuid(), "Auental II", "SV Auental"),
        };

        for (var startwert = 0; startwert < 50; startwert++)
        {
            var gruppen = Auslosung.InGruppen(teams, 2, startwert);
            gruppen.ShouldAllBe(g => g.Select(t => t.Verein).Distinct().Count() == g.Count);
        }
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(7, "H")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    public void Gruppennamen(int index, string name) => Auslosung.Gruppenname(index).ShouldBe(name);

    private static List<Teilnehmer> Teams(int anzahl) =>
        Enumerable.Range(1, anzahl).Select(i => new Teilnehmer(Guid.NewGuid(), $"Team {i}")).ToList();
}
