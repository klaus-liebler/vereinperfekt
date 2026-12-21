using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Nachrichten an die Gruppe samt Eltern (UC-403): Empfänger, Rechte, Lesebestätigung, Postausgang.</summary>
public class NachrichtenDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateTimeOffset Jetzt = new(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static NachrichtenDienst Dienst(PostgresDatenbank db, Guid? person, DateTimeOffset? jetzt = null)
    {
        var (ausfuehrung, zeit) = (new FesteAusfuehrung(person), new FesteZeit(jetzt ?? Jetzt));
        return new(db, ausfuehrung, zeit, new(db, ausfuehrung, zeit, new Application.Turniere.Turnierereignisse(), Testdatenbank.Feldschutz), new Postausgang(db, ausfuehrung, zeit));
    }

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) =>
        db.Q<Einheitsangaben>().Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    [Fact]
    public async Task Nachricht_erreicht_Eltern_und_zeigt_der_Leitung_den_Lesestand()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna, kerstin) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "anna.brinkmann"), await PersonAsync(db, "kerstin.overbeck"));
        var id = await Dienst(db, jonas).SendenAsync(await EinheitAsync(db, "Fußball E-Jugend"), Empfaengerkreis.Alle, " Training fällt aus ", "Morgen\r\nkein Training.", A);

        await using var db2 = t.Neu();
        (await Dienst(db2, kerstin).ListeAsync(A)).Single(z => z.Id == id).Ungelesen.ShouldBeTrue();
        var ansicht = await Dienst(db2, kerstin).AnsichtAsync(id, A);
        (ansicht.Betreff, ansicht.Text, ansicht.DarfBestaetigen, ansicht.Lesestand).ShouldBe(("Training fällt aus", "Morgen\nkein Training.", true, null));
        ansicht.GelesenAm.ShouldBeNull("Ansehen allein ist keine Bestätigung");

        await Dienst(db2, kerstin, Jetzt.AddHours(2)).BestaetigenAsync(id, A);
        await Dienst(db2, kerstin, Jetzt.AddHours(3)).BestaetigenAsync(id, A);   // zweites Mal ohne Wirkung
        (await Dienst(db2, kerstin).AnsichtAsync(id, A)).GelesenAm.ShouldBe(Jetzt.AddHours(2));
        (await Dienst(db2, kerstin).ListeAsync(A)).Single(z => z.Id == id).Ungelesen.ShouldBeFalse();

        var stand = (await Dienst(db2, jonas).AnsichtAsync(id, A)).Lesestand.ShouldNotBeNull();
        stand.Single(z => z.Mitglied == "Noah Overbeck").Gelesen.ShouldBeTrue();
        stand.Single(z => z.Mitglied == "Mats Brinkmann").Leser.Select(l => l.Name).ShouldBe(["Anna Brinkmann", "Jonas Brinkmann"]);
        stand.Single(z => z.Mitglied == "Mia Hölscher").Leser.ShouldBeEmpty("ohne erfasste Eltern bekommt ein Kind nichts");
        (await db2.Q<Nachrichtenempfaenger>().CountAsync(e => e.GruppennachrichtId == id && e.PersonId == anna, A)).ShouldBe(1);

        // Postausgang: nie an die Absenderin oder den Absender selbst, alles am Vorgang der Nachricht
        var vorgang = await db2.Q<Gruppennachricht>().Where(n => n.Id == id).Select(n => n.VorgangId).SingleAsync(A);
        var post = await db2.Q<Postausgangseintrag>().Where(e => e.VorgangId == vorgang && e.Weg == Zustellweg.Mail).ToListAsync(A);
        post.ShouldNotContain(e => e.EmpfaengerPersonId == jonas);
        post.Select(e => e.EmpfaengerPersonId).ShouldBeUnique();
    }

    [Fact]
    public async Task Fremde_lesen_schreiben_und_bestaetigen_nicht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, lena, derya) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "lena.kemper"), await PersonAsync(db, "derya.yilmaz"));
        var eJugend = await EinheitAsync(db, "Fußball E-Jugend");
        var id = await Dienst(db, jonas).SendenAsync(eJugend, Empfaengerkreis.Eltern, "Elternabend", "Freitag im Vereinsheim.", A);

        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, derya).AnsichtAsync(id, A))).Grundcode.ShouldBe("NACHRICHT_UNBEKANNT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, derya).BestaetigenAsync(id, A))).Grundcode.ShouldBe("NACHRICHT_UNBEKANNT");
        (await Dienst(db, derya).ListeAsync(A)).ShouldNotContain(z => z.Id == id);
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).SendenAsync(eJugend, Empfaengerkreis.Alle, "a", "b", A))).Grundcode.ShouldBe("KEINE_GRUPPENLEITUNG");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, null).ListeAsync(A))).Grundcode.ShouldBe("NICHT_ANGEMELDET");
        // Der ganze Verein ist keine Gruppe (Rundschreiben kommen mit UC-406)
        var verein = await EinheitAsync(db, "SC26 Greven");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, jonas).SendenAsync(verein, Empfaengerkreis.Alle, "a", "b", A))).Grundcode.ShouldBe("KEINE_GRUPPENLEITUNG");
    }

    [Fact]
    public async Task Rechtliche_Betreuung_liest_mit_und_eine_Kontaktsperre_schliesst_aus()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (petra, derya) = (await PersonAsync(db, "petra.lohmann"), await PersonAsync(db, "derya.yilmaz"));
        var team = await EinheitAsync(db, "Inklusionsteam Fußball");
        await using var tx = await db.Database.BeginTransactionAsync(A);   // Sperre nur für diesen Test
        var emir = await db.Q<Sorgebeziehung>().Where(s => s.PersonId == derya).Select(s => s.KindId).SingleAsync(A);
        var v = Vorgang.Neu("Testsperre", Jetzt, Kanal.Startdaten);
        db.AddRange(v, new Sperre { KindId = emir, GesperrtePersonId = derya, Art = Sperrart.Kontaktsperre, GueltigVon = Testdatenbank.Turniertag, ErfasstDurchId = v.Id });
        await db.SaveChangesAsync(A);

        var id = await Dienst(db, petra).SendenAsync(team, Empfaengerkreis.Alle, "Sommerfest", "Wer bringt Salat mit?", A);
        var stand = (await Dienst(db, petra).AnsichtAsync(id, A)).Lesestand.ShouldNotBeNull();
        stand.Single(z => z.Mitglied == "Karl Westhues").Leser.Select(l => l.Name).ShouldBe(["Karl Westhues", "Marion Westhues"]);
        stand.Single(z => z.Mitglied == "Emir Yilmaz").Leser.ShouldBeEmpty();
        await tx.RollbackAsync(A);
    }

    [Fact]
    public async Task Abholverbot_schliesst_nicht_von_Nachrichten_aus()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (petra, derya) = (await PersonAsync(db, "petra.lohmann"), await PersonAsync(db, "derya.yilmaz"));
        var team = await EinheitAsync(db, "Inklusionsteam Fußball");
        await using var tx = await db.Database.BeginTransactionAsync(A);
        var emir = await db.Q<Sorgebeziehung>().Where(s => s.PersonId == derya).Select(s => s.KindId).SingleAsync(A);
        var v = Vorgang.Neu("Testsperre", Jetzt, Kanal.Startdaten);
        db.AddRange(v, new Sperre { KindId = emir, GesperrtePersonId = derya, Art = Sperrart.Abholverbot, GueltigVon = Testdatenbank.Turniertag, ErfasstDurchId = v.Id });
        await db.SaveChangesAsync(A);

        var id = await Dienst(db, petra).SendenAsync(team, Empfaengerkreis.Eltern, "Sommerfest", "Wer bringt Salat mit?", A);
        (await Dienst(db, derya).AnsichtAsync(id, A)).DarfBestaetigen.ShouldBeTrue();
        await tx.RollbackAsync(A);
    }

    [Fact]
    public async Task Nach_der_Frist_verschwindet_die_Nachricht_mit_allen_Kopien()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "kerstin.overbeck"));
        var eJugend = await EinheitAsync(db, "Fußball E-Jugend");
        await using var tx = await db.Database.BeginTransactionAsync(A);   // sonst verschickt ein anderer Test die Kopie, während sie gelöscht wird
        var vorher = Jetzt.AddDays(-366);
        var alt = await Dienst(db, jonas, vorher).SendenAsync(eJugend, Empfaengerkreis.Alle, "Altes Fristtest", "Alter Text", A);
        await Dienst(db, kerstin, vorher).BestaetigenAsync(alt, A);
        var neu = await Dienst(db, jonas, Jetzt.AddDays(-364)).SendenAsync(eJugend, Empfaengerkreis.Alle, "Neues Fristtest", "Neuer Text", A);
        var versand = await db.Q<Gruppennachricht>().Where(n => n.Id == alt).Select(n => n.VorgangId).SingleAsync(A);
        var gelesen = await db.Q<Lesebestaetigung>().Where(l => l.GruppennachrichtId == alt).Select(l => l.VorgangId).SingleAsync(A);
        // Eine verschickte Kopie mit Versuch, unabhängig davon, wer in den Demodaten eine Mailadresse hat
        var kopie = new Postausgangseintrag { VorgangId = versand, EmpfaengerPersonId = kerstin, Adresse = "a@verein.example.org", Betreff = "Altes Fristtest", Text = "Alter Text" };
        db.AddRange(kopie, new Zustellversuch { PostausgangseintragId = kopie.Id, Zeitpunkt = vorher, Erfolgreich = true, Kanal = "Mock" });
        await db.SaveChangesAsync(A);

        db.ChangeTracker.Clear();
        (await Dienst(db, null).AbgelaufeneLoeschenAsync(A)).ShouldBe(1);
        (await db.Q<Gruppennachricht>().Where(n => n.Id == alt || n.Id == neu).Select(n => n.Id).ToListAsync(A)).ShouldBe([neu]);
        (await db.Q<Postausgangseintrag>().AnyAsync(e => e.VorgangId == versand, A)).ShouldBeFalse("sonst bliebe der Text im Postausgang stehen");
        (await db.Q<Vorgang>().Where(v => v.Id == versand || v.Id == gelesen).Select(v => v.Id).ToListAsync(A)).ShouldBe([versand]);
        var protokoll = await db.Q<Vorgang>().SingleAsync(v => v.Art == "Nachrichten gelöscht", A);
        (protokoll.Kanal, protokoll.Regel, protokoll.Grund).ShouldBe((Kanal.Automatik, "Löschfrist 365 Tage nach dem Versand", "1 Nachrichten, 1 Lesebestätigungen"));
        (await Dienst(db, null).AbgelaufeneLoeschenAsync(A)).ShouldBe(0);
        await tx.RollbackAsync(A);
    }
}
