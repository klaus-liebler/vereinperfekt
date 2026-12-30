using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Antraege;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

public class AntragDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private AntragDienst Dienst(PostgresDatenbank db, Guid? person, int tageSpaeter = 0)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Heute.AddDays(tageSpaeter).ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, ausfuehrung, zeit, t.Dienst(db, person, Heute), new Postausgang(db, ausfuehrung, zeit));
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
        (await Should.ThrowAsync<FachlicherFehler>(() => d.EinreichenAsync(Kind("Falsch") with { Mail = "Text <a@verein.example.org>" }, "direkt", null, A)))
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

        var ergebnis = await gf.AnnehmenAsync(id, Heute, abbruch: A);
        var person = ergebnis.Wert;
        ergebnis.Folgeschritte.Schritte.ShouldContain(s => s.Text.Contains("sorgeberechtigt", StringComparison.Ordinal) && s.Adresse.StartsWith("personen/", StringComparison.Ordinal));
        (await db.Gueltig<Haushaltsmitgliedschaft>(Heute).CountAsync(h => h.PersonId == person, A)).ShouldBe(1);
        // Die Mutter steht mit Sorgebeziehung im selben Haushalt und bekommt die Post (FA-229)
        var eltern = await VereinPerfekt.Application.Personen.Familienrechte.ZustellberechtigteAsync(db, Heute, [person], A);
        var mutter = eltern[person].ShouldHaveSingleItem();
        (await db.Gueltig<Personenname>(Heute).SingleAsync(n => n.PersonId == mutter, A)).Vorname.ShouldBe("Eva");
        (await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == mutter).Select(h => h.HaushaltId).SingleAsync(A))
            .ShouldBe(await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == person).Select(h => h.HaushaltId).SingleAsync(A));
        (await db.Gueltig<Kontaktweg>(Heute).CountAsync(k => k.PersonId == person && k.Art == Kontaktart.TelefonMobil, A)).ShouldBe(1);
        (await gf.ListeAsync(true, A)).ShouldNotContain(z => z.Id == id);
        (await Should.ThrowAsync<FachlicherFehler>(() => gf.AnnehmenAsync(id, Heute, abbruch: A))).Grundcode.ShouldBe("ENTSCHIEDEN");
    }

    /// <summary>Geschwister kommen in den Haushalt der Eltern statt in einen neuen (FA-236); wer schon erfasst ist, wird nicht doppelt angelegt.</summary>
    [Fact]
    public async Task Annehmen_schlaegt_den_vorhandenen_Haushalt_vor_und_nimmt_eine_erfasste_Person()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gf = Dienst(db, await PersonAsync(db, "jonas.brinkmann"));
        AntragEntwurf Von(string vorname, string mail, string strasse) => Kind("Geschwister") with { Vorname = vorname, Mail = mail, ErziehungsberechtigtMail = mail, Strasse = strasse };
        async Task<Guid> Eingang(AntragEntwurf e) => (await Dienst(db, null).EinreichenAsync(e, "direkt", null, A)).Wert;
        Task<Guid> Haushalt(Guid p) => db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == p).Select(h => h.HaushaltId).SingleAsync(A);

        var erste = await Eingang(Von("Pia", "geschwister@verein.example.org", "Geschwisterweg 1"));
        (await gf.ListeAsync(true, A)).Single(z => z.Id == erste).Haushalte.ShouldBeEmpty();
        var pia = (await gf.AnnehmenAsync(erste, Heute, abbruch: A)).Wert;

        // Dieselbe Mutter, andere Anschrift im Antrag; und dieselbe Anschrift mit anderer Mail
        var (ueberMutter, ueberOrt, fremd) = (await Eingang(Von("Tom", "geschwister@verein.example.org", "Andersweg 9")), await Eingang(Von("Ole", "oma@verein.example.org", "geschwisterweg 1 ")), await Eingang(Von("Fee", "fremd@verein.example.org", "Fremdweg 3")));
        var liste = await gf.ListeAsync(true, A);
        liste.Single(z => z.Id == ueberMutter).Haushalte.ShouldHaveSingleItem().ShouldSatisfyAllConditions(h => h.UeberEltern.ShouldBeTrue(), h => h.Text.ShouldContain("Geschwisterweg 1"));
        liste.Single(z => z.Id == ueberOrt).Haushalte.ShouldHaveSingleItem().UeberEltern.ShouldBeFalse();
        liste.Single(z => z.Id == fremd).Haushalte.ShouldBeEmpty();
        var tom = (await gf.AnnehmenAsync(ueberMutter, Heute, liste.Single(z => z.Id == ueberMutter).Haushalte[0].HaushaltId, abbruch: A)).Wert;
        (await Haushalt(tom)).ShouldBe(await Haushalt(pia));

        // Fee steht schon ohne Mitgliedschaft in der Verwaltung
        var fee = await new FamilienDienst(db, new FesteAusfuehrung(await PersonAsync(db, "jonas.brinkmann")), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)), t.Dienst(db, await PersonAsync(db, "jonas.brinkmann"), Heute))
            .PersonAnlegenAsync("Fee", "Geschwister", new(2017, 3, 1), null, null, A);
        (await gf.ListeAsync(true, A)).Single(z => z.Id == fremd).MoeglicheDubletten.ShouldContain(d => d.PersonId == fee);
        (await gf.AnnehmenAsync(fremd, Heute, person: fee, abbruch: A)).Wert.ShouldBe(fee);
    }

    [Fact]
    public async Task Einreichen_stellt_Bestaetigung_ohne_freie_Eingaben_ein_und_der_Postausgang_nennt_den_Antrag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var e = Kind("Bestaetigt") with { Vorname = "https://boese.example.com", Mail = "Bestaetigt@verein.example.org", ErziehungsberechtigtMail = "Bestaetigt-Eltern@verein.example.org" };
        var ergebnis = await Dienst(db, null).EinreichenAsync(e, "direkt", null, A);
        ergebnis.Folgeschritte.Meldung.ShouldContain("Bestätigung geht an bestaetigt@verein.example.org und bestaetigt-eltern@verein.example.org");

        var post = await db.Q<Postausgangseintrag>().SingleAsync(p => p.MitgliedsantragId == ergebnis.Wert && p.Adresse == "bestaetigt@verein.example.org", A);
        (post.EmpfaengerPersonId, post.Adresse, post.Anlass).ShouldBe((null, "bestaetigt@verein.example.org", AntragDienst.AnlassEingang));
        post.Betreff.ShouldBe("Ihr Mitgliedsantrag beim SC26 Greven ist angekommen");
        post.Text.ShouldContain("19.12.2026 um 11:00 Uhr");
        post.Text.ShouldContain("Fußball: Fußball E-Jugend");
        post.Text.ShouldNotContain("boese.example.com");
        post.Text.ShouldNotContain("Bestaetigt");
        post.Text.ShouldNotContain("Begleitperson");
        (await db.Q<Vorgang>().SingleAsync(v => v.Id == post.VorgangId, A)).ShouldSatisfyAllConditions(
            v => v.Kanal.ShouldBe(Kanal.OnlineAntrag), v => v.HandelndePersonId.ShouldBeNull());

        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        var uebersicht = (await new Postausgang(db, new FesteAusfuehrung(jonas), zeit).SeiteAsync(new(), A)).Zeilen;
        uebersicht.Single(z => z.Id == post.Id).Empfaenger.ShouldBe("https://boese.example.com Bestaetigt (Antrag)");
        uebersicht.Single(z => z.Adresse == "bestaetigt-eltern@verein.example.org").Empfaenger
            .ShouldBe("Eva Bestaetigt (Antrag https://boese.example.com Bestaetigt)");
    }

    [Fact]
    public async Task Erziehungsberechtigte_bekommen_eine_eigene_Bestaetigung_bei_gleicher_Adresse_nur_eine_Erwachsene_keine()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, null);
        var getrennt = (await d.EinreichenAsync(Kind("Getrennt") with { Mail = "kind@verein.example.org", ErziehungsberechtigtMail = "eltern@verein.example.org" },
            "direkt", null, A)).Wert;
        var eltern = await db.Q<Postausgangseintrag>().SingleAsync(p => p.MitgliedsantragId == getrennt && p.Adresse == "eltern@verein.example.org", A);
        eltern.Text.ShouldContain("als erziehungsberechtigt angegeben");
        eltern.Text.ShouldNotContain("Getrennt");
        eltern.Text.ShouldNotContain("Begleitperson");
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.MitgliedsantragId == getrennt, A)).ShouldBe(2);

        var gleich = (await d.EinreichenAsync(Kind("Gleich") with { Mail = "gleich@verein.example.org", ErziehungsberechtigtMail = "Gleich@verein.example.org" },
            "direkt", null, A)).Wert;
        (await db.Q<Postausgangseintrag>().SingleAsync(p => p.MitgliedsantragId == gleich, A)).Text.ShouldContain("als erziehungsberechtigt angegeben");

        var erwachsen = (await d.EinreichenAsync(Kind("Erwachsen") with { Geburtsdatum = new(1990, 1, 1), Mail = "erwachsen@verein.example.org" }, "direkt", null, A)).Wert;
        (await db.Q<Postausgangseintrag>().SingleAsync(p => p.MitgliedsantragId == erwachsen, A)).Adresse.ShouldBe("erwachsen@verein.example.org");
    }

    [Fact]
    public async Task Ist_die_Grenze_fuer_die_Eltern_erreicht_bekommt_das_Kind_trotzdem_seine_Bestaetigung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, null);
        for (var i = 0; i <= Antragsregeln.BestaetigungenJeTag; i++)
        {
            await d.EinreichenAsync(Kind("Grenze") with { Mail = $"grenze{i}@verein.example.org", ErziehungsberechtigtMail = "grenze-eltern@verein.example.org" }, "direkt", null, A);
        }

        (await db.Q<Postausgangseintrag>().CountAsync(p => p.Adresse == "grenze-eltern@verein.example.org" && p.Unterdrueckt == null, A)).ShouldBe(Antragsregeln.BestaetigungenJeTag);
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.Adresse == $"grenze{Antragsregeln.BestaetigungenJeTag}@verein.example.org" && p.Unterdrueckt == null, A)).ShouldBe(1);

        // Die unterdrückte Mail ist am Antrag und im Postausgang sichtbar und wird nie verschickt.
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var antraege = (await Dienst(db, jonas).ListeAsync(true, A)).Where(a => a.Name.EndsWith("Grenze", StringComparison.Ordinal)).ToList();
        var betroffen = antraege.Single(a => a.UnterdrueckteBestaetigungen.Count > 0);
        betroffen.Mail.ShouldBe($"grenze{Antragsregeln.BestaetigungenJeTag}@verein.example.org");
        betroffen.UnterdrueckteBestaetigungen.ShouldBe(["grenze-eltern@verein.example.org"]);

        var post = new Postausgang(db, new FesteAusfuehrung(jonas), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero)));
        await using var zuruecknehmen = await db.Database.BeginTransactionAsync(A);   // andere Tests behalten ihren Postausgang
        var zustellung = new Merkzustellung();
        while (await Versand.DurchlaufAsync(post, zustellung, A) > 0)
        {
        }

        zustellung.Adressen.Count(x => x == "grenze-eltern@verein.example.org").ShouldBe(Antragsregeln.BestaetigungenJeTag);
        var zeile = (await post.SeiteAsync(new(), A)).Zeilen.Single(z => z.Adresse == "grenze-eltern@verein.example.org" && z.Stand == Zustellstand.Unterdrueckt);
        zeile.Versuche.ShouldBe(0);
        zeile.Bemerkung.ShouldNotBeNull().ShouldContain("Mailgrenze");
    }

    private sealed class Merkzustellung : IZustellung
    {
        public List<string> Adressen { get; } = [];

        public string Name => "Test";

        public IReadOnlyList<Zustellweg> Wege => [Zustellweg.Mail];

        public Task<Zustellergebnis> ZustellenAsync(Sendung sendung, CancellationToken abbruch = default)
        {
            Adressen.Add(sendung.Adresse!);   // Mail hat immer eine Adresse (Prüfbedingung)
            return Task.FromResult(new Zustellergebnis(true, null));
        }
    }

    [Fact]
    public async Task Je_Adresse_gibt_es_nur_begrenzt_viele_Bestaetigungen_der_Antrag_geht_trotzdem_ein()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, null);
        for (var i = 0; i < Antragsregeln.BestaetigungenJeTag; i++)
        {
            await d.EinreichenAsync(Kind("Vielfach") with { Mail = "vielfach@verein.example.org", ErziehungsberechtigtMail = "vielfach@verein.example.org" }, "direkt", null, A);
        }

        var letzter = await d.EinreichenAsync(Kind("Vielfach") with { Mail = "VIELFACH@verein.example.org", ErziehungsberechtigtMail = "vielfach@verein.example.org" }, "direkt", null, A);
        letzter.Folgeschritte.Meldung.ShouldNotContain("Bestätigung");
        (await db.Q<Mitgliedsantrag>().CountAsync(a => a.Nachname == "Vielfach", A)).ShouldBe(Antragsregeln.BestaetigungenJeTag + 1);
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.Adresse == "vielfach@verein.example.org" && p.Unterdrueckt == null, A)).ShouldBe(Antragsregeln.BestaetigungenJeTag);
    }

    [Fact]
    public async Task Nachricht_braucht_genau_einen_Empfaenger()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var vorgang = Vorgang.Neu("Test", new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero), Kanal.Automatik);
        db.Add(vorgang);
        db.Add(new Postausgangseintrag { VorgangId = vorgang.Id, Adresse = "niemand@verein.example.org" });
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(A));
    }

    [Fact]
    public async Task Nach_der_Frist_verschwinden_abgelehnte_Antraege_und_angenommene_verlieren_Anschrift_und_Kontakt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gf = Dienst(db, await PersonAsync(db, "jonas.brinkmann"));
        var ab = (await Dienst(db, null).EinreichenAsync(Kind("Fristablehnung"), "direkt", null, A)).Wert;
        var an = (await Dienst(db, null).EinreichenAsync(Kind("Fristannahme"), "direkt", null, A)).Wert;
        await gf.AblehnenAsync(ab, "Test", A);
        await gf.AnnehmenAsync(an, Heute, abbruch: A);
        (await Dienst(db, null, 89).AlteLoeschenAsync(A)).ShouldBe(0);   // Vorgabe 90 Tage

        (await Dienst(db, null, 91).AlteLoeschenAsync(A)).ShouldBeGreaterThanOrEqualTo(2);
        await using var neu = t.Neu();
        (await neu.Q<Mitgliedsantrag>().AnyAsync(a => a.Id == ab, A)).ShouldBeFalse();
        (await neu.Q<Antragseinwilligung>().AnyAsync(x => x.MitgliedsantragId == ab, A)).ShouldBeFalse();
        (await neu.Q<Postausgangseintrag>().AnyAsync(x => x.MitgliedsantragId == ab, A)).ShouldBeFalse();
        var gekuerzt = await neu.Q<Mitgliedsantrag>().SingleAsync(a => a.Id == an, A);
        (gekuerzt.Nachname, gekuerzt.Strasse, gekuerzt.Mail, gekuerzt.Telefon, gekuerzt.Unterstuetzung).ShouldBe(("Fristannahme", "", "", null, null));
        (await neu.Q<Antragseinwilligung>().CountAsync(x => x.MitgliedsantragId == an, A)).ShouldBe(5);
        (await neu.Q<Postausgangseintrag>().Where(x => x.MitgliedsantragId == an).Select(x => x.Adresse).ToListAsync(A)).ShouldAllBe(x => x == "");
        (await Dienst(neu, null, 92).AlteLoeschenAsync(A)).ShouldBe(0);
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
