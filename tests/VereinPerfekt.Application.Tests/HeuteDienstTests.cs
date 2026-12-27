using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Startseite „Heute“ und Kalender-Abo; jeder Test legt eine eigene Einladung an, damit andere Tests nicht stören.</summary>
public class HeuteDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private const string Server = "https://verein.example.org";

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private HeuteDienst Heute(PostgresDatenbank db, Guid? person)
    {
        var zeit = new FesteZeit(new DateTimeOffset(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var ausfuehrung = new FesteAusfuehrung(person);
        return new(db, ausfuehrung, zeit, t.Auswaerts(db, person), t.Dienst(db, person, Testdatenbank.Turniertag),
            new(db, ausfuehrung, zeit, new Application.Turniere.Turnierereignisse()), new(db, ausfuehrung, zeit, new(db, ausfuehrung, zeit, t.Turniere(db, person), new(db, ausfuehrung, zeit)), new(db, ausfuehrung, zeit)), new(db, ausfuehrung, zeit, new(db, ausfuehrung, zeit)), new(db, ausfuehrung, zeit));
    }

    private KalenderaboDienst Abo(PostgresDatenbank db, Guid? person) => new(db, new FesteAusfuehrung(person),
        new FesteZeit(new DateTimeOffset(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero)), Heute(db, person));

    private static Task<Guid> EinladungAsync(PostgresDatenbank db, string name) => Testdatenbank.EinladungAsync(db, name, A);

    [Fact]
    public async Task Eltern_sehen_nur_ihre_Kinder_die_Antwort_zaehlt_sofort_und_Fremde_sehen_den_Termin_nicht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var id = await EinladungAsync(db, "Heute-Cup");
        var kerstin = await PersonAsync(db, "kerstin.overbeck");

        var termin = (await Heute(db, kerstin).AnsichtAsync(A)).Termine.Single(x => x.Id == id);
        var noah = termin.Personen.ShouldHaveSingleItem();
        (noah.Vorname, noah.Ich, noah.DarfAntworten, termin.AntwortFehlt).ShouldBe(("Noah", false, true, true));

        await t.Antworten(db, kerstin).AngemeldetAsync(id, noah.PersonId, Antwort.Absage, abbruch: A);
        var danach = (await Heute(db, kerstin).AnsichtAsync(A)).Termine.Single(x => x.Id == id);
        (danach.AntwortFehlt, danach.Abgesagt).ShouldBe((false, true));

        (await Heute(db, await PersonAsync(db, "lena.kemper")).AnsichtAsync(A)).Termine.ShouldNotContain(x => x.Id == id);
        (await Should.ThrowAsync<FachlicherFehler>(() => Heute(db, null).AnsichtAsync(A))).Grundcode.ShouldBe("NICHT_ANGEMELDET");
    }

    [Fact]
    public async Task Eigenes_Turnier_steht_bei_der_Familie_und_Aufgaben_nur_bei_der_Verwaltung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var eltern = await Heute(db, await PersonAsync(db, "kerstin.overbeck")).AnsichtAsync(A);
        eltern.Termine.ShouldContain(x => x.Art == Terminart.EigenesTurnier && x.Datum == Testdatenbank.Turniertag);
        eltern.Aufgaben.ShouldAllBe(x => x.Link == "nachrichten");

        await using var zuruecknehmen = await db.Database.BeginTransactionAsync(A);
        var antrag = new Domain.Antraege.Mitgliedsantrag { Vorname = "Test", Nachname = "Heute" };
        antrag.Durch(Vorgang.Neu("Mitgliedsantrag eingegangen", DateTimeOffset.UnixEpoch, Kanal.OnlineAntrag));
        db.Add(antrag);
        await db.SaveChangesAsync(A);
        (await Heute(db, await PersonAsync(db, "jonas.brinkmann")).AnsichtAsync(A)).Aufgaben.ShouldContain(x => x.Link == "mitglieder/antraege");
    }

    [Fact]
    public async Task Kalender_Link_gilt_bis_zum_naechsten_Link_Widerruf_oder_gesperrten_Zugang_und_laesst_Absagen_weg()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var id = await EinladungAsync(db, "Kalender-Cup");
        var abgesagt = await EinladungAsync(db, "Absage-Cup");
        var kerstin = await PersonAsync(db, "kerstin.overbeck");
        var noah = (await t.Auswaerts(db, kerstin).AnsichtAsync(id, A)).Teilnehmer.Single().PersonId;
        await t.Antworten(db, kerstin).AngemeldetAsync(id, noah, Antwort.Zusage, "geheime Bemerkung", A);
        await t.Antworten(db, kerstin).AngemeldetAsync(abgesagt, noah, Antwort.Absage, abbruch: A);

        var dienst = Abo(db, kerstin);
        var (erster, _) = await dienst.ErzeugenAsync(A);
        (await db.Q<Zugangslink>().AnyAsync(x => x.CodeHash == erster, A)).ShouldBeFalse();   // nur der Hash steht in der Datenbank
        // Abruf ohne Anmeldung
        var text = (await Abo(db, null).DateiAsync(erster, Server, A)).ShouldNotBeNull().Replace("\r\n ", "", StringComparison.Ordinal);
        text.ShouldContain("SUMMARY:Kalender-Cup (Fußball E-Jugend)");
        text.ShouldContain($"Noah: kommt mit\\n{Server}/auswaerts/{id}");
        text.ShouldNotContain("Absage-Cup");
        text.ShouldNotContain("geheime Bemerkung");
        text.ShouldNotContain("Overbeck");

        var (zweiter, schritte) = await dienst.ErzeugenAsync(A);
        schritte.Meldung.ShouldContain("frühere Link gilt nicht mehr");
        (await dienst.DateiAsync(erster, Server, A)).ShouldBeNull();
        (await dienst.DateiAsync(zweiter, Server, A)).ShouldNotBeNull();

        await using (await db.Database.BeginTransactionAsync(A))   // Sperre nur für diese Prüfung
        {
            var vorgang = Vorgang.Neu("Test", DateTimeOffset.UnixEpoch, Kanal.Automatik);
            db.Add(vorgang);
            db.Add(Zeitachse.Erfassen(new Zugangssperre { ZugangId = await db.Q<Zugang>().Where(z => z.PersonId == kerstin).Select(z => z.Id).SingleAsync(A) },
                Testdatenbank.Turniertag, null, vorgang));
            await db.SaveChangesAsync(A);
            (await dienst.DateiAsync(zweiter, Server, A)).ShouldBeNull();
        }

        await dienst.WiderrufenAsync(A);
        (await dienst.DateiAsync(zweiter, Server, A)).ShouldBeNull();
        (await dienst.AktivSeitAsync(A)).ShouldBeNull();
        (await dienst.DateiAsync("unbekannt", Server, A)).ShouldBeNull();
    }
}
