using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Tests.Turniere;

public class TurnierplanungTests
{
    private static readonly DateTimeOffset Anpfiff = new(2026, 5, 23, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2, 4, 2)]
    [InlineData(2, 3, 2)]
    [InlineData(1, 5, 3)]
    [InlineData(4, 4, 3)]
    public void Gruppenspiele_belegen_kein_Team_doppelt_je_Zeitfenster(int gruppen, int jeGruppe, int felder)
    {
        var einteilung = Enumerable.Range(0, gruppen)
            .ToDictionary(g => Auslosung.Gruppenname(g), _ => (IReadOnlyList<Guid>)Enumerable.Range(0, jeGruppe).Select(_ => Guid.NewGuid()).ToList());

        var plan = Turnierplanung.Gruppenspiele(einteilung, felder, Anpfiff, TimeSpan.FromMinutes(15));

        plan.Count.ShouldBe(gruppen * jeGruppe * (jeGruppe - 1) / 2);
        plan.Select(s => s.Nummer).ShouldBe(Enumerable.Range(1, plan.Count));
        foreach (var fenster in plan.GroupBy(s => s.Beginn))
        {
            fenster.Count().ShouldBeLessThanOrEqualTo(felder);
            fenster.Select(s => s.Feld).Distinct().Count().ShouldBe(fenster.Count());
            var teams = fenster.SelectMany(s => new[] { s.Heim, s.Gast }).ToList();
            teams.Distinct().Count().ShouldBe(teams.Count);
        }
    }

    [Fact]
    public void Endrunde_aus_zwei_Gruppen_hat_Halbfinale_ueber_Kreuz_Platz_drei_und_Finale()
    {
        Guid a1 = Guid.NewGuid(), a2 = Guid.NewGuid(), b1 = Guid.NewGuid(), b2 = Guid.NewGuid();

        var ko = Turnierplanung.Endrunde([[a1, a2], [b1, b2]], spielUmPlatzDrei: true);

        ko.Select(k => k.Bezeichnung).ShouldBe(["Halbfinale 1", "Halbfinale 2", "Spiel um Platz 3", "Finale"]);
        ko[0].Heim.Mannschaft.ShouldBe(a1);
        ko[0].Gast.Mannschaft.ShouldBe(b2);
        ko[1].Heim.Mannschaft.ShouldBe(b1);
        ko[1].Gast.Mannschaft.ShouldBe(a2);
        ko[2].Heim.ShouldBe(KoSeite.VerliererAus(0));
        ko[3].Gast.ShouldBe(KoSeite.SiegerAus(1));
    }

    [Fact]
    public void Besetzung_folgt_den_Ergebnissen_und_bleibt_bei_Unentschieden_offen()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), d = Guid.NewGuid();
        Guid hf1 = Guid.NewGuid(), hf2 = Guid.NewGuid(), p3 = Guid.NewGuid(), fin = Guid.NewGuid();
        List<Spielverweis> spiele =
        [
            new(hf1, a, b, null, true, null, true),
            new(hf2, c, d, null, true, null, true),
            new(p3, null, null, hf1, false, hf2, false),
            new(fin, null, null, hf1, true, hf2, true),
        ];

        var offen = Turnierplanung.Besetzungen(spiele, new Dictionary<Guid, (int, int)> { [hf1] = (2, 1), [hf2] = (1, 1) });
        offen[fin].ShouldBe(new Besetzung(a, null));
        offen[p3].ShouldBe(new Besetzung(b, null));

        var fertig = Turnierplanung.Besetzungen(spiele, new Dictionary<Guid, (int, int)> { [hf1] = (0, 3), [hf2] = (4, 2) });
        fertig[fin].ShouldBe(new Besetzung(b, c));
        fertig[p3].ShouldBe(new Besetzung(a, d));

        // a zieht vor dem Halbfinale zurück: b kommt ohne Spiel ins Finale, a stünde im Spiel um Platz 3, das d dann ebenfalls kampflos gewinnt.
        var ohneA = Turnierplanung.Besetzungen(spiele, new Dictionary<Guid, (int, int)> { [hf2] = (4, 2) }, new HashSet<Guid> { a });
        (ohneA[fin], ohneA[p3]).ShouldBe((new Besetzung(b, c), new Besetzung(a, d)));

        // Ein gespieltes Ergebnis gilt weiter, auch wenn die siegreiche Mannschaft danach zurückzieht.
        Turnierplanung.Besetzungen(spiele, new Dictionary<Guid, (int, int)> { [hf1] = (2, 0), [hf2] = (4, 2) }, new HashSet<Guid> { a })[fin].ShouldBe(new Besetzung(a, c));
    }
}
