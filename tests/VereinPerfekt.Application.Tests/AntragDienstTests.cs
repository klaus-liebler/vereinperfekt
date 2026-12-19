using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Antraege;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

public class AntragDienstTests(Testdatenbank t)
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private AntragDienst Dienst(PostgresDatenbank db, Guid? person)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        return new(db, new FesteAusfuehrung(person), zeit, t.Dienst(db, person, Heute));
    }

    private static AntragEntwurf Kind(string nachname) => new(
        "Pia", nachname, new(2017, 3, 1), Geschlecht.Weiblich, "familie@verein.example.org", "0170 1111111", "Weg 1", "48268", "Greven",
        ["fussball-e-jugend", "Schach"], Datenschutz: true, Satzung: true, Fotos: true,
        ErziehungsberechtigtName: "Eva " + nachname, ErziehungsberechtigtMail: "familie@verein.example.org", ErziehungsberechtigteZustimmung: true,
        Unterstuetzung: "Braucht eine Begleitperson.");

    [Fact]
    public async Task Formular_zeigt_Abteilungen_mit_Schluessel_und_Bereich()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var f = await Dienst(db, null).FormularAsync(A);
        f.Verein.ShouldBe("SC26 Greven");
        f.Abteilungen.Single(a => a.Schluessel == "fussball-e-jugend").Bereich.ShouldBe("Fußball");
        f.Abteilungen.ShouldNotContain(a => a.Name == "Vorstand"); // Gremien sind keine Antragsauswahl
    }

    [Fact]
    public async Task Minderjaehrige_brauchen_Zustimmung_Pflichtfelder_werden_geprueft()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, null);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.EinreichenAsync(Kind("Ohnezustimmung") with { ErziehungsberechtigteZustimmung = false }, "direkt", null, A)))
            .Grundcode.ShouldBe("ERZIEHUNGSBERECHTIGTE");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.EinreichenAsync(Kind("Ohnesatzung") with { Satzung = false }, "direkt", null, A)))
            .Grundcode.ShouldBe("EINWILLIGUNG");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.EinreichenAsync(Kind("Falsch") with { Mail = "keine-mail" }, "direkt", null, A)))
            .Grundcode.ShouldBe("MAIL");
        (await Should.ThrowAsync<FachlicherFehler>(() => d.EinreichenAsync(Kind("Unbekannt") with { Abteilungen = ["Reiten"] }, "direkt", null, A)))
            .Grundcode.ShouldBe("ABTEILUNG");
        (await db.Q<Mitgliedsantrag>().CountAsync(a => a.Nachname == "Ohnezustimmung" || a.Nachname == "Falsch", A)).ShouldBe(0);
    }

    [Fact]
    public async Task Antrag_einreichen_und_annehmen_legt_Mitglied_mit_Haushalt_an_zweites_Annehmen_scheitert()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var id = (await Dienst(db, null).EinreichenAsync(Kind("Annehmtest"), "TYPO3", "https://www.verein.example.org/mitmachen", A)).Wert;
        var antrag = await db.Q<Mitgliedsantrag>().SingleAsync(a => a.Id == id, A);
        (antrag.Quelle, antrag.Herkunft).ShouldBe(("typo3", "https://www.verein.example.org"));
        (await db.Q<Antragseinwilligung>().CountAsync(e => e.MitgliedsantragId == id, A)).ShouldBe(5);

        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var gf = Dienst(db, jonas);
        var zeile = (await gf.ListeAsync(true, A)).Single(z => z.Id == id);
        (zeile.Stand, zeile.Alter, zeile.Abteilungen.Count).ShouldBe((Antragsstand.Offen, 9, 2));
        zeile.Unterstuetzung.ShouldBe("Braucht eine Begleitperson.");

        var ergebnis = await gf.AnnehmenAsync(id, Heute, A);
        var person = ergebnis.Wert;
        ergebnis.Folgeschritte.Schritte.ShouldContain(s => s.Text.Contains("Erziehungsberechtigte", StringComparison.Ordinal));
        (await db.Gueltig<Haushaltsmitgliedschaft>(Heute).CountAsync(h => h.PersonId == person, A)).ShouldBe(1);
        (await db.Gueltig<Kontaktweg>(Heute).CountAsync(k => k.PersonId == person && k.Art == Kontaktart.TelefonMobil, A)).ShouldBe(1);
        (await gf.ListeAsync(true, A)).ShouldNotContain(z => z.Id == id);
        (await Should.ThrowAsync<FachlicherFehler>(() => gf.AnnehmenAsync(id, Heute, A))).Grundcode.ShouldBe("ENTSCHIEDEN");
    }

    [Fact]
    public async Task Ablehnen_braucht_Grund_und_Befugnis()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var id = (await Dienst(db, null).EinreichenAsync(Kind("Ablehntest"), "direkt", null, A)).Wert;
        var anna = await PersonAsync(db, "anna.brinkmann");
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, anna).AblehnenAsync(id, "Test", A));
        var gf = Dienst(db, await PersonAsync(db, "jonas.brinkmann"));
        (await Should.ThrowAsync<FachlicherFehler>(() => gf.AblehnenAsync(id, " ", A))).Grundcode.ShouldBe("GRUND_FEHLT");
        await gf.AblehnenAsync(id, "Testantrag", A);
        (await gf.ListeAsync(false, A)).Single(z => z.Id == id).ShouldSatisfyAllConditions(
            z => z.Stand.ShouldBe(Antragsstand.Abgelehnt), z => z.Grund.ShouldBe("Testantrag"));
    }

    [Fact]
    public async Task Websites_werden_als_Origin_eingetragen_und_nur_diese_sind_erlaubt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gf = Dienst(db, await PersonAsync(db, "jonas.brinkmann"));
        await gf.SeiteEintragenAsync("https://Musik.Verein.example.org/ueber-uns", "Testseite", A);
        (await Should.ThrowAsync<FachlicherFehler>(() => gf.SeiteEintragenAsync("musik.verein.example.org", null, A))).Grundcode.ShouldBe("DOPPELT");
        (await gf.ErlaubteHerkunftAsync("https://musik.verein.example.org", A)).ShouldBeTrue();
        (await gf.ErlaubteHerkunftAsync("https://boese.example.com", A)).ShouldBeFalse();
        var seite = (await gf.SeitenAsync(A)).Single(s => s.Adresse == "https://musik.verein.example.org");
        await gf.SeiteEntfernenAsync(seite.Id, A);
        (await gf.ErlaubteHerkunftAsync("https://musik.verein.example.org", A)).ShouldBeFalse();
    }
}
