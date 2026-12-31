using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Auswaerts;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Fremdergebnisse;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Vorabanfrage und fester Termin (UC-715, FA-725, FA-726), Einladungen zu Spielen und Kaderprüfung (UC-716, FA-727, FA-728).</summary>
public partial class AntwortTests
{
    private static readonly DateOnly Spieltag = Heute.AddDays(25);
    private static readonly DateOnly Entscheidung = Heute.AddDays(12);

    /// <summary>Vorabanfrage eines erfundenen Vereins an die E-Jugend; die Mannschaft ist gefragt.</summary>
    private async Task<(Guid Id, Guid Gruppe, Guid Veranstaltung, string Ziel)> AnfrageAsync(PostgresDatenbank db, Dienste jonas, string name)
    {
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var (id, _) = await t.Auswaerts(db, jonas.Ich).AnlegenAsync(new AuswaertsEntwurf(gruppe, name, "FC Wiesenau", "Wiesenau", Spieltag, new(10, 0), "Vereinsheim, 9 Uhr", null, "Mail an jugend@verein.example.org", false, Entscheidung), A);
        await jonas.Zusagen.EinladenAsync(gruppe, [$"a{id:N}"], null, Entscheidung.AddDays(-2), false, A);
        return (id, gruppe, await db.Q<Auswaertsteilnahme>().Where(a => a.Id == id).Select(a => a.VeranstaltungId).SingleAsync(A), $"a{id:N}");
    }

    private static Task<List<Postausgangseintrag>> MailsAsync(PostgresDatenbank db, Guid an, string anlass, string name) =>
        db.Q<Postausgangseintrag>().AsNoTracking().Where(e => e.EmpfaengerPersonId == an && e.Anlass == anlass && e.Betreff.Contains(name)).ToListAsync(A);

