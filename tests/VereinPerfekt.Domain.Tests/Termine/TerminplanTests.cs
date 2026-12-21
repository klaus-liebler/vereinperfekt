using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;

namespace VereinPerfekt.Domain.Tests.Termine;

public class TerminplanTests
{
    private static readonly DateOnly Montag = new(2026, 11, 2);
    private static readonly Guid Verein = Guid.NewGuid(), Jugend = Guid.NewGuid(), Chor = Guid.NewGuid();
    private static readonly Guid Halle = Guid.NewGuid(), A = Guid.NewGuid(), B = Guid.NewGuid(), Platz = Guid.NewGuid();

    private static readonly Vorgang V = Vorgang.Neu("Test", DateTimeOffset.UnixEpoch, Kanal.Startdaten);

    private static (Regeltermin R, Regelterminangaben A) Woche(Guid gruppe, Guid? raum, int von = 17, int bis = 19, bool ferien = false)
    {
        var r = new Regeltermin { EinheitId = gruppe };
        return (r, Zeitachse.Erfassen(new Regelterminangaben
        {
            RegelterminId = r.Id, Wochentag = Wochentag.Montag, Beginn = new(von, 0), Ende = new(bis, 0), RaumId = raum, AuchInFerien = ferien,
        }, Montag, null, V));
    }

    private static Terminplan Plan((Regeltermin R, Regelterminangaben A)[] regeln, Gruppentermin[]? termine = null, Ferienzeit[]? ferien = null, Raumsperre[]? sperren = null, Raumreservierung[]? reservierungen = null) => new(
        regeln.Select(r => r.R).ToList(), regeln.Select(r => r.A).ToList(), termine ?? [], ferien ?? [], sperren ?? [], reservierungen ?? [],
        new Dictionary<Guid, Guid?> { [Verein] = null, [Jugend] = Verein, [Chor] = Verein },
        new(new Dictionary<Guid, Guid?> { [Halle] = null, [A] = Halle, [B] = Halle, [Platz] = null }));

    [Fact]
    public void Woechentlich_ab_Gueltigkeit_und_nur_im_Zeitraum()
    {
        var w = Woche(Jugend, A);
        w.A.GueltigBis = Montag.AddDays(14);   // ausschließlich: der dritte Montag zählt nicht mehr
        Plan([w]).Vorkommen(Montag.AddDays(-30), Montag.AddDays(60)).Select(v => v.Datum).ShouldBe([Montag, Montag.AddDays(7)]);
        Plan([w]).Vorkommen(Montag.AddDays(1), Montag.AddDays(6)).ShouldBeEmpty();
        Plan([w]).Vorkommen(Montag, Montag, new HashSet<Guid> { Chor }).ShouldBeEmpty();
    }

    [Fact]
    public void Verlegter_Termin_erscheint_nur_am_neuen_Tag_auch_von_ausserhalb_des_Zeitraums()
    {
        var w = Woche(Jugend, A);
        var verlegt = new Gruppentermin { RegelterminId = w.R.Id, Datum = Montag, NeuesDatum = Montag.AddDays(2), RaumId = Platz };
        var plan = Plan([w], [verlegt]);
        plan.Vorkommen(Montag, Montag).ShouldBeEmpty();
        var v = plan.Vorkommen(Montag.AddDays(1), Montag.AddDays(3)).ShouldHaveSingleItem();
        (v.Datum, v.Beginn, v.RaumId, v.Verlegt, v.Ausfall).ShouldBe((Montag.AddDays(2), new TimeOnly(17, 0), (Guid?)Platz, true, null));
        plan.Finden(Terminschluessel.Lesen(v.Schluessel.ToString())!.Value).ShouldBe(v);
    }

    [Fact]
    public void Ferien_des_Vereins_gelten_fuer_Gruppen_ausser_der_Termin_findet_auch_dann_statt_oder_ist_eigens_hineingelegt()
    {
        var ferien = new Ferienzeit { EinheitId = Verein, Bezeichnung = "Ferien", Von = Montag, Bis = Montag.AddDays(6) };
        var normal = Woche(Jugend, A);
        var immer = Woche(Chor, B, ferien: true);
        var plan = Plan([normal, immer], [new Gruppentermin { EinheitId = Jugend, Datum = Montag, Beginn = new(10, 0), Ende = new(11, 0) }], [ferien]);
        var tag = plan.Vorkommen(Montag, Montag);
        tag.Single(v => v.Schluessel.Id == normal.R.Id).Ausfall.ShouldBe("Ferien");
        tag.Where(v => v.Schluessel.Id != normal.R.Id).ShouldAllBe(v => v.Ausfall == null);

        var hinein = new Gruppentermin { RegelterminId = normal.R.Id, Datum = Montag.AddDays(7), NeuesDatum = Montag.AddDays(1) };
        Plan([normal], [hinein], [ferien]).Vorkommen(Montag.AddDays(1), Montag.AddDays(1)).ShouldHaveSingleItem().Ausfall.ShouldBeNull();
    }

