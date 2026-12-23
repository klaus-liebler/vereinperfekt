using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Datenschutz;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Datenauskunft und Anonymisieren (FA-220, FA-221): Liste vollständig, Rechte, Inhalt, Hindernisse.</summary>
public class DatenschutzTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    internal static readonly DateOnly Heute = new(2026, 12, 21);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    internal static DatenschutzDienst Dienst(PostgresDatenbank db, Guid? person, DateOnly? am = null)
    {
        var zeit = new FesteZeit(new DateTimeOffset((am ?? Heute).ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, ausfuehrung, zeit, new PdfErzeuger(), Testdatenbank.Feldschutz, new Application.Kommunikation.Postausgang(db, ausfuehrung, zeit));
    }

    internal static async Task<Guid> PersonAsync(PostgresDatenbank db, string vorname, string nachname) =>
        await db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    private static IEnumerable<(Type Tabelle, string Spalte, Type Ziel)> Verweise() =>
        Datenbank.Entitaetstypen.SelectMany(t => t.GetProperties()
            .Where(p => (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?)) && p.Name.EndsWith("Id", StringComparison.Ordinal) && p.Name != "Id")
            .Select(p => (t, p.Name, Fremdschluessel.Ziel(t, p.Name)))
            .Where(v => v.Item3 is not null)
            .Select(v => (v.t, v.Name, v.Item3!)));

    /// <summary>Eine neue Tabelle mit Personenbezug muss sich entscheiden, sonst fehlt sie in Auskunft und Anonymisierung.</summary>
    [Fact]
    public void Jede_Personenspalte_steht_in_der_Liste()
    {
        var spalten = Verweise().Where(v => v.Ziel == typeof(Person)).Select(v => $"{v.Tabelle.Name}.{v.Spalte}").Order().ToList();
        var liste = Personendaten.Bereiche.Select(b => $"{b.Tabelle}.{b.Spalte}").Order().ToList();
        liste.ShouldBe(spalten);
    }

    [Fact]
    public void Was_auf_geloeschte_Zeilen_zeigt_geht_mit()
    {
        foreach (var b in Personendaten.Bereiche.Where(b => b.Umgang == Umgang.Loeschen && !Personendaten.Kern.Contains(b.Tabelle)))
        {
            var abhaengig = Verweise().Where(v => v.Ziel.Name == b.Tabelle && v.Tabelle.Name != b.Tabelle).Select(v => $"{v.Tabelle.Name}.{v.Spalte}").Order().ToList();
            (b.Mit ?? []).Order().ToList().ShouldBe(abhaengig, b.Tabelle);
        }

        foreach (var b in Personendaten.Bereiche.Where(b => b.Umgang == Umgang.Schwaerzen))
        {
            var typ = Datenbank.Entitaetstypen.Single(t => t.Name == b.Tabelle);
            b.Geschwaerzt.ShouldNotBeEmpty();
            b.Geschwaerzt!.ShouldAllBe(s => typ.GetProperty(s) != null && typ.GetProperty(s)!.PropertyType == typeof(string));
        }
    }

    [Fact]
    public void Spaltennamen_werden_lesbar()
    {
        DatenschutzDienst.Beschriftung("RueckgabeBis").ShouldBe("Rückgabe bis");
        DatenschutzDienst.Beschriftung("KautionCent").ShouldBe("Kaution");
        DatenschutzDienst.Beschriftung("GueltigVon").ShouldBe("Gültig von");
    }

    [Fact]
    public async Task Eltern_bekommen_Auskunft_fuer_ihre_Kinder_aber_nicht_fuer_andere()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var derya = await PersonAsync(db, "Derya", "Yilmaz");
        var dienst = Dienst(db, derya);
        var fuerMich = await dienst.FuerMichAsync(A);
        fuerMich.ShouldContain(p => p.PersonId == derya && p.Selbst);
        var emir = fuerMich.Single(p => !p.Selbst).PersonId;
        (await dienst.DarfAuskunftAsync(emir, A)).Erlaubt.ShouldBeTrue();
        (await dienst.DarfAuskunftAsync(Demodaten.Vorfuehrperson, A)).Grundcode.ShouldBe("KEINE_AUSKUNFT");
        await Should.ThrowAsync<FachlicherFehler>(() => dienst.AuskunftAsync(Demodaten.Vorfuehrperson, A));

        var auskunft = await dienst.AuskunftAsync(emir, A);
        auskunft.Abschnitte.Select(a => a.Ueberschrift).ShouldContain("Mitgliedschaften");
        auskunft.Abschnitte.Single(a => a.Ueberschrift == "Sorgeberechtigte").Zeilen.ShouldContain(z => z.Contains("Derya Yilmaz"));
        var profil = auskunft.Abschnitte.Single(a => a.Ueberschrift == "Teilhabeprofil");
        profil.Kopf.ShouldContain("Angabe");
        profil.Zeilen.Select(z => z[^1]).ShouldNotContain(w => w.Contains("Schlüssel fehlt"));
    }

    [Fact]
    public async Task Auskunft_nennt_Daten_lesbar_und_ohne_Geheimnisse()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var derya = await PersonAsync(db, "Derya", "Yilmaz");
        var auskunft = await Dienst(db, derya).AuskunftAsync(derya, A);
        auskunft.Abschnitte.Single(a => a.Ueberschrift == "Telefon und E-Mail").Zeilen.ShouldContain(z => z.Contains("0171 0000001"));
        auskunft.Abschnitte.Single(a => a.Ueberschrift == "Anschrift").Zeilen.ShouldContain(z => z.Contains("Lindenweg 12"));
        var mitgliedschaft = auskunft.Abschnitte.Single(a => a.Ueberschrift == "Mitgliedschaften");
        mitgliedschaft.Kopf.ShouldContain("Einheit");
        mitgliedschaft.Zeilen.ShouldContain(z => z.Contains("SC26 Greven"));
        auskunft.Abschnitte.SelectMany(a => a.Kopf).ShouldNotContain("Code hash");

        var (name, pdf) = await Dienst(db, derya).PdfAsync(derya, A);
        name.ShouldStartWith("datenauskunft-derya-yilmaz-");
        pdf.Take(4).ShouldBe("%PDF"u8.ToArray());

        // Stimmzettel (WK-1121): nur, wofür; nichts von Schlüssel und Unterschrift
        var umfrage = await db.Q<Domain.Umfragen.Umfrage>().FirstAsync(u => u.Anonym, A);
        db.Add(new Domain.Versammlungen.Stimmvermerk { StimmurneId = await db.Q<Domain.Versammlungen.Stimmurne>().Where(u => u.UmfrageId == umfrage.Id).Select(u => u.Id).SingleAsync(A), PersonId = derya, Verdeckt = [1], Unterschrift = [2] });
        await db.SaveChangesAsync(A);
        var stimmen = (await Dienst(db, derya).AuskunftAsync(derya, A)).Abschnitte.Single(a => a.Ueberschrift.StartsWith("Stimmzettel", StringComparison.Ordinal));
        (stimmen.Kopf.Count, stimmen.Zeilen.Single().Single()).ShouldBe((1, umfrage.Titel));
    }

    [Fact]
    public async Task Verwaltung_sieht_Ehemalige_und_Hindernisse()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Demodaten.Vorfuehrperson);
        var olaf = await PersonAsync(db, "Olaf", "Kortmann");
        (await dienst.EhemaligeAsync(A)).ShouldContain(e => e.PersonId == olaf && e.Ausgetreten == new DateOnly(2026, 1, 1));
        (await dienst.VorschauAsync(Demodaten.Vorfuehrperson, A)).Moeglich.Grundcode.ShouldBe("NOCH_MITGLIED");
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, olaf).EhemaligeAsync(A));
    }
}

