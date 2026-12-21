using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Aktionen für angehakte Zeilen (Q-33): Rechte, Teilerfolge, Rundschreiben an Eltern.</summary>
public class SammelTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private SammelDienst Dienst(PostgresDatenbank db, Guid wer)
    {
        var (ich, mitglieder) = (new FesteAusfuehrung(wer), t.Dienst(db, wer, Heute));
        return new(db, ich, Zeit, mitglieder, new(db, ich, Zeit, mitglieder), new GliederungsDienst(db, ich, Zeit, mitglieder), new Postausgang(db, ich, Zeit), new Sammellauf(db));
    }

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string nachname, string vorname) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    [Fact]
    public async Task Zu_Gruppe_hinzufuegen_meldet_wer_kein_Mitglied_ist_und_laesst_die_uebrigen_gelten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ida, mia, kerstin) = (await PersonAsync(db, "Brinkmann", "Ida"), await PersonAsync(db, "Hölscher", "Mia"), await PersonAsync(db, "Overbeck", "Kerstin"));
        var gruppe = await EinheitAsync(db, "Inklusionssport");
        var ergebnis = await Dienst(db, Jonas).ZuGruppeAsync([ida, kerstin, mia], gruppe, Heute, A);
        ergebnis.Nicht.Single().ShouldSatisfyAllConditions(n => n.Id.ShouldBe(kerstin), n => n.Name.ShouldBe("Kerstin Overbeck"), n => n.Grund.ShouldContain("nicht Mitglied"));
        ergebnis.Schritte.Meldung.ShouldStartWith("2 Mitglieder ab 19.12.2026 in Inklusionssport. Nicht möglich bei 1: Kerstin Overbeck");
        (await db.Gueltig<Mitgliedschaft>(Heute).CountAsync(m => m.EinheitId == gruppe && (m.PersonId == ida || m.PersonId == mia), A)).ShouldBe(2);

        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).ZuGruppeAsync([kerstin], gruppe, Heute, A))).Grundcode.ShouldBe("NICHTS_ERLEDIGT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).ZuGruppeAsync([], gruppe, Heute, A))).Grundcode.ShouldBe("AUSWAHL_FEHLT");
    }

    [Fact]
    public async Task Nur_die_Verwaltung_darf_und_die_Ausgabe_wird_festgehalten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (lena, kerstin, ida) = (await PersonAsync(db, "Kemper", "Lena"), await PersonAsync(db, "Overbeck", "Kerstin"), await PersonAsync(db, "Brinkmann", "Ida"));
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).AustretenAsync([ida], Heute, null, A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).RundschreibenAsync([ida], "Hallo", "Text", A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, kerstin).AusgabeFesthaltenAsync(3, ["Name"], "CSV", A))).Grundcode.ShouldBe("KEINE_FUNKTION");
        await Dienst(db, lena).AusgabeFesthaltenAsync(3, ["Name", "Alter"], "Excel", A);
        (await db.Q<Vorgang>().SingleAsync(v => v.Art == "Mitgliederliste exportiert", A)).ShouldSatisfyAllConditions(
            v => v.HandelndePersonId.ShouldBe(lena), v => v.Grund.ShouldBe("3 Zeilen als Excel: Name, Alter"));
    }

    [Fact]
    public async Task Rundschreiben_erreicht_bei_Kindern_die_Eltern_und_jede_Person_nur_einmal()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ida, mats, anna) = (await PersonAsync(db, "Brinkmann", "Ida"), await PersonAsync(db, "Brinkmann", "Mats"), await PersonAsync(db, "Brinkmann", "Anna"));
        await Dienst(db, Jonas).RundschreibenAsync([ida, mats], "Hallenputz", "Bitte Besen mitbringen.", A);
        var vorgang = await db.Q<Vorgang>().SingleAsync(v => v.Art == "Rundschreiben", A);
        var post = await db.Q<Postausgangseintrag>().Where(e => e.VorgangId == vorgang.Id && e.Weg == Zustellweg.Mail).ToListAsync(A);
        post.ShouldContain(e => e.EmpfaengerPersonId == anna);
        post.ShouldNotContain(e => e.EmpfaengerPersonId == ida || e.EmpfaengerPersonId == mats);
        post.Select(e => e.EmpfaengerPersonId).ShouldBeUnique();
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).RundschreibenAsync([ida], " ", "Text", A))).Grundcode.ShouldBe("NACHRICHT_UNVOLLSTAENDIG");
    }

    [Fact]
    public async Task Ein_ganzer_Ast_laesst_sich_auf_einmal_aufloesen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ich, mitglieder) = (new FesteAusfuehrung(Jonas), t.Dienst(db, Jonas, Heute));
        var gliederung = new GliederungsDienst(db, ich, Zeit, mitglieder);
        var verein = (await gliederung.LadenAsync(A)).VereinId;
        var oben = await gliederung.AnlegenAsync(Einheitsart.Abteilung, "Dart", verein, Heute, A);
        var unten = await gliederung.AnlegenAsync(Einheitsart.Gruppe, "Dart Jugend", oben.Wert, Heute, A);
        var ergebnis = await Dienst(db, Jonas).AufloesenAsync([oben.Wert, unten.Wert, verein], Heute.AddDays(30), false, A);
        ergebnis.Nicht.Single().Id.ShouldBe(verein);
        ergebnis.Schritte.Meldung.ShouldStartWith("2 Einheiten enden");
    }

    [Fact]
    public async Task Mitglied_seit_ueberdauert_einen_Statuswechsel()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var zeile = (await t.Dienst(db, Jonas, Heute).ListeAsync(Heute, abbruch: A)).Single(z => z.Sortiername == "Brinkmann, Ida");
        (zeile.Status, zeile.Seit).ShouldBe(("Aktiv", new DateOnly(2025, 9, 1)));
    }
}
