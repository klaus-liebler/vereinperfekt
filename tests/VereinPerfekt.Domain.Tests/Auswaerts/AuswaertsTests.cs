using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Tests.Auswaerts;

public class AuswaertsTests
{
    private static readonly DateTimeOffset T = new(2026, 5, 1, 8, 0, 0, TimeSpan.Zero);

    private static Fahrangebot A(int plaetze, int kindersitze = 0, bool rollstuhl = false, Fahrtrichtung r = Fahrtrichtung.HinUndZurueck, int minute = 0) =>
        Am(new Fahrangebot { Plaetze = plaetze, Kindersitze = kindersitze, Rollstuhlplatz = rollstuhl, Richtung = r }, minute);

    private static Mitfahrgesuch G(int plaetze = 1, bool kindersitz = false, bool rollstuhl = false, Fahrtrichtung r = Fahrtrichtung.HinUndZurueck, int minute = 0) =>
        Am(new Mitfahrgesuch { Plaetze = plaetze, Kindersitz = kindersitz, Rollstuhl = rollstuhl, Richtung = r }, minute);

    private static T2 Am<T2>(T2 zeile, int minute) where T2 : Arbeitsdatensatz
    {
        zeile.AngelegtVon(Vorgang.Neu("Test", T.AddMinutes(minute), Kanal.App));
        return zeile;
    }

    [Fact]
    public void Mitfahrboerse_ueberbucht_nie_und_beachtet_Kindersitz_Rollstuhl_und_Richtung()
    {
        var auto = A(2, kindersitze: 1);
        Mitfahrboerse.Passt(auto, G(2), [G(1)]).Grundcode.ShouldBe("VOLL");
        Mitfahrboerse.Passt(auto, G(kindersitz: true), [G(kindersitz: true)]).Grundcode.ShouldBe("KINDERSITZ");
        Mitfahrboerse.Passt(auto, G(rollstuhl: true), []).Grundcode.ShouldBe("ROLLSTUHL");
        Mitfahrboerse.Passt(A(3, r: Fahrtrichtung.Hin), G(r: Fahrtrichtung.Zurueck), []).Grundcode.ShouldBe("RICHTUNG");
        Mitfahrboerse.Passt(A(3, r: Fahrtrichtung.Hin), G(r: Fahrtrichtung.Hin), []).Erlaubt.ShouldBeTrue();
        Mitfahrboerse.Passt(auto, G(), [G()]).Erlaubt.ShouldBeTrue();
    }

    [Fact]
    public void Vorschlag_setzt_schwierige_Gesuche_zuerst_und_fuellt_Autos_auf()
    {
        var gross = A(4, minute: 0);
        var mitRollstuhl = A(2, rollstuhl: true, minute: 1);
        var klein = A(1, minute: 2);
        var rollstuhl = G(2, rollstuhl: true, minute: 5);
        var einzel = G(minute: 1);
        var zuViel = G(4, minute: 2);

        var v = Mitfahrboerse.Vorschlag([gross, mitRollstuhl, klein], [einzel, zuViel, rollstuhl], new Dictionary<Guid, List<Mitfahrgesuch>>());

        v.ShouldContain((rollstuhl.Id, mitRollstuhl.Id));
        v.ShouldContain((zuViel.Id, gross.Id));
        v.ShouldContain((einzel.Id, klein.Id)); // füllt das kleinste passende Auto
        v.Count.ShouldBe(3);
    }

    [Fact]
    public void Export_in_allen_Formaten_und_Meldeportal_liest_den_eigenen_Export_wieder_ein()
    {
        Kaderzeile[] kader =
        [
            new("Mats", "Brinkmann", new(2016, 6, 21), Kaderrolle.Spieler, 7, "Tor"),
            new("Noah", "Overbeck", new(2016, 3, 8), Kaderrolle.Spieler),
            new("Jonas", "Brinkmann", null, Kaderrolle.Betreuer),
        ];

        var tabelle = Kaderexport.Formatieren(kader, Kaderformat.Tabelle, false).Split(Environment.NewLine);
        tabelle[0].ShouldBe("Nr.\tNachname\tVorname\tJahrgang\tPosition\tRolle");
        tabelle[1].ShouldBe("7\tBrinkmann\tMats\t2016\tTor\tSpieler/in");
        Kaderexport.Formatieren(kader, Kaderformat.Csv, true).ShouldContain(";Overbeck;Noah;08.03.2016;;Spieler/in");
        var text = Kaderexport.Formatieren(kader, Kaderformat.Text, false, "Meldung SC26");
        text.ShouldContain("#7 Mats Brinkmann (2016, Tor)");
        text.ShouldContain("– Noah Overbeck (2016)");
        text.ShouldContain("Betreuung:");

        var (gelesen, fehler) = Kaderexport.Einlesen(Kaderexport.Formatieren(kader, Kaderformat.Meldeportal, false) + "X\nOle;Torwart\nPia;Spieler;20x6");
        fehler.Count.ShouldBe(3);
        gelesen.Select(k => (k.Name, k.Rolle, k.Geburtsjahr, k.Rueckennummer, k.Position)).ShouldBe(
        [
            ("Mats Brinkmann", Kaderrolle.Spieler, (int?)2016, (int?)7, "Tor"), ("Noah Overbeck", Kaderrolle.Spieler, 2016, null, null),
            ("Jonas Brinkmann", Kaderrolle.Betreuer, null, null, null),
        ]);
    }

    [Fact]
    public void Kaderpruefung_mit_Rueckennummern_und_ohne_Kader()
    {
        var regeln = new Kaderregeln(null, null, null, false, Kaderangabe.Namen, RueckennummerPflicht: true, PositionPflicht: true, VorlaufMinuten: 60);
        var befunde = Kaderpruefung.Pruefen(regeln,
        [
            new Kadereintrag { Name = "Ada", Rueckennummer = 5, Position = "Tor" }, new Kadereintrag { Name = "Ben", Rueckennummer = 5 },
            new Kadereintrag { Name = "Cem" },
        ]);
        befunde.Where(b => b.Sperrt).Select(b => b.Text).ShouldBe(
            ["Ben: Position fehlt.", "Cem: Rückennummer fehlt.", "Cem: Position fehlt.", "Rückennummer 5 ist doppelt vergeben (Ada, Ben)."], ignoreOrder: true);
        regeln.Kaderfrist(T).ShouldBe(T.AddHours(-1));

        Kaderpruefung.Pruefen(regeln with { Angabe = Kaderangabe.Keine }, []).ShouldBeEmpty();
    }
}
