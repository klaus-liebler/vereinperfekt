using Microsoft.EntityFrameworkCore;
using MimeKit;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;
using VereinPerfekt.Infrastructure.Zustellung;

namespace VereinPerfekt.Application.Tests;

/// <summary>Rundschreiben (UC-406, FA-227): Empfänger, Anrede, Platzhalter, Bilder, Archiv und wer es lesen darf.</summary>
public class RundschreibenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private RundschreibenDienst Dienst(PostgresDatenbank db, Guid wer, TimeProvider? zeit = null)
    {
        zeit ??= Zeit;
        var (ich, mitglieder) = (new FesteAusfuehrung(wer), t.Dienst(db, wer, Heute));
        return new(db, ich, zeit, mitglieder, new(db, ich, zeit, mitglieder), new(db, ich, zeit));
    }

    private static Rundschreibenangabe Angabe(string betreff, string text, Anredestil anrede = Anredestil.Neutral, string? gemeinsam = null, params (string Adresse, byte[] Inhalt)[] bilder) =>
        new(betreff, text, anrede, gemeinsam, bilder.ToDictionary(b => b.Adresse, b => b.Inhalt));

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string nachname, string vorname) =>
        db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == nachname && n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    private static Task<List<Postausgangseintrag>> MailsAsync(PostgresDatenbank db, string betreff) =>
        db.Q<Postausgangseintrag>().AsNoTracking().Where(e => e.Betreff == betreff && e.Weg == Zustellweg.Mail).ToListAsync(A);

    [Fact]
    public async Task Erreicht_bei_Kindern_die_Eltern_jede_Person_einmal_und_mit_eigener_Anrede()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ida, mats, anna) = (await PersonAsync(db, "Brinkmann", "Ida"), await PersonAsync(db, "Brinkmann", "Mats"), await PersonAsync(db, "Brinkmann", "Anna"));
        await Dienst(db, Jonas).SendenAsync(Empfaengerwahl.Genau([ida, mats]), Angabe("Hallenputz", "**Bitte** Besen mitbringen.", Anredestil.Foermlich), A);
        var post = await MailsAsync(db, "Hallenputz");
        post.ShouldNotContain(e => e.EmpfaengerPersonId == ida || e.EmpfaengerPersonId == mats);
        post.Select(e => e.EmpfaengerPersonId).ShouldBeUnique();
        post.Single(e => e.EmpfaengerPersonId == anna).Text.ShouldBe("Sehr geehrte Frau Brinkmann,\n\nBitte Besen mitbringen.\n\nJonas Brinkmann");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).SendenAsync(Empfaengerwahl.Genau([ida]), Angabe(" ", "Text"), A))).Grundcode.ShouldBe("NACHRICHT_UNVOLLSTAENDIG");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, Jonas).SendenAsync(Empfaengerwahl.Genau([]), Angabe("x", "Text"), A))).Grundcode.ShouldBe("AUSWAHL_FEHLT");
    }

    [Fact]
    public async Task Platzhalter_gelten_wie_am_Tag_des_Versands_und_bleiben_in_der_Vorlage()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (d, ida) = (Dienst(db, Jonas), await PersonAsync(db, "Brinkmann", "Ida"));
        (await Should.ThrowAsync<FachlicherFehler>(() => d.SendenAsync(Empfaengerwahl.Genau([ida]), Angabe("Hallo", "{Vornme}"), A))).Grundcode.ShouldBe("PLATZHALTER_UNBEKANNT");
        await d.SendenAsync(Empfaengerwahl.Genau([ida]), Angabe("Stand {Datum}", "Vom {Verein}.\n\n{Absender}", Anredestil.Gemeinsam, "Liebe Eltern, liebe Kinder"), A);
        var mail = (await MailsAsync(db, "Stand 19. Dezember 2026"))[0];
        mail.Text.ShouldStartWith("Liebe Eltern, liebe Kinder,\n\nVom ");
        mail.Text.ShouldNotContain("{");
        mail.Text.Split("Jonas Brinkmann").Length.ShouldBe(2);
        (await d.ArchivAsync(A)).ShouldContain(z => z.Betreff == "Stand 19. Dezember 2026" && z.Von == "Jonas Brinkmann" && z.Empfaenger > 0);
        (await d.MusterAsync(A)).ShouldContain(m => m.Gruppe == "Früher gesendet" && m.Betreff == "Stand {Datum}" && m.GemeinsameAnrede == "Liebe Eltern, liebe Kinder");
    }

    [Fact]
    public async Task Bild_haengt_an_der_Mail_steht_im_Archiv_und_taugt_als_Vorlage()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (d, ida, anna, lena) = (Dienst(db, Jonas), await PersonAsync(db, "Brinkmann", "Ida"), await PersonAsync(db, "Brinkmann", "Anna"), await PersonAsync(db, "Kemper", "Lena"));
        var an = Empfaengerwahl.Genau([ida]);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.SendenAsync(an, Angabe("Fremd", "![x](https://fremd.example/x.png)"), A))).Grundcode.ShouldBe("BILD_FEHLT");
        (await d.VorschauAsync(an, Angabe("Bild", "![Halle](blob:1)", bilder: ("blob:1", Png)), A)).Html.ShouldContain("src=\"blob:1\"");
        await d.SendenAsync(an, Angabe("Mit Bild", "Neu: ![Halle](blob:1)", bilder: ("blob:1", Png)), A);

        var sendung = (await new Postausgang(db, new FesteAusfuehrung(Jonas), Zeit).WartendeAsync([Zustellweg.Mail], 1000, A)).First(s => s.Betreff == "Mit Bild");
        var bild = sendung.Bilder.Single();
        sendung.Html!.ShouldContain($"src=\"cid:{bild.Kennung}\" alt=\"Halle\"");
        sendung.Html!.ShouldContain("Guten Tag ");
        sendung.Text.ShouldContain("[Bild: Halle]");
        using var m = SmtpVersand.Nachricht(new(sendung.Id, "test@verein.example.org", sendung.Betreff, sendung.Text, null, sendung.Html) { Bilder = sendung.Bilder }, new("Verein", "post@verein.example.org"));
        m.TextBody!.ShouldContain("[Bild: Halle]");
        m.HtmlBody!.ShouldContain("<body>");
        m.BodyParts.OfType<MimePart>().ShouldContain(p => p.ContentId == bild.Kennung);

        var id = (await d.ArchivAsync(A)).First(z => z.Betreff == "Mit Bild").Id;
        (await Dienst(db, anna).LesenAsync(id, A)).Html.ShouldContain($"src=\"rundschreiben/bild/{bild.Kennung}\"");
        (await Dienst(db, anna).BildAsync(Guid.Parse(bild.Kennung), A)).ShouldNotBeNull();
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).LesenAsync(id, A))).Grundcode.ShouldBe("UNBEKANNT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).BildAsync(Guid.Parse(bild.Kennung), A))).Grundcode.ShouldBe("UNBEKANNT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).SendenAsync(an, Angabe("x", "y"), A))).Grundcode.ShouldBe("KEIN_RUNDSCHREIBEN");

        var muster = await d.AlsVorlageAsync(id, A);
        await d.SendenAsync(an, Angabe("Noch einmal", muster.Text), A);
        (await db.Q<Rundschreibenbild>().CountAsync(b => b.BildId == Guid.Parse(bild.Kennung), A)).ShouldBe(2);
    }

    [Fact]
    public async Task Bild_einer_Vorlage_ueberlebt_das_letzte_Rundschreiben_und_geht_mit_der_Vorlage()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        TextvorlagenDienst Vorlagen(TimeProvider zeit) => new(db, new FesteAusfuehrung(Jonas), zeit, new(db, new FesteAusfuehrung(Jonas), zeit, new Postausgang(db, new FesteAusfuehrung(Jonas), zeit)));
        var (d, ida) = (Dienst(db, Jonas), await PersonAsync(db, "Brinkmann", "Ida"));
        await d.SendenAsync(Empfaengerwahl.Genau([ida]), Angabe("Für die Vorlage", "![Halle](blob:1)", bilder: ("blob:1", Png)), A);
        var text = (await d.AlsVorlageAsync((await d.ArchivAsync(A)).First(z => z.Betreff == "Für die Vorlage").Id, A)).Text;
        var bild = Guid.Parse(text.Split(Rundschreiben.Bildpfad)[1][..36]);
        await Vorlagen(Zeit).SpeichernAsync(null, "Mit Bild", "Halle", text, A);

        LaufendeZeit Spaeter(int jahre) => new(Zeit.GetUtcNow().AddYears(jahre));
        async Task LoeschenAsync(int jahre)
        {
            db.ChangeTracker.Clear();
            await Dienst(db, Jonas, Spaeter(jahre)).AlteLoeschenAsync(A);
        }

        await LoeschenAsync(20);
        await LoeschenAsync(20);
        (await db.Q<Rundschreibenbild>().AnyAsync(b => b.BildId == bild, A)).ShouldBeFalse();
        (await db.Q<Vorlagenbild>().CountAsync(b => b.BildId == bild, A)).ShouldBe(1);
        (await d.BildAsync(bild, A)).ShouldNotBeNull();
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, ida).BildAsync(bild, A))).Grundcode.ShouldBe("UNBEKANNT");
        (await d.VorschauAsync(Empfaengerwahl.Genau([ida]), Angabe("Aus der Vorlage", text), A)).Html.ShouldContain(bild.ToString());

        await Vorlagen(Spaeter(20)).BeendenAsync("Mit Bild", A);
        await LoeschenAsync(20);
        (await db.Q<Bild>().AnyAsync(b => b.Id == bild, A)).ShouldBeTrue();   // noch zurückzuholen
        await LoeschenAsync(40);
        (await db.Q<Bild>().AnyAsync(b => b.Id == bild, A)).ShouldBeFalse();
        (await db.Q<Vorlagenbild>().AnyAsync(b => b.BildId == bild, A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Einheiten_gelten_samt_allem_darunter_und_nach_Kreis()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var d = Dienst(db, Jonas);
        var verein = (await d.EinheitenAsync(A))[0];
        verein.Tiefe.ShouldBe(0);
        async Task<int> ZahlAsync(Rundschreibenkreis kreis) => (await d.VorschauAsync(new([], [verein.Id], kreis), Angabe("x", "y"), A)).Empfaenger;
        var (mitglieder, leitung, beide) = (await ZahlAsync(Rundschreibenkreis.Mitglieder), await ZahlAsync(Rundschreibenkreis.Leitung), await ZahlAsync(Rundschreibenkreis.Beide));
        leitung.ShouldBeInRange(1, mitglieder);
        beide.ShouldBeGreaterThanOrEqualTo(mitglieder);
        (await db.Q<Rundschreiben>().AnyAsync(r => r.Betreff == "x", A)).ShouldBeFalse();   // eine Vorschau speichert nichts
    }

    [Fact]
    public async Task Abteilungsleitung_schreibt_nur_an_die_eigene_Abteilung_und_sieht_nur_Eigenes()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ida, petra) = (await PersonAsync(db, "Brinkmann", "Ida"), await PersonAsync(db, "Lohmann", "Petra"));
        var (alle, eigene) = (Dienst(db, Jonas), Dienst(db, petra));
        await alle.SendenAsync(Empfaengerwahl.Genau([ida]), Angabe("Nur vom Vorstand", "![Halle](blob:1)", bilder: ("blob:1", Png)), A);
        var fremd = (await alle.ArchivAsync(A)).First(z => z.Betreff == "Nur vom Vorstand").Id;
        (await alle.SchreibtAnAlleAsync(A)).ShouldBeTrue();
        (await eigene.SchreibtAnAlleAsync(A)).ShouldBeFalse();

        var einheiten = await eigene.EinheitenAsync(A);
        einheiten[0].Tiefe.ShouldBe(0);
        einheiten.Count.ShouldBeInRange(1, (await alle.EinheitenAsync(A)).Count - 1);
        var ergebnis = await eigene.SendenAsync(new([], [einheiten[0].Id]), Angabe("Aus der Abteilung", "Hallo"), A);
        ergebnis.Schritte.Schritte.ShouldNotContain(x => x.Adresse == "postausgang");   // den sieht nur die Verwaltung

        var verein = (await alle.EinheitenAsync(A))[0].Id;
        (await Should.ThrowAsync<FachlicherFehler>(() => eigene.VorschauAsync(new([], [verein]), Angabe("x", "y"), A))).Grundcode.ShouldBe("FREMDE_ABTEILUNG");
        (await Should.ThrowAsync<FachlicherFehler>(() => eigene.SendenAsync(new([ida], [einheiten[0].Id]), Angabe("x", "y"), A))).Grundcode.ShouldBe("FREMDE_ABTEILUNG");

        (await eigene.ArchivAsync(A)).Select(z => z.Betreff).ShouldBe(["Aus der Abteilung"]);
        (await alle.ArchivAsync(A)).ShouldContain(z => z.Betreff == "Aus der Abteilung" && z.Von == "Petra Lohmann");
        (await eigene.MusterAsync(A)).ShouldNotContain(m => m.Betreff == "Nur vom Vorstand");
        (await Should.ThrowAsync<FachlicherFehler>(() => eigene.AlsVorlageAsync(fremd, A))).Grundcode.ShouldBe("UNBEKANNT");
        (await Should.ThrowAsync<FachlicherFehler>(() => eigene.LesenAsync(fremd, A))).Grundcode.ShouldBe("UNBEKANNT");
        var bild = await db.Q<Rundschreibenbild>().Where(b => b.RundschreibenId == fremd).Select(b => b.BildId).SingleAsync(A);
        (await Should.ThrowAsync<FachlicherFehler>(() => eigene.SendenAsync(new([], [einheiten[0].Id]), Angabe("x", $"![x]({Rundschreiben.Bildpfad}{bild})"), A))).Grundcode.ShouldBe("BILD_FEHLT");
    }

    [Fact]
    public async Task Nach_der_Frist_verschwinden_Rundschreiben_Kopien_und_Bilder_die_niemand_mehr_braucht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (d, ida) = (Dienst(db, Jonas), await PersonAsync(db, "Brinkmann", "Ida"));
        var an = Empfaengerwahl.Genau([ida]);
        await d.SendenAsync(an, Angabe("Frist alt", "![Alt](blob:1) ![Bleibt](blob:2)", bilder: [("blob:1", Png), ("blob:2", Png)]), A);
        var alt = await db.Q<Rundschreiben>().Include(r => r.Vorgang).SingleAsync(r => r.Betreff == "Frist alt", A);
        var bilder = CorePerfect.Gestaltung.Gestaltungstext.Bildadressen(alt.Text).Select(a => Guid.Parse(a[Rundschreiben.Bildpfad.Length..])).ToList();
        await d.SendenAsync(an, Angabe("Frist neu", $"![Bleibt]({Rundschreiben.Bildpfad}{bilder[1]})"), A);
        (await d.AlteLoeschenAsync(A)).ShouldBe(0);

        var vorgang = alt.VorgangId;
        await db.Q<Vorgang>().Where(v => v.Id == vorgang).ExecuteUpdateAsync(s => s.SetProperty(v => v.Zeitpunkt, Zeit.GetUtcNow().AddDays(-731)), A);
        db.NeuBeginnen();
        (await d.AlteLoeschenAsync(A)).ShouldBe(1);
        db.NeuBeginnen();
        (await db.Q<Rundschreiben>().Where(r => r.Betreff.StartsWith("Frist")).Select(r => r.Betreff).ToListAsync(A)).ShouldBe(["Frist neu"]);
        (await db.Q<Postausgangseintrag>().AnyAsync(e => e.Betreff == "Frist alt", A)).ShouldBeFalse();
        (await db.Q<Postausgangseintrag>().AnyAsync(e => e.Betreff == "Frist neu", A)).ShouldBeTrue();
        (await db.Q<Bild>().Where(b => bilder.Contains(b.Id)).Select(b => b.Id).ToListAsync(A)).ShouldBe([bilder[1]]);
        (await db.Q<Vorgang>().SingleAsync(v => v.Id == vorgang, A)).Grund.ShouldBe("an eine Person");
        (await db.Q<Vorgang>().AnyAsync(v => v.Art == "Rundschreiben gelöscht" && v.Kanal == Kanal.Automatik, A)).ShouldBeTrue();
    }
}
