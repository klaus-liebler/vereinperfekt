using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Tests.Finanzen;

public class BeitragsrechnerTests
{
    private static readonly Guid Verein = Guid.CreateVersion7(), Schach = Guid.CreateVersion7(), Tennis = Guid.CreateVersion7(), Haushalt = Guid.CreateVersion7();
    private static readonly Abrechnungszeitraum Jahr = Abrechnungszeitraum.Um(new(2026, 5, 3), Beitragszeitraum.Jahr);

    private static readonly Beitragssatz[] Saetze =
    [
        new() { EinheitId = Verein, Status = Mitgliedsstatus.Aktiv, AbAlter = 0, JahresbetragCent = 6000 },
        new() { EinheitId = Verein, Status = Mitgliedsstatus.Aktiv, AbAlter = 18, JahresbetragCent = 12000 },
        new() { EinheitId = Verein, Status = Mitgliedsstatus.Ehrenmitglied, AbAlter = 0, JahresbetragCent = 0 },
        new() { EinheitId = Schach, Status = Mitgliedsstatus.Aktiv, AbAlter = 0, JahresbetragCent = 2400 },
        new() { EinheitId = Tennis, Status = Mitgliedsstatus.Aktiv, AbAlter = 0, JahresbetragCent = 9000 },
    ];

    private static Beitragsordnung Ordnung(long aufnahme = 0, long? abteilungen = null, long? familie = null, bool anteilig = true) => new()
    {
        EinheitId = Verein, Anteilig = anteilig, AufnahmegebuehrCent = aufnahme, AbteilungenHoechstensCent = abteilungen, FamilieHoechstensCent = familie,
    };

    private static Beitragsmitglied Mitglied(int? alter, int monate = 12, bool neu = false, int ermaessigung = 0, Guid? haushalt = null,
        Mitgliedsstatus status = Mitgliedsstatus.Aktiv, params Guid[] abteilungen) =>
        new(Guid.CreateVersion7(), alter, status, monate, neu, abteilungen.Select(a => new Abteilungsteilnahme(a, "Abteilung", Mitgliedsstatus.Aktiv)).ToList(),
            ermaessigung, haushalt);

    private static long Summe(Beitragsordnung o, params Beitragsmitglied[] m) => Beitragsrechner.Rechnen(o, Saetze, m, Jahr).Posten.Sum(p => p.BetragCent);

    [Theory]
    [InlineData(17, 6000)]
    [InlineData(18, 12000)]
    [InlineData(80, 12000)]
    public void Altersstufe_gilt_ab_dem_Alter(int alter, long erwartet) => Summe(Ordnung(), Mitglied(alter)).ShouldBe(erwartet);

    [Fact]
    public void Fehlendes_Alter_und_fehlender_Satz_werden_gemeldet_statt_geraten()
    {
        var ohneAlter = Mitglied(null);
        var ohneSatz = Mitglied(40, status: Mitgliedsstatus.Passiv);
        var e = Beitragsrechner.Rechnen(Ordnung(), Saetze, [ohneAlter, ohneSatz, Mitglied(70, status: Mitgliedsstatus.Ehrenmitglied)], Jahr);
        e.Posten.ShouldBeEmpty();
        e.Abweichungen.ShouldBe([(ohneAlter.PersonId, Beitragsabweichung.AlterUnbekannt), (ohneSatz.PersonId, Beitragsabweichung.KeinSatz)]);
    }

    [Fact]
    public void Anteilig_nach_angefangenen_Monaten_oder_voller_Zeitraum()
    {
        Summe(Ordnung(), Mitglied(30, monate: 5, abteilungen: Schach)).ShouldBe(5000 + 1000);
        Summe(Ordnung(anteilig: false), Mitglied(30, monate: 5)).ShouldBe(12000);
        var quartal = Abrechnungszeitraum.Um(new(2026, 5, 3), Beitragszeitraum.Quartal);
        (quartal.Von, quartal.Bis, quartal.Text).ShouldBe((new(2026, 4, 1), new(2026, 6, 30), "2. Quartal 2026"));
        quartal.AngefangeneMonate(new(2020, 1, 1), null).ShouldBe(3);
        quartal.AngefangeneMonate(new(2026, 5, 31), null).ShouldBe(2);
        quartal.AngefangeneMonate(new(2020, 1, 1), new(2026, 5, 1)).ShouldBe(1);   // Austritt zum 30.04.
        quartal.AngefangeneMonate(new(2026, 7, 1), null).ShouldBe(0);
    }