/// <summary>Anonymisieren ändert die Datenbank, deshalb mit eigener Kopie.</summary>
public class AnonymisierungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anonymisieren_ersetzt_den_Namen_loescht_Eigenes_und_behaelt_Statistik()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var olaf = await DatenschutzTests.PersonAsync(db, "Olaf", "Kortmann");
        var dienst = DatenschutzTests.Dienst(db, Demodaten.Vorfuehrperson);
        var vorschau = await dienst.VorschauAsync(olaf, A);
        vorschau.Moeglich.Erlaubt.ShouldBeTrue(vorschau.Moeglich.Text);
        vorschau.Bereiche.ShouldContain(b => b.Ueberschrift == "Anmeldung" && b.Umgang == Umgang.Loeschen);
        vorschau.Bereiche.ShouldContain(b => b.Ueberschrift == "Mitgliedschaften" && b.Umgang == Umgang.Behalten);
        var mitgliedschaften = await db.Q<Mitgliedschaft>().CountAsync(m => m.PersonId == olaf, A);
        var brief = new Domain.Kommunikation.Postausgangseintrag { EmpfaengerPersonId = olaf, Adresse = "olaf@verein.example.org", Betreff = "Abschied", Text = "Lieber Olaf", Anlass = "Test" };
        var vorgang = Vorgang.Neu("Test", DateTimeOffset.UtcNow, Kanal.Verwaltung);
        brief.Durch(vorgang);
        db.AddRange(vorgang, brief);
        await db.SaveChangesAsync(A);

        (await dienst.AnonymisierenAsync(olaf, A)).Meldung.ShouldContain("Olaf Kortmann ist anonymisiert");

        await using var neu = t.Neu();
        var namen = await neu.Q<Personenname>().Where(n => n.PersonId == olaf).ToListAsync(A);
        namen.Single().Vorname.ShouldBe("Anonymisiert");
        (await neu.Q<Personenkern>().SingleAsync(k => k.PersonId == olaf, A)).Geburtsdatum.ShouldBe(new DateOnly(1970, 1, 1));
        (await neu.Q<Zugang>().AnyAsync(z => z.PersonId == olaf, A)).ShouldBeFalse();
        (await neu.Q<Kontaktweg>().AnyAsync(k => k.PersonId == olaf, A)).ShouldBeFalse();
        (await neu.Q<Domain.Kommunikation.Postausgangseintrag>().SingleAsync(p => p.Id == brief.Id, A)).ShouldSatisfyAllConditions(p => p.Adresse.ShouldBe(""), p => p.Text.ShouldBe(""), p => p.Betreff.ShouldBe("Abschied"));
        (await neu.Q<Haushaltsmitgliedschaft>().AnyAsync(h => h.PersonId == olaf, A)).ShouldBeFalse();
        (await neu.Q<Mitgliedschaft>().CountAsync(m => m.PersonId == olaf, A)).ShouldBe(mitgliedschaften);
        (await neu.Q<Datenschutzschritt>().AnyAsync(x => x.PersonId == olaf && x.Art == Datenschutzart.Anonymisiert, A)).ShouldBeTrue();

        var danach = DatenschutzTests.Dienst(neu, Demodaten.Vorfuehrperson);
        (await danach.EhemaligeAsync(A)).ShouldNotContain(e => e.PersonId == olaf);
        (await danach.VorschauAsync(olaf, A)).Moeglich.Grundcode.ShouldBe("SCHON_ANONYM");

        // Die Ausnahme galt nur für das eine Speichern
        neu.Remove(await neu.Q<Mitgliedschaft>().FirstAsync(m => m.PersonId == olaf, A));
        await Should.ThrowAsync<InvalidOperationException>(() => neu.SaveChangesAsync(A));
    }

}

