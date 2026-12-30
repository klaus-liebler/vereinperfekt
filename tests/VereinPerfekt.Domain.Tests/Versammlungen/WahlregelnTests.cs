using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Domain.Tests.Versammlungen;

/// <summary>Vorschläge für fällige Wahlen (FA-1208).</summary>
public class WahlregelnTests
{
    private static readonly DateOnly Versammlung = new(2027, 3, 12);

    private static Satzungsregeln Regeln(int vorstand, int pruefung = 0, int weitere = 0) => new(new Dictionary<Satzungsregelart, Regelwert>
    {
        [Satzungsregelart.AmtszeitVorstand] = new(vorstand, "§ 8 Abs. 3", true),
        [Satzungsregelart.AmtszeitKassenpruefung] = new(pruefung, null, true),
        [Satzungsregelart.AmtszeitWeitereAemter] = new(weitere, null, true),
    });

    private static Amtsdauer Amt(Rolle rolle, DateOnly ab, DateOnly? bis = null) => new(rolle, Guid.NewGuid(), ab, bis);

    private static Amtsdauer[] Voll(DateOnly ab) => [Amt(Rolle.Vorstand, ab), Amt(Rolle.Kassenwart, ab), Amt(Rolle.Kassenpruefung, ab)];

    [Theory]
    [InlineData("2025-03-14", true)]    // endet 14.03.2027, zwei Tage nach der Versammlung
    [InlineData("2024-03-01", true)]    // schon abgelaufen
    [InlineData("2025-09-12", true)]    // endet genau sechs Monate später
    [InlineData("2025-11-01", false)]   // endet vor der nächsten Versammlung, aber erst in acht Monaten: nur Hinweis
    public void Faellig_ist_was_bis_kurz_nach_der_Versammlung_endet(string gewaehlt, bool vorausgewaehlt)
    {
        var v = Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, Voll(DateOnly.Parse(gewaehlt, System.Globalization.CultureInfo.InvariantCulture)), Regeln(2, 2)).ToList();
        v.Select(x => x.Rolle).ShouldBe([Rolle.Vorstand, Rolle.Kassenwart, Rolle.Kassenpruefung]);
        v.ShouldAllBe(x => x.Vorausgewaehlt == vorausgewaehlt && !x.RegelFehlt && x.Plaetze == 1);
    }

    [Fact]
    public void Frisch_Gewaehlte_brauchen_keine_Wahl() => Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, Voll(new(2026, 3, 20)), Regeln(3, 3)).ShouldBeEmpty();

    [Fact]
    public void Versetzte_Amtszeiten_ergeben_nur_die_faelligen_Plaetze()
    {
        Amtsdauer[] inhaber = [Amt(Rolle.Vorstand, new(2025, 3, 1)), Amt(Rolle.Vorstand, new(2026, 3, 1)), Amt(Rolle.Vorstand, new(2025, 3, 1)), .. Voll(new(2026, 3, 1))[1..]];
        var v = Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, inhaber, Regeln(2, 2)).Where(x => x.Vorausgewaehlt).ShouldHaveSingleItem();
        (v.Rolle, v.Plaetze).ShouldBe((Rolle.Vorstand, 2));
    }

    [Fact]
    public void Ohne_Regel_nur_ein_Hinweis_und_ein_eingetragenes_Ende_gilt_immer()
    {
        var v = Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, [Amt(Rolle.Vorstand, new(2015, 1, 1)), Amt(Rolle.Kassenwart, new(2015, 1, 1), new(2027, 3, 31)), Amt(Rolle.Kassenpruefung, new(2026, 3, 1))], Regeln(0, 1)).ToDictionary(x => x.Rolle);
        (v[Rolle.Vorstand].RegelFehlt, v[Rolle.Vorstand].Vorausgewaehlt).ShouldBe((true, false));
        (v[Rolle.Kassenwart].RegelFehlt, v[Rolle.Kassenwart].Vorausgewaehlt).ShouldBe((false, true));
        v[Rolle.Kassenpruefung].Vorausgewaehlt.ShouldBeTrue();
    }

    [Fact]
    public void Ruecktritt_macht_einen_Platz_frei_bis_jemand_nachgewaehlt_ist()
    {
        var voll = Voll(new(2026, 3, 1));
        (Rolle, DateOnly)[] zurueck = [(Rolle.Vorstand, new(2026, 9, 1))];
        var v = Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, voll, Regeln(3, 3), zurueck).ShouldHaveSingleItem();
        (v.Rolle, v.Plaetze, v.Vorausgewaehlt).ShouldBe((Rolle.Vorstand, 1, true));
        Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, [.. voll, Amt(Rolle.Vorstand, new(2026, 10, 1))], Regeln(3, 3), zurueck).ShouldBeEmpty();
        // Erst nach der Versammlung: dann noch keine Nachwahl
        Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, voll, Regeln(3, 3), [(Rolle.Vorstand, Versammlung.AddDays(1))]).ShouldBeEmpty();
        // Zusammen mit einer ohnehin fälligen Wahl
        Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, Voll(new(2025, 3, 1)), Regeln(2, 3), zurueck).Single(x => x.Rolle == Rolle.Vorstand).Plaetze.ShouldBe(2);
    }

    [Fact]
    public void Unbesetzte_Pflichtaemter_werden_vorgeschlagen_und_dieselbe_Person_zaehlt_einmal()
    {
        var ich = Guid.NewGuid();
        Amtsdauer[] inhaber = [new(Rolle.Vorstand, ich, new(2025, 3, 1)), new(Rolle.Vorstand, ich, new(2025, 3, 1))];
        var v = Wahlregeln.Vorschlaege(Einheitsart.Verein, Versammlung, inhaber, Regeln(2)).ToDictionary(x => x.Rolle, x => (x.Plaetze, x.Vorausgewaehlt));
        v.ShouldBe(new Dictionary<Rolle, (int, bool)> { [Rolle.Vorstand] = (1, true), [Rolle.Kassenwart] = (1, true), [Rolle.Kassenpruefung] = (2, true) }, ignoreOrder: true);
        Wahlregeln.Vorschlaege(Einheitsart.Abteilung, Versammlung, [], Regeln(2)).ShouldHaveSingleItem().Rolle.ShouldBe(Rolle.Abteilungsleitung);
        Wahlregeln.Vorschlaege(Einheitsart.Gremium, Versammlung, [], Regeln(2)).ShouldBeEmpty();
    }
}
