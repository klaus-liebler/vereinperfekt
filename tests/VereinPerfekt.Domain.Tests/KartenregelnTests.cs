using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Karten;

namespace VereinPerfekt.Domain.Tests;

public class KartenregelnTests
{
    private static readonly DateTimeOffset Bestellt = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);   // 12 Uhr in Greven

    private static readonly DateTimeOffset Beginn = Kartenregeln.Beginn(new(2026, 6, 20), new(19, 30));

    [Fact]
    public void Fristen_haengen_am_Zahlweg()
    {
        Beginn.UtcDateTime.ShouldBe(new DateTime(2026, 6, 20, 17, 30, 0));
        Kartenregeln.FreiAb(Zahlweg.Online, Bestellt, Beginn, 30, false).ShouldBe(Bestellt.AddMinutes(15));
        Kartenregeln.FreiAb(Zahlweg.Online, Bestellt, Beginn, 30, true).ShouldBe(Bestellt.AddMinutes(60));
        Kartenregeln.FreiAb(Zahlweg.Ueberweisung, Bestellt, Beginn, 30, false).UtcDateTime.ShouldBe(new DateTime(2026, 6, 8, 22, 0, 0));   // der 8. Juni zählt noch ganz
        Kartenregeln.FreiAb(Zahlweg.VorOrt, Bestellt, Beginn, 45, false).ShouldBe(Beginn.AddMinutes(-45));
    }

    [Fact]
    public void Codes_lassen_sich_abtippen()
    {
        var code = Kartenregeln.NeuerCode();
        code.ShouldMatch("^[A-HJ-NP-Z2-9]{4}(-[A-HJ-NP-Z2-9]{4}){2}$");
        Kartenregeln.Hash(code.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal)).ShouldBe(Kartenregeln.Hash(code));
        Enumerable.Range(0, 200).Select(_ => Kartenregeln.NeuerCode()).Distinct().Count().ShouldBe(200);
    }

    [Fact]
    public void Begleitplatz_und_Begleitkarte_gehoeren_zu_jemandem()
    {
        Kartenregeln.Hindernis([Platzart.Begleitung], [Kartenart.Normal])!.ShouldContain("Rollstuhlplätzen");
        Kartenregeln.Hindernis([Platzart.Rollstuhl, Platzart.Begleitung], [Kartenart.Ermaessigt, Kartenart.Begleitung]).ShouldBeNull();
        Kartenregeln.Hindernis([], [Kartenart.Begleitung])!.ShouldContain("andere Karte");
        Kartenregeln.Hindernis([Platzart.Sitzplatz, Platzart.Sitzplatz], [Kartenart.Normal, Kartenart.Begleitung]).ShouldBeNull();
    }

    [Fact]
    public void Vorschlag_sitzt_zusammen_und_mittig()
    {
        var gruppe = Guid.NewGuid();
        // Drei Reihen zu zehn Plätzen, Gang nach Platz 5 (Spalte 5 bleibt leer)
        var alle = Enumerable.Range(0, 3).SelectMany(y => Enumerable.Range(0, 10)
            .Select(i => new Platz { PlatzgruppeId = gruppe, Reihe = $"{y + 1}", Nummer = i + 1, X = i < 5 ? i : i + 1, Y = y })).ToList();
        var drei = Kartenregeln.Zusammen(alle, alle, 3);
        drei.Select(p => p.X).ShouldBe([2, 3, 4]);
        drei.ShouldAllBe(p => p.Y == drei[0].Y);
        Kartenregeln.Zusammen(alle, alle, 6).ShouldBeEmpty();   // über den Gang hinweg ist nicht nebeneinander
        alle.Where(p => p.X is >= 2 and <= 4).ToList().ForEach(p => p.Art = Platzart.Rollstuhl);
        Kartenregeln.Zusammen(alle, alle, 3).Select(p => p.X).ShouldBe([6, 7, 8]);   // Rollstuhlplätze schlägt das System niemandem ungefragt vor
        Kartenregeln.Zusammen([], alle, 2).ShouldBeEmpty();
    }
}