/// <summary>Eigene Kopie: Die Forderung soll keinen anderen Test stören.</summary>
public class AufbewahrungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Finanzdaten_halten_die_Anonymisierung_zehn_Jahre_auf()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var olaf = await DatenschutzTests.PersonAsync(db, "Olaf", "Kortmann");
        var vorgang = Vorgang.Neu("Test", DateTimeOffset.UtcNow, Kanal.Verwaltung);
        var forderung = new Domain.Finanzen.Forderung { Nummer = 99999, ZahlerPersonId = olaf, Faellig = new(2025, 3, 1) };
        forderung.Durch(vorgang);
        db.AddRange(vorgang, forderung);
        await db.SaveChangesAsync(A);

        var vorschau = await DatenschutzTests.Dienst(db, Demodaten.Vorfuehrperson).VorschauAsync(olaf, A);
        vorschau.Moeglich.Grundcode.ShouldBe("STEUERLICHE_AUFBEWAHRUNG");
        vorschau.FruehestensAb.ShouldBe(new DateOnly(2036, 1, 1));
        await Should.ThrowAsync<FachlicherFehler>(() => DatenschutzTests.Dienst(db, Demodaten.Vorfuehrperson).AnonymisierenAsync(olaf, A));

        // Bis dahin einschränken (Art. 18): weg, was die Buchführung nicht braucht; Name bleibt
        vorschau.Einschraenken.Erlaubt.ShouldBeTrue();
        await DatenschutzTests.Dienst(db, Demodaten.Vorfuehrperson).EinschraenkenAsync(olaf, A);
        await using var neu = t.Neu();
        (await neu.Q<Kontaktweg>().AnyAsync(k => k.PersonId == olaf, A)).ShouldBeFalse();
        (await neu.Q<Zugang>().AnyAsync(z => z.PersonId == olaf, A)).ShouldBeFalse();
        (await neu.Gueltig<Personenname>(DatenschutzTests.Heute).SingleAsync(n => n.PersonId == olaf, A)).Nachname.ShouldBe("Kortmann");
        var zeile = (await DatenschutzTests.Dienst(neu, Demodaten.Vorfuehrperson).EhemaligeAsync(A)).Single(e => e.PersonId == olaf);
        (zeile.Eingeschraenkt, zeile.Einschraenkbar).ShouldBe((true, false));
        (await Should.ThrowAsync<FachlicherFehler>(() => DatenschutzTests.Dienst(neu, Demodaten.Vorfuehrperson).EinschraenkenAsync(olaf, A))).Grundcode.ShouldBe("SCHON_EINGESCHRAENKT");
    }
}