    [Fact]
    public void Hoechstbetrag_der_Abteilungen_dann_Aufnahmegebuehr_dann_Ermaessigung()
    {
        var p = Beitragsrechner.Rechnen(Ordnung(aufnahme: 1000, abteilungen: 10000), Saetze, [Mitglied(30, neu: true, ermaessigung: 50, abteilungen: [Schach, Tennis])], Jahr).Posten;
        p.Select(x => x.BetragCent).ShouldBe([12000, 2400, 9000, -1400, 1000, -11000, -500]);
        p[^2].Text.ShouldBe("Ermäßigung");   // ohne Grund (Q-26)
        Summe(Ordnung(aufnahme: 1000), Mitglied(30, neu: true, ermaessigung: 100)).ShouldBe(0);
    }

    [Theory]
    [InlineData(-6000, Beitragsteil.Grundbeitrag)]
    [InlineData(-5000, Beitragsteil.Abteilungen)]   // nach dem Höchstbetrag
    [InlineData(-500, Beitragsteil.Aufnahmegebuehr)]
    [InlineData(-11000, Beitragsteil.Grundbeitrag, Beitragsteil.Abteilungen)]
    public void Ermaessigung_gilt_nur_fuer_die_gewaehlten_Teile(long abzug, params Beitragsteil[] teile)
    {
        var m = Mitglied(30, neu: true, ermaessigung: 50, abteilungen: [Schach, Tennis]) with { ErmaessigungTeile = teile };
        Beitragsrechner.Rechnen(Ordnung(aufnahme: 1000, abteilungen: 10000), Saetze, [m], Jahr).Posten
            .Where(p => p.Art is Positionsart.Ermaessigung or Positionsart.ErmaessigungAufnahme).Sum(p => p.BetragCent).ShouldBe(abzug);
    }

    [Fact]
    public void Familienhoechstbetrag_wird_auf_den_Cent_verteilt_und_gilt_auch_im_Nachlauf()
    {
        var o = Ordnung(aufnahme: 1000, familie: 20000);
        Beitragsmitglied[] familie = [Mitglied(40, haushalt: Haushalt), Mitglied(41, haushalt: Haushalt), Mitglied(9, haushalt: Haushalt, neu: true)];
        var e = Beitragsrechner.Rechnen(o, Saetze, familie, Jahr);
        e.Posten.Sum(p => p.BetragCent).ShouldBe(20000 + 1000);   // Aufnahmegebühr kommt dazu
        e.Posten.Where(p => p.Art == Positionsart.FamilieHoechstens).Select(p => p.BetragCent).ShouldBe([-4000, -4000, -2000], ignoreOrder: true);

        // Nachlauf: 18.000 sind schon gefordert, es bleiben höchstens 2.000; ist alles ausgeschöpft, kostet das nächste Kind nichts.
        Beitragsmitglied[] kind = [Mitglied(7, haushalt: Haushalt)];
        Beitragsrechner.Rechnen(o, Saetze, kind, Jahr, new Dictionary<Guid, long> { [Haushalt] = 18000 }).Posten.Sum(p => p.BetragCent).ShouldBe(2000);
        Beitragsrechner.Rechnen(o, Saetze, kind, Jahr, new Dictionary<Guid, long> { [Haushalt] = 20000 }).Posten.Sum(p => p.BetragCent).ShouldBe(0);

        // Ungerade Reste: Summe stimmt auf den Cent
        Summe(Ordnung(familie: 10001), familie).ShouldBe(10001);
        Summe(Ordnung(familie: 5000), Mitglied(40, haushalt: Haushalt)).ShouldBe(12000);   // allein keine Familie
    }
}
