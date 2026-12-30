using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Fundbuero;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

public class FundbueroDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    [Fact]
    public async Task Gruppe_wird_einmal_gefragt_Gehoert_mir_passt_genau_und_Vereinseigenes_geht_ins_Inventar()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (lena, anna) = (await PersonAsync(db, "lena.kemper"), await PersonAsync(db, "anna.brinkmann"));
        FundgruppenDienst Gruppen(Guid person) => new(db, new FesteAusfuehrung(person), new FesteZeit(Jetzt), Dienst(db, person), new(db, new FesteAusfuehrung(person), new FesteZeit(Jetzt)));
        var foto = await db.Q<Bild>().Where(b => b.Alternativtext == "Blaue Trinkflasche mit Stern").Select(b => b.Inhalt).SingleAsync(A);
        var dienst = Dienst(db, lena);
        var tt = (await dienst.GruppenAsync(A)).Single(g => g.Name == "Tischtennis").Id;

        var schlaeger = (await dienst.ErfassenAsync(new FundEntwurf(Fundkategorie.Ausruestung, "Schläger, roter Griff", "Platte 2", Jetzt.AddHours(-1), null, "Schrank") { Foto = foto, EinheitId = tt, WertCent = 4000 }, A)).Wert;
        var kette = (await dienst.ErfassenAsync(new FundEntwurf(Fundkategorie.Schmuck, "Silberkette mit Anker", "Umkleide", Jetzt.AddHours(-1), null, "Tresor") { Foto = foto }, A)).Wert;
        await Gruppen(lena).FragenAsync(schlaeger, tt, A);
        await Gruppen(lena).FragenAsync(kette, tt, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => Gruppen(lena).FragenAsync(kette, tt, A))).Grundcode.ShouldBe("SCHON_GEFRAGT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Gruppen(anna).FragenAsync(kette, tt, A))).Grundcode.ShouldBe("KEINE_FUNKTION");
        var post = await db.Q<Domain.Kommunikation.Postausgangseintrag>().AsNoTracking().Where(p => p.Betreff == "Liegen geblieben bei Tischtennis").Select(p => p.Text).ToListAsync(A);
        post.ShouldContain(p => p.Contains("roter Griff"));
        post.ShouldAllBe(p => !p.Contains("Kette") && !p.Contains("Anker") && !p.Contains("Schmuck"));   // Wertsachen: nichts Näheres

        // Mitglied: Foto nur bei unkritischen Sachen; „Gehört mir“ führt im Fundbüro genau zu dieser Sache
        var sicht = (await Dienst(db, anna).AnsichtAsync(A)).Offen;
        var bild = sicht.Single(f => f.Id == schlaeger).BildId!.Value;
        (sicht.Single(f => f.Id == kette).BildId, sicht.Single(f => f.Id == schlaeger).WertCent).ShouldBe((null, null));
        (await Dienst(db, anna).BildAsync(bild, A)).ShouldNotBeNull();
        (await Dienst(db, null).BildAsync(bild, A)).ShouldBeNull();
        var kettenbild = (await dienst.AnsichtAsync(A)).Offen.Single(f => f.Id == kette).BildId!.Value;
        (await Dienst(db, anna).BildAsync(kettenbild, A)).ShouldBeNull();
        (await Should.ThrowAsync<FachlicherFehler>(() => Gruppen(anna).GehoertMirAsync(kette, " ", A))).Grundcode.ShouldBe("BESCHREIBUNG_FEHLT");
        await Gruppen(anna).GehoertMirAsync(schlaeger, null, A);
        (await Dienst(db, anna).AnsichtAsync(A)).Offen.Single(f => f.Id == schlaeger).Meine.ShouldBeTrue();
        var meldung = (await dienst.AnsichtAsync(A)).Verluste.Single(v => v.Beschreibung == "Schläger, roter Griff");
        meldung.Treffer[0].ShouldBe(new Fundtreffer(schlaeger, 100, "als eigene erkannt"));
        await dienst.AusgebenAsync(schlaeger, "Anna Brinkmann", null, meldung.Id, A);
        (await db.Q<Bild>().AnyAsync(b => b.Id == bild, A)).ShouldBeFalse();   // Foto wird nicht mehr gebraucht

        // Über der Wertgrenze nur zum städtischen Fundbüro, mit der kurzen Frist
        var jacke = (await dienst.ErfassenAsync(new FundEntwurf(Fundkategorie.Kleidung, "Lederjacke, neu", "Tribüne", Jetzt.AddHours(-1), null, "Schrank") { WertCent = 1001 }, A)).Wert;
        (await dienst.AnsichtAsync(A)).Offen.Single(f => f.Id == jacke).Abgabewege.ShouldBe([Fundverbleib.StaedtischesFundbuero]);

        var ball = (await Gruppen(lena).InventarAsync(A))[0];
        var folge = await Gruppen(lena).InsInventarAsync(jacke, ball.Id, A);
        folge.Meldung.ShouldContain("INV-");
        (await db.Q<Fundsachenausgabe>().AsNoTracking().SingleAsync(x => x.FundsacheId == jacke, A)).InventarstueckId.ShouldBe(ball.Id);
        (await Should.ThrowAsync<FachlicherFehler>(() => Gruppen(anna).GehoertMirAsync(jacke, null, A))).Grundcode.ShouldBe("SCHON_AUSGEGEBEN");
    }

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Jetzt = new(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static FundbueroDienst Dienst(PostgresDatenbank db, Guid? person, DateTimeOffset? jetzt = null, Turnierereignisse? ereignisse = null) =>
        new(db, new FesteAusfuehrung(person), new FesteZeit(jetzt ?? Jetzt), ereignisse ?? new Turnierereignisse());

    [Fact]
    public async Task Fundbuero_sieht_Kontakt_und_Treffer_Mitglied_sieht_nur_eigene_Meldung_und_keine_Wertsachendetails()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var lena = await PersonAsync(db, "lena.kemper");
        var anna = await PersonAsync(db, "anna.brinkmann");

        var fundbuero = await Dienst(db, lena).AnsichtAsync(A);
        fundbuero.Verwalten.Erlaubt.ShouldBeTrue();
        var gast = fundbuero.Verluste.Single(v => v.Gast && v.Kategorie == Fundkategorie.Kleidung);
        gast.Kontakt.ShouldBe("wiese@verein.example.org");
        gast.Treffer.Count.ShouldBe(1);
        fundbuero.Verluste[0].Dringend.ShouldBeTrue(); // Sportbrille steht oben
        fundbuero.Offen.Single(f => f.Kategorie == Fundkategorie.Elektronik).Beschreibung.ShouldNotBeNull();

        var mitglied = await Dienst(db, anna).AnsichtAsync(A);
        mitglied.Verwalten.Grundcode.ShouldBe("KEINE_FUNKTION");
        mitglied.Verluste.ShouldHaveSingleItem().Meldende.ShouldBe("Anna Brinkmann");
        mitglied.Verluste[0].Kontakt.ShouldBeNull();
        var kopfhoerer = mitglied.Offen.Single(f => f.Kategorie == Fundkategorie.Elektronik);
        (kopfhoerer.Beschreibung, kopfhoerer.Aufbewahrungsort).ShouldBe((null, null));
        mitglied.Offen.Single(f => f.Kategorie == Fundkategorie.Trinkflasche).Veranstaltung.ShouldBe("Hallencup E-Jugend");
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, anna).ErfassenAsync(
            new FundEntwurf(Fundkategorie.Kleidung, "Mütze", "Halle", Jetzt, null, "Kiste"), A));
    }

    [Fact]
    public async Task Gast_meldet_ohne_Konto_Fundbuero_erfasst_und_gibt_Wertsache_nur_mit_Nachweis_aus()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var cup = await db.Q<Veranstaltung>().Where(x => x.Name == "Hallencup E-Jugend").Select(x => x.Id).SingleAsync(A);

        // Gast ohne Kontakt wird abgewiesen, mit Kontakt angenommen; er sieht keine Fundsachen, nur dass es Treffer geben könnte
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, null).VerlustMeldenAsync(
            new VerlustEntwurf(Fundkategorie.Elektronik, "Handy rot", null, Jetzt.AddHours(-1), cup, "Gast", null), A));
        (await Dienst(db, null).VerlustMeldenAsync(
            new VerlustEntwurf(Fundkategorie.Elektronik, "Rotes Handy mit Glitzerhülle", "Tribüne", Jetzt.AddHours(-1), cup, "Kim Test", "kim@verein.example.org"), A))
            .Meldung.ShouldContain("Bisher ist nichts Passendes");

        var dienst = Dienst(db, jonas);
        var erfasst = await dienst.ErfassenAsync(new FundEntwurf(Fundkategorie.Elektronik, "Handy, rot, Glitzerhülle", "Tribüne Sporthalle", Jetzt, cup, "Turniertisch"), A);
        erfasst.Folgeschritte.Meldung.ShouldContain("1 offene Verlustmeldung");

        var verlust = (await dienst.AnsichtAsync(A)).Verluste.Single(v => v.Meldende == "Kim Test");
        verlust.Treffer[0].FundsacheId.ShouldBe(erfasst.Wert);
        verlust.Treffer[0].Grund.ShouldContain("gleiche Veranstaltung");

        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.AusgebenAsync(erfasst.Wert, "Kim Test", null, verlust.Id, A))).Grundcode.ShouldBe("NACHWEIS_FEHLT");
        await dienst.AusgebenAsync(erfasst.Wert, "Kim Test", "rote Glitzerhülle, Sperrbild Hund", verlust.Id, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.AusgebenAsync(erfasst.Wert, "Jemand", "x", null, A))).Grundcode.ShouldBe("SCHON_AUSGEGEBEN");

        var danach = await dienst.AnsichtAsync(A);
        danach.Verluste.ShouldNotContain(v => v.Id == verlust.Id);
        danach.Ausgegeben.ShouldContain(f => f.Id == erfasst.Wert && f.AnWen == "Kim Test");
    }

    [Fact]
    public async Task Nicht_Abgeholtes_wird_erst_nach_der_Frist_abgegeben_Wertsachen_nur_ans_staedtische_Fundbuero()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        // Zwei Jahre vor dem Turniertag, damit weder Demodaten noch andere Tests passen
        var damals = Jetzt.AddYears(-2);
        var muetze = (await Dienst(db, jonas, damals).ErfassenAsync(new FundEntwurf(Fundkategorie.Kleidung, "Mütze Abgabetest", "Halle", damals, null, "Kiste"), A)).Wert;
        var ring = (await Dienst(db, jonas, damals).ErfassenAsync(new FundEntwurf(Fundkategorie.Schmuck, "Ring Abgabetest", "Halle", damals, null, "Tresor"), A)).Wert;

        var nach20 = Dienst(db, jonas, damals.AddDays(20));
        (await Should.ThrowAsync<FachlicherFehler>(() => nach20.AbgebenAsync(muetze, Fundverbleib.Gespendet, A))).Grundcode.ShouldBe("FRIST");
        (await Should.ThrowAsync<FachlicherFehler>(() => nach20.AbgebenAsync(ring, Fundverbleib.Entsorgt, A))).Grundcode.ShouldBe("ABGABEWEG");
        var offen = (await nach20.AnsichtAsync(A)).Offen;
        (offen.Single(f => f.Id == muetze).AbgabeFaellig, offen.Single(f => f.Id == ring).AbgabeFaellig).ShouldBe((false, true));
        await nach20.AbgebenAsync(ring, Fundverbleib.StaedtischesFundbuero, A);

        var nach91 = Dienst(db, jonas, damals.AddDays(91));
        // von einem Mitglied, damit der Löschfrist-Test der Gastdaten unberührt bleibt
        var anna = await PersonAsync(db, "anna.brinkmann");
        await Dienst(db, anna, damals.AddDays(1)).VerlustMeldenAsync(
            new VerlustEntwurf(Fundkategorie.Kleidung, "Mütze Abgabetest", null, damals.AddHours(-1), null, null, null), A);
        (await Should.ThrowAsync<FachlicherFehler>(() => nach91.AbgebenAsync(muetze, Fundverbleib.Gespendet, A))).Grundcode.ShouldBe("PASSENDE_MELDUNG");
        await nach91.VerlustErledigenAsync((await nach91.AnsichtAsync(A)).Verluste.Single(v => v.Beschreibung == "Mütze Abgabetest").Id, A);
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, anna, damals.AddDays(91)).AbgebenAsync(muetze, Fundverbleib.Gespendet, A));
        await nach91.AbgebenAsync(muetze, Fundverbleib.Gespendet, A);
        (await nach91.AnsichtAsync(A)).Ausgegeben.Single(f => f.Id == muetze).Verbleib.ShouldBe(Fundverbleib.Gespendet);
        (await Should.ThrowAsync<FachlicherFehler>(() => nach91.AbgebenAsync(muetze, Fundverbleib.Entsorgt, A))).Grundcode.ShouldBe("SCHON_AUSGEGEBEN");
    }

    [Fact]
    public async Task Monitor_zeigt_Fundsachen_des_Turniers_ohne_Wertsachen_und_ohne_Orte()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var leitung = t.Turniere(db, jonas);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (id, _) = await leitung.AnlegenAsync(new TurnierEntwurf("Fundfolientest", einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0), "Halle", Regelwerk.Fussball), A);
        var veranstaltung = (await leitung.AnsichtAsync(id, A)).VeranstaltungId;
        var monitore = t.Monitore(db, null);
        (await monitore.FundsachenAsync(id, A)).Leer.ShouldBeTrue();

        var ereignisse = new Turnierereignisse();
        var gemeldet = new List<Guid>();
        ereignisse.Geaendert += gemeldet.Add;
        var dienst = Dienst(db, jonas, null, ereignisse);
        var schal = (await dienst.ErfassenAsync(new FundEntwurf(Fundkategorie.Kleidung, "Schal, grün", "Umkleide 3", Jetzt, veranstaltung, "Geräteraum"), A)).Wert;
        await dienst.ErfassenAsync(new FundEntwurf(Fundkategorie.Hilfsmittel, "Hörgerät links", "Tribüne", Jetzt, veranstaltung, "Turniertisch"), A);

        var folie = await monitore.FundsachenAsync(id, A);
        folie.Sachen.ShouldBe([(Fundkategorie.Kleidung, "Schal, grün")]);
        (folie.Wertsachen, folie.Weitere).ShouldBe((true, 0));

        await dienst.AusgebenAsync(schal, "Vater von Ben", null, null, A);
        (await monitore.FundsachenAsync(id, A)).Sachen.ShouldBeEmpty();
        gemeldet.ShouldBe([id, id, id]);
    }

    [Fact]
    public async Task Gastdaten_werden_nach_der_Frist_geloescht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        // Gemeldet ein halbes Jahr vor dem Turniertag, damit die Gastmeldung der Demodaten unberührt bleibt
        var damals = Jetzt.AddDays(-200);
        (await Dienst(db, null, damals).VerlustMeldenAsync(
            new VerlustEntwurf(Fundkategorie.Schluessel, "Schlüsselbund mit Fußball-Anhänger", null, damals.AddDays(-1), null, "Alex Test", "0000"), A)).ShouldNotBeNull();

        (await Dienst(db, null, damals.AddDays(30)).GastdatenLoeschenAsync(A)).ShouldBe(0);
        (await Dienst(db, null, damals + Fundregeln.LoeschfristGastdaten + TimeSpan.FromDays(1)).GastdatenLoeschenAsync(A)).ShouldBe(1);

        db.ChangeTracker.Clear();
        var geloescht = await db.Q<Verlustmeldung>().SingleAsync(v => v.Beschreibung == "Schlüsselbund mit Fußball-Anhänger", A);
        (geloescht.Name, geloescht.Kontakt).ShouldBe((null, null));
        geloescht.BeendetDurchId.ShouldNotBeNull();
        (await db.Q<Verlustmeldung>().CountAsync(v => v.AngelegtDurch.HandelndePersonId != null && v.BeendetDurchId == null, A)).ShouldBeGreaterThan(0); // Mitglieder bleiben
    }
}