public class DatenschutzautomatikTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Automatik_kuendigt_an_laesst_zurueckstellen_und_anonymisiert_am_Tag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var olaf = await DatenschutzTests.PersonAsync(db, "Olaf", "Kortmann");   // ausgetreten zum 01.01.2026, Frist 365 Tage
        var heute = DatenschutzTests.Heute;
        (await DatenschutzTests.Dienst(db, null).AutomatikAsync(A)).ShouldBeGreaterThan(0);
        var plan = (await DatenschutzTests.Dienst(db, Demodaten.Vorfuehrperson).EhemaligeAsync(A)).Single(e => e.PersonId == olaf);
        (plan.Vorhaben, plan.Angekuendigt, plan.Geplant).ShouldBe((Datenschutzart.Anonymisiert, true, heute.AddDays(DatenschutzDienst.Vorlauf)));
        (await db.Q<Domain.Kommunikation.Postausgangseintrag>().CountAsync(p => p.Anlass == "Datenschutz", A)).ShouldBeGreaterThan(0);

        await DatenschutzTests.Dienst(db, null).AutomatikAsync(A);   // am selben Tag nicht noch einmal
        (await db.Q<Datenschutzschritt>().CountAsync(s => s.PersonId == olaf && s.Art == Datenschutzart.Angekuendigt, A)).ShouldBe(1);

        var gf = DatenschutzTests.Dienst(db, Demodaten.Vorfuehrperson);
        (await Should.ThrowAsync<FachlicherFehler>(() => gf.ZurueckstellenAsync(olaf, new(2027, 3, 1), " ", A))).Grundcode.ShouldBe("GRUND_FEHLT");
        await gf.ZurueckstellenAsync(olaf, new(2027, 3, 1), "Ehrung wird vorbereitet", A);
        plan = (await gf.EhemaligeAsync(A)).Single(e => e.PersonId == olaf);
        (plan.Angekuendigt, plan.ZurueckgestelltBis, plan.Zurueckgestellt).ShouldBe((false, new DateOnly(2027, 3, 1), "Ehrung wird vorbereitet"));

        await DatenschutzTests.Dienst(db, null, heute.AddDays(DatenschutzDienst.Vorlauf)).AutomatikAsync(A);   // ruht
        (await db.Q<Datenschutzschritt>().AnyAsync(s => s.PersonId == olaf && s.Art == Datenschutzart.Anonymisiert, A)).ShouldBeFalse();

        await DatenschutzTests.Dienst(db, null, new(2027, 3, 2)).AutomatikAsync(A);   // neu angekündigt
        await DatenschutzTests.Dienst(db, null, new(2027, 4, 1)).AutomatikAsync(A);
        await using var neu = t.Neu();
        (await neu.Q<Datenschutzschritt>().AnyAsync(s => s.PersonId == olaf && s.Art == Datenschutzart.Anonymisiert, A)).ShouldBeTrue();
        (await neu.Q<Personenname>().SingleAsync(n => n.PersonId == olaf, A)).Vorname.ShouldBe("Anonymisiert");
    }
}
