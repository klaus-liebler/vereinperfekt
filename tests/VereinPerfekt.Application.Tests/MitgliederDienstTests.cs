using Microsoft.EntityFrameworkCore;
using Npgsql;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

public class MitgliederDienstTests(Testdatenbank t)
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
        (await dienst.ListeAsync(new(2025, 12, 31), suche: "Kortmann", abbruch: A)).Count.ShouldBe(1);
        (await dienst.ListeAsync(new(2026, 1, 1), suche: "Kortmann", abbruch: A)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Suche_ist_fehlertolerant_bei_Umlauten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = t.Dienst(db, Demodaten.Vorfuehrperson, Heute);
        (await dienst.ListeAsync(Heute, suche: "hoelscher", abbruch: A)).Single().Sortiername.ShouldBe("Hölscher, Mia");
        (await dienst.ListeAsync(Heute, suche: "Bussmann", abbruch: A)).Single().Sortiername.ShouldBe("Bußmann, Günter");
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
            Mitgliedsstatus.Aktiv, [schach]), A);
        schritte.Hauptschritt!.Adresse.ShouldBe($"/personen/{person}");
        await using var db2 = t.Neu();
        var akte = (await t.Dienst(db2, Demodaten.Vorfuehrperson, Heute).AkteAsync(person, Heute, A))!;
        akte.Nummer.ShouldNotBeNull().ShouldBeGreaterThan(1000);
        akte.Mitgliedschaften.Select(m => m.Einheit).ShouldBe(["SC26 Greven", "Schach"]);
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

    [Fact]
    public async Task Austritt_beendet_Mitgliedschaften_und_bietet_Funktionen_an()
    {
        t.SicherstellenOderUeberspringen();
        var petra = await PersonAsync("Lohmann", "Petra");
        await using var db = t.Neu();
        var schritte = await t.Dienst(db, Demodaten.Vorfuehrperson, Heute).AustretenAsync(petra, new(2027, 1, 1), null, A);
        schritte.Hauptschritt!.Text.ShouldBe("Funktionen der Person prüfen");
        await using var db2 = t.Neu();
        (await t.Dienst(db2, Demodaten.Vorfuehrperson, Heute).ListeAsync(new(2027, 1, 1), suche: "Lohmann", abbruch: A)).ShouldBeEmpty();
    }
}