    [Fact]
    public async Task Vorabanfrage_fragt_wer_koennte_und_die_Zusage_uebernimmt_die_Antworten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin, anna, gast) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"), await AlsAsync(db, "anna.brinkmann"), await AlsAsync(db, null));
        var (id, gruppe, veranstaltung, ziel) = await AnfrageAsync(db, jonas, "Vorab-Cup");
        var (noah, mats) = (await KindAsync(db, "Noah"), await KindAsync(db, "Mats"));

        // Die Mail sagt deutlich, dass noch nichts fest ist, und fragt nicht nach einer Zusage
        var mail = (await MailsAsync(db, kerstin.Ich, "Termineinladung", "Vorab-Cup")).Single();
        mail.Betreff.ShouldStartWith("Vorabanfrage: Vorab-Cup");
        mail.Text.ShouldContain($"Noch nicht zugesagt: Wir entscheiden bis zum {Entscheidung:dd.MM.yyyy}, ob wir teilnehmen.");
        mail.Text.ShouldContain("Ich könnte");
        mail.Text.ShouldNotContain("Zusagen und in den Kalender");
        var code = (await CodesAsync(db, jonas.Post, kerstin.Ich)).Distinct().Single(c => true);
        var seite = (await gast.Antwort.SeiteAsync(code, A)).Termin;
        seite.Ziel.Vorab.ShouldBeTrue();
        await gast.Antwort.AntwortenAsync(code, seite.EinladungId, Antwort.Zusage, true, A);
        (await GrundcodeAsync(() => gast.Antwort.KalenderAsync(code, seite.EinladungId, A))).ShouldBe("NOCH_NICHT_FEST");
        await anna.Antwort.AngemeldetAsync(id, mats, Antwort.Absage, abbruch: A);

        // Nur die Leitung sieht den Stand und entscheidet
        (await kerstin.Zusagen.VorabansichtAsync(veranstaltung, A)).ShouldBeNull();
        (await GrundcodeAsync(() => kerstin.Zusagen.VeranstalterZusagenAsync(veranstaltung, Spieltag, abbruch: A))).ShouldNotBeNull();
        var stand = (await jonas.Zusagen.VorabansichtAsync(veranstaltung, A)).ShouldNotBeNull();
        (stand.Angefragt, stand.Zugesagt, stand.Abgesagt).ShouldBe((true, 1, 1));
        stand.Kader.Single().Lage.Vollstaendig.ShouldBeFalse();

        // Am Tag der Entscheidung steht es bei „Zu tun“, vorher nicht
        (await ZusagenDienst.ZuTunAsync(db, jonas.Ich, Entscheidung.AddDays(-1), A)).ShouldNotContain(z => z.Text.Contains("Vorab-Cup"));
        (await ZusagenDienst.ZuTunAsync(db, jonas.Ich, Entscheidung, A)).Single(z => z.Text.Contains("Vorab-Cup")).Text.ShouldStartWith("Dem Veranstalter antworten: ");

        // Zusagen geht auch mit unvollständigem Kader: „Ich könnte“ zählt, wer abgesagt hat, bleibt in Ruhe, Offene bekommen die Einladung
        var spaeter = await AlsAsync(db, "jonas.brinkmann", Um(Heute, 11));
        await spaeter.Zusagen.VeranstalterZusagenAsync(veranstaltung, Spieltag.AddDays(-3), abbruch: A);
        var fest = (await MailsAsync(db, kerstin.Ich, "Termin steht fest", "Vorab-Cup")).Single();
        fest.Text.ShouldContain("Fester Termin: Wir haben dem Veranstalter zugesagt.");
        (await MailsAsync(db, anna.Ich, "Termin steht fest", "Vorab-Cup")).ShouldBeEmpty();
        (await MailsAsync(db, anna.Ich, "Termineinladung", "Vorab-Cup")).Count.ShouldBe(1);
        var personen = (await jonas.Zusagen.TerminAsync(gruppe, ziel, A)).Personen;
        (personen.Single(p => p.PersonId == noah) is { Antwort: Antwort.Zusage, AusVorabanfrage: true }).ShouldBeTrue();
        personen.Single(p => p.PersonId == mats).Antwort.ShouldBe(Antwort.Absage);

        // Der alte Link gilt weiter, jetzt mit Kalenderdatei; zurück zur Vorabanfrage geht es nicht
        (await gast.Antwort.KalenderAsync(code, seite.EinladungId, A)).ShouldContain("STATUS:CONFIRMED");
        (await GrundcodeAsync(() => jonas.Zusagen.AnfragenAsync(veranstaltung, Entscheidung, A))).ShouldBe("SCHON_FEST");
        (await GrundcodeAsync(() => spaeter.Zusagen.VeranstalterZusagenAsync(veranstaltung, Spieltag, abbruch: A))).ShouldBe("KEINE_ANFRAGE");
    }

    [Fact]
    public async Task Alter_Link_nach_der_Zusage_macht_aus_ich_koennte_keine_Zusage()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin, gast) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"), await AlsAsync(db, null, Um(Heute, 12)));
        var (id, gruppe, veranstaltung, ziel) = await AnfrageAsync(db, jonas, "Spaet-Cup");
        var noah = await KindAsync(db, "Noah");
        var code = (await CodesAsync(db, jonas.Post, kerstin.Ich)).Distinct().Single();
        var alt = (await gast.Antwort.SeiteAsync(code, A)).Termin.EinladungId;
        await (await AlsAsync(db, "jonas.brinkmann", Um(Heute, 11))).Zusagen.VeranstalterZusagenAsync(veranstaltung, Spieltag.AddDays(-3), abbruch: A);

        // Direkt aus der alten Mail mit „Ich könnte“: nicht eintragen, sondern neu fragen
        (await gast.Antwort.AntwortenAsync(code, alt, Antwort.Zusage, true, A)).ShouldBeNull();
        (await jonas.Zusagen.TerminAsync(gruppe, ziel, A)).Personen.Single(p => p.PersonId == noah).Antwort.ShouldBeNull();
        // Auf der Seite selbst steht der neue Stand, dort gilt der Klick
        (await gast.Antwort.AntwortenAsync(code, alt, Antwort.Zusage, false, A)).ShouldBe(Antwort.Zusage);
        id.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task Neuer_Tag_bei_der_Zusage_fragt_alle_neu()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        var (id, gruppe, veranstaltung, ziel) = await AnfrageAsync(db, jonas, "Verlegt-Cup");
        var noah = await KindAsync(db, "Noah");
        await kerstin.Antwort.AngemeldetAsync(id, noah, Antwort.Zusage, abbruch: A);
        var spaeter = await AlsAsync(db, "jonas.brinkmann", Um(Heute, 11));
        (await spaeter.Zusagen.VeranstalterZusagenAsync(veranstaltung, Spieltag, datum: Spieltag.AddDays(1), abbruch: A)).Meldung.ShouldContain("alle neu gefragt");
        var a = await jonas.Zusagen.TerminAsync(gruppe, ziel, A);
        (a.Ziel.Datum, a.Personen.Single(p => p.PersonId == noah).Antwort).ShouldBe((Spieltag.AddDays(1), null));
        (await MailsAsync(db, kerstin.Ich, "Termin steht fest", "Verlegt-Cup")).ShouldBeEmpty();
        (await MailsAsync(db, kerstin.Ich, "Termineinladung", "Verlegt-Cup")).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Nicht_teilnehmen_sagt_allen_Bescheid_ausser_denen_die_nicht_konnten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin, anna, gast) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"), await AlsAsync(db, "anna.brinkmann"), await AlsAsync(db, null));
        var (id, _, veranstaltung, _) = await AnfrageAsync(db, jonas, "Ohne-uns-Cup");
        var code = (await CodesAsync(db, jonas.Post, kerstin.Ich)).Distinct().Single();
        await anna.Antwort.AngemeldetAsync(id, await KindAsync(db, "Mats"), Antwort.Absage, abbruch: A);
        await jonas.Zusagen.NichtTeilnehmenAsync(veranstaltung, "Zu wenige haben Zeit.", A);

        (await MailsAsync(db, kerstin.Ich, "Keine Teilnahme", "Ohne-uns-Cup")).Single().Text.ShouldContain("Zu wenige haben Zeit.");
        (await MailsAsync(db, anna.Ich, "Keine Teilnahme", "Ohne-uns-Cup")).ShouldBeEmpty();
        var seite = (await gast.Antwort.SeiteAsync(code, A)).Termin;
        (seite.Ziel.Abgelehnt, seite.Antworten.Grundcode).ShouldBe((true, "FAELLT_AUS"));
        (await GrundcodeAsync(() => jonas.Zusagen.VeranstalterZusagenAsync(veranstaltung, Spieltag, abbruch: A))).ShouldNotBeNull();
        (await ZusagenDienst.ZuTunAsync(db, jonas.Ich, Entscheidung, A)).ShouldNotContain(z => z.Text.Contains("Ohne-uns-Cup"));
    }

    [Fact]
    public async Task Ligaspiel_und_eigenes_Turnier_laden_ein_und_pruefen_den_Kader()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var (jonas, kerstin, anna) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"), await AlsAsync(db, "anna.brinkmann"));
        var (noah, mats) = (await KindAsync(db, "Noah"), await KindAsync(db, "Mats"));
        var spiel = await db.Q<Fremdspiel>().Where(s => s.Tag == Heute.AddDays(5) && s.Heim == "SC26 Greven").Select(s => s.Id).SingleAsync(A);
        var ziel = $"l{spiel:N}";

        // Vorführdaten: mindestens vier, im Tor steht Lukas, Noah kann einspringen
        var kader = (await jonas.Zusagen.TerminAsync(gruppe, ziel, A)).Kader.ShouldNotBeNull();
        (kader.Zugesagt, kader.Mindestzahl, kader.Vollstaendig).ShouldBe((0, 4, false));
        await kerstin.Antwort.AngemeldetAsync(spiel, noah, Antwort.Zusage, abbruch: A);
        await anna.Antwort.AngemeldetAsync(spiel, mats, Antwort.Zusage, abbruch: A);
        (await jonas.Zusagen.TerminAsync(gruppe, ziel, A)).Kader!.Zugesagt.ShouldBe(2);

        // Eigene Zahl nur für dieses Spiel, danach wieder die der Mannschaft
        (await GrundcodeAsync(() => jonas.Zusagen.KaderzahlFuerAsync(gruppe, ziel, 3, 2, A))).ShouldBe("EINGABE_UNGUELTIG");
        await jonas.Zusagen.KaderzahlFuerAsync(gruppe, ziel, 2, null, A);
        var a = await jonas.Zusagen.TerminAsync(gruppe, ziel, A);
        (a.EigeneKaderzahl, a.Kader!.Mindestzahl).ShouldBe((true, 2));
        a.Kader.Fehlende.ShouldBe(["Tor"]);   // genug Kinder, aber niemand fest fürs Tor
        await jonas.Zusagen.KaderzahlFuerAsync(gruppe, ziel, null, null, A);
        (await jonas.Zusagen.TerminAsync(gruppe, ziel, A)).Kader!.Mindestzahl.ShouldBe(4);
        await jonas.Zusagen.KaderzahlSetzenAsync(gruppe, 5, 8, A);
        (await jonas.Zusagen.AnsichtAsync(gruppe, A)).Termine.Single(z => z.Ziel.Schluesseltext == ziel).Kader!.Mindestzahl.ShouldBe(5);

        // Eigenes Turnier: dieselbe Einladung; eine Vorabanfrage gibt es nur gegenüber einem Veranstalter
        var mannschaft = await (from m in db.Q<Turniermannschaft>() join x in db.Q<Turnier>() on m.TurnierId equals x.Id join v in db.Q<Veranstaltung>() on x.VeranstaltungId equals v.Id
                                where v.Name == "Frühjahrscup E-Jugend" && m.EinheitId == gruppe select m.Id).SingleAsync(A);
        await jonas.Zusagen.EinladenAsync(gruppe, [$"t{mannschaft:N}"], null, Heute.AddDays(50), false, A);
        await kerstin.Antwort.AngemeldetAsync(mannschaft, noah, Antwort.Absage, abbruch: A);
        (await jonas.Zusagen.TerminAsync(gruppe, $"t{mannschaft:N}", A)).Personen.Single(p => p.PersonId == noah).Antwort.ShouldBe(Antwort.Absage);
        (await GrundcodeAsync(() => kerstin.Antwort.AngemeldetAsync(spiel, mats, Antwort.Absage, abbruch: A))).ShouldBe("NICHT_EINGELADEN");
    }

    [Fact]
    public async Task Verlegtes_Ligaspiel_oeffnet_die_Antworten_und_sagt_nur_der_Leitung_Bescheid()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        var noah = await KindAsync(db, "Noah");
        var spiel = await db.Q<Fremdspiel>().AsNoTracking().SingleAsync(s => s.Tag >= Heute && s.Heim == "SC26 Greven" && s.BeendetDurchId == null, A);
        await kerstin.Antwort.AngemeldetAsync(spiel.Id, noah, Antwort.Zusage, abbruch: A);
        var zeit = new LaufendeZeit(Um(Heute, 11));
        var ergebnisse = new Application.Fremdergebnisse.FremdergebnisDienst(db, new FesteAusfuehrung(jonas.Ich), zeit, t.Turniere(db, jonas.Ich), t.Auswaerts(db, jonas.Ich), [], new(db, new FesteAusfuehrung(jonas.Ich), zeit, Testdatenbank.Feldschutz));
        Task EinfuegenAsync(string wann) => ergebnisse.EinfuegenAsync(spiel.FremdwettbewerbId, Application.Fremdergebnisse.Einfuegeart.Spiele, $"{wann} SC26 Greven - SG Brückenhain", abbruch: A);
        Task<Antwort?> AntwortAsync() => db.Q<Rueckmeldung>().Where(r => r.FremdspielId == spiel.Id && r.PersonId == noah).OrderByDescending(r => r.Vorgang.Zeitpunkt).Select(r => r.Antwort).FirstAsync(A);

        await EinfuegenAsync($"{spiel.Tag:dd.MM.yyyy} {spiel.Beginn:HH:mm}");   // unverändert
        (await AntwortAsync()).ShouldBe(Antwort.Zusage);
        await EinfuegenAsync($"{spiel.Tag:dd.MM.yyyy} 15:00");
        (await AntwortAsync()).ShouldBeNull();
        var nachrichten = await db.Q<Postausgangseintrag>().Where(e => e.Betreff.Contains("Spiel verlegt") && e.Weg == Zustellweg.Mail).Select(e => e.EmpfaengerPersonId).ToListAsync(A);
        nachrichten.ShouldAllBe(p => p == jonas.Ich);
        nachrichten.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Eigene_Veranstaltung_mit_Auffuehrung_laesst_sich_erst_als_Vorabanfrage_fuehren()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(jonas.Ich), new LaufendeZeit(Um(Heute)));
        var fest = new Veranstaltung { EinheitId = gruppe, Name = "Auftritt Stadtfest", Ort = "Marktplatz", ErsterTag = Spieltag };
        fest.AngelegtVon(vorgang);
        db.Add(fest);
        await db.SaveChangesAsync(A);
        (await jonas.Zusagen.VorabansichtAsync(fest.Id, A))!.Vorabanfrage.Grundcode.ShouldBe("NICHTS_ZU_FRAGEN");
        var punkt = new Programmpunkt { VeranstaltungId = fest.Id, Titel = "Auftritt", Art = Programmart.Vorstellung };
        punkt.AngelegtVon(db.NeuerVorgang("Test", new FesteAusfuehrung(jonas.Ich), new LaufendeZeit(Um(Heute))));
        db.Add(punkt);
        await db.SaveChangesAsync(A);

        (await GrundcodeAsync(() => jonas.Zusagen.AnfragenAsync(fest.Id, Spieltag.AddDays(1), A))).ShouldBe("ENTSCHEIDUNGSFRIST");
        await jonas.Zusagen.AnfragenAsync(fest.Id, Entscheidung, A);
        (await jonas.Zusagen.TerminAsync(gruppe, $"p{punkt.Id:N}", A)).Ziel.Vorab.ShouldBeTrue();
        (await GrundcodeAsync(() => jonas.V.AbsagenAsync(fest.Id, "x", A))).ShouldBe("VORABANFRAGE");
        await (await AlsAsync(db, "jonas.brinkmann", Um(Heute, 10))).Zusagen.VeranstalterZusagenAsync(fest.Id, Spieltag, abbruch: A);
        (await jonas.Zusagen.TerminAsync(gruppe, $"p{punkt.Id:N}", A)).Ziel.Lage!.Stand.ShouldBe(Terminzusage.Zugesagt);
    }
}
