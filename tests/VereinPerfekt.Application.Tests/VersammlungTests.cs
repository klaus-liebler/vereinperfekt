using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Versammlungen (Modul 12): Frist, Einladung, Tagesordnung und Anträge.</summary>
public class VersammlungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<VersammlungsDienst> DienstAsync(PostgresDatenbank db, string kennung, DateOnly tag, int stunde = 10)
    {
        var (wer, zeit) = (new FesteAusfuehrung(await PersonAsync(db, kennung)), new FesteZeit(new DateTimeOffset(tag.ToDateTime(new(stunde, 0)), TimeSpan.Zero)));
        return new(db, wer, zeit, new Postausgang(db, wer, zeit), new PdfErzeuger());
    }

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    [Fact]
    public async Task Einladen_mit_Frist_Nachtrag_und_Antrag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await DienstAsync(db, "ute.hoffmann", Heute);
        var anna = await DienstAsync(db, "anna.brinkmann", Heute);
        var verein = await EinheitAsync(db, "SC26 Greven");
        var entwurf = new Versammlungsentwurf(verein, "Hauptversammlung Test", Heute.AddDays(15), new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null);

        (await GrundcodeAsync(() => anna.AnlegenAsync(entwurf, A))).ShouldBe("NICHT_EINBERUFEN");
        (await GrundcodeAsync(() => ute.AnlegenAsync(entwurf with { Form = Versammlungsform.Virtuell }, A))).ShouldBe("VIRTUELL_NICHT_ERLAUBT");
        (await GrundcodeAsync(() => ute.AnlegenAsync(entwurf with { Datum = Heute.AddDays(-1) }, A))).ShouldBe("ANGABEN_UNVOLLSTAENDIG");
        var (id, _) = await ute.AnlegenAsync(entwurf, A);
        var a = await ute.AnsichtAsync(id, A);
        a.Punkte.Select(p => p.Nummer).ShouldBe(Enumerable.Range(1, a.Punkte.Count));
        a.Punkte[^1].Art.ShouldBe(Punktart.Verschiedenes);
        a.LetzterEinladungstag.ShouldBe(Heute);   // 14 volle Tage zwischen Einladung und Versammlung
        a.Ladungsfrist.Fundstelle.ShouldBe("§ 9 Abs. 2");
        (await GrundcodeAsync(() => anna.AnsichtAsync(id, A))).ShouldBe("KEINE_VERSAMMLUNG");

        // Neue Punkte landen vor „Verschiedenes“
        await ute.PunktAnlegenAsync(id, Punktart.Antrag, "Neue Halle", "Erläuterung", A);
        a = await ute.AnsichtAsync(id, A);
        a.Punkte[^2].Titel.ShouldBe("Neue Halle");
        await ute.PunktVerschiebenAsync(a.Punkte[^2].Id, -1, A);
        (await ute.AnsichtAsync(id, A)).Punkte[^3].Titel.ShouldBe("Neue Halle");
        await ute.RahmenpunktAnlegenAsync(id, new(21, 0), "Ehrungen", A);

        // Wer keine Mail hat, bekommt einen Brief, sonst bleibt nur der Hinweis
        var mats = await db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == "Mats").Select(n => n.PersonId).FirstAsync(A);
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var mail = await db.Q<Kontaktweg>().Where(k => k.PersonId == jonas && k.Art == Kontaktart.Mail && k.ErsetztDurchId == null).ToListAsync(A);
        db.Anwenden(Zeitachse.Setzen(mail, null, Heute, null, db.NeuerVorgang("Test", new FesteAusfuehrung(null), new FesteZeit(new(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero))), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(A);
        await ute.EinladenAsync(id, null, A);
        var empfaenger = await db.Q<Einladungsempfaenger>().Where(e => db.Q<Versammlungseinladung>().Any(x => x.Id == e.VersammlungseinladungId && x.VersammlungId == id)).ToListAsync(A);
        empfaenger.Where(e => e.PersonId == jonas).Select(e => e.Weg).Distinct().ShouldBe([Einladungsweg.Brief]);
        empfaenger.Where(e => e.FuerPersonId == mats).Select(e => e.PersonId).ShouldBe([jonas, await PersonAsync(db, "anna.brinkmann")], ignoreOrder: true);   // Kind: nur die Eltern
        (await db.Q<Postausgangseintrag>().Where(p => p.Betreff == "Einladung: Hauptversammlung Test am 07.06.2026" && p.Text.Contains("Ehrungen") && p.Text.Contains("Neue Halle")).CountAsync(A))
            .ShouldBe(empfaenger.Where(e => e.Weg == Einladungsweg.Mail).Select(e => e.PersonId).Distinct().Count());
        (await ute.BriefeAsync(id, A)).Inhalt.Length.ShouldBeGreaterThan(1000);
        a = await ute.AnsichtAsync(id, A);
        (a.Geaendert, a.Einladungen.Single().Rechtzeitig, a.Punkte.Any(p => p.ZuSpaet)).ShouldBe((false, true, false));
        (await GrundcodeAsync(() => ute.PunktAendernAsync(a.Punkte[0].Id, Punktart.Formalie, "Anders", null, A))).ShouldBe("SCHON_EINGELADEN");

        // Antrag eines Mitglieds am nächsten Tag, aufgenommen: Nachtrag nötig, nach der Frist nur mit Grund, der Punkt bleibt als verspätet gekennzeichnet
        anna = await DienstAsync(db, "anna.brinkmann", Heute.AddDays(1));
        ute = await DienstAsync(db, "ute.hoffmann", Heute.AddDays(1), 12);
        (await anna.AnsichtAsync(id, A)).Einladungen.ShouldBeEmpty();   // Versandliste sieht nur, wer vorbereitet
        await anna.AntragStellenAsync(id, "Trikots", "Der Verein kauft neue Trikots.", A);
        await anna.AntragStellenAsync(id, "Fahnen", "Neue Fahnen.", A);
        var antraege = (await ute.AnsichtAsync(id, A)).Antraege;
        antraege.Select(x => x.Von).Distinct().ShouldBe(["Anna Brinkmann"]);
        await ute.AntragAufnehmenAsync(antraege.Single(x => x.Titel == "Trikots").Id, A);
        (await GrundcodeAsync(() => ute.AntragAufnehmenAsync(antraege.Single(x => x.Titel == "Trikots").Id, A))).ShouldBe("SCHON_AUFGENOMMEN");
        (await GrundcodeAsync(() => ute.AntragBeendenAsync(antraege.Single(x => x.Titel == "Fahnen").Id, " ", A))).ShouldBe("TEXT_FEHLT");
        await ute.AntragBeendenAsync(antraege.Single(x => x.Titel == "Fahnen").Id, "Schon beschlossen", A);
        (await ute.AnsichtAsync(id, A)).Geaendert.ShouldBeTrue();
        (await GrundcodeAsync(() => ute.BriefeAsync(id, A))).ShouldBe("EINLADUNG_VERALTET");
        ute = await DienstAsync(db, "ute.hoffmann", Heute.AddDays(1), 13);
        (await GrundcodeAsync(() => ute.EinladenAsync(id, null, A))).ShouldBe("LADUNGSFRIST");
        await ute.EinladenAsync(id, "Antrag kam nach der Einladung", A);
        a = await ute.AnsichtAsync(id, A);
        (a.Geaendert, a.Einladungen[1].Rechtzeitig).ShouldBe((false, false));
        a.Punkte.Where(p => p.ZuSpaet).Select(p => p.Titel).ShouldBe(["Trikots"]);
        (await anna.AnsichtAsync(id, A)).Antraege.Single(x => x.Titel == "Fahnen").NichtAufgenommen.ShouldBe("Schon beschlossen");

        // Nach der Antragsfrist und Absage
        (await GrundcodeAsync(async () => await (await DienstAsync(db, "anna.brinkmann", Heute.AddDays(9))).AntragStellenAsync(id, "Spät", "x", A))).ShouldBe("ANTRAGSFRIST");
        await ute.AbsagenAsync(id, "Saal gesperrt", A);
        (await GrundcodeAsync(() => ute.EinladenAsync(id, null, A))).ShouldBe("ABGESAGT");
        db.Anwenden(Zeitachse.Setzen([], new Kontaktweg { PersonId = jonas, Art = Kontaktart.Mail, Wert = mail[0].Wert }, Heute, null,
            db.NeuerVorgang("Test", new FesteAusfuehrung(null), new FesteZeit(new(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero))), Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(A);
    }

    [Fact]
    public async Task Stimmrecht_nach_Alter_und_Mitgliedschaft_im_Gremium_nach_Funktion()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var verein = await EinheitAsync(db, "SC26 Greven");
        var alle = (await Versammlungsrechte.MitgliederAsync(db, verein, Heute, A)).ToDictionary(m => m.PersonId);
        async Task<bool> StimmrechtAsync(string kennung) => alle[await PersonAsync(db, kennung)].Stimmrecht;
        (await StimmrechtAsync("anna.brinkmann")).ShouldBeTrue();
        (await StimmrechtAsync("guenter.bussmann")).ShouldBeTrue();     // Ehrenmitglied
        (await StimmrechtAsync("derya.yilmaz")).ShouldBeFalse();        // fördernd
        alle.ContainsKey(await PersonAsync(db, "kerstin.overbeck")).ShouldBeFalse();
        var kinder = await db.Gueltig<Personenkern>(Heute).Where(k => k.Geburtsdatum > Heute.AddYears(-16)).Select(k => k.PersonId).ToListAsync(A);
        alle.Values.Where(m => kinder.Contains(m.PersonId)).ShouldAllBe(m => !m.Stimmrecht);

        // Der Vorstand hat eigene Regeln mit kürzerer Frist, ohne die zum Stimmrecht der Mitglieder; die Abteilung folgt dem Verein
        var vorstand = await EinheitAsync(db, "Vorstand");
        (await Versammlungsrechte.RegelnAsync(db, vorstand, Heute, A))[Satzungsregelart.Ladungsfrist].ShouldBe(new(7, null, false));
        (await Versammlungsrechte.RegelnAsync(db, await EinheitAsync(db, "Tischtennis"), Heute, A))[Satzungsregelart.Ladungsfrist].ShouldBe(new(14, "§ 9 Abs. 2", true));
        (await GrundcodeAsync(async () => await (await DienstAsync(db, "ute.hoffmann", Heute)).RegelAendernAsync(vorstand, Satzungsregelart.StimmrechtPassiv, 1, null, Heute, A))).ShouldBe("REGEL_UNGUELTIG");

        // Gremium: wer dort eine Funktion hat, ohne Kassenprüfung
        (await Versammlungsrechte.MitgliederAsync(db, await EinheitAsync(db, "Vorstand"), Heute, A)).Select(m => m.PersonId)
            .ShouldBe([await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "bernd.albers")], ignoreOrder: true);
    }
}
