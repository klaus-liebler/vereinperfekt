using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;

namespace VereinPerfekt.Domain.Tests.Gemeinsam;

public class ZeitachseTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Personenname Name(string nachname) => new() { Vorname = "Lena", Nachname = nachname };

    [Fact]
    public void Aenderung_ab_Datum_grenzt_die_alte_Version_ab()
    {
        var alt = Zeitachse.Erfassen(Name("Schulte"), new(2012, 2, 1), null, Vorgang.Neu("Aufnahme", T0, Kanal.Startdaten));
        var v = Vorgang.Neu("Name geändert", T0.AddDays(10), Kanal.Verwaltung);

        var a = Zeitachse.Setzen([alt], Name("Kemper"), new(2024, 6, 15), null, v, Erfassungsart.AenderungAbDatum);

        a.Ersetzt.ShouldBe([alt]);
        alt.ErsetztDurchId.ShouldBe(v.Id);
        a.Neu.Count.ShouldBe(2);
        var links = a.Neu.Single(n => n.Erfassungsart == Erfassungsart.Abgrenzung);
        links.Nachname.ShouldBe("Schulte");
        links.GueltigBis.ShouldBe(new DateOnly(2024, 6, 15));
        a.Neu.Single(n => n.Erfassungsart == Erfassungsart.AenderungAbDatum).GueltigVon.ShouldBe(new DateOnly(2024, 6, 15));
    }

    [Fact]
    public void Stichtag_zeigt_alten_Wissensstand()
    {
        var alt = Zeitachse.Erfassen(Name("Schulte"), new(2012, 2, 1), null, Vorgang.Neu("Aufnahme", T0, Kanal.Startdaten));
        var a = Zeitachse.Setzen([alt], Name("Kemper"), new(2024, 6, 15), null, Vorgang.Neu("Name geändert", T0.AddDays(10), Kanal.Verwaltung),
            Erfassungsart.AenderungAbDatum);
        var alle = a.Neu.Append(alt).ToList();

        alle.AlsStichtag(new(2025, 1, 1)).Single().Nachname.ShouldBe("Kemper");
        alle.AlsStichtag(new(2020, 1, 1)).Single().Nachname.ShouldBe("Schulte");
        alle.AlsStichtag(new(2025, 1, 1), T0.AddDays(5)).Single().Nachname.ShouldBe("Schulte"); // damals noch nicht bekannt
    }

    [Fact]
    public void Korrektur_ohne_Grund_wird_abgelehnt()
    {
        var alt = Zeitachse.Erfassen(Name("Schulte"), new(2012, 2, 1), null, Vorgang.Neu("Aufnahme", T0, Kanal.Startdaten));
        Should.Throw<FachlicherFehler>(() =>
                Zeitachse.Setzen([alt], Name("Schultze"), alt.GueltigVon, null, Vorgang.Neu("Korrektur", T0, Kanal.Verwaltung), Erfassungsart.Korrektur))
            .Grundcode.ShouldBe("GRUND_FEHLT");
    }

    [Fact]
    public void Beenden_setzt_kein_neues_Wertstueck()
    {
        var alt = Zeitachse.Erfassen(Name("Schulte"), new(2012, 2, 1), null, Vorgang.Neu("Aufnahme", T0, Kanal.Startdaten));
        var a = Zeitachse.Setzen([alt], null, new(2026, 1, 1), null, Vorgang.Neu("Austritt", T0, Kanal.Verwaltung), Erfassungsart.AenderungAbDatum);
        a.Neu.Single().GueltigBis.ShouldBe(new DateOnly(2026, 1, 1));
    }

    [Fact]
    public void Ungueltiger_Zeitraum_wird_abgelehnt() =>
        Should.Throw<FachlicherFehler>(() => Zeitachse.Setzen<Personenname>([], Name("X"), new(2026, 5, 1), new(2026, 5, 1),
            Vorgang.Neu("x", T0, Kanal.Verwaltung), Erfassungsart.AenderungAbDatum)).Grundcode.ShouldBe("ZEITRAUM_UNGUELTIG");
}
