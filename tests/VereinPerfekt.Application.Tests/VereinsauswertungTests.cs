using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswertungen;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verbaende;
using VereinPerfekt.Domain.Auswertungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using CorePerfect.Auswertung;

namespace VereinPerfekt.Application.Tests;

/// <summary>Eigene Auswertungen (FA-1704, FA-1705): Kennzahlen stimmen mit der festen Statistik überein, Rechte, Speichern und Teilen, Vergleich mit früheren Abfragen.</summary>
public class VereinsauswertungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;
    private static readonly Dictionary<string, IReadOnlyList<string>> Ohne = [];

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private Auswertungsdienst Dienst(PostgresDatenbank db, Guid? person, int tageSpaeter = 0)
    {
        var tag = Heute.AddDays(tageSpaeter);
        var zeit = new FesteZeit(new DateTimeOffset(tag.ToDateTime(new(10, 0)), TimeSpan.Zero));
        var mitglieder = t.Dienst(db, person, tag);
        return new(new Vereinsauswertung(db, new FesteAusfuehrung(person), zeit, mitglieder), new Auswertungsspeicher(db, new FesteAusfuehrung(person), zeit, mitglieder));
    }

    private static Auswertungsbeschreibung B(string kennzahl, string[]? nach = null, Dictionary<string, IReadOnlyList<string>>? filter = null, Zeitraum? z = null) =>
        new(kennzahl, nach ?? [], filter ?? Ohne, z ?? (kennzahl == Vereinsauswertung.Mitglieder ? new(Zeitraumart.Fest, null, Heute) : new(Zeitraumart.LaufendesJahr)));

    [Fact]
    public async Task Kennzahlen_stimmen_mit_der_festen_Statistik_ueberein()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var mitglieder = t.Dienst(db, jonas, Heute);
        for (var i = 0; i < 6; i++)
        {
            var (id, _) = await mitglieder.AufnehmenAsync(new Aufnahme($"Test{i}", $"Probe{i}", new(1990, 5, 1), Geschlecht.Weiblich, new(Heute.Year - 2, 2, 1), Mitgliedsstatus.Aktiv, [], Wohnen.Unbekannt), A);
            await mitglieder.AustretenAsync(id, new(Heute.Year - 1, 12, 31), null, A);
        }

        var s = await StatistikDienst.RechnenAsync(db, Heute, Heute, A);
        var quelle = new Vereinsauswertung(db, new FesteAusfuehrung(jonas), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)), mitglieder);
        var katalog = await quelle.KatalogAsync(A);
        async Task<Auswertungsergebnis> Rechnen(Auswertungsbeschreibung b)
        {
            b.Pruefen(katalog, Heute).ShouldBeEmpty();
            var (von, bis) = b.Zeitraum.Tage(Heute);
            return Auswertungsrechner.Rechnen(await quelle.FaktenAsync(katalog.Kennzahl(b.Kennzahl)!, von, bis, A), b, katalog, 1);
        }

        var abteilungen = await Rechnen(B(Vereinsauswertung.Mitglieder, [Vereinsauswertung.Abteilung]));
        abteilungen.Gesamt.ShouldBe(s.Gesamt);
        abteilungen.Zellen.Where(z => z.Schluessel[0] != Auswertungsrechner.OhneAngabe).Select(z => (z.Schluessel[0], (int)z.Wert!)).Order().ShouldBe(s.Abteilungen.Where(a => a.Anzahl > 0).Select(a => (a.Name, a.Anzahl)).Order());
        (await Rechnen(B(Vereinsauswertung.Mitglieder, [Vereinsauswertung.Alter]))).Zellen.Where(z => z.Schluessel[0] != Auswertungsrechner.OhneAngabe)
            .Select(z => (z.Schluessel[0], (int)z.Wert!)).ShouldBe(s.Alter.Where(a => a.Summe > 0).Select(a => (Anzeige.Text(a.Gruppe), a.Summe)));

        foreach (var jahr in new[] { Heute.Year - 2, Heute.Year - 1 })
        {
            var zeitraum = Zeitraum.Fest(new(jahr, 1, 1), new(jahr, 12, 31));
            var j = s.Entwicklung.Single(x => x.Jahr == jahr);
            (await Rechnen(B(Vereinsauswertung.Eintritte, z: zeitraum))).Gesamt.ShouldBe(j.Eintritte);
            (await Rechnen(B(Vereinsauswertung.Austritte, z: zeitraum))).Gesamt.ShouldBe(j.Austritte);
        }

        s.Entwicklung.Single(x => x.Jahr == Heute.Year - 1).Austritte.ShouldBeGreaterThanOrEqualTo(6);
        (await Rechnen(B(Vereinsauswertung.Helferstunden, z: Zeitraum.Fest(new(Heute.Year, 1, 1), new(Heute.Year, 12, 31))))).Gesamt.ShouldBe(s.Arbeitsminuten / 60m);
        var beteiligung = await Rechnen(B(Vereinsauswertung.Beteiligung, [Vereinsauswertung.Gruppe], z: new(Zeitraumart.ZwoelfMonate)));
        beteiligung.Zellen.ShouldNotBeEmpty();
        beteiligung.Zellen.ShouldAllBe(z => z.Wert >= 0 && z.Wert <= 100);
        foreach (var a in s.Anwesenheit.Where(a => a.Quote is not null))
        {
            Math.Round(beteiligung.Zellen.Single(z => z.Schluessel[0] == a.Gruppe).Wert!.Value).ShouldBe(a.Quote!.Value, 1m);
        }
    }

    [Fact]
    public async Task Ohne_Verwaltungsrecht_gibt_es_weder_Kennzahlen_noch_Daten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, lena) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "lena.kemper"));
        var (id, _) = await Dienst(db, jonas).SpeichernAsync(null, "Bestand", B(Vereinsauswertung.Mitglieder), geteilt: true, kachel: true, A);
        foreach (var fremd in new Guid?[] { lena, null })
        {
            var dienst = Dienst(db, fremd);
            (await dienst.KatalogAsync(A)).Kennzahlen.ShouldBeEmpty();
            (await dienst.AusfuehrenAsync(B(Vereinsauswertung.Mitglieder), A)).ShouldSatisfyAllConditions(a => a.Ergebnis.ShouldBeNull(), a => a.Fehler.ShouldNotBeEmpty());
            (await dienst.GespeicherteAsync(A)).ShouldBeEmpty();
            (await dienst.SpeichernAsync(null, "X", B(Vereinsauswertung.Mitglieder), false, false, A)).Id.ShouldBeNull();
            (await Should.ThrowAsync<FachlicherFehler>(() => dienst.EntfernenAsync(id!.Value, A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
        }
    }

    [Fact]
    public async Task Kasse_wertet_Geld_und_Veranstaltungen_aus_aber_keine_Mitglieder()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (bernd, ute, petra) = (await PersonAsync(db, "bernd.albers"), await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "petra.lohmann"));
        var kasse = Dienst(db, bernd);
        (await kasse.KatalogAsync(A)).Kennzahlen.Select(k => k.Schluessel).ShouldBe([Vereinsauswertung.Einnahmen, Vereinsauswertung.Ausgaben, Vereinsauswertung.Veranstaltungen, Vereinsauswertung.Besucher, Vereinsauswertung.Karten]);
        (await Dienst(db, ute).KatalogAsync(A)).Kennzahlen.Count.ShouldBe(10);
        (await Dienst(db, petra).KatalogAsync(A)).Kennzahlen.ShouldBeEmpty();   // Abteilungsleitung: ihr Finanzcockpit, nicht das des Vereins

        // Dieselben Zahlen wie im Finanzcockpit
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));
        var wer = new FesteAusfuehrung(bernd);
        var planung = new PlanungsDienst(db, wer, zeit, new Versammlungen.BeschlussDienst(db, wer, zeit, new Kommunikation.Postausgang(db, wer, zeit)), []);
        var cockpit = await planung.CockpitAsync(Heute.Year, A);
        var bild = CorePerfect.Planung.Planrechner.Rechnen(cockpit.Fakten, cockpit.Merkmale[0], false);
        var jahr = Zeitraum.Fest(new(Heute.Year, 1, 1), new(Heute.Year, 12, 31));
        var einnahmen = (await kasse.AusfuehrenAsync(B(Vereinsauswertung.Einnahmen, [Vereinsauswertung.Kategorie, Vereinsauswertung.Kostenstelle], z: jahr), A)).Ergebnis!;
        einnahmen.Gesamt.ShouldBe(bild.Einnahmen.IstCent / 100m);
        einnahmen.Zellen.ShouldContain(z => z.Schluessel[0] == "Spenden" && z.Schluessel[1] == "ganzer Verein" && z.Wert > 0);
        (await kasse.AusfuehrenAsync(B(Vereinsauswertung.Ausgaben, z: jahr), A)).Ergebnis!.Gesamt.ShouldBe(bild.Ausgaben.IstCent / 100m);

        // Das Sommerfest vom letzten Mal: 1.186,50 Euro am Grill, 487,20 Euro Einkauf
        var zweiJahre = Zeitraum.Fest(new(Heute.Year - 1, 1, 1), new(Heute.Year, 12, 31));
        var jeFest = (await kasse.AusfuehrenAsync(B(Vereinsauswertung.Ausgaben, [Vereinsauswertung.Veranstaltung], z: zweiJahre), A)).Ergebnis!;
        jeFest.Zellen.Single(z => z.Schluessel[0].StartsWith("Sommerfest", StringComparison.Ordinal)).Wert.ShouldBe(487.20m);

        var feste = (await kasse.AusfuehrenAsync(B(Vereinsauswertung.Veranstaltungen, [Vereinsauswertung.Programm], z: zweiJahre), A)).Ergebnis!;
        feste.Zellen.Select(z => z.Schluessel[0]).ShouldContain("Turnier");
        feste.Zellen.ShouldAllBe(z => !z.Verdeckt);   // Veranstaltungen sind keine Personen
        var karten = (await kasse.AusfuehrenAsync(B(Vereinsauswertung.Karten, [Vereinsauswertung.Veranstaltung], z: Zeitraum.Fest(Heute.AddYears(-1), Heute.AddYears(1))), A)).Ergebnis!;
        karten.Gesamt.ShouldBe(await db.Q<Domain.Karten.Karte>().CountAsync(k => k.AusgestelltDurchId != null && k.BeendetDurchId == null
            && db.Q<Domain.Karten.Kartenpreis>().Any(p => p.Id == k.KartenpreisId && (p.Art == Domain.Karten.Kartenart.Normal || p.Art == Domain.Karten.Kartenart.Ermaessigt)), A));
        karten.Gesamt!.Value.ShouldBeGreaterThan(0);

        // Geteiltes sieht nur, wer die Kennzahl selbst auswerten darf
        await Dienst(db, ute).SpeichernAsync(null, "Bestand", B(Vereinsauswertung.Mitglieder), geteilt: true, kachel: false, A);
        await Dienst(db, ute).SpeichernAsync(null, "Einnahmen im Jahr", B(Vereinsauswertung.Einnahmen, [Zeitdimension.Monat]), geteilt: true, kachel: false, A);
        (await kasse.GespeicherteAsync(A)).Select(g => g.Titel).ShouldBe(["Einnahmen im Jahr"]);
        (await kasse.SpeichernAsync(null, "Bestand", B(Vereinsauswertung.Mitglieder), false, false, A)).Id.ShouldBeNull();
        (await kasse.AusfuehrenAsync(B(Vereinsauswertung.Mitglieder), A)).Ergebnis.ShouldBeNull();
        foreach (var k in new[] { Vereinsauswertung.Einnahmen, Vereinsauswertung.Besucher })
        {
            (await kasse.ProbierenAsync(B(k, [Vereinsauswertung.Veranstaltung]), A)).Ergebnis!.Gesamt!.Value.ShouldBeGreaterThan(0);
        }
    }

    [Fact]
    public async Task Speichern_teilen_aendern_und_loeschen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, ute) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "ute.hoffmann"));
        var (meine, ihre) = (Dienst(db, jonas), Dienst(db, ute));
        var abteilungen = (await meine.KatalogAsync(A)).Dimension(Vereinsauswertung.Abteilung)!.Werte!.Take(2).ToList();
        var b = B(Vereinsauswertung.Eintritte, [Zeitdimension.Monat, Vereinsauswertung.Geschlechter], new() { [Vereinsauswertung.Abteilung] = abteilungen }) with { Darstellung = Darstellung.Linie };
        var id = (await meine.SpeichernAsync(null, " Eintritte je Monat ", b, geteilt: false, kachel: true, A)).Id!.Value;
        var g = (await meine.GespeicherteAsync(A)).Single();
        (g.Id, g.Titel, g.Eigen, g.Kachel).ShouldBe((id, "Eintritte je Monat", true, true));
        (g.Beschreibung.Auswahl, g.Beschreibung.Darstellung).ShouldBe((b.Auswahl, Darstellung.Linie));
        g.Beschreibung.Dimensionen.ShouldBe(b.Dimensionen);
        (await ihre.GespeicherteAsync(A)).ShouldBeEmpty();

        (await meine.SpeichernAsync(id, "Eintritte", b, geteilt: true, kachel: false, A)).Id.ShouldBe(id);
        (await db.Q<Auswertungsfrage>().CountAsync(A)).ShouldBe(1);   // dieselbe Frage steht nur einmal da
        (await ihre.GespeicherteAsync(A)).Single().ShouldSatisfyAllConditions(x => x.Titel.ShouldBe("Eintritte"), x => x.Eigen.ShouldBeFalse());
        (await Should.ThrowAsync<FachlicherFehler>(() => ihre.SpeichernAsync(id, "Meins", b, true, false, A))).Grundcode.ShouldBe("NICHT_EIGENE_AUSWERTUNG");
        (await Should.ThrowAsync<FachlicherFehler>(() => ihre.EntfernenAsync(id, A))).Grundcode.ShouldBe("NICHT_EIGENE_AUSWERTUNG");
        await meine.EntfernenAsync(id, A);
        (await ihre.GespeicherteAsync(A)).ShouldBeEmpty();
        (await db.Q<Auswertungsvorlage>().CountAsync(A)).ShouldBe(1);   // beendet, nicht gelöscht
    }

    [Fact]
    public async Task Laeufe_stehen_je_Tag_einmal_im_Protokoll_und_schuetzen_vor_Differenzen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var mitglieder = t.Dienst(db, jonas, Heute);
        var vorgang = Vorgang.Neu("Testdaten", new DateTimeOffset(Heute.ToDateTime(new(8, 0)), TimeSpan.Zero), Kanal.Startdaten);
        db.Add(vorgang);
        for (var i = 0; i < 8; i++)
        {
            // Sechs Frauen und zwei Männer mit je zwei Stunden im Jahr 2021, für das die Demodaten keine kennen
            var (person, _) = await mitglieder.AufnehmenAsync(new Aufnahme($"Hilf{i}", $"Reich{i}", new(1990, 5, 1), i < 6 ? Geschlecht.Weiblich : Geschlecht.Maennlich, new(2020, 1, 1), Mitgliedsstatus.Aktiv, [], Wohnen.Unbekannt), A);
            var g = new Stundengutschrift { PersonId = person, Datum = new(2021, 6, 1), Minuten = 120, Taetigkeit = "Aufbau" };
            g.AngelegtVon(vorgang);
            db.Add(g);
        }

        await db.SaveChangesAsync(A);
        var jahr = Zeitraum.Fest(new(2021, 1, 1), new(2021, 12, 31));
        var alle = B(Vereinsauswertung.Helferstunden, z: jahr);
        (await Dienst(db, jonas).AusfuehrenAsync(alle, A)).ShouldSatisfyAllConditions(a => a.Fehler.ShouldBeEmpty(), a => a.Ergebnis!.Gesamt.ShouldBe(16));
        (await Dienst(db, jonas).AusfuehrenAsync(alle, A)).Fehler.ShouldBeEmpty();
        (await db.Q<Auswertungslauf>().CountAsync(A)).ShouldBe(1);
        (await Dienst(db, jonas, 1).AusfuehrenAsync(alle, A)).Fehler.ShouldBeEmpty();   // die Kachel von gestern darf heute wieder rechnen
        (await db.Q<Auswertungslauf>().CountAsync(A)).ShouldBe(2);

        // „alle“ minus „nur Frauen“ ergäbe die Stunden der zwei Männer
        var frauen = B(Vereinsauswertung.Helferstunden, filter: new() { [Vereinsauswertung.Geschlechter] = ["weiblich"] }, z: jahr);
        var abgelehnt = await Dienst(db, jonas).AusfuehrenAsync(frauen, A);
        abgelehnt.Ergebnis.ShouldBeNull();
        abgelehnt.Fehler.Single().ShouldContain("früheren Abfragen");
        (await db.Q<Auswertungslauf>().CountAsync(l => l.Ablehnung != null, A)).ShouldBe(1);
        (await Dienst(db, await PersonAsync(db, "ute.hoffmann")).AusfuehrenAsync(frauen, A)).Ergebnis!.Gesamt.ShouldBe(12);   // wer „alle“ nicht gesehen hat, darf
    }
}
