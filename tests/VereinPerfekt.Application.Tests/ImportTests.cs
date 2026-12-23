using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Mitgliederliste übernehmen (UC-210, FA-219).</summary>
public class ImportTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;

    private const string Kopf = "Mitglieds-Nr;Name;Vorname;Geburtsdatum;Anrede;Eintritt;Austritt;Abteilung;E-Mail;Telefon;Straße;PLZ;Ort;Mutter;E-Mail Mutter;IBAN;Kontoinhaber;Mandatsdatum;Mandatsreferenz\n";
    private const string Iban1 = "DE02 1203 0000 0000 2020 51", Iban2 = "DE89 3704 0044 0532 0130 00";

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private ImportDienst Dienst(PostgresDatenbank db, Guid? wer) =>
        new(db, new FesteAusfuehrung(wer), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)), t.Dienst(db, wer, Heute));

    private static async Task<string> FehlerAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static byte[] Csv(params string[] zeilen) => Encoding.UTF8.GetBytes(Kopf + string.Join('\n', zeilen));

    private static async Task<Importeinstellungen> VorschlagAsync(ImportDienst dienst, CorePerfect.Tabellen.Tabelle tabelle) =>
        new(await dienst.VorschlagenAsync(tabelle, A), null, false, new Dictionary<string, Guid?>(), new Dictionary<int, bool>());

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string nachname, string vorname) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    [Fact]
    public async Task Familie_mit_Gruppe_Haushalt_und_Mandat_uebernehmen_und_wieder_zuruecknehmen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Jonas);
        var vorher = await BestandAsync(db);
        var tabelle = await dienst.LesenAsync("alt.csv", Csv(
            $"5001;Demirel;Can;03.04.2015;Herr;01.08.2022;;Fußball E-Jugend;familie@verein.example.org;0171 2345678;Mühlenweg 4;48268;Greven;Demirel, Aylin;familie@verein.example.org;{Iban1};Aylin Demirel;01.08.2025;M-17",
            $"5002;Demirel;Ela;07.11.2017;Frau;01.09.2024;;Fußball;familie@verein.example.org;;Mühlenweg 4;48268;Greven;Aylin Demirel;familie@verein.example.org;{Iban1};Aylin Demirel;01.08.2025;M-18",
            "1001;Kamp;Holger;12.05.1960;Herr;01.01.1981;;Schach, Tischtennis;holger@verein.example.org;02571 1234;Ringstraße 9;48268;Greven;;;;;;",
            ";Alt;Otto;01.01.1950;Herr;01.01.1970;31.12.2020;Schach;;;;;;;;;;;"), A);
        var e = await VorschlagAsync(dienst, tabelle);
        e.Felder.ShouldNotContain(Importfeld.Ignorieren);

        var p = await dienst.PruefenAsync(tabelle, e, A);
        p.Zeilen.Select(z => z.Stand).ShouldBe([Importstand.Neu, Importstand.Neu, Importstand.Neu, Importstand.Ausgelassen]);
        p.Unbekannt.ShouldBeEmpty();
        (p.Mitglieder, p.Eltern, p.Haushalte, p.Mandate).ShouldBe((3, 1, 2, 1));
        p.Zeilen[0].Einheiten.ShouldBe(["Fußball", "Fußball E-Jugend"]);
        p.Zeilen[2].Hinweise.ShouldContain(h => h.Contains("1001", StringComparison.Ordinal));   // Nummer schon vergeben
        (await BestandAsync(db)).ShouldBe(vorher);   // die Vorschau speichert nichts

        await dienst.ImportierenAsync(tabelle, e, A);
        var can = await PersonAsync(db, "Demirel", "Can");
        var ela = await PersonAsync(db, "Demirel", "Ela");
        var aylin = await PersonAsync(db, "Demirel", "Aylin");
        (await db.Q<Mitgliedsnummer>().Where(n => n.PersonId == can).Select(n => n.Nummer).SingleAsync(A)).ShouldBe(5001);
        (await db.Q<Mitgliedsnummer>().MaxAsync(n => n.Nummer, A)).ShouldBe(5003);
        (await db.Q<Sorgebeziehung>().Where(s => s.PersonId == aylin).Select(s => s.KindId).ToListAsync(A)).ShouldBe([can, ela], ignoreOrder: true);
        (await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == can || h.PersonId == ela || h.PersonId == aylin).Select(h => h.HaushaltId).Distinct().CountAsync(A)).ShouldBe(1);
        // Die Mailadresse der Mutter steht nur bei ihr, ihre Kinder teilen sich ihr Mandat.
        (await db.Gueltig<Kontaktweg>(Heute).Where(k => k.Wert == "familie@verein.example.org").Select(k => k.PersonId).ToListAsync(A)).ShouldBe([aylin]);
        var mandat = await db.Q<SepaMandat>().SingleAsync(m => m.PersonId == aylin, A);
        (mandat.Referenz, mandat.Iban).ShouldBe(("M-17", "DE02120300000000202051"));
        (await db.Gueltig<Beitragszahler>(Heute).CountAsync(b => b.ZahlerPersonId == aylin, A)).ShouldBe(2);
        // Ohne Geburtsdatum, aber Mutter: gilt als erwachsen, darf also zahlen und bestellen
        (await Familienrechte.VolljaehrigeAsync(db, Heute, [aylin, can], A)).ShouldBe([aylin]);
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(x => x.Art == Einheitsart.Verein).Select(x => x.EinheitId).SingleAsync(A);
        (await db.Gueltig<Mitgliedschaft>(new(2023, 1, 1)).AnyAsync(m => m.PersonId == can && m.EinheitId == verein, A)).ShouldBeTrue();
        (await db.Q<Postausgangseintrag>().CountAsync(x => x.EmpfaengerPersonId == aylin || x.EmpfaengerPersonId == can, A)).ShouldBe(0);

        // Dieselbe Datei noch einmal: alle schon da
        var nochmal = await dienst.PruefenAsync(tabelle, e, A);
        nochmal.SchonImportiert.ShouldNotBeNull();
        nochmal.Zeilen.Take(3).ShouldAllBe(z => z.Stand == Importstand.Vorhanden);
        (await FehlerAsync(() => dienst.ImportierenAsync(tabelle, e, A))).ShouldBe("NICHTS_NEU");

        var lauf = (await dienst.LetzteAsync(A)).ShouldHaveSingleItem();
        (lauf.Personen, lauf.Zurueckgenommen, lauf.Wer).ShouldBe((4, false, "Jonas Brinkmann"));
        await dienst.ZuruecknehmenAsync(lauf.Id, A);
        (await BestandAsync(db)).ShouldBe(vorher);
        (await dienst.LetzteAsync(A)).Single().Zurueckgenommen.ShouldBeTrue();
        (await FehlerAsync(() => dienst.ZuruecknehmenAsync(lauf.Id, A))).ShouldBe("SCHON_ZURUECK");
        (await dienst.PruefenAsync(tabelle, e, A)).Mitglieder.ShouldBe(3);
    }

    [Fact]
    public async Task Dubletten_und_unbekannte_Abteilungen_klaert_ein_Mensch()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Jonas);
        var tabelle = await dienst.LesenAsync("alt.csv", Csv(
            ";Brinkmann;Mats;21.06.2016;;01.08.2022;;Fußball;;;;;;;;;;;",         // Zeile 2: schon da
            ";Meyer-Hoffmann;Ute;05.11.1968;;01.01.1990;;;;;;;;;;;;;",             // Zeile 3: vielleicht geheiratet
            ";Neu;Nele;01.02.1990;;01.03.2020;;Turnen;;;;;;;;;;;",                 // Zeile 4: Turnen gibt es nicht
            ";Neu;Nele;01.02.1990;;01.03.2020;;Schach;;;;;;;;;;;",                 // Zeile 5: dieselbe, zweite Abteilung
            ";Kaputt;Karla;31.02.1990;;01.03.2020;;;;;;;;;;;;;"), A);              // Zeile 6
        var e = await VorschlagAsync(dienst, tabelle);
        var p = await dienst.PruefenAsync(tabelle, e, A);
        p.Zeilen.Select(z => z.Stand).ShouldBe([Importstand.Vorhanden, Importstand.Klaeren, Importstand.Neu, Importstand.Zusammengefasst, Importstand.Fehler]);
        p.Zeilen[1].Treffer.ShouldBe("Ute Hoffmann");
        var turnen = p.Unbekannt.ShouldHaveSingleItem();
        (turnen.Name, turnen.Personen, turnen.Ab).ShouldBe(("Turnen", 1, new DateOnly(2020, 3, 1)));
        (await FehlerAsync(() => dienst.ImportierenAsync(tabelle, e, A))).ShouldBe("EINHEIT_UNBEKANNT");

        var tischtennis = await db.Gueltig<Einheitsangaben>(Heute).Where(x => x.Name == "Tischtennis").Select(x => x.EinheitId).SingleAsync(A);
        e = e with { Einheiten = new Dictionary<string, Guid?> { ["Turnen"] = tischtennis } };
        (await FehlerAsync(() => dienst.ImportierenAsync(tabelle, e, A))).ShouldBe("KLAEREN");
        e = e with { Uebernehmen = new Dictionary<int, bool> { [3] = false } };
        p = await dienst.PruefenAsync(tabelle, e, A);
        p.Zeilen[2].Einheiten.ShouldBe(["Schach", "Tischtennis"]);
        await dienst.ImportierenAsync(tabelle, e, A);
        (await db.Gueltig<Personenname>(Heute).CountAsync(n => n.Nachname == "Meyer-Hoffmann" || n.Nachname == "Kaputt", A)).ShouldBe(0);
        (await db.Gueltig<Personenname>(Heute).CountAsync(n => n.Nachname == "Brinkmann" && n.Vorname == "Mats", A)).ShouldBe(1);

        // Hängt schon etwas daran, bleibt der Import
        var nele = await PersonAsync(db, "Neu", "Nele");
        await t.Dienst(db, Jonas, Heute).NameAendernAsync(nele, "Nele", "Neumann", Heute, Erfassungsart.AenderungAbDatum, null, A);
        var f = await Should.ThrowAsync<FachlicherFehler>(async () => await dienst.ZuruecknehmenAsync((await dienst.LetzteAsync(A)).Single().Id, A));
        f.Grundcode.ShouldBe("IMPORT_BENUTZT");
        f.Message.ShouldContain("Nele Neumann");
        (await db.Gueltig<Personenname>(Heute).AnyAsync(n => n.PersonId == nele, A)).ShouldBeTrue();
    }

    [Fact]
    public async Task Kind_kommt_zu_vorhandenen_Eltern_und_Geschwister_teilen_nur_dasselbe_Konto()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Jonas);
        var anschrift = await db.Gueltig<Anschrift>(Heute).Where(a => a.Strasse == "Am Sportplatz 3").FirstAsync(A);
        var tabelle = await dienst.LesenAsync("alt.csv", Csv(
            $";Brinkmann;Jule;01.02.2020;;01.01.2026;;;;;Am Sportplatz 3;{anschrift.Postleitzahl};{anschrift.Ort};Anna Brinkmann;;{Iban1};;01.01.2026;",
            $";Brinkmann;Jost;01.02.2020;;01.01.2026;;;;;Am Sportplatz 3;{anschrift.Postleitzahl};{anschrift.Ort};Anna Brinkmann;;{Iban2};;01.01.2026;",
            $";Allein;Alma;01.02.2015;;01.01.2026;;;;;;;;;;{Iban2};;01.01.2026;",
            ";Falsch;Fred;01.02.1980;;01.01.2026;;;;;;;;;;DE00 1234;;01.01.2026;"), A);
        var e = await VorschlagAsync(dienst, tabelle);
        var p = await dienst.PruefenAsync(tabelle, e, A);
        (p.Mitglieder, p.Eltern, p.Haushalte, p.Mandate).ShouldBe((4, 0, 0, 1));
        p.Zeilen[1].Hinweise.ShouldContain(h => h.Contains("anderen Konto", StringComparison.Ordinal));
        p.Zeilen[2].Hinweise.ShouldContain(h => h.Contains("Elternteil", StringComparison.Ordinal));
        p.Zeilen[3].Hinweise.ShouldContain(h => h.Contains("IBAN", StringComparison.Ordinal));
        await dienst.ImportierenAsync(tabelle, e, A);
        var (anna, jule) = (await PersonAsync(db, "Brinkmann", "Anna"), await PersonAsync(db, "Brinkmann", "Jule"));
        (await db.Q<Sorgebeziehung>().AnyAsync(s => s.PersonId == anna && s.KindId == jule, A)).ShouldBeTrue();
        (await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == jule).Select(h => h.HaushaltId).SingleAsync(A)).ShouldBe(anschrift.HaushaltId);
        await dienst.ZuruecknehmenAsync((await dienst.LetzteAsync(A)).Single().Id, A);
        (await db.Gueltig<Haushaltsmitgliedschaft>(Heute).CountAsync(h => h.HaushaltId == anschrift.HaushaltId, A)).ShouldBe(4);
    }

    [Fact]
    public async Task Nur_wer_Mitglieder_verwaltet_darf_importieren()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var lena = await PersonAsync(db, "Kemper", "Lena");
        (await FehlerAsync(() => Dienst(db, lena).LesenAsync("a.csv", Csv(";A;B"), A))).ShouldBe("NICHT_VERWALTEND");
        (await FehlerAsync(() => Dienst(db, null).LetzteAsync(A))).ShouldBe("NICHT_VERWALTEND");
        (await FehlerAsync(() => Dienst(db, Jonas).LesenAsync("a.csv", [], A))).ShouldBe("DATEI_UNLESBAR");
    }

    [Theory]
    [InlineData("Anna", "Ott", "1990-02-03", "Anna Maria", "Ott", "1990-02-03", Uebereinstimmung.Sicher)]
    [InlineData("Jürgen", "Groß", "1990-02-03", "Juergen", "Gross", "1990-02-03", Uebereinstimmung.Sicher)]
    [InlineData("Anna", "Ott", "1990-02-03", "Anna", "Kamp", "1990-02-03", Uebereinstimmung.Moeglich)]
    [InlineData("Anna", "Ott", "1990-02-03", "Anna", "Ott", "1990-03-02", Uebereinstimmung.Moeglich)]
    [InlineData("Stefan", "Meier", "1990-02-03", "Stephan", "Meyer", "1990-02-03", Uebereinstimmung.Moeglich)]
    [InlineData("Lisa", "Ott", "1990-02-03", "Lena", "Ott", "1990-02-03", Uebereinstimmung.Keine)]
    [InlineData("Anna", "Ott", "1990-02-03", "Anna", "Ott", "1961-07-20", Uebereinstimmung.Keine)]
    public void Personenvergleich_ist_vorsichtig(string v1, string n1, string g1, string v2, string n2, string g2, Uebereinstimmung erwartet) =>
        Personenvergleich.Vergleichen(new(v1, n1, DateOnly.Parse(g1, System.Globalization.CultureInfo.InvariantCulture)),
            new(v2, n2, DateOnly.Parse(g2, System.Globalization.CultureInfo.InvariantCulture))).Stand.ShouldBe(erwartet);

    private static async Task<(int, int, int, int, int, int)> BestandAsync(PostgresDatenbank db) =>
        (await db.Q<Person>().CountAsync(A), await db.Q<Haushalt>().CountAsync(A), await db.Q<Sorgebeziehung>().CountAsync(A), await db.Q<SepaMandat>().CountAsync(A),
            await db.Q<Mitgliedschaft>().CountAsync(A), await db.Q<Kontaktweg>().CountAsync(A));
}
