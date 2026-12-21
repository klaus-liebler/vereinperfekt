using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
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
        await dienst.AendernAsync(neu.Wert, "Fußball C-Jugend", fussball, ab, A);
        var zeile = (await dienst.LadenAsync(A)).Zeilen.Single(z => z.Id == neu.Wert);
        (zeile.Name, zeile.Tiefe, zeile.Mitglieder).ShouldBe(("Fußball D-Jugend", 1, 2));
        zeile.Hinweise.ShouldBe([$"heißt ab {ab:dd.MM.yyyy} Fußball C-Jugend"]);
        (await FehlerAsync(() => dienst.AendernAsync(neu.Wert, "Anders", fussball, Heute, A))).ShouldBe("SCHON_GEPLANT");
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
        (await FehlerAsync(() => dienst.AendernAsync(jugend, "Fußball E-Jugend", unter, Heute, A))).ShouldBe("KREIS");
        (await FehlerAsync(() => dienst.AendernAsync(jugend, "Fußball E-Jugend", jugend, Heute, A))).ShouldBe("KREIS");
        (await FehlerAsync(() => dienst.AendernAsync(fussball, "Fußball", schach, Heute, A))).ShouldBe("EINORDNUNG_UNGUELTIG");

        // Ein Kreis entsteht auch gegen schon geplante Änderungen nicht.
        await dienst.AendernAsync(unter, "Torwarttraining", schach, Heute.AddDays(30), A);
        await dienst.AendernAsync(jugend, "Fußball E-Jugend", unter, Heute.AddDays(40), A);
        (await FehlerAsync(() => dienst.AendernAsync(unter, "Torwarttraining", jugend, Heute.AddDays(50), A))).ShouldBe("KREIS");

        var schritte = await dienst.AendernAsync(jugend, "Fußball E-Jugend", schach, Heute.AddDays(40), A);
        schritte.Hauptschritt!.Text.ShouldBe("In Schach aufnehmen");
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

        (await FehlerAsync(() => dienst.AnlegenAsync(Einheitsart.Abteilung, "Boule", inklusion, Heute, A))).ShouldBe("NICHT_VERWALTEND");
        (await FehlerAsync(() => dienst.AnlegenAsync(Einheitsart.Gruppe, "Blitzschach", schach, Heute, A))).ShouldBe("FREMDE_ABTEILUNG");
        (await FehlerAsync(() => dienst.AendernAsync(jugend, "Meine", inklusion, Heute, A))).ShouldBe("FREMDE_ABTEILUNG");
        (await FehlerAsync(() => dienst.AendernAsync(neu, "Rollstuhlbasketball", schach, Heute, A))).ShouldBe("FREMDE_ABTEILUNG");
        (await FehlerAsync(() => dienst.AendernAsync(inklusion, "Neuer Name", schach, Heute, A))).ShouldBe("NICHT_VERWALTEND");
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