    [Fact]
    public void Gesperrte_Halle_trifft_ihre_Teile_und_gesperrter_Teil_die_ganze_Halle_aber_nicht_den_anderen_Teil()
    {
        var (a, b, ganz) = (Woche(Jugend, A), Woche(Chor, B), Woche(Chor, Halle, 8, 9));
        string?[] Ausfaelle(Guid gesperrt) => Plan([a, b, ganz], null, null, [new Raumsperre { RaumId = gesperrt, Bezeichnung = "Boden", Von = Montag, Bis = Montag }]) is var p
            ? [p.Finden(new(a.R.Id, Montag))!.Ausfall, p.Finden(new(b.R.Id, Montag))!.Ausfall, p.Finden(new(ganz.R.Id, Montag))!.Ausfall] : [];
        Ausfaelle(Halle).ShouldBe(["Boden", "Boden", "Boden"]);
        Ausfaelle(A).ShouldBe(["Boden", null, "Boden"]);
        Ausfaelle(Platz).ShouldBe([null, null, null]);
    }

    [Fact]
    public void Doppelbelegung_zaehlt_Teil_und_Ganzes_nicht_zwei_Teile_und_nicht_anschliessende_oder_abgesagte_Termine()
    {
        int Konflikte(params (Regeltermin, Regelterminangaben)[] w) => Plan(w) is var p ? p.Konflikte(Montag, Montag).Count : 0;
        Konflikte(Woche(Jugend, A), Woche(Chor, B)).ShouldBe(0);
        Konflikte(Woche(Jugend, A), Woche(Chor, Halle)).ShouldBe(1);
        Konflikte(Woche(Jugend, A), Woche(Chor, A, 18, 20)).ShouldBe(1);
        Konflikte(Woche(Jugend, A), Woche(Chor, A, 19, 20)).ShouldBe(0);
        Konflikte(Woche(Jugend, null), Woche(Chor, null)).ShouldBe(0);

        var (x, y) = (Woche(Jugend, A), Woche(Chor, A));
        var aus = new Gruppentermin { RegelterminId = x.R.Id, Datum = Montag };
        aus.BeendetVon(V);
        var plan = Plan([x, y], [aus]);
        plan.Konflikte(Montag, Montag).ShouldBeEmpty();
        plan.Finden(new(x.R.Id, Montag))!.Ausfall.ShouldBe(Terminplan.OhneGrund);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0190000000007000800000000000000a-20261332")]
    [InlineData("0190000000007000800000000000000a-20261102-1")]
    public void Unlesbarer_Schluessel_ergibt_nichts(string text) => Terminschluessel.Lesen(text).ShouldBeNull();

    [Fact]
    public void Kennung_ist_je_Tag_verschieden_und_bleibt_gleich()
    {
        var id = Guid.NewGuid();
        new Terminschluessel(id, Montag).Kennung.ShouldBe(new Terminschluessel(id, Montag).Kennung);
        new Terminschluessel(id, Montag).Kennung.ShouldNotBe(new Terminschluessel(id, Montag.AddDays(7)).Kennung);
        new Terminschluessel(id, null).Kennung.ShouldBe(id);
    }

    [Fact]
    public void Termin_ueber_Mitternacht_belegt_den_Raum_bis_in_den_naechsten_Tag()
    {
        var nacht = Woche(Chor, A, 22, 1);
        Gruppentermin Frueh(int beginn) => new() { EinheitId = Jugend, Datum = Montag.AddDays(1), Beginn = new(beginn, 0), Ende = new(9, 0), RaumId = Halle };
        var plan = Plan([nacht], [Frueh(0), Frueh(1)]);
        plan.Finden(new(nacht.R.Id, Montag))!.EndetAm.ShouldBe(Montag.AddDays(1).ToDateTime(new(1, 0)));
        plan.Konflikte(Montag, Montag.AddDays(1)).Count(k => k.A.Schluessel == new Terminschluessel(nacht.R.Id, Montag).ToString()).ShouldBe(1);

        Terminplan.ZeitenGueltig(new(22, 0), new(1, 0)).ShouldBeTrue();
        Terminplan.ZeitenGueltig(new(22, 0), new(0, 0)).ShouldBeTrue();
        Terminplan.ZeitenGueltig(new(18, 0), new(18, 0)).ShouldBeFalse();
        Terminplan.ZeitenGueltig(new(18, 0), new(17, 30)).ShouldBeFalse();
    }
}
