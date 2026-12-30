using Microsoft.EntityFrameworkCore;
using Npgsql;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

public class MitgliederDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private async Task<Guid> PersonAsync(string nachname, string vorname)
    {
        await using var db = t.Neu();
        return await db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);
    }

    [Fact]
    public async Task Ohne_Funktion_keine_Mitgliederliste()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = t.Dienst(db, await PersonAsync("Brinkmann", "Ida"), Heute);
        (await dienst.DarfLesenAsync(A)).Erlaubt.ShouldBeFalse();
        await Should.ThrowAsync<FachlicherFehler>(() => dienst.ListeAsync(Heute, abbruch: A));
    }

    [Fact]
    public async Task Uebungsleitung_darf_lesen_aber_nicht_aufnehmen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = t.Dienst(db, await PersonAsync("Kemper", "Lena"), Heute);
        (await dienst.DarfLesenAsync(A)).Erlaubt.ShouldBeTrue();
        (await dienst.DarfVerwaltenAsync(A)).Grundcode.ShouldBe("NICHT_VERWALTEND");
    }

    [Fact]
    public async Task Stichtagsliste_beruecksichtigt_Austritt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = t.Dienst(db, Demodaten.Vorfuehrperson, Heute);
        (await dienst.ListeAsync(new(2025, 12, 31), abbruch: A)).ShouldContain(z => z.Sortiername.StartsWith("Kortmann"));
        (await dienst.ListeAsync(new(2026, 1, 1), abbruch: A)).ShouldNotContain(z => z.Sortiername.StartsWith("Kortmann"));
    }

    [Fact]
    public async Task Akte_zeigt_alle_Rollen_einer_Person()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var akte = (await t.Dienst(db, Demodaten.Vorfuehrperson, Heute).AkteAsync(Demodaten.Vorfuehrperson, Heute, A))!;
        akte.Funktionen.Select(f => f.Rolle).ShouldBe([Rolle.Geschaeftsfuehrung, Rolle.Uebungsleitung], ignoreOrder: true);
        akte.Mitgliedschaften.Count.ShouldBe(2);
        akte.Familie.Count(f => f.Beschreibung.StartsWith("Kind", StringComparison.Ordinal)).ShouldBe(2);
    }

    [Fact]
    public async Task Rechtliche_Betreuung_behaelt_Befugnisse_bei_Volljaehrigen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var karl = await PersonAsync("Westhues", "Karl");
        var akte = (await t.Dienst(db, Demodaten.Vorfuehrperson, Heute).AkteAsync(karl, Heute, A))!;
        akte.Familie.Single().Befugnisse.ShouldContain(Befugnis.Auskunft);
    }

    [Fact]
    public async Task Aufnahme_vergibt_fortlaufende_Nummer_und_Mitgliedschaften()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = t.Dienst(db, Demodaten.Vorfuehrperson, Heute);
        var schach = (await dienst.EinheitenAsync(Heute, A)).Single(e => e.Name == "Schach").EinheitId;
        var (person, schritte) = await dienst.AufnehmenAsync(new Aufnahme("Theo", "Lammers", new(2015, 3, 3), Geschlecht.Maennlich, Heute,
            Mitgliedsstatus.Aktiv, [schach], Wohnen.Unbekannt), A);
        schritte.Hauptschritt!.Adresse.ShouldBe($"personen/{person}");
        await using var db2 = t.Neu();
        var akte = (await t.Dienst(db2, Demodaten.Vorfuehrperson, Heute).AkteAsync(person, Heute, A))!;
        akte.Nummer.ShouldNotBeNull().ShouldBeGreaterThan(1000);
        akte.Mitgliedschaften.Select(m => m.Einheit).ShouldBe(["SC26 Greven", "Schach"]);

        // Vor einer zweiten Aufnahme fällt die Person auf, auch mit Tippfehler
        (await dienst.VielleichtSchonDaAsync("Theo", "Lamers", new(2015, 3, 3), A)).ShouldNotBeNull().PersonId.ShouldBe(person);
        (await dienst.VielleichtSchonDaAsync("Karla", "Lammers", new(2011, 5, 6), A)).ShouldBeNull();
    }

    [Fact]
    public async Task Namensaenderung_ab_Datum_und_Historie()
    {
        t.SicherstellenOderUeberspringen();
        var elif = await PersonAsync("Demir", "Elif");
        await using (var db = t.Neu())
        {
            await t.Dienst(db, Demodaten.Vorfuehrperson, Heute).NameAendernAsync(elif, "Elif", "Demir-Kaya", new(2027, 1, 1),
                Erfassungsart.AenderungAbDatum, "Heirat", A);
        }

        await using var db2 = t.Neu();
        var dienst = t.Dienst(db2, Demodaten.Vorfuehrperson, Heute);
        (await dienst.AkteAsync(elif, Heute, A))!.Name!.Nachname.ShouldBe("Demir");
        var akte = (await dienst.AkteAsync(elif, new(2027, 1, 2), A))!;
        akte.Name!.Nachname.ShouldBe("Demir-Kaya");
        akte.Historie.Count(h => h.Angabe == "Name" && h.Ersetzt).ShouldBe(1);
    }

    [Fact]
    public async Task Datenbank_verhindert_ueberlappende_Versionen()
    {
        t.SicherstellenOderUeberspringen();
        var paul = await PersonAsync("Niehues", "Paul");
        await using var db = t.Neu();
        var v = Vorgang.Neu("Fehlerhafte Erfassung", DateTimeOffset.UtcNow, Kanal.Verwaltung);
        db.Add(v);
        db.Add(Zeitachse.Erfassen(new Personenname { PersonId = paul, Vorname = "Paul", Nachname = "Doppelt" }, new(2020, 1, 1), null, v));
        // Die Ausschlussbedingung ist aufgeschoben (DEFERRABLE) und greift beim Abschluss der Transaktion.
        var e = await Should.ThrowAsync<PostgresException>(() => db.SaveChangesAsync(A));
        e.ConstraintName.ShouldBe("Personenname_keine_ueberlappung");
    }

    private BestandspflegeDienst Pflege(Infrastructure.Persistenz.PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)), t.Dienst(db, wer, Heute));

    private HaushaltDienst Haushalt(Infrastructure.Persistenz.PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)), t.Dienst(db, wer, Heute));

    [Fact]
    public async Task Umzug_Kontakt_und_Abteilungswechsel_ab_einem_Tag()
    {
        t.SicherstellenOderUeberspringen();
        var jonas = Demodaten.Vorfuehrperson;
        await using var db = t.Neu();

        // Eigene Familie, damit die Beiträge der Demofamilien gleich bleiben
        var (ida, _) = await t.Dienst(db, jonas, Heute).AufnehmenAsync(new Aufnahme("Ina", "Umzug", new(2015, 3, 3), Geschlecht.Weiblich, Heute, Mitgliedsstatus.Aktiv, [], Wohnen.Unbekannt), A);
        var (anna, _) = await t.Dienst(db, jonas, Heute).AufnehmenAsync(new Aufnahme("Alma", "Umzug", new(1985, 3, 3), Geschlecht.Weiblich, Heute, Mitgliedsstatus.Aktiv, [], Wohnen.Unbekannt), A);
        await Haushalt(db, jonas).UmziehenAsync(ida, new("Alter Weg 9", "48268", "Greven"), Heute, false, abbruch: A);
        var haushalt = await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == ida).Select(h => h.HaushaltId).SingleAsync(A);
        var v = Vorgang.Neu("Testdaten", DateTimeOffset.UtcNow, Kanal.Startdaten);
        db.AddRange(v, Zeitachse.Erfassen(new Haushaltsmitgliedschaft { HaushaltId = haushalt, PersonId = anna }, Heute, null, v));
        await db.SaveChangesAsync(A);
        var dienst = Pflege(db, jonas);
        var ab = Heute.AddDays(20);
        (await Should.ThrowAsync<FachlicherFehler>(() => Pflege(db, anna).AngabenAsync(ida, A))).Grundcode.ShouldBe("NICHT_VERWALTEND");

        // Die ganze Familie zieht um, danach zieht Anna allein weiter.
        await Haushalt(db, jonas).UmziehenAsync(ida, new("Neuer Weg 1", "48268", "Greven"), ab, true, abbruch: A);
        async Task<string?> Strasse(Guid p, DateOnly tag) => (await t.Dienst(db, jonas, Heute).AkteAsync(p, tag, A))!.Anschrift?.Strasse;
        (await Strasse(ida, ab.AddDays(-1))).ShouldBe("Alter Weg 9");
        (await Strasse(anna, ab)).ShouldBe("Neuer Weg 1");
        await Haushalt(db, jonas).UmziehenAsync(anna, new("Einzelweg 2", "48268", "Greven"), ab.AddDays(30), false, abbruch: A);
        (await Strasse(anna, ab.AddDays(30))).ShouldBe("Einzelweg 2");
        (await Strasse(ida, ab.AddDays(30))).ShouldBe("Neuer Weg 1");

        await dienst.KontaktAendernAsync(anna, "anna.neu@verein.example.org", "0151 0000000", A);
        var neu = await dienst.AngabenAsync(anna, A);
        (neu.Mail, neu.Telefon).ShouldBe(("anna.neu@verein.example.org", "0151 0000000"));
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.KontaktAendernAsync(anna, "keine Adresse", null, A))).Grundcode.ShouldBe("MAIL_UNGUELTIG");

        // Wechsel: alte Abteilung endet, neue beginnt, der Verein bleibt
        var einheiten = await t.Dienst(db, jonas, Heute).EinheitenAsync(Heute, A);
        var schach = einheiten.Single(e => e.Name == "Schach").EinheitId;
        var verein = einheiten.Single(e => e.Art == Einheitsart.Verein).EinheitId;
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.AbteilungenAendernAsync(ida, [verein], ab, A))).Grundcode.ShouldBe("EINHEIT_UNGUELTIG");
        await dienst.AbteilungenAendernAsync(ida, [schach], ab, A);
        async Task<string[]> Dabei(DateOnly tag) => (await t.Dienst(db, jonas, Heute).AkteAsync(ida, tag, A))!.Mitgliedschaften.Where(m => m.Bis is null || m.Bis > tag).Where(m => m.Von <= tag).Select(m => m.Einheit).ToArray();
        (await Dabei(ab)).ShouldBe(["SC26 Greven", "Schach"], ignoreOrder: true);
        (await Dabei(ab.AddDays(-1))).ShouldNotContain("Schach");
    }

    [Fact]
    public async Task Austritt_beendet_Mitgliedschaften_und_bietet_Funktionen_an()
    {
        t.SicherstellenOderUeberspringen();
        var petra = await PersonAsync("Lohmann", "Petra");
        await using var db = t.Neu();
        var schritte = await t.Dienst(db, Demodaten.Vorfuehrperson, Heute).AustretenAsync(petra, new(2027, 1, 1), null, A);
        schritte.Hauptschritt!.Text.ShouldBe("Funktionen der Person prüfen");
        await using var db2 = t.Neu();
        (await t.Dienst(db2, Demodaten.Vorfuehrperson, Heute).ListeAsync(new(2027, 1, 1), abbruch: A)).ShouldNotContain(z => z.Sortiername.StartsWith("Lohmann"));

        // Austritt zurücknehmen (Kündigung zurückgezogen): über das Änderungsprotokoll, danach ist sie wieder dabei
        var d2 = t.Dienst(db2, Demodaten.Vorfuehrperson, Heute);
        var austritt = (await d2.LetzterAustrittAsync(petra, A)).ShouldNotBeNull();
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));
        await new Aenderungsprotokoll(db2, new FesteAusfuehrung(Demodaten.Vorfuehrperson), zeit).ZuruecknehmenAsync(austritt, "Kündigung zurückgezogen", A);
        (await d2.ListeAsync(new(2027, 1, 1), abbruch: A)).ShouldContain(z => z.Sortiername.StartsWith("Lohmann"));
        (await d2.LetzterAustrittAsync(petra, A)).ShouldBeNull();
    }

    [Fact]
    public async Task Geburtsdatum_korrigieren_Geschlecht_und_Status_ab_Datum()
    {
        t.SicherstellenOderUeberspringen();
        var lena = await PersonAsync("Kemper", "Lena");
        var ida = await PersonAsync("Brinkmann", "Ida");
        await using var db = t.Neu();
        var d = t.Dienst(db, Demodaten.Vorfuehrperson, Heute);
        var kern = await db.Gueltig<Personenkern>(Heute).SingleAsync(k => k.PersonId == lena, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.KernAendernAsync(lena, kern.Geburtsdatum.AddDays(1), kern.Geschlecht, Heute, Erfassungsart.Korrektur, null, A))).Grundcode.ShouldBe("GRUND_FEHLT");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.KernAendernAsync(lena, kern.Geburtsdatum.AddDays(1), kern.Geschlecht, Heute, Erfassungsart.AenderungAbDatum, null, A))).Grundcode.ShouldBe("GEBURT_NUR_KORREKTUR");
        await d.KernAendernAsync(lena, kern.Geburtsdatum.AddDays(1), kern.Geschlecht, Heute, Erfassungsart.Korrektur, "Tippfehler im Antrag", A);
        (await db.Gueltig<Personenkern>(kern.Geburtsdatum.AddDays(1)).SingleAsync(k => k.PersonId == lena, A)).Geburtsdatum.ShouldBe(kern.Geburtsdatum.AddDays(1));
        await d.KernAendernAsync(lena, kern.Geburtsdatum.AddDays(1), Geschlecht.Divers, Heute.AddDays(3), Erfassungsart.AenderungAbDatum, null, A);
        (await db.Gueltig<Personenkern>(Heute).SingleAsync(k => k.PersonId == lena, A)).Geschlecht.ShouldBe(kern.Geschlecht);
        (await db.Gueltig<Personenkern>(Heute.AddDays(3)).SingleAsync(k => k.PersonId == lena, A)).Geschlecht.ShouldBe(Geschlecht.Divers);

        // Sorge der Eltern beginnt mit Idas Geburt: ein späteres Geburtsdatum passt nicht dazu
        var idaKern = await db.Gueltig<Personenkern>(Heute).SingleAsync(k => k.PersonId == ida, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.KernAendernAsync(ida, idaKern.Geburtsdatum.AddDays(10), idaKern.Geschlecht, Heute, Erfassungsart.Korrektur, "x", A))).Grundcode.ShouldBe("SORGE_VOR_GEBURT");

        await d.StatusAendernAsync(lena, Mitgliedsstatus.Ruhend, Heute.AddDays(5), true, A);
        (await db.Gueltig<Mitgliedschaft>(Heute).Where(m => m.PersonId == lena).Select(m => m.Status).ToListAsync(A)).ShouldNotContain(Mitgliedsstatus.Ruhend);
        (await db.Gueltig<Mitgliedschaft>(Heute.AddDays(5)).Where(m => m.PersonId == lena).Select(m => m.Status).ToListAsync(A)).ShouldAllBe(s => s == Mitgliedsstatus.Ruhend);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.StatusAendernAsync(lena, Mitgliedsstatus.Ruhend, Heute.AddDays(6), true, A))).Grundcode.ShouldBe("UNVERAENDERT");
    }
}
