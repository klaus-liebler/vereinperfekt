using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Abteilungen und Gruppen pflegen (UC-209, FA-218).</summary>
public class GliederungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private GliederungsDienst Dienst(PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), Zeit, t.Dienst(db, wer, Heute));

    private BestandspflegeDienst Pflege(PostgresDatenbank db, Guid wer) => new(db, new FesteAusfuehrung(wer), Zeit, t.Dienst(db, wer, Heute));

    private static async Task<string> FehlerAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string nachname, string vorname) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    [Fact]
    public async Task Gruppe_anlegen_besetzen_und_ab_einem_Tag_umbenennen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Jonas);
        var fussball = await EinheitAsync(db, "Fußball");
        var neu = await dienst.AnlegenAsync(Einheitsart.Gruppe, " Fußball D-Jugend ", fussball, Heute, A);
        neu.Folgeschritte.Hauptschritt!.Text.ShouldBe("Mitglieder zuordnen");
        (await FehlerAsync(() => dienst.AnlegenAsync(Einheitsart.Gruppe, "fussball d-jugend", fussball, Heute, A))).ShouldBe("NAME_VERGEBEN");

        // Ida ist noch nicht im Fußball: Die Gruppe bringt die Abteilung mit.
        var ida = await PersonAsync(db, "Brinkmann", "Ida");
        var sophie = await PersonAsync(db, "Terhorst", "Sophie");
        await Pflege(db, Jonas).ZuordnenAsync(neu.Wert, [ida, sophie], Heute, A);
        (await db.Gueltig<Mitgliedschaft>(Heute).CountAsync(m => m.PersonId == ida && (m.EinheitId == fussball || m.EinheitId == neu.Wert), A)).ShouldBe(2);
        (await db.Gueltig<Mitgliedschaft>(Heute).CountAsync(m => m.PersonId == sophie && m.EinheitId == fussball, A)).ShouldBe(1);
        (await Pflege(db, Jonas).ZuordenbareAsync(neu.Wert, A)).ShouldNotContain(z => z.PersonId == ida);

        var ab = Heute.AddMonths(2);
        await dienst.AendernAsync(neu.Wert, "Fußball C-Jugend", Einheitsart.Gruppe, ab, null, abbruch: A);
        var zeile = (await dienst.LadenAsync(A)).Zeilen.Single(z => z.Id == neu.Wert);
        (zeile.Name, zeile.Tiefe, zeile.Mitglieder).ShouldBe(("Fußball D-Jugend", 2, 2));
        zeile.Hinweise.ShouldBe([$"heißt ab {ab:dd.MM.yyyy} Fußball C-Jugend"]);
        (await FehlerAsync(() => dienst.AendernAsync(neu.Wert, "Anders", Einheitsart.Gruppe, Heute, null, abbruch: A))).ShouldBe("SCHON_GEPLANT");
        // Auch ein erst geplanter Name ist vergeben.
        (await FehlerAsync(() => dienst.AnlegenAsync(Einheitsart.Gruppe, "Fußball C-Jugend", fussball, Heute, A))).ShouldBe("NAME_VERGEBEN");
    }

    [Fact]
    public async Task Umgliedern_ohne_Kreis_und_mit_Hinweis_auf_fehlende_Mitglieder()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Jonas);
        var schach = await EinheitAsync(db, "Schach");
        var jugend = await EinheitAsync(db, "Fußball E-Jugend");
        var fussball = await EinheitAsync(db, "Fußball");
        var unter = (await dienst.AnlegenAsync(Einheitsart.Gruppe, "Torwarttraining", jugend, Heute, A)).Wert;
        (await FehlerAsync(() => dienst.UmhaengenAsync(jugend, unter, Heute, A))).ShouldBe("KREIS");
        (await FehlerAsync(() => dienst.UmhaengenAsync(jugend, jugend, Heute, A))).ShouldBe("KREIS");
        (await FehlerAsync(() => dienst.UmhaengenAsync(fussball, unter, Heute, A))).ShouldBe("KREIS");
        var vorstand = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Gremium).Select(e => e.EinheitId).FirstAsync(A);
        (await FehlerAsync(() => dienst.UmhaengenAsync(fussball, vorstand, Heute, A))).ShouldBe("NICHT_HIER");

        // Ein Kreis entsteht auch gegen schon geplante Änderungen nicht.
        await dienst.UmhaengenAsync(unter, schach, Heute.AddDays(30), A);
        await dienst.UmhaengenAsync(jugend, unter, Heute.AddDays(40), A);
        (await FehlerAsync(() => dienst.UmhaengenAsync(unter, jugend, Heute.AddDays(50), A))).ShouldBe("KREIS");

        var schritte = await dienst.UmhaengenAsync(jugend, schach, Heute.AddDays(40), A);
        schritte.Hauptschritt!.Text.ShouldBe("In Schach aufnehmen");
    }

    [Fact]
    public async Task Aemter_ohne_Wahl_und_Gremien_vergibt_der_Vorstand()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Jonas);
        var (lena, petra) = (await PersonAsync(db, "Kemper", "Lena"), await PersonAsync(db, "Lohmann", "Petra"));
        var stand = await dienst.LadenAsync(A);
        var verein = stand.VereinId;
        stand.Zeilen[0].DarfAemter.Erlaubt.ShouldBeTrue();
        stand.Zeilen[0].DarfAendern.Erlaubt.ShouldBeFalse();
        stand.Zeilen[0].Leitungen.ShouldContain(l => l.Rolle == Rolle.Geschaeftsfuehrung);

        // Amt im Verein ohne Wahl: Shop ab heute, später beendet; Vorstand und Kassenprüfung gibt es hier nicht
        await dienst.LeitungEintragenAsync(verein, lena, Rolle.Shop, Heute, A);
        (await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == lena && f.EinheitId == verein && f.Rolle == Rolle.Shop, A)).ShouldBeTrue();
        (await FehlerAsync(() => dienst.LeitungEintragenAsync(verein, lena, Rolle.Vorstand, Heute, A))).ShouldBe("ROLLE_UNGUELTIG");
        (await FehlerAsync(() => dienst.LeitungEintragenAsync(verein, lena, Rolle.Kassenpruefung, Heute, A))).ShouldBe("ROLLE_UNGUELTIG");
        // Gewähltes Amt: endet nur mit Grund als Rücktritt und kommt als Nachwahl wieder
        var guenter = await PersonAsync(db, "Bußmann", "Günter"); var gremium = await EinheitAsync(db, "Vorstand");
        (await FehlerAsync(() => dienst.LeitungBeendenAsync(gremium, guenter, Rolle.Kassenpruefung, Heute, A))).ShouldNotBeNull();
        (await FehlerAsync(() => dienst.RuecktrittAsync(gremium, guenter, Rolle.Kassenpruefung, Heute.AddDays(3), " ", A))).ShouldBe("TEXT_FEHLT");
        (await FehlerAsync(() => dienst.RuecktrittAsync(verein, lena, Rolle.Shop, Heute.AddDays(3), "x", A))).ShouldBe("KEIN_AMT");
        (await FehlerAsync(() => Dienst(db, lena).RuecktrittAsync(gremium, guenter, Rolle.Kassenpruefung, Heute.AddDays(3), "x", A))).ShouldBe("NICHT_VERWALTEND");
        await dienst.RuecktrittAsync(gremium, guenter, Rolle.Kassenpruefung, Heute.AddDays(3), "Rücktritt, Brief", A);
        (await db.Gueltig<Funktion>(Heute.AddDays(3)).AnyAsync(f => f.PersonId == guenter && f.Rolle == Rolle.Kassenpruefung, A)).ShouldBeTrue();
        (await db.Gueltig<Funktion>(Heute.AddDays(4)).AnyAsync(f => f.PersonId == guenter && f.Rolle == Rolle.Kassenpruefung, A)).ShouldBeFalse();
        (await FehlerAsync(() => dienst.RuecktrittAsync(gremium, guenter, Rolle.Kassenpruefung, Heute.AddDays(3), "x", A))).ShouldBe("KEIN_AMT");
        await dienst.LeitungBeendenAsync(verein, lena, Rolle.Shop, Heute.AddDays(30), A);
        (await db.Gueltig<Funktion>(Heute.AddDays(31)).AnyAsync(f => f.PersonId == lena && f.Rolle == Rolle.Shop, A)).ShouldBeFalse();
        (await FehlerAsync(() => dienst.AendernAsync(verein, "Anders", Einheitsart.Verein, Heute, null, abbruch: A))).ShouldBe("UNBEKANNT");

        // Gremium anlegen, Mitglieder eintragen: Sie gehören damit zu seinen Sitzungen
        var fest = (await dienst.AnlegenAsync(Einheitsart.Gremium, "Festausschuss", verein, Heute, A)).Wert;
        await dienst.LeitungEintragenAsync(fest, lena, Rolle.Gremiumsmitglied, Heute, A);
        (await Versammlungsrechte.MitgliederAsync(db, fest, Heute, A)).ShouldContain(m => m.PersonId == lena);
        (await FehlerAsync(() => dienst.LeitungEintragenAsync(fest, lena, Rolle.Vorstand, Heute, A))).ShouldBe("ROLLE_UNGUELTIG");
        (await FehlerAsync(() => dienst.AnlegenAsync(Einheitsart.Gruppe, "Unterausschuss", fest, Heute, A))).ShouldBe("NICHT_HIER");
        (await FehlerAsync(() => dienst.AendernAsync(fest, "Festausschuss", Einheitsart.Abteilung, Heute, null, abbruch: A))).ShouldBe("ART_GREMIUM");
        await dienst.AendernAsync(fest, "Fest- und Feierausschuss", Einheitsart.Gremium, Heute, null, abbruch: A);

        // Nur Vorstand und Geschäftsführung
        (await FehlerAsync(() => Dienst(db, petra).LeitungEintragenAsync(fest, lena, Rolle.Gremiumsmitglied, Heute, A))).ShouldBe("NICHT_VERWALTEND");
        (await FehlerAsync(() => Dienst(db, petra).LeitungEintragenAsync(verein, lena, Rolle.Sponsoring, Heute, A))).ShouldBe("NICHT_VERWALTEND");
        (await FehlerAsync(() => dienst.AufloesenAsync(fest, Heute.AddDays(5), false, A))).ShouldBe("NOCH_BESETZT");
        await dienst.AufloesenAsync(fest, Heute.AddDays(5), true, A);
        (await db.Gueltig<Funktion>(Heute.AddDays(6)).AnyAsync(f => f.EinheitId == fest, A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Anschrift_des_Vereins_gilt_ab_einem_Tag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        VereinsprofilDienst Profil(Guid wer) => new(db, new FesteAusfuehrung(wer), Zeit);
        var profil = Profil(await PersonAsync(db, "Hoffmann", "Ute"));
        var vorher = await profil.AnschriftAsync(Heute, A);
        (await FehlerAsync(async () => await Profil(await PersonAsync(db, "Kemper", "Lena")).AnschriftAendernAsync("Weg 1", "12345", "Musterstadt", Heute, A))).ShouldBe("NICHT_VORSTAND");
        (await FehlerAsync(() => profil.AnschriftAendernAsync("Weg 1", " ", "Musterstadt", Heute, A))).ShouldBe("ANSCHRIFT_FEHLT");
        await profil.AnschriftAendernAsync(" Weg 1 ", "12345", "Musterstadt", Heute.AddDays(400), A);
        (await profil.AnschriftAsync(Heute, A))?.Strasse.ShouldBe(vorher?.Strasse);
        (await profil.AnschriftAsync(Heute.AddDays(400), A))!.Strasse.ShouldBe("Weg 1");
        (await FehlerAsync(() => profil.AnschriftAendernAsync("Weg 1", "12345", "Musterstadt", Heute.AddDays(400), A))).ShouldBe("UNVERAENDERT");
    }

    [Fact]
    public async Task Abteilungsleitung_nur_fuer_die_eigene_Abteilung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var petra = await PersonAsync(db, "Lohmann", "Petra");
        var lena = await PersonAsync(db, "Kemper", "Lena");
        var (inklusion, schach, jugend) = (await EinheitAsync(db, "Inklusionssport"), await EinheitAsync(db, "Schach"), await EinheitAsync(db, "Fußball E-Jugend"));
        var dienst = Dienst(db, petra);
        var neu = (await dienst.AnlegenAsync(Einheitsart.Gruppe, "Rollstuhlbasketball", inklusion, Heute, A)).Wert;
        await dienst.LeitungEintragenAsync(neu, lena, Rolle.Uebungsleitung, Heute, A);
        (await db.Gueltig<Funktion>(Heute).AnyAsync(f => f.PersonId == lena && f.EinheitId == neu && f.Rolle == Rolle.Uebungsleitung, A)).ShouldBeTrue();
        await dienst.LeitungBeendenAsync(neu, lena, Rolle.Uebungsleitung, Heute, A);
        (await db.Gueltig<Funktion>(Heute.AddDays(1)).AnyAsync(f => f.PersonId == lena && f.EinheitId == neu, A)).ShouldBeFalse();

        // Auch weiter unten: eine Abteilung in der Abteilung, darin eine Gruppe, und umgehängt wird nur im eigenen Teilbaum
        var boule = (await dienst.AnlegenAsync(Einheitsart.Abteilung, "Boule", inklusion, Heute, A)).Wert;
        var offen = (await dienst.AnlegenAsync(Einheitsart.Gruppe, "Boule offen", boule, Heute, A)).Wert;
        await dienst.UmhaengenAsync(neu, offen, Heute, A);
        var stand = (await dienst.LadenAsync(A)).Zeilen;
        stand.Single(z => z.Id == neu).Tiefe.ShouldBe(4);
        stand.Where(z => z.DarfAendern.Erlaubt).Select(z => z.Id).ShouldBe(stand.SkipWhile(z => z.Id != inklusion).Skip(1).TakeWhile(z => z.Tiefe > 1).Select(z => z.Id));
        (await FehlerAsync(() => dienst.AnlegenAsync(Einheitsart.Abteilung, "Darts", stand[0].Id, Heute, A))).ShouldBe("FREMDE_ABTEILUNG");
        (await FehlerAsync(() => dienst.AendernAsync(boule, "Boule", Einheitsart.Gremium, Heute, null, abbruch: A))).ShouldBe("ART_GREMIUM");
        (await FehlerAsync(() => dienst.AnlegenAsync(Einheitsart.Gremium, "Abteilungsrat", inklusion, Heute, A))).ShouldBe("NICHT_VERWALTEND");
        await dienst.LeitungEintragenAsync(boule, lena, Rolle.Abteilungsleitung, Heute, A);
        (await FehlerAsync(() => dienst.AendernAsync(boule, "Boule", Einheitsart.Gruppe, Heute, null, abbruch: A))).ShouldBe("LEITUNG_PASST_NICHT");
        // Lena leitet jetzt Boule und alles darunter, aber nicht Boule selbst
        (await FehlerAsync(() => Dienst(db, lena).AendernAsync(boule, "Pétanque", Einheitsart.Abteilung, Heute, null, abbruch: A))).ShouldBe("NICHT_VERWALTEND");
        await Dienst(db, lena).AendernAsync(neu, "Rollstuhl-Boule", Einheitsart.Gruppe, Heute, null, abbruch: A);
        (await Versammlungsrechte.EinheitenAsync(db, petra, Heute, A))!.ShouldContain(boule);
        (await FehlerAsync(() => dienst.AnlegenAsync(Einheitsart.Gruppe, "Blitzschach", schach, Heute, A))).ShouldBe("FREMDE_ABTEILUNG");
        (await FehlerAsync(() => dienst.UmhaengenAsync(jugend, inklusion, Heute, A))).ShouldBe("FREMDE_ABTEILUNG");
        (await FehlerAsync(() => dienst.UmhaengenAsync(neu, schach, Heute, A))).ShouldBe("FREMDE_ABTEILUNG");
        (await FehlerAsync(() => dienst.AendernAsync(inklusion, "Neuer Name", Einheitsart.Abteilung, Heute, null, abbruch: A))).ShouldBe("NICHT_VERWALTEND");
        (await FehlerAsync(() => dienst.LeitungEintragenAsync(inklusion, lena, Rolle.Abteilungsleitung, Heute, A))).ShouldBe("NICHT_VERWALTEND");
        (await FehlerAsync(() => dienst.LeitungEintragenAsync(neu, lena, Rolle.Vorstand, Heute, A))).ShouldBe("ROLLE_UNGUELTIG");
        // Übungsleitungen sehen freigegebene Teilhabeprofile, deshalb trägt sich niemand selbst ein.
        (await FehlerAsync(() => dienst.LeitungEintragenAsync(neu, petra, Rolle.Uebungsleitung, Heute, A))).ShouldBe("NICHT_SELBST");
        (await FehlerAsync(() => Dienst(db, lena).AnlegenAsync(Einheitsart.Gruppe, "Damen", schach, Heute, A))).ShouldBe("FREMDE_ABTEILUNG");
        (await FehlerAsync(() => Pflege(db, petra).ZuordnenAsync(neu, [lena], Heute, A))).ShouldBe("NICHT_VERWALTEND");
        var ida = await PersonAsync(db, "Brinkmann", "Ida");
        (await FehlerAsync(() => Dienst(db, ida).LadenAsync(A))).ShouldBe("KEINE_FUNKTION");
    }

    [Fact]
    public async Task Umhaengen_ab_einem_Tag_und_jede_Person_zaehlt_einmal()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Jonas);
        var verein = (await dienst.LadenAsync(A)).VereinId;
        var sport = (await dienst.AnlegenAsync(Einheitsart.Abteilung, "Ballsport", verein, Heute, A)).Wert;
        var volleyball = (await dienst.AnlegenAsync(Einheitsart.Abteilung, "Volleyball", sport, Heute, A)).Wert;
        var damen = (await dienst.AnlegenAsync(Einheitsart.Gruppe, "Volleyball Damen", volleyball, Heute, A)).Wert;
        var (ida, sophie) = (await PersonAsync(db, "Brinkmann", "Ida"), await PersonAsync(db, "Terhorst", "Sophie"));
        // Eine Gruppe bringt alles mit, worunter sie steht
        await Pflege(db, Jonas).ZuordnenAsync(damen, [ida], Heute, A);
        await Pflege(db, Jonas).ZuordnenAsync(volleyball, [sophie], Heute, A);
        var zeile = (await dienst.LadenAsync(A)).Zeilen.Single(z => z.Id == sport);
        (zeile.Mitglieder, zeile.NurDarunter).ShouldBe((2, 0));

        var ab = Heute.AddMonths(1);
        var schach = await EinheitAsync(db, "Schach");
        (await dienst.UmhaengenAsync(volleyball, schach, ab, A)).Hauptschritt!.Text.ShouldBe("In Schach aufnehmen");
        var stand = (await dienst.LadenAsync(A)).Zeilen;
        stand.Single(z => z.Id == volleyball).Ueber.ShouldBe(sport);
        stand.Single(z => z.Id == volleyball).Hinweise.ShouldBe([$"gehört ab {ab:dd.MM.yyyy} zu Schach"]);
        (await db.Gueltig<Einheitsangaben>(ab).SingleAsync(e => e.EinheitId == volleyball, A)).UebergeordneteEinheitId.ShouldBe(schach);
        (await db.Gueltig<Einheitsangaben>(ab).SingleAsync(e => e.EinheitId == damen, A)).UebergeordneteEinheitId.ShouldBe(volleyball);
        (stand[0].Art, stand[0].Tiefe).ShouldBe((Einheitsart.Verein, 0));
        stand.Single(z => z.Name == "Fußball E-Jugend").Termine.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Aufloesen_erst_wenn_nichts_mehr_daran_haengt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = Dienst(db, Jonas);
        var (fussball, jugend) = (await EinheitAsync(db, "Fußball"), await EinheitAsync(db, "Fußball E-Jugend"));
        (await FehlerAsync(() => dienst.AufloesenAsync(fussball, Heute, true, A))).ShouldBe("HAT_GRUPPEN");
        (await FehlerAsync(() => dienst.AufloesenAsync(jugend, Heute, true, A))).ShouldBe("HAT_TERMINE");

        var neu = (await dienst.AnlegenAsync(Einheitsart.Gruppe, "Fußball F-Jugend", fussball, Heute, A)).Wert;
        var ida = await PersonAsync(db, "Brinkmann", "Ida");
        await Pflege(db, Jonas).ZuordnenAsync(neu, [ida], Heute, A);
        var ende = Heute.AddDays(10);
        (await FehlerAsync(() => dienst.AufloesenAsync(neu, ende, false, A))).ShouldBe("NOCH_BESETZT");
        await dienst.AufloesenAsync(neu, ende, true, A);
        (await db.Gueltig<Einheitsangaben>(ende).AnyAsync(e => e.EinheitId == neu, A)).ShouldBeTrue();
        (await db.Gueltig<Einheitsangaben>(ende.AddDays(1)).AnyAsync(e => e.EinheitId == neu, A)).ShouldBeFalse();
        (await db.Gueltig<Mitgliedschaft>(ende.AddDays(1)).Where(m => m.PersonId == ida).Select(m => m.EinheitId).ToListAsync(A)).ShouldNotContain(neu);
        (await dienst.LadenAsync(A)).Zeilen.Single(z => z.Id == neu).Hinweise.ShouldBe([$"endet am {ende:dd.MM.yyyy}"]);

        // Wer danach noch dazukommt, endet mit der Gruppe; der Name wird nach dem letzten Tag wieder frei.
        await Pflege(db, Jonas).ZuordnenAsync(neu, [await PersonAsync(db, "Demir", "Elif")], Heute, A);
        (await db.Gueltig<Mitgliedschaft>(ende.AddDays(1)).AnyAsync(m => m.EinheitId == neu, A)).ShouldBeFalse();
        await dienst.AnlegenAsync(Einheitsart.Gruppe, "Fußball F-Jugend", fussball, ende.AddDays(1), A);
    }
}
