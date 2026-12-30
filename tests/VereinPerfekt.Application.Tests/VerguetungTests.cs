using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Vergütung (Modul 19): Vorschlag aus der Anwesenheit, Einreichen, Vier-Augen-Freigabe, Überweisungsdatei, Buchung, Freibeträge.</summary>
public class VerguetungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly DateOnly Vormonat = new DateOnly(Heute.Year, Heute.Month, 1).AddMonths(-1);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<(VerguetungsDienst V, AbrechnungsDienst D)> AlsAsync(PostgresDatenbank db, string kennung)
    {
        var (wer, zeit) = (new FesteAusfuehrung(await PersonAsync(db, kennung)), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero)));
        return (new(db, wer, zeit), new(db, wer, zeit, new(db, wer, zeit)));
    }

    [Fact]
    public void Betrag_je_Stunde_je_Termin_und_je_Monat()
    {
        Verguetungsregeln.BetragCent(Satzart.Stunde, 1800, 100).ShouldBe(3000);
        Verguetungsregeln.BetragCent(Satzart.Termin, 2500, 100).ShouldBe(2500);
        Verguetungsregeln.BetragCent(Satzart.Termin, 2500, 0).ShouldBe(0);
        Verguetungsregeln.BetragCent(Satzart.Monat, 20000, 0).ShouldBe(20000);
        new Freibetragszeile(default, "", Verguetungsart.Uebungsleiterpauschale, 200000, 100000, 330000, false).Warnung.ShouldBeTrue();
        new Freibetragszeile(default, "", Verguetungsart.Uebungsleiterpauschale, 200000, 90000, 330000, false).Warnung.ShouldBeFalse();
    }

    [Fact]
    public async Task Von_der_Anwesenheit_bis_zur_gebuchten_Ueberweisung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (nina, petra, bernd, lena) = (await AlsAsync(db, "nina.rolfes"), await AlsAsync(db, "petra.lohmann"), await AlsAsync(db, "bernd.albers"), await AlsAsync(db, "lena.kemper"));
        var vorschlag = await nina.D.VorschlagAsync(Vormonat, A);
        vorschlag.Count.ShouldBeGreaterThan(2);
        vorschlag.ShouldAllBe(l => l.BetragCent == 3600 && l.Minuten == 90);
        var stunden = vorschlag.Select(l => new Stundenangabe(l.AnwesenheitId!.Value, 90, null)).ToList();
        var team = vorschlag[0].EinheitId;

        (await GrundcodeAsync(() => nina.D.EinreichenAsync(Heute, stunden, [], A))).ShouldBe("MONAT_UNGUELTIG");
        stunden[0] = stunden[0] with { Minuten = 120 };
        (await GrundcodeAsync(() => nina.D.EinreichenAsync(Vormonat, stunden, [], A))).ShouldBe("GRUND_FEHLT");
        stunden[0] = stunden[0] with { Abweichung = "Elterngespräch danach" };
        (await GrundcodeAsync(() => nina.D.EinreichenAsync(Vormonat, stunden, [new(team, Heute, "Fahrt", null, 20, Verguetungsart.Aufwandsersatz)], A))).ShouldBe("POSTEN_UNGUELTIG");
        await nina.D.EinreichenAsync(Vormonat, stunden, [new(team, Vormonat.AddDays(5), "Turnier in Auental", null, 20, Verguetungsart.Minijob)], A);
        var summe = vorschlag.Count * 3600 + 1200 + 600;
        var eingereicht = (await nina.D.MeineAsync(A)).Abrechnungen.Single(a => a.Monat == Vormonat);
        (eingereicht.SummeCent, eingereicht.Positionen.Single(p => p.Text == "Fahrt 20 km: Turnier in Auental").Art).ShouldBe((summe, Verguetungsart.Aufwandsersatz));
        (await GrundcodeAsync(() => nina.D.EinreichenAsync(Vormonat, stunden, [], A))).ShouldBe("SCHON_EINGEREICHT");

        // Die Abteilungsleitung sieht nur ihre Gruppe und keine Beträge; niemand gibt die eigene frei
        var zurFreigabe = (await petra.D.ZurFreigabeAsync(A)).ShouldHaveSingleItem();
        (zurFreigabe.Id, zurFreigabe.SummeCent, zurFreigabe.Positionen.All(p => p.BetragCent is null)).ShouldBe((eingereicht.Id, null, true));
        (await GrundcodeAsync(() => nina.D.FreigebenAsync(eingereicht.Id, A))).ShouldBe("KEINE_FREIGABE");
        await petra.D.ZurueckgebenAsync(eingereicht.Id, "Der Erste war Feiertag", A);
        (await nina.D.MeineAsync(A)).Zurueckgegeben.Single().Grund.ShouldBe("Der Erste war Feiertag");
        (await nina.D.ZuTunAsync(A)).ShouldContain(z => z.Text.Contains("Feiertag"));
        stunden[0] = stunden[0] with { Minuten = 0, Abweichung = "war Feiertag" };
        await nina.D.EinreichenAsync(Vormonat, stunden, [], A);
        var neu = (await petra.D.ZurFreigabeAsync(A)).Single().Id;
        await petra.D.FreigebenAsync(neu, A);

        (await GrundcodeAsync(() => lena.D.AuszahlungenAsync(A))).ShouldBe("KEINE_KASSE");
        (await GrundcodeAsync(() => petra.V.UebersichtAsync(A))).ShouldBe("KEINE_KASSE");
        var vorher = (await bernd.D.AuszahlungenAsync(A)).Bereit;
        vorher.Count.ShouldBe(3);
        var am = Bankkalender.Ab(Heute.AddDays(1));
        await bernd.D.AuszahlenAsync(am, A);
        var lauf = (await bernd.D.AuszahlungenAsync(A)).Auszahlungen.First(z => !z.Verworfen);
        var ausgelegt = lauf.Auslagen.ShouldHaveSingleItem().Id;   // freigegebene Auslage aus den Demodaten, geht in dieselbe Überweisung
        var gesamt = vorher.Sum(b => b.SummeCent!.Value) + 3480;
        (lauf.Zahlungen, lauf.SummeCent).ShouldBe((4, gesamt));
        var datei = Encoding.UTF8.GetString((await bernd.D.DateiAsync(lauf.Id, A)).Inhalt);
        datei.ShouldContain("pain.001.001.09");
        datei.ShouldContain("<IBAN>DE75512108001245126199</IBAN>");
        datei.ShouldContain($"<CtrlSum>{(gesamt / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}</CtrlSum>");
        Encoding.UTF8.GetString((await bernd.D.DateiAsync(lauf.Id, A)).Inhalt).ShouldBe(datei);
        (await GrundcodeAsync(() => nina.D.ZurueckziehenAsync(neu, A))).ShouldBe("NICHT_MOEGLICH");

        await bernd.D.VerwerfenAsync(lauf.Id, A);
        (await bernd.D.AuszahlungenAsync(A)).Bereit.Count.ShouldBe(3);
        await bernd.D.AuszahlenAsync(am, A);
        lauf = (await bernd.D.AuszahlungenAsync(A)).Auszahlungen.First(z => !z.Verworfen);

        // Abbuchung auf dem Kontoauszug: je Abteilung eine Buchung
        var auszug = new Kontoauszug { Iban = "DE00TEST", Kennung = "verguetung-test", Bis = Heute };
        auszug.Durch(Vorgang.Neu("Test", new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero), Kanal.Automatik, regel: "Test", grund: "Test"));
        db.AddRange(auszug, new Kontoumsatz { KontoauszugId = auszug.Id, Buchungstag = Heute, BetragCent = -gesamt, Verwendungszweck = "Sammelüberweisung" });
        await db.SaveChangesAsync(A);
        var umsatz = (await bernd.D.AuszahlungenAsync(A)).Auszahlungen.First(z => z.Id == lauf.Id).Umsaetze.ShouldHaveSingleItem().Id;
        var kategorie = await db.Q<Buchungskategorie>().Where(k => k.Name.StartsWith("Übungsleitung")).Select(k => k.Id).FirstAsync(A);
        await bernd.D.BuchenAsync(lauf.Id, umsatz, kategorie, new Dictionary<Guid, Guid> { [ausgelegt] = kategorie }, A);
        (await db.Q<Buchung>().Where(b => b.KontoumsatzId == umsatz).Select(b => b.EinheitId).ToListAsync(A)).Count.ShouldBe(3);   // je Abteilung eine, dazu die Auslage einzeln
        (await nina.D.MeineAsync(A)).Abrechnungen.ShouldAllBe(a => a.Stand == Abrechnungsstand.Gebucht);
        (await GrundcodeAsync(() => bernd.D.BuchenAsync(lauf.Id, umsatz, kategorie, new Dictionary<Guid, Guid> { [ausgelegt] = kategorie }, A))).ShouldBe("SCHON_GEBUCHT");
        (await GrundcodeAsync(() => bernd.D.VerwerfenAsync(lauf.Id, A))).ShouldBe("SCHON_GEBUCHT");
    }

    [Fact]
    public async Task Verzicht_auf_die_Auszahlung_wird_je_Abteilung_Verguetung_und_Spende()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (lena, ute, bernd) = (await AlsAsync(db, "lena.kemper"), await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "bernd.albers"));
        var offen = (await lena.D.MeineAsync(A)).Abrechnungen.Single(a => a.Stand == Abrechnungsstand.Eingereicht);
        offen.Verzicht.ShouldNotBeNull().Erlaubt.ShouldBeTrue();
        // Ein zweiter Posten bei einer anderen Kostenstelle und einer aus einem Minijob, der beim Lohnbüro bleibt
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        db.AddRange(new Abrechnungsposition { VerguetungsabrechnungId = offen.Id, EinheitId = verein, Tag = Vormonat, Art = Verguetungsart.Aufwandsersatz, Text = "Fahrt 20 km", BetragCent = 600 },
            new Abrechnungsposition { VerguetungsabrechnungId = offen.Id, EinheitId = verein, Tag = Vormonat, Art = Verguetungsart.Minijob, Text = "Platzpflege", BetragCent = 5000 });
        await db.SaveChangesAsync(A);

        (await GrundcodeAsync(() => ute.D.AufAuszahlungVerzichtenAsync(offen.Id, A))).ShouldBe("UNBEKANNT");
        await lena.D.AufAuszahlungVerzichtenAsync(offen.Id, A);
        (await GrundcodeAsync(() => lena.D.AufAuszahlungVerzichtenAsync(offen.Id, A))).ShouldBe("SCHON_VERZICHTET");
        var wer = new FesteAusfuehrung(await PersonAsync(db, "bernd.albers"));
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero));
        var buch = new BuchhaltungsDienst(db, wer, zeit);
        var kategorien = await buch.KategorienAsync(abbruch: A);
        var (verguetung, spende) = (kategorien.First(k => k.Name.StartsWith("Übungsleitung", StringComparison.Ordinal)).Id, kategorien.Single(k => k.FuerSpenden).Id);
        (await GrundcodeAsync(() => bernd.D.VerzichtBuchenAsync(offen.Id, verguetung, spende, A))).ShouldBe("KEIN_VERZICHT");   // vier Augen gelten auch hier
        (await AbrechnungsDienst.UngebuchteVerzichteAsync(db, Heute.Year, A)).ShouldBe(1);
        await ute.D.FreigebenAsync(offen.Id, A);
        (await bernd.D.AuszahlungenAsync(A)).Bereit.ShouldNotContain(z => z.Id == offen.Id);
        (await bernd.D.VerzichteAsync(A)).ShouldHaveSingleItem().AuszahlbarCent.ShouldBe(offen.SummeCent!.Value + 600);
        (await bernd.D.ZuTunAsync(A)).ShouldContain(z => z.Link.EndsWith("#verzichte", StringComparison.Ordinal));
        (await GrundcodeAsync(() => ute.D.VerzichtBuchenAsync(offen.Id, verguetung, spende, A))).ShouldBe("NICHT_KASSENWART");

        await bernd.D.VerzichtBuchenAsync(offen.Id, verguetung, spende, A);
        (await lena.D.MeineAsync(A)).Abrechnungen.Single(a => a.Id == offen.Id).Stand.ShouldBe(Abrechnungsstand.Gespendet);
        (await GrundcodeAsync(() => lena.D.ZurueckziehenAsync(offen.Id, A))).ShouldBe("NICHT_MOEGLICH");
        async Task<List<Spende>> SpendenAsync() => await db.Q<Spende>().AsNoTracking().Where(s => s.VerguetungsabrechnungId == offen.Id && s.BeendetDurchId == null).ToListAsync(A);
        var paare = await SpendenAsync();
        paare.Count.ShouldBe(2);
        var ids = paare.SelectMany(s => new[] { s.BuchungId, s.AusgabeBuchungId!.Value }).ToList();
        (await db.Q<Buchung>().Where(b => ids.Contains(b.Id)).Select(b => b.BetragCent).ToListAsync(A)).Order().ShouldBe(new long[] { -offen.SummeCent!.Value, -600, 600, offen.SummeCent!.Value });

        // Ein Storno nimmt alles zurück, danach lässt sich neu buchen
        await buch.StornierenAsync(paare[0].AusgabeBuchungId!.Value, "falsche Kategorie", A);
        (await SpendenAsync()).ShouldBeEmpty();
        (await bernd.D.VerzichteAsync(A)).ShouldHaveSingleItem();
        await bernd.D.VerzichtBuchenAsync(offen.Id, verguetung, spende, A);
        (await SpendenAsync()).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Stufe_umbenennen_und_erst_unbenutzt_beenden()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var ute = await AlsAsync(db, "ute.hoffmann");
        var stufen = (await ute.V.UebersichtAsync(A)).Stufen;
        var b = stufen.Single(s => s.Name == "mit B-Lizenz");
        (await GrundcodeAsync(() => ute.V.StufeUmbenennenAsync(b.Id, stufen.First(s => s.Id != b.Id).Name, A))).ShouldBe("STUFE_VORHANDEN");
        await ute.V.StufeUmbenennenAsync(b.Id, "Trainer mit B-Lizenz", A);
        (await ute.V.UebersichtAsync(A)).Stufen.ShouldContain(s => s.Id == b.Id && s.Name == "Trainer mit B-Lizenz");
        if ((await ute.V.UebersichtAsync(A)).Vereinbarungen.Count > 0)
        {
            (await GrundcodeAsync(() => ute.V.StufeBeendenAsync(b.Id, A))).ShouldBe("STUFE_IN_GEBRAUCH");
        }

        await ute.V.StufeAnlegenAsync("Aushilfe", null, 1200, A);
        var neu = (await ute.V.UebersichtAsync(A)).Stufen.Single(s => s.Name == "Aushilfe");
        await ute.V.StufeBeendenAsync(neu.Id, A);
        (await ute.V.UebersichtAsync(A)).Stufen.ShouldNotContain(s => s.Id == neu.Id);
    }

    [Fact]
    public async Task Vereinbarung_Satzaenderung_Minijob_und_Erklaerung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ute, jonas, bernd) = (await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "bernd.albers"));
        var (ich, anna) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "anna.brinkmann"));
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        (await GrundcodeAsync(() => jonas.V.VereinbarenAsync(new(ich, verein, Verguetungsart.Ehrenamtspauschale, Satzart.Monat, null, 5000, Vormonat, null), A))).ShouldBe("EIGENE_VERGUETUNG");
        (await GrundcodeAsync(() => bernd.V.VereinbarenAsync(new(anna, verein, Verguetungsart.Minijob, Satzart.Monat, null, 30000, Vormonat, null), A))).ShouldBe("NICHT_VORSTAND");
        await ute.V.VereinbarenAsync(new(anna, verein, Verguetungsart.Minijob, Satzart.Monat, null, 58000, Vormonat, null), A);

        // Minijob: kein Freibetrag zu erklären, keine Überweisung, aber auf der Liste für das Lohnbüro und mit Warnung
        var a = await AlsAsync(db, "anna.brinkmann");
        (await a.D.MeineAsync(A)).Erklaerungen.ShouldBeEmpty();
        await a.D.EinreichenAsync(Vormonat, [], [], A);
        var id = (await ute.D.ZurFreigabeAsync(A)).Single(z => z.PersonId == anna).Id;
        await ute.D.FreigebenAsync(id, A);
        (await bernd.D.AuszahlungenAsync(A)).Bereit.ShouldNotContain(z => z.PersonId == anna);
        Encoding.UTF8.GetString(await bernd.D.LohnlisteAsync(Vormonat, A)).ShouldContain("580,00;Monatspauschale");
        (await ute.V.UebersichtAsync(A)).Freibetraege.Single(f => f.PersonId == anna).Warnung.ShouldBeTrue();
        await a.D.ZurueckziehenAsync(id, A);
        await ute.V.BeendenAsync((await ute.V.UebersichtAsync(A)).Vereinbarungen.Single(v => v.PersonId == anna).Id, Vormonat.AddDays(-1), A);
        (await a.D.MeineAsync(A)).Betrifft.ShouldBeFalse();

        // Ehrenamt: erst erklären, dann einreichen
        await ute.V.VereinbarenAsync(new(anna, verein, Verguetungsart.Ehrenamtspauschale, Satzart.Monat, null, 4000, Vormonat, Heute), A);
        (await GrundcodeAsync(() => a.D.EinreichenAsync(Vormonat, [], [], A))).ShouldBe("ERKLAERUNG_FEHLT");
        await a.D.ErklaerenAsync(Verguetungsart.Ehrenamtspauschale, 90000, A);
        await a.D.EinreichenAsync(Vormonat, [], [], A);
        (await a.D.MeineAsync(A)).Freibetraege.Single(f => f.Art == Verguetungsart.Ehrenamtspauschale).SummeCent.ShouldBe(94000);
        await a.D.ZurueckziehenAsync((await a.D.MeineAsync(A)).Abrechnungen.Single().Id, A);
        await ute.V.BeendenAsync((await ute.V.UebersichtAsync(A)).Vereinbarungen.Single(v => v.PersonId == anna).Id, Vormonat.AddDays(-1), A);

        // Neuer Satz ab nächstem Monat lässt den Vormonat unberührt; Lenas Lizenz läuft bald ab
        var stufe = (await ute.V.UebersichtAsync(A)).Stufen.Single(s => s.Name == "mit B-Lizenz");
        await ute.V.SatzAendernAsync(stufe.Id, 2600, Vormonat.AddMonths(2), A);
        var danach = await ute.V.UebersichtAsync(A);
        danach.Stufen.Single(s => s.Id == stufe.Id).Naechster.ShouldBe((Vormonat.AddMonths(2), 2600));
        danach.Vereinbarungen.Single(v => v.Person == "Lena Kemper").Hinweis!.ShouldContain("läuft am");
        (await (await AlsAsync(db, "nina.rolfes")).D.VorschlagAsync(Vormonat, A)).ShouldAllBe(l => l.SatzCent == 2400);
        (await (await AlsAsync(db, "lena.kemper")).D.ZuTunAsync(A)).ShouldContain(z => z.Text.StartsWith("Nachweis verlängern"));
    }
}
