using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Tests.Turniere;

public class KaderpruefungTests
{
    private static Kadereintrag K(string name, int? jahr, Kaderrolle rolle = Kaderrolle.Spieler, string? pass = null, DateTimeOffset? erfasst = null)
    {
        var k = new Kadereintrag { Name = name, Geburtsjahr = jahr, Rolle = rolle, Passnummer = pass };
        k.AngelegtVon(Vorgang.Neu("Kader gemeldet", erfasst ?? DateTimeOffset.UnixEpoch, Kanal.Zugangslink));
        return k;
    }

    [Fact]
    public void Jahrgang_Hoechstzahl_und_Passnummer_sperren_fehlender_Betreuer_ist_nur_Hinweis()
    {
        var regeln = new Kaderregeln(2016, 2017, 2, PassnummerPflicht: true);

        var befunde = Kaderpruefung.Pruefen(regeln, [K("Ada", 2016, pass: "P1"), K("Ben", 2014, pass: "P2"), K("Cem", null), K("Ada", 2016, Kaderrolle.Begleitperson)]);

        befunde.Where(b => b.Sperrt).Select(b => b.Text).ShouldBe(
        [
            "3 Spieler/innen gemeldet, erlaubt sind höchstens 2.",
            "Ben: Jahrgang 2014 ist nicht zugelassen (2016 bis 2017).",
            "Cem: Geburtsjahr fehlt.",
            "Cem: Pass- bzw. Lizenznummer fehlt.",
        ]);
        befunde.Where(b => !b.Sperrt).Count().ShouldBe(2);   // Ada doppelt, kein Betreuer
    }

    [Fact]
    public void Begleitpersonen_zaehlen_nicht_zur_Hoechstzahl_und_Bestaetigung_verfaellt_bei_Aenderung()
    {
        var regeln = new Kaderregeln(null, null, 1, false);
        List<Kadereintrag> kader = [K("Ada", 2016), K("Tim", null, Kaderrolle.Begleitperson), K("Uwe", null, Kaderrolle.Betreuer)];
        Kaderpruefung.Pruefen(regeln, kader).ShouldBeEmpty();

        var t0 = DateTimeOffset.UnixEpoch;
        var best = new Kaderbestaetigung { Eintraege = 3 };
        best.Durch(Vorgang.Neu("Kader bestätigt", t0.AddHours(1), Kanal.Zugangslink));
        Kaderstand.Bestaetigt(best, kader).ShouldBeTrue();
        kader.Add(K("Neu", 2016, erfasst: t0.AddHours(2)));
        Kaderstand.Bestaetigt(best, kader).ShouldBeFalse();
    }
}
