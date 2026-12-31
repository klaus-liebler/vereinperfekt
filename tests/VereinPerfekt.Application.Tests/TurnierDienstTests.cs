using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

public class TurnierDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<Guid> TurnierAsync(PostgresDatenbank db, string name) =>
        await (from x in db.Q<Turnier>() join v in db.Q<Veranstaltung>() on x.VeranstaltungId equals v.Id
               where (x.Bezeichnung ?? v.Name) == name select x.Id).SingleAsync(A);

    [Fact]
    public async Task Hallencup_der_Demodaten_ist_ausgelost_mit_Tabellen_und_Korrektur()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var cup = await TurnierAsync(db, "Hallencup E-Jugend");

        var a = await t.Turniere(db, null).AnsichtAsync(cup, A);

        a.Phase.ShouldBe(Turnierphase.Gruppenphase);
        a.Startwert.ShouldBe(2026);
        a.Tabellen.Keys.ShouldBe(["A", "B"]);
        a.Tabellen.Values.ShouldAllBe(z => z.Count == 4);
        a.Spiele.Count.ShouldBe(12);
        a.Spiele.Count(s => s.Gespielt).ShouldBe(6);
        var korrigiert = a.Spiele.Single(s => s.Nummer == 2);
        (korrigiert.ToreHeim, korrigiert.ToreGast, korrigiert.Meldungen).ShouldBe((1, 0, 2));
        a.EndrundeNachStand.Count.ShouldBe(2);
        // Vereinskollegen getrennt: die drei SC26-Mannschaften verteilen sich auf beide Gruppen
        a.Mannschaften.Where(m => m.Verein == "SC26 Greven").Select(m => m.Gruppe).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task Leiten_duerfen_Uebungsleitung_der_Einheit_und_Geschaeftsfuehrung_aber_nicht_andere_Abteilungen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var cup = await TurnierAsync(db, "Hallencup E-Jugend");
        var tt = await TurnierAsync(db, "Vereinsmeisterschaft Tischtennis");
        var lena = await PersonAsync(db, "lena.kemper");
        var anna = await PersonAsync(db, "anna.brinkmann");
        var petra = await PersonAsync(db, "petra.lohmann");

        (await t.Turniere(db, Demodaten.Vorfuehrperson).DarfLeitenAsync(cup, A)).Erlaubt.ShouldBeTrue();
        (await t.Turniere(db, lena).DarfLeitenAsync(tt, A)).Erlaubt.ShouldBeTrue();
        (await t.Turniere(db, lena).DarfLeitenAsync(cup, A)).Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");
        (await t.Turniere(db, petra).DarfLeitenAsync(cup, A)).Erlaubt.ShouldBeFalse();
        (await t.Turniere(db, anna).DarfAnlegenAsync(A)).Erlaubt.ShouldBeFalse();
        (await t.Turniere(db, null).DarfLeitenAsync(cup, A)).Grundcode.ShouldBe("NICHT_ANGEMELDET");

        var spiel = (await t.Turniere(db, null).AnsichtAsync(cup, A)).Spiele.First(s => !s.Gespielt);
        var fehler = await Should.ThrowAsync<FachlicherFehler>(() => t.Turniere(db, anna).EintragenAsync(spiel.Id, 1, 0, abbruch: A));
        fehler.Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");
    }

    [Fact]
    public async Task Korrektur_braucht_einen_Grund_und_meldet_die_Aenderung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var cup = await TurnierAsync(db, "Hallencup E-Jugend");
        var ereignisse = new Turnierereignisse();
        var gemeldet = new List<Guid>();
        ereignisse.Geaendert += gemeldet.Add;
        var dienst = t.Turniere(db, Demodaten.Vorfuehrperson, ereignisse);
        var spiel = (await dienst.AnsichtAsync(cup, A)).Spiele.Single(s => s.Nummer == 1);

        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.EintragenAsync(spiel.Id, 5, 0, abbruch: A))).Grundcode.ShouldBe("GRUND_FEHLT");
        (await dienst.EintragenAsync(spiel.Id, 2, 1, abbruch: A)).Meldung.ShouldContain("nichts geändert");
        gemeldet.ShouldBeEmpty();

        var schritte = await dienst.EintragenAsync(spiel.Id, 3, 1, "Tor nachgetragen", abbruch: A);

        schritte.Meldung.ShouldContain("2:1 → 3:1");
        gemeldet.ShouldBe([cup]);
        var meldung = await db.Q<Ergebnismeldung>().Include(m => m.Vorgang).Where(m => m.SpielId == spiel.Id)
            .OrderByDescending(m => m.Vorgang.Zeitpunkt).ThenByDescending(m => m.Id).FirstAsync(A);
        (meldung.Vorgang.Grund, meldung.Vorgang.HandelndePersonId).ShouldBe(("Tor nachgetragen", Demodaten.Vorfuehrperson));
    }

    [Fact]
    public async Task Vom_Anlegen_ueber_Los_und_Gruppenphase_bis_zum_Finale()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var lena = await PersonAsync(db, "lena.kemper");
        var dienst = t.Turniere(db, lena);
        var einheit = (await dienst.EinheitenZumLeitenAsync(A)).Single();
        einheit.Name.ShouldBe("Tischtennis");

        var (id, _) = await dienst.AnlegenAsync(new TurnierEntwurf("Doppel-Cup", einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(14, 0),
            "Turnhalle Lindenweg", Regelwerk.Saetze, Felder: 2, SpieldauerMinuten: 20, WechselzeitMinuten: 5, Gruppen: 2, SpielUmPlatzDrei: false), A);
        foreach (var name in new[] { "Kemper/Demir", "Hoffmann/Brinkmann", "Niehues/Albers", "Ostendorf/Bußmann", "Terhorst/Ahlers" })
        {
            await dienst.MannschaftMeldenAsync(id, name, "SC26 Greven", abbruch: A);
        }

        (await dienst.DarfEndrundeBestaetigenAsync(id, A)).Grundcode.ShouldBe("PHASE");

        // Vor der Auslosung lässt sich alles ändern, danach nur noch Felder und Zeiten (FA-818)
        var plan = await dienst.PlanAsync(id, A);
        await dienst.PlanAendernAsync(id, plan with { SpielUmPlatzDrei = true, Felder = 3 }, A);
        await dienst.PlanAendernAsync(id, plan, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.PlanAendernAsync(id, plan with { Gruppen = 3 }, A))).Grundcode.ShouldBe("GRUPPEN_UNGUELTIG");
        await dienst.AuslosenAsync(id, 7, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.PlanAendernAsync(id, plan with { Gruppen = 1 }, A))).Grundcode.ShouldBe("SCHON_AUSGELOST");
        var vorher = (await dienst.AnsichtAsync(id, A)).Spiele;
        await dienst.PlanAendernAsync(id, plan with { Felder = 1, Beginn = new TimeOnly(15, 0) }, A);
        var nachher = (await dienst.AnsichtAsync(id, A)).Spiele;
        nachher.Select(s => (s.Heim, s.Gast)).Order().ShouldBe(vorher.Select(s => (s.Heim, s.Gast)).Order());
        nachher.ShouldAllBe(s => s.Feld == 1);
        nachher.Min(s => s.Beginn).ShouldBe(vorher.Min(s => s.Beginn).AddHours(1));
        nachher.Select(s => s.Beginn).Distinct().Count().ShouldBe(4);
        await dienst.PlanAendernAsync(id, plan, A);
        (await dienst.DarfAuslosenAsync(id, A)).Grundcode.ShouldBe("AUSGELOST");
        (await dienst.DarfMeldenAsync(id, A)).Grundcode.ShouldBe("AUSGELOST");

        // Gruppenspiele: die besser Gesetzten gewinnen deutlich, damit kein Gleichstand entsteht.
        var a = await dienst.AnsichtAsync(id, A);
        a.Spiele.Count.ShouldBe(4);   // Gruppe mit 3 (3 Spiele) und mit 2 (1 Spiel)
        var setz = a.Mannschaften.ToDictionary(m => m.Id, m => m.Setzplatz);
        foreach (var s in a.Spiele.Take(3))
        {
            await Eintragen(s);
        }

        (await dienst.DarfEndrundeBestaetigenAsync(id, A)).Grundcode.ShouldBe("GRUPPENPHASE_OFFEN");
        await Eintragen(a.Spiele[3]);
        await dienst.EndrundeBestaetigenAsync(id, A);

        a = await dienst.AnsichtAsync(id, A);
        a.Phase.ShouldBe(Turnierphase.Endrunde);
        var ko = a.Spiele.Where(s => s.Stufe == Spielstufe.Endrunde).ToList();
        ko.Select(s => s.Runde).ShouldBe(["Halbfinale 1", "Halbfinale 2", "Finale"]);
        ko.Min(s => s.Beginn).ShouldBeGreaterThan(a.Spiele.Where(s => s.Stufe == Spielstufe.Gruppenphase).Max(s => s.Beginn));
        ko[2].HeimText.ShouldBe($"Sieger Spiel {ko[0].Nummer}");
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.EintragenAsync(ko[2].Id, 3, 0, abbruch: A))).Grundcode.ShouldBe("NICHT_BESETZT");
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.EintragenAsync(ko[0].Id, 2, 2, abbruch: A))).Grundcode.ShouldBe("KEIN_SIEGER");

        await dienst.EintragenAsync(ko[0].Id, 3, 1, abbruch: A);
        await dienst.EintragenAsync(ko[1].Id, 0, 3, abbruch: A);
        a = await dienst.AnsichtAsync(id, A);
        var finale = a.Spiele.Single(s => s.Id == ko[2].Id);
        (finale.Heim, finale.Gast).ShouldBe((ko[0].Heim, ko[1].Gast));

        // Korrektur im Halbfinale tauscht den Finalisten aus und sagt das
        var korrektur = await dienst.EintragenAsync(ko[0].Id, 1, 3, "Ergebnis vertauscht", abbruch: A);
        korrektur.Meldung.ShouldContain($"Spiel {finale.Nummer}");
        a = await dienst.AnsichtAsync(id, A);
        a.Spiele.Single(s => s.Id == ko[2].Id).Heim.ShouldBe(ko[0].Gast);

        await dienst.EintragenAsync(ko[2].Id, 3, 2, abbruch: A);
        (await dienst.AnsichtAsync(id, A)).Phase.ShouldBe(Turnierphase.Beendet);

        async Task Eintragen(SpielAnsicht s)
        {
            var heimBesser = setz[s.Heim!.Value] < setz[s.Gast!.Value];
            var abstand = Math.Abs(setz[s.Heim.Value] - setz[s.Gast.Value]);
            await dienst.EintragenAsync(s.Id, heimBesser ? 3 : 3 - Math.Min(abstand, 3), heimBesser ? 3 - Math.Min(abstand, 3) : 3, abbruch: A);
        }
    }

    /// <summary>Turnier mit vier Mannschaften; liefert den Code für Feld 1 und dessen erstes Spiel.</summary>
    private async Task<(Guid Cup, string Code, Guid Spiel)> FeldturnierAsync(PostgresDatenbank db, TurnierDienst leitung, string name)
    {
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (cup, _) = await leitung.AnlegenAsync(new TurnierEntwurf(name, einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0), "Halle", Regelwerk.Fussball, Gruppen: 1), A);
        foreach (var n in new[] { "A", "B", "C", "D" })
        {
            await leitung.MannschaftMeldenAsync(cup, n, n, abbruch: A);
        }

        await leitung.AuslosenAsync(cup, 1, A);
        return (cup, await t.FeldcodeAsync(db, cup, 1, Demodaten.Vorfuehrperson, A), (await leitung.AnsichtAsync(cup, A)).Spiele.First(s => s.Feld == 1).Id);
    }

    [Fact]
    public async Task Nachgesendete_Meldungen_zaehlen_nur_einmal_auch_nach_einer_Korrektur()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson);
        var gemeldet = new List<Guid>();
        var ereignisse = new Turnierereignisse();
        ereignisse.Geaendert += gemeldet.Add;
        var feld = t.Turniere(db, null, ereignisse);
        var (cup, code, spiel) = await FeldturnierAsync(db, leitung, "Funkloch");
        var stand = new Geraetesendung(Ids.Neu(), TimeSpan.Zero);
        await leitung.AblaufAsync(spiel, Ablaufart.Anpfiff, A);
        await feld.ZwischenstandPerFeldAsync(code, spiel, 1, 0, stand, A);
        await feld.ZwischenstandPerFeldAsync(code, spiel, 1, 0, stand, A);

        var ende = new Geraetesendung(Ids.Neu(), TimeSpan.FromMinutes(12.5));
        await feld.EintragenPerFeldAsync(code, spiel, 2, 1, ende, A);
        await feld.ZwischenstandPerFeldAsync(code, spiel, 1, 0, stand, A);   // verspätete Wiederholung nach dem Endstand
        (await feld.EintragenPerFeldAsync(code, spiel, 2, 1, ende, A)).Meldung.ShouldContain("schon angekommen");
        gemeldet.ShouldBe([cup, cup], "nur echte Änderungen");
        var meldungen = await db.Q<Ergebnismeldung>().AsNoTracking().Include(m => m.Vorgang).Where(m => m.SpielId == spiel).OrderBy(m => m.Id).ToListAsync(A);
        meldungen.Select(m => (m.Id, m.Art, m.Vorgang.Grund)).ShouldBe([(stand.Kennung, Meldungsart.Zwischenstand, null),
            (ende.Kennung, Meldungsart.Endstand, "Ohne Netz erfasst, 12 Minuten später nachgesendet")]);

        // Antwort ging verloren, inzwischen hat die Turnierleitung korrigiert: kein neuer Widerspruch
        await leitung.EintragenAsync(spiel, 2, 2, "Schiedsrichterbericht", A);
        await feld.EintragenPerFeldAsync(code, spiel, 2, 1, ende, A);
        var s = (await feld.AnsichtAsync(cup, A)).Spiele.Single(x => x.Id == spiel);
        (s.ToreHeim, s.ToreGast, s.Strittig, s.Korrigiert).ShouldBe((2, 2, false, true));

        var anderes = (await feld.AnsichtAsync(cup, A)).Spiele.Last(x => x.Feld == 1).Id;
        (await Should.ThrowAsync<FachlicherFehler>(() => feld.EintragenPerFeldAsync(code, anderes, 2, 1, ende, A))).Grundcode.ShouldBe("KENNUNG_UNGUELTIG");
    }

    [Fact]
    public async Task Abweichende_Meldung_zaehlt_nicht_und_wartet_auf_die_Turnierleitung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson);
        var feld = t.Turniere(db, null);
        var (cup, code, spiel) = await FeldturnierAsync(db, leitung, "Widerspruch");
        async Task<SpielAnsicht> StandAsync() => (await feld.AnsichtAsync(cup, A)).Spiele.Single(x => x.Id == spiel);
        await feld.EintragenPerFeldAsync(code, spiel, 2, 1, new(Ids.Neu(), TimeSpan.Zero), A);
        var zweite = new Geraetesendung(Ids.Neu(), TimeSpan.Zero);
        (await feld.EintragenPerFeldAsync(code, spiel, 3, 1, zweite, A)).Meldung.ShouldContain("steht schon 2:1 fest");
        await feld.EintragenPerFeldAsync(code, spiel, 3, 1, zweite, A);
        await feld.EintragenPerFeldAsync(code, spiel, 3, 1, new(Ids.Neu(), TimeSpan.Zero), A);
        (await db.Q<Ergebnismeldung>().CountAsync(m => m.SpielId == spiel && m.Art == Meldungsart.Abweichung, A)).ShouldBe(1);
        var s = await StandAsync();
        (s.ToreHeim, s.ToreGast, s.AbweichendHeim, s.AbweichendGast, s.Korrigiert).ShouldBe((2, 1, 3, 1, false));

        (await leitung.EintragenAsync(spiel, 2, 1, abbruch: A)).Meldung.ShouldContain("bleibt bei 2:1");
        s = await StandAsync();
        (s.Strittig, s.Korrigiert).ShouldBe((false, false), "bestätigt ist nicht korrigiert");

        await feld.EintragenPerFeldAsync(code, spiel, 4, 1, new(Ids.Neu(), TimeSpan.Zero), A);
        (await StandAsync()).Strittig.ShouldBeTrue();
        await leitung.EintragenAsync(spiel, 4, 1, "Abweichende Meldung vom Feld übernommen", A);
        s = await StandAsync();
        (s.ToreHeim, s.Strittig, s.Korrigiert).ShouldBe((4, false, true));
    }

    [Fact]
    public async Task Gleichzeitige_Endstaende_zweier_Geraete_ergeben_einen_Endstand_und_einen_Widerspruch()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (cup, code, spiel) = await FeldturnierAsync(db, t.Turniere(db, Demodaten.Vorfuehrperson), "Gleichzeitig");
        var uhr = new LaufendeZeit();   // mit stehender Uhr entschiede die zufällige Id, welche Meldung die jüngere ist
        await Task.WhenAll(Enumerable.Range(1, 6).Select(async i =>
        {
            await using var eigene = t.Neu();
            await new Application.Turniere.TurnierDienst(eigene, new VereinPerfekt.Application.Kern.FesteAusfuehrung(null), uhr, new(), Testdatenbank.Feldschutz).EintragenPerFeldAsync(code, spiel, i, 0, new(Ids.Neu(), TimeSpan.Zero), A);
        }));
        var arten = await db.Q<Ergebnismeldung>().Where(m => m.SpielId == spiel).Select(m => m.Art).ToListAsync(A);
        arten.Count(a => a == Meldungsart.Endstand).ShouldBe(1);
        arten.Count(a => a == Meldungsart.Abweichung).ShouldBe(5);
        (await t.Turniere(db, null).AnsichtAsync(cup, A)).Spiele.Single(s => s.Id == spiel).Strittig.ShouldBeTrue();
    }

    [Fact]
    public async Task Feld_Links_erlauben_Eingabe_nur_fuer_das_eigene_Feld_und_lassen_sich_widerrufen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson);
        var anonym = t.Turniere(db, null);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (cup, _) = await leitung.AnlegenAsync(new TurnierEntwurf("Feldtest", einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0),
            "Halle", Regelwerk.Fussball, Gruppen: 1), A);
        foreach (var n in new[] { "A", "B", "C", "D" })
        {
            await leitung.MannschaftMeldenAsync(cup, n, n, abbruch: A);
        }

        await leitung.AuslosenAsync(cup, 1, A);
        var code1 = await t.FeldcodeAsync(db, cup, 1, Demodaten.Vorfuehrperson, A);
        var offen = (await anonym.AnsichtAsync(cup, A)).Spiele.Where(s => !s.Gespielt && s.Besetzt).ToList();
        var aufFeld1 = offen.First(s => s.Feld == 1);
        var aufFeld2 = offen.First(s => s.Feld == 2);

        (await Should.ThrowAsync<FachlicherFehler>(() => anonym.EintragenPerFeldAsync(code1, aufFeld2.Id, 1, 0, abbruch: A))).Grundcode.ShouldBe("ANDERES_FELD");
        // Live am Feld: Zwischenstände erscheinen in der Ansicht, zählen aber nicht für die Tabelle
        await anonym.AblaufPerFeldAsync(code1, aufFeld1.Id, Ablaufart.Anpfiff, abbruch: A);
        await anonym.ZwischenstandPerFeldAsync(code1, aufFeld1.Id, 1, 0, abbruch: A);
        await anonym.ZwischenstandPerFeldAsync(code1, aufFeld1.Id, 1, 1, abbruch: A);
        var laufend = (await anonym.AnsichtAsync(cup, A)).Spiele.Single(s => s.Id == aufFeld1.Id);
        (laufend.Laeuft, laufend.Gespielt, laufend.LaufendHeim, laufend.LaufendGast).ShouldBe((true, false, 1, 1));
        (await anonym.AnsichtAsync(cup, A)).Tabellen["A"].Sum(z => z.Spiele).ShouldBe(0);

        await anonym.EintragenPerFeldAsync(code1.ToLowerInvariant(), aufFeld1.Id, 2, 2, abbruch: A);
        (await Should.ThrowAsync<FachlicherFehler>(() => anonym.ZwischenstandPerFeldAsync(code1, aufFeld1.Id, 3, 2, abbruch: A))).Grundcode.ShouldBe("SCHON_BEENDET");
        var gespielt = (await anonym.AnsichtAsync(cup, A)).Spiele.Single(s => s.Id == aufFeld1.Id);
        (gespielt.Laeuft, gespielt.ToreHeim, gespielt.Meldungen).ShouldBe((false, 2, 1));
        var meldung = await db.Q<Ergebnismeldung>().Include(m => m.Vorgang).Where(m => m.SpielId == aufFeld1.Id && m.Art == Meldungsart.Endstand).SingleAsync(A);
        (meldung.Vorgang.Kanal, meldung.Vorgang.HandelndePersonId).ShouldBe((Kanal.Zugangslink, (Guid?)null));
        (await db.Q<Zugangslink>().SingleAsync(l => l.Id == meldung.Vorgang.ZugangslinkId, A)).Feld.ShouldBe(1);

        // Doppelerfassung von einem zweiten Gerät: gleiche Meldung ändert nichts, abweichende darf nur die Turnierleitung (mit Grund)
        (await anonym.EintragenPerFeldAsync(code1, aufFeld1.Id, 2, 2, abbruch: A)).Meldung.ShouldContain("nichts geändert");
        (await anonym.EintragenPerFeldAsync(code1, aufFeld1.Id, 3, 2, abbruch: A)).Meldung.ShouldContain("zur Prüfung");
        (await Should.ThrowAsync<FachlicherFehler>(() => leitung.EintragenAsync(aufFeld1.Id, 3, 2, abbruch: A))).Grundcode.ShouldBe("GRUND_FEHLT");
        (await leitung.EintragenAsync(aufFeld1.Id, 3, 2, "Schiedsrichterbericht", A)).Meldung.ShouldContain("2:2 → 3:2");

        await t.Adressen(db, Demodaten.Vorfuehrperson).FeldErneuernAsync(cup, 1, A);
        (await anonym.GeraetAsync(code1, Zugangslinkart.Feld, A)).ShouldBeNull();
        (await Should.ThrowAsync<FachlicherFehler>(() => anonym.EintragenPerFeldAsync(code1, aufFeld1.Id, 3, 2, abbruch: A))).Grundcode.ShouldBe("LINK_UNGUELTIG");
    }

    [Fact]
    public async Task Gleichstand_nach_allen_Kriterien_wird_per_Los_entschieden_und_gibt_die_Endrunde_frei()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var direkt = Losziehung.Varianten(Regelwerk.Fussball)[1].Reihenfolge;
        var (id, _) = await leitung.AnlegenAsync(new TurnierEntwurf("Lostest", einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0),
            "Halle", Regelwerk.Fussball, Gruppen: 1, Kriterien: direkt), A);
        foreach (var n in new[] { "Rot", "Blau", "Gelb" })
        {
            await leitung.MannschaftMeldenAsync(id, n, n, abbruch: A);
        }

        await leitung.AuslosenAsync(id, 3, A);
        var a = await leitung.AnsichtAsync(id, A);
        a.Kriterien.ShouldBe(direkt);
        (await leitung.DarfLosentscheidAsync(id, "A", A)).Grundcode.ShouldBe("GRUPPE_OFFEN");
        foreach (var s in a.Spiele)
        {
            await leitung.EintragenAsync(s.Id, 1, 1, abbruch: A);
        }

        (await leitung.DarfEndrundeBestaetigenAsync(id, A)).Grundcode.ShouldBe("GLEICHSTAND");
        var schritte = await leitung.LosentscheidAsync(id, "A", 99, A);
        schritte.Meldung.ShouldContain("Startwert 99");

        a = await leitung.AnsichtAsync(id, A);
        a.Tabellen["A"].Select(z => z.Platz).ShouldBe([1, 2, 3]);
        a.Tabellen["A"].ShouldAllBe(z => z.PerLos && !z.Gleichstand);
        a.Lose.Single().Startwert.ShouldBe(99);
        (await leitung.DarfLosentscheidAsync(id, "A", A)).Grundcode.ShouldBe("KEIN_GLEICHSTAND");
        (await leitung.DarfEndrundeBestaetigenAsync(id, A)).Erlaubt.ShouldBeTrue();

        // Korrektur löst den Gleichstand auf: das alte Los greift nicht mehr
        await leitung.EintragenAsync(a.Spiele[0].Id, 2, 1, "Tor übersehen", A);
        (await leitung.AnsichtAsync(id, A)).Tabellen["A"].ShouldAllBe(z => !z.PerLos);
    }

    [Fact]
    public async Task Folienplan_je_Monitor_faellt_auf_Turnierplan_und_Vorgabe_zurueck_und_Hinweise_lassen_sich_ausblenden()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson);
        var monitore = t.Monitore(db, Demodaten.Vorfuehrperson);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (id, _) = await leitung.AnlegenAsync(new TurnierEntwurf("Folientest", einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0), "Halle", Regelwerk.Fussball), A);
        const int beamer = 2;   // Monitor an Feld 2
        (await Should.ThrowAsync<FachlicherFehler>(() => monitore.PlanSetzenAsync(id, 9, [new(Folienart.Tabellen, 10, Folienbedingung.Immer)], A))).Grundcode.ShouldBe("UNBEKANNT");

        var (vorgabe, eigen) = await monitore.PlanAsync(id, beamer, A);
        (vorgabe.Count, eigen).ShouldBe((Folienplan.Vorgabe.Count, false));

        await monitore.PlanSetzenAsync(id, null, [new(Folienart.AlsNaechstes, 15, Folienbedingung.Immer), new(Folienart.Hinweise, 6, Folienbedingung.Immer)], A);
        (await monitore.PlanAsync(id, beamer, A)).Schritte.Select(s => s.Art).ShouldBe([Folienart.AlsNaechstes, Folienart.Hinweise]);
        await monitore.PlanSetzenAsync(id, beamer, [new(Folienart.LetzteErgebnisse, 20, Folienbedingung.Immer)], A);
        (await monitore.PlanAsync(id, beamer, A)).ShouldSatisfyAllConditions(p => p.Eigener.ShouldBeTrue(), p => p.Schritte.Single().Art.ShouldBe(Folienart.LetzteErgebnisse));
        (await monitore.PlanAsync(id, null, A)).Schritte.Count.ShouldBe(2);
        await monitore.PlanSetzenAsync(id, beamer, [], A);
        (await monitore.PlanAsync(id, beamer, A)).Schritte.Count.ShouldBe(2);
        (await Should.ThrowAsync<FachlicherFehler>(() => monitore.PlanSetzenAsync(id, null, [new(Folienart.Tabellen, 1, Folienbedingung.Immer)], A))).Grundcode.ShouldBe("DAUER");

        await monitore.HinweisAnlegenAsync(id, "Grill", "Am Eingang", "Eingang", abbruch: A);
        var (folien, inhalt) = await monitore.FolienAsync(id, beamer, Turnierphase.Planung, A);
        inhalt.Hinweise.Single().Titel.ShouldBe("Grill");
        folien.Count(f => f.Art == Folienart.Hinweise).ShouldBe(1);
        folien.Count(f => f.Art == Folienart.Hinweise).ShouldBe(1);

        // Bild und Lageplan (FA-903): öffentlich nur, solange die Folie zu sehen ist
        var grill = inhalt.Hinweise.Single().Id;
        var foto = await db.Q<Bild>().Where(b => b.Alternativtext == "Grill mit Würstchen").Select(b => b.Inhalt).SingleAsync(A);
        await monitore.HinweisBildAsync(grill, foto, "Grill", A);
        await monitore.LageplanAsync(id, foto, "Plan der Halle", A);
        (await Should.ThrowAsync<FachlicherFehler>(() => monitore.HinweisAendernAsync(grill, "Grill", "Am Eingang", null, "K4", A))).Grundcode.ShouldBe("PLANFELD");
        await monitore.HinweisAendernAsync(grill, "Grill", "Am Eingang", null, "c10", A);
        inhalt = (await monitore.FolienAsync(id, beamer, Turnierphase.Planung, A)).Inhalt;
        (inhalt.Hinweise.Single().Planfeld, inhalt.Hinweise.Single().Bildtext, inhalt.Lageplan!.Alternativtext).ShouldBe(("C10", "Grill", "Plan der Halle"));
        var bild = inhalt.Hinweise.Single().BildId!.Value;
        (await monitore.BildAsync(bild, A)).ShouldNotBeNull();
        await monitore.HinweisAusblendenAsync(grill, A);
        (await monitore.BildAsync(bild, A)).ShouldBeNull();
        (await monitore.BildAsync(inhalt.Lageplan.Id, A)).ShouldNotBeNull();
        await monitore.HinweisZeigenAsync(grill, A);
        await monitore.HinweisBildAsync(grill, null, null, A);
        (await db.Q<Bild>().AnyAsync(b => b.Id == bild, A)).ShouldBeFalse();
        await monitore.HinweisAusblendenAsync(grill, A);
        (await monitore.HinweiseAsync(id, true, A)).ShouldBeEmpty();
        (await monitore.HinweiseAsync(id, false, A)).Single().SichtbarJetzt.ShouldBeFalse();

        var fremd = t.Monitore(db, await PersonAsync(db, "lena.kemper"));
        (await Should.ThrowAsync<FachlicherFehler>(() => fremd.HinweisAnlegenAsync(id, "x", "y", null, abbruch: A))).Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");
    }

    [Fact]
    public async Task Kaderdaten_vergangener_Turniere_werden_nach_der_Frist_geloescht_Mannschaften_bleiben()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var einheit = (await t.Turniere(db, Demodaten.Vorfuehrperson).EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend").EinheitId;

        async Task<(Guid Turnier, Guid Mannschaft)> MitKaderAsync(string name, DateOnly datum)
        {
            var v = Vorgang.Neu("Testdaten", new DateTimeOffset(Testdatenbank.Turniertag.AddDays(-100).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), Kanal.Startdaten);
            var veranstaltung = new Veranstaltung { EinheitId = einheit, Name = name, Ort = "Halle", ErsterTag = datum };
            var turnier = new Turnier { VeranstaltungId = veranstaltung.Id, Beginn = new(10, 0) };
            var m = new Turniermannschaft { TurnierId = turnier.Id, Name = name + " E1", Setzplatz = 1 };
            var k = new Kadereintrag { TurniermannschaftId = m.Id, Name = "Ada" };
            var b = new Kaderbestaetigung { TurniermannschaftId = m.Id, Eintraege = 1, BestaetigtVon = "Uwe" };
            veranstaltung.AngelegtVon(v);
            turnier.AngelegtVon(v);
            m.AngelegtVon(v);
            k.AngelegtVon(v);
            b.Durch(v);
            db.AddRange(v, veranstaltung, turnier, m, k, b);
            await db.SaveChangesAsync(A);
            return (turnier.Id, m.Id);
        }

        var alt = await MitKaderAsync("Löschfrist alt", Testdatenbank.Turniertag.AddDays(-91));
        var jung = await MitKaderAsync("Löschfrist jung", Testdatenbank.Turniertag.AddDays(-90));

        (await t.Meldungen(db, null).KaderdatenLoeschenAsync(A)).ShouldBe(1);
        (await db.Q<Kadereintrag>().CountAsync(k => k.TurniermannschaftId == alt.Mannschaft, A)).ShouldBe(0);
        (await db.Q<Kaderbestaetigung>().CountAsync(k => k.TurniermannschaftId == alt.Mannschaft, A)).ShouldBe(0);
        (await db.Q<Kadereintrag>().CountAsync(k => k.TurniermannschaftId == jung.Mannschaft, A)).ShouldBe(1);
        var ansicht = (await t.Meldungen(db, Demodaten.Vorfuehrperson).UebersichtAsync(alt.Turnier, A)).Single();
        (ansicht.KaderGeloescht, ansicht.Ueberfaellig, ansicht.Befunde.Count).ShouldBe((true, false, 0));
        (await db.Q<Vorgang>().SingleAsync(v => v.Art == "Kaderdaten gelöscht", A)).Grund.ShouldBe("1 Kadereinträge");
        (await t.Meldungen(db, null).KaderdatenLoeschenAsync(A)).ShouldBe(0);
    }

    [Fact]
    public async Task Gastverein_meldet_ueber_Einladungslink_mit_Kaderpruefung_Bestaetigung_und_Meldeschluss()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var anonym = t.Meldungen(db, null);

        // Demodaten: SV Auental hat einen zu alten Spieler gemeldet
        var demo = (await anonym.PortalAsync(Demodaten.DemoMeldecode.ToLowerInvariant(), A)).ShouldNotBeNull();
        demo.Verein.ShouldBe("SV Auental");
        demo.Mannschaften.Single().Befunde.ShouldContain(b => b.Sperrt && b.Text.Contains("2014"));
        (await Should.ThrowAsync<FachlicherFehler>(() => anonym.BestaetigenAsync(Demodaten.DemoMeldecode, demo.Mannschaften[0].MannschaftId, "Sandra Auer", A)))
            .Grundcode.ShouldBe("KADER_FEHLERHAFT");

        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson);
        var melde = t.Meldungen(db, Demodaten.Vorfuehrperson);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (id, _) = await leitung.AnlegenAsync(new TurnierEntwurf("Meldetest", einheit.EinheitId, Testdatenbank.Turniertag.AddDays(30), new TimeOnly(10, 0), "Halle", Regelwerk.Fussball, Gruppen: 1), A);
        var schluss = new DateTimeOffset(Testdatenbank.Turniertag.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        await melde.AusschreibungSetzenAsync(id, schluss, new Kaderregeln(2016, 2017, 3, false), A);
        (await Should.ThrowAsync<FachlicherFehler>(() => t.Meldungen(db, null).EinladenAsync(id, "FC Wiesenau", A))).Grundcode.ShouldBe("NICHT_ANGEMELDET");
        var (pfad, _) = await melde.EinladenAsync(id, "FC Wiesenau", A);
        var code = pfad["meldung/".Length..];

        await anonym.MannschaftMeldenAsync(code, "FC Wiesenau E1", abbruch: A);
        var portal = (await anonym.PortalAsync(code, A))!;
        var mannschaft = portal.Mannschaften.Single().MannschaftId;
        portal.Offen.Erlaubt.ShouldBeTrue();
        await anonym.KaderEintragenAsync(code, mannschaft, Kaderrolle.Spieler, "Ada", 2016, null, null, abbruch: A);
        await anonym.KaderEintragenAsync(code, mannschaft, Kaderrolle.Betreuer, "Uwe", null, null, null, abbruch: A);
        await anonym.BestaetigenAsync(code, mannschaft, "Uwe Trainer", A);
        (await anonym.PortalAsync(code, A))!.Mannschaften.Single().Bestaetigt.ShouldBeTrue();

        // Fremde Mannschaft über diesen Link: nicht erlaubt; Übersicht der Leitung zeigt Verein und Kader
        (await Should.ThrowAsync<FachlicherFehler>(() => anonym.KaderEintragenAsync(code, demo.Mannschaften[0].MannschaftId, Kaderrolle.Spieler, "X", 2016, null, null, abbruch: A)))
            .Grundcode.ShouldBe("FREMD");
        var uebersicht = await melde.UebersichtAsync(id, A);
        uebersicht.Single().ShouldSatisfyAllConditions(u => u.Verein.ShouldBe("FC Wiesenau"), u => u.Spieler.ShouldBe(1), u => u.Bestaetigt.ShouldBeTrue());
        var anna = t.Meldungen(db, await PersonAsync(db, "anna.brinkmann"));
        (await Should.ThrowAsync<FachlicherFehler>(() => anna.UebersichtAsync(id, A))).Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");

        // Meldeschluss in der Vergangenheit sperrt das Portal
        await melde.AusschreibungSetzenAsync(id, schluss.AddDays(-5), new Kaderregeln(2016, 2017, 3, false), A);
        (await anonym.PortalAsync(code, A))!.Offen.Grundcode.ShouldBe("MELDESCHLUSS");
        (await Should.ThrowAsync<FachlicherFehler>(() => anonym.MannschaftMeldenAsync(code, "FC Wiesenau E2", abbruch: A))).Grundcode.ShouldBe("MELDESCHLUSS");

        // Klaus 19.12.2026: Der Kader muss erst vor dem ersten Spiel feststehen – nach dem Meldeschluss geht er noch
        await anonym.KaderEintragenAsync(code, mannschaft, Kaderrolle.Spieler, "Ben", 2017, null, null, abbruch: A);

        // Rückennummer verlangt: fehlende und doppelte sperren; Kaderfrist 2 Tage vor dem ersten Spiel
        await melde.AusschreibungSetzenAsync(id, schluss, new Kaderregeln(2016, 2017, 3, false, RueckennummerPflicht: true, VorlaufMinuten: 2 * 1440), A);
        await anonym.KaderEintragenAsync(code, mannschaft, Kaderrolle.Spieler, "Cem", 2016, null, null, rueckennummer: 7, abbruch: A);
        await anonym.KaderEintragenAsync(code, mannschaft, Kaderrolle.Spieler, "Dana", 2016, null, null, rueckennummer: 7, abbruch: A);
        var mitNummern = (await anonym.PortalAsync(code, A))!.Mannschaften.Single();
        mitNummern.Befunde.ShouldContain(b => b.Sperrt && b.Text.Contains("Rückennummer 7 ist doppelt"));
        mitNummern.Befunde.ShouldContain(b => b.Sperrt && b.Text == "Ada: Rückennummer fehlt.");
        Vereinszeit.Lokal(mitNummern.Kaderfrist).ShouldBe(Testdatenbank.Turniertag.AddDays(28).ToDateTime(new TimeOnly(10, 0)));

        // Kinderturnier ohne Kader: Mannschaft melden genügt, der Kader ist gesperrt
        await melde.AusschreibungSetzenAsync(id, schluss, new Kaderregeln(null, null, null, false, Kaderangabe.Keine), A);
        var ohne = (await anonym.PortalAsync(code, A))!.Mannschaften.Single();
        (ohne.Befunde.Count, ohne.KaderNoetig, ohne.Ueberfaellig).ShouldBe((0, false, false));
        (await Should.ThrowAsync<FachlicherFehler>(() => anonym.KaderEintragenAsync(code, mannschaft, Kaderrolle.Spieler, "Eva", 2016, null, null, abbruch: A)))
            .Grundcode.ShouldBe("KEIN_KADER");
    }

    [Fact]
    public async Task Einzelturnier_zeigt_oeffentlich_nur_Namen_mit_Einwilligung_und_der_Widerruf_wirkt_sofort()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ereignisse = new Turnierereignisse();
        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson, ereignisse);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (id, _) = await leitung.AnlegenAsync(new TurnierEntwurf("Schnellschach", einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0), "Halle",
            Regelwerk.Schach, Gruppen: 1, Einzelturnier: true), A);
        await leitung.MannschaftMeldenAsync(id, "Ada Beispiel", "SV Auental", "braucht einen ruhigen Platz", Einwilligende.Selbst, A);
        (await leitung.MannschaftMeldenAsync(id, "Ben Beispiel", "FC Wiesenau", abbruch: A)).Meldung.ShouldContain("Startnr. 2");
        await leitung.MannschaftMeldenAsync(id, "Cem Beispiel", "", abbruch: A);
        await leitung.AuslosenAsync(id, 1, A);

        // Turnierleitung sieht alles, alle anderen nur Namen mit Einwilligung; nirgends Bemerkung oder Verein der übrigen
        var intern = await leitung.EigeneAnsichtAsync(id, A);
        intern.Mannschaften.Select(m => m.Name).ShouldBe(["Ada Beispiel", "Ben Beispiel", "Cem Beispiel"]);
        intern.Mannschaften.Select(m => m.NameOeffentlich).ShouldBe([true, false, false]);
        foreach (var offen in new[] { await leitung.AnsichtAsync(id, A), await t.Turniere(db, await PersonAsync(db, "anna.brinkmann")).EigeneAnsichtAsync(id, A) })
        {
            offen.Mannschaften.Select(m => (m.Name, m.Bemerkung)).ShouldBe([("Ada Beispiel", null), ("Startnr. 2", null), ("Startnr. 3", null)]);
            offen.Mannschaften[1].Verein.ShouldBeEmpty();
            offen.Mannschaftsname(offen.Mannschaften[1].Id).ShouldBe("Startnr. 2");
            offen.Spiele.SelectMany(s => new[] { s.HeimText, s.GastText }).Distinct().Order(StringComparer.Ordinal).ShouldBe(["Ada Beispiel", "Startnr. 2", "Startnr. 3"]);
        }

        // Datenpakete der Live-Seite: keine Namen ohne Einwilligung, Widerruf ohne Warten auf den Takt
        var uhr = new FesteZeit(new DateTimeOffset(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        using var verteiler = new Live.LiveVerteiler(new Direktquelle(leitung, id), ereignisse, uhr);
        async Task<string> AllesAsync() => string.Concat((await verteiler.OeffnenAsync(Live.LiveVerteiler.Code(id), A))!.Pakete.Values.Select(p => System.Text.Encoding.UTF8.GetString(p.Inhalt)));
        var pakete = await AllesAsync();
        pakete.ShouldContain("Ada Beispiel");
        pakete.ShouldContain("Startnr. 2");
        new[] { "Ben", "Cem", "Wiesenau", "ruhigen" }.ShouldAllBe(x => !pakete.Contains(x));

        await leitung.EintragenAsync(intern.Spiele[0].Id, 2, 0, abbruch: A);
        (await AllesAsync()).ShouldContain("\"toreHeim\":2");   // startet die Wartezeit des Takts
        await leitung.NamensfreigabeAsync(intern.Mannschaften[0].Id, null, A);
        (await AllesAsync()).ShouldNotContain("Beispiel");
        await leitung.NamensfreigabeAsync(intern.Mannschaften[1].Id, Einwilligende.Vertretung, A);
        (await AllesAsync()).ShouldContain("Ben Beispiel");

        // Rechte und Schutz vor versehentlichem Veröffentlichen
        var anna = t.Turniere(db, await PersonAsync(db, "anna.brinkmann"));
        (await Should.ThrowAsync<FachlicherFehler>(() => anna.NamensfreigabeAsync(intern.Mannschaften[2].Id, Einwilligende.Selbst, A))).Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");
        (await Should.ThrowAsync<FachlicherFehler>(() => leitung.LiveEinstellenAsync(id, 15, true, false, A))).Grundcode.ShouldBe("EINZEL_HAT_MELDUNGEN");
    }

    [Fact]
    public async Task Mitglieder_und_Eltern_entscheiden_selbst_ueber_den_Namen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var zeit = new LaufendeZeit(new DateTimeOffset(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        EinzelmeldeDienst Als(Guid person)
        {
            var wer = new FesteAusfuehrung(person);
            return new(db, wer, zeit, t.Turniere(db, person), new(db, wer, zeit), new Turnierereignisse());
        }

        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson);
        var (chef, mutter) = (Als(Demodaten.Vorfuehrperson), Als(await PersonAsync(db, "kerstin.overbeck")));
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (id, _) = await leitung.AnlegenAsync(new TurnierEntwurf("Technikpokal", einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0), "Halle", Regelwerk.Schach, Gruppen: 1, Einzelturnier: true), A);

        var noah = (await chef.KandidatenAsync(id, A)).Single(k => k.Name.StartsWith("Overbeck, Noah", StringComparison.Ordinal)).Id;
        (await chef.MeldenAsync(id, noah, null, A)).Meldung.ShouldContain("benachrichtigt");
        (await Should.ThrowAsync<FachlicherFehler>(() => chef.MeldenAsync(id, noah, null, A))).Grundcode.ShouldBe("DOPPELT");
        (await Should.ThrowAsync<FachlicherFehler>(() => mutter.KandidatenAsync(id, A))).Grundcode.ShouldBe("KEINE_TURNIERLEITUNG");
        (await chef.KandidatenAsync(id, A)).ShouldNotContain(k => k.Id == noah);
        async Task<string> OeffentlichAsync() => (await leitung.AnsichtAsync(id, A)).Mannschaften[0].Name;
        (await OeffentlichAsync()).ShouldBe("Startnr. 1");

        var meldung = (await mutter.MeineAsync(A)).Single(m => m.Turnier == "Technikpokal");
        (meldung.Selbst, meldung.Ich, meldung.Einwilligen.Erlaubt).ShouldBe((false, Einwilligende.Vertretung, true));
        await mutter.EntscheidenAsync(meldung.MannschaftId, true, A);
        (await OeffentlichAsync()).ShouldBe("Noah Overbeck");

        // Das Kind darf zurücknehmen, aber nicht einwilligen; Fremde sehen nichts
        var kind = Als(noah);
        (await kind.MeineAsync(A)).Single(m => m.MannschaftId == meldung.MannschaftId).Einwilligen.Erlaubt.ShouldBeFalse();
        await kind.EntscheidenAsync(meldung.MannschaftId, false, A);
        (await OeffentlichAsync()).ShouldBe("Startnr. 1");
        (await Should.ThrowAsync<FachlicherFehler>(() => kind.EntscheidenAsync(meldung.MannschaftId, true, A))).Grundcode.ShouldBe("NUR_ELTERN");
        (await Should.ThrowAsync<FachlicherFehler>(async () => await Als(await PersonAsync(db, "anna.brinkmann")).EntscheidenAsync(meldung.MannschaftId, true, A))).Grundcode.ShouldBe("UNBEKANNT");

        // Von Hand Gemeldete nachträglich zuordnen; Gäste anderer Vereine nicht
        await leitung.MannschaftMeldenAsync(id, "Luk", "", abbruch: A);
        await leitung.MannschaftMeldenAsync(id, "Gast", "SV Auental", abbruch: A);
        var liste = (await leitung.EigeneAnsichtAsync(id, A)).Mannschaften;
        var lukas = (await chef.KandidatenAsync(id, A))[0];
        await chef.ZuordnenAsync(liste[1].Id, lukas.Id, A);
        (await db.Q<Turniermannschaft>().AsNoTracking().SingleAsync(m => m.Id == liste[1].Id, A)).PersonId.ShouldBe(lukas.Id);
        (await Should.ThrowAsync<FachlicherFehler>(async () => await chef.ZuordnenAsync(liste[2].Id, (await chef.KandidatenAsync(id, A))[0].Id, A))).Grundcode.ShouldBe("FREMDER_VEREIN");
    }

    private sealed class Direktquelle(TurnierDienst dienst, Guid turnier) : Live.ILivequelle
    {
        public Task<IReadOnlyList<Guid>> IdsAsync(CancellationToken abbruch) => Task.FromResult<IReadOnlyList<Guid>>([turnier]);

        public async Task<Live.Livedaten> LadenAsync(Guid id, CancellationToken abbruch) => Live.Livezuschnitt.Daten(await dienst.AnsichtAsync(id, abbruch));
    }

    [Fact]
    public async Task Gastverein_traegt_Einwilligung_der_Eltern_ein_und_widerruft_auch_nach_Meldeschluss()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var leitung = t.Turniere(db, Demodaten.Vorfuehrperson);
        var melde = t.Meldungen(db, Demodaten.Vorfuehrperson);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var jahr = Testdatenbank.Turniertag.Year;
        var schluss = new DateTimeOffset(Testdatenbank.Turniertag.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var (id, _) = await leitung.AnlegenAsync(new TurnierEntwurf("Jugendschach", einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0), "Halle",
            Regelwerk.Schach, Gruppen: 1, Meldeschluss: schluss, Ausschreibung: new Kaderregeln(jahr - 17, jahr - 8, null, false, Kaderangabe.Keine), Einzelturnier: true), A);
        var (pfad, _) = await melde.EinladenAsync(id, "FC Wiesenau", A);
        var code = pfad["meldung/".Length..];
        var gast = t.Meldungen(db, null);
        await leitung.MannschaftMeldenAsync(id, "Dana Muster", "SV Auental", abbruch: A);

        (await Should.ThrowAsync<FachlicherFehler>(() => gast.MannschaftMeldenAsync(code, "Emil Muster", Einwilligende.Selbst, A))).Grundcode.ShouldBe("NUR_ELTERN");
        db.ChangeTracker.Clear();
        await gast.MannschaftMeldenAsync(code, "Emil Muster", Einwilligende.Vertretung, A);
        await gast.MannschaftMeldenAsync(code, "Dana Muster", abbruch: A);   // gleicher Name bei einem anderen Verein: erlaubt und nicht verraten
        var portal = (await gast.PortalAsync(code, A))!;
        (portal.Einzelturnier, portal.NurVertretung).ShouldBe((true, true));
        portal.Mannschaften.Select(m => (m.Startnummer, m.NameOeffentlich)).ShouldBe([(2, Einwilligende.Vertretung), (3, null)]);

        // Zurückgezogen: Freigabe weg, Startnummer nicht doppelt vergeben
        await gast.MannschaftZurueckziehenAsync(code, portal.Mannschaften[1].MannschaftId, A);
        await gast.MannschaftZurueckziehenAsync(code, portal.Mannschaften[0].MannschaftId, A);
        await gast.MannschaftMeldenAsync(code, "Emil Muster", Einwilligende.Vertretung, A);
        await leitung.MannschaftMeldenAsync(id, "Fine Muster", "", abbruch: A);
        (await leitung.AnsichtAsync(id, A)).Mannschaften.Select(m => m.Name).ShouldBe(["Startnr. 1", "Emil Muster", "Startnr. 5"]);

        await melde.AusschreibungSetzenAsync(id, schluss.AddDays(-5), new Kaderregeln(jahr - 17, jahr - 8, null, false, Kaderangabe.Keine), A);
        var emil = (await gast.PortalAsync(code, A))!.Mannschaften.Single();
        await gast.NamensfreigabeAsync(code, emil.MannschaftId, null, A);
        (await leitung.AnsichtAsync(id, A)).Mannschaften.ShouldAllBe(m => m.Name.StartsWith("Startnr."));
        var dana = (await leitung.EigeneAnsichtAsync(id, A)).Mannschaften[0].Id;
        (await Should.ThrowAsync<FachlicherFehler>(() => gast.NamensfreigabeAsync(code, dana, Einwilligende.Vertretung, A))).Grundcode.ShouldBe("FREMD");
    }
}
