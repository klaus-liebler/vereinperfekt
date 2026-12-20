using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Satzung und Ordnungen in Fassungen (UC-1301 bis UC-1303); die Demodaten enthalten eine Satzung mit zwei Fassungen und einem Entwurf.</summary>
public class OrdnungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static async Task<OrdnungsDienst> DienstAsync(PostgresDatenbank db, string kennung, DateOnly tag)
    {
        var (wer, zeit) = (new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A)), new FesteZeit(new DateTimeOffset(tag.ToDateTime(new(10, 0)), TimeSpan.Zero)));
        var post = new Postausgang(db, wer, zeit);
        return new(db, wer, zeit, new(db, wer, zeit, post), new(db, wer, zeit, post, new PdfErzeuger()), new PdfErzeuger());
    }

    [Fact]
    public async Task Ordnung_vom_Entwurf_bis_zur_geltenden_Fassung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ute, anna) = (await DienstAsync(db, "ute.hoffmann", Heute), await DienstAsync(db, "anna.brinkmann", Heute));
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        (await GrundcodeAsync(() => anna.AnlegenAsync(Ordnungsart.Ehrenordnung, null, A))).ShouldNotBeNull();
        (await GrundcodeAsync(() => ute.AnlegenAsync(Ordnungsart.Satzung, "Zweite Satzung", A))).ShouldBe("SCHON_VORHANDEN");
        var (id, _) = await ute.AnlegenAsync(Ordnungsart.Ehrenordnung, null, A);
        await ute.EntwurfSpeichernAsync(id, "§ 1 Ehrennadel\nDie Ehrennadel bekommen Mitglieder nach 25 Jahren.", A);
        await ute.EntwurfSpeichernAsync(id, "§ 1 Ehrennadel\nDie Ehrennadel bekommen Mitglieder nach 25 Jahren.\n§ 2 Ehrenmitglieder\nEhrenmitglieder zahlen keinen Beitrag.", A);
        var entwurf = (await ute.AnsichtAsync(id, A)).Fassungen.ShouldHaveSingleItem();
        (await anna.AnsichtAsync(id, A)).Fassungen.ShouldBeEmpty();
        (await anna.ListeAsync(A)).ShouldNotContain(o => o.Id == id);
        (await GrundcodeAsync(() => anna.PdfAsync(entwurf.Id, A))).ShouldBe("ORDNUNG_UNBEKANNT");
        (await ute.SuchenAsync("Ehrennadel", A)).ShouldBeEmpty();   // Entwürfe gelten nicht

        (await GrundcodeAsync(() => ute.InKraftSetzenAsync(entwurf.Id, Heute, null, null, null, null, false, A))).ShouldBe("BESCHLUSS_FEHLT");
        (await GrundcodeAsync(() => ute.InKraftSetzenAsync(entwurf.Id, Heute.AddDays(-5), null, Heute.AddDays(-3), verein, null, false, A))).ShouldBe("DATUM_UNGUELTIG");
        await ute.InKraftSetzenAsync(entwurf.Id, Heute.AddDays(-2), null, Heute.AddDays(-3), verein, null, false, A);
        (await GrundcodeAsync(() => ute.InKraftSetzenAsync(entwurf.Id, Heute, null, Heute.AddDays(-3), verein, null, false, A))).ShouldBe("KEIN_ENTWURF");
        var f = (await anna.AnsichtAsync(id, A)).Fassungen.ShouldHaveSingleItem();
        (f.Von, f.Bis, f.BeschlossenAm).ShouldBe((Heute.AddDays(-2), null, Heute.AddDays(-3)));

        // Zweite Fassung erst in der Zukunft: Die Suche findet bis dahin die alte
        await ute.EntwurfSpeichernAsync(id, "§ 1 Ehrennadel\nDie Ehrennadel bekommen Mitglieder nach 20 Jahren.", A);
        var zweite = (await ute.AnsichtAsync(id, A)).Fassungen[0];
        await ute.InKraftSetzenAsync(zweite.Id, Heute.AddDays(30), null, Heute, verein, null, false, A);
        (await ute.AnsichtAsync(id, A)).Fassungen.Select(x => (x.Von, x.Bis)).ShouldBe([(Heute.AddDays(30), null), (Heute.AddDays(-2), Heute.AddDays(30))]);
        var treffer = (await anna.SuchenAsync("ehrenmitglied", A)).Where(x => x.OrdnungId == id).ToList().ShouldHaveSingleItem();   // Wortstamm
        (treffer.Nr, treffer.Titel).ShouldBe((1, "§ 2 Ehrenmitglieder"));
        treffer.Auszug.ShouldContain(OrdnungsDienst.TrefferVon);
        (await (await DienstAsync(db, "anna.brinkmann", Heute.AddDays(30))).SuchenAsync("ehrenmitglied", A)).ShouldNotContain(x => x.OrdnungId == id);
        (await anna.SuchenAsync("nadel", A)).ShouldContain(x => x.OrdnungId == id);   // Wortteil
        (await anna.SuchenAsync("' OR 1=1 -- & | !", A)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Satzung_gilt_erst_nach_der_Eintragung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ute, anna) = (await DienstAsync(db, "ute.hoffmann", Heute), await DienstAsync(db, "anna.brinkmann", Heute));
        var satzung = (await ute.ListeAsync(A)).Single(o => o.Art == Ordnungsart.Satzung);
        (satzung.Entwurf, (await anna.ListeAsync(A)).Single(o => o.Id == satzung.Id).Entwurf).ShouldBe((true, false));
        var a = await ute.AnsichtAsync(satzung.Id, A);
        (a.Fassungen.Count, a.Fassungen[0].Entwurf, a.Fassungen[1].GiltAm(Heute), a.Fassungen[2].GiltAm(Heute)).ShouldBe((3, true, true, false));
        (await anna.SuchenAsync("Ladungsfrist Einberufung", A)).ShouldBeEmpty();
        (await anna.SuchenAsync("Fristen", A)).ShouldContain(x => x.Titel.StartsWith("§ 9", StringComparison.Ordinal));
        var (_, pdf) = await ute.PdfAsync(a.Fassungen[0].Id, A);
        Encoding.ASCII.GetString(pdf, 0, 5).ShouldBe("%PDF-");

        // Entwurf als Unterlage zum Punkt der Hauptversammlung
        var (punkt, _) = (await ute.PunkteAsync(Ordnungsart.Satzung, A)).First(p => p.Name.Contains("Jugendvertretung", StringComparison.Ordinal));
        await ute.InVersammlungGebenAsync(a.Fassungen[0].Id, punkt, A);
        (await db.Q<Versammlungsunterlage>().AnyAsync(u => u.TagesordnungspunktId == punkt && u.Dateiname == "Satzung Entwurf.pdf", A)).ShouldBeTrue();

        var einheiten = await db.Gueltig<Einheitsangaben>(Heute).ToListAsync(A);
        var (verein, vorstand) = (einheiten.Single(e => e.Art == Einheitsart.Verein).EinheitId, einheiten.Single(e => e.Name == "Vorstand").EinheitId);
        var entwurf = a.Fassungen[0].Id;
        (await GrundcodeAsync(() => ute.InKraftSetzenAsync(entwurf, Heute, null, Heute.AddDays(-20), vorstand, Heute, false, A))).ShouldBe("BESCHLUSS_FEHLT");
        db.ChangeTracker.Clear();
        (await GrundcodeAsync(() => ute.InKraftSetzenAsync(entwurf, Heute, null, Heute.AddDays(-20), verein, null, false, A))).ShouldBe("REGISTER_FEHLT");
        db.ChangeTracker.Clear();
        (await GrundcodeAsync(() => ute.InKraftSetzenAsync(entwurf, Heute.AddDays(-5), null, Heute.AddDays(-20), verein, Heute.AddDays(-2), false, A))).ShouldBe("DATUM_UNGUELTIG");
        db.ChangeTracker.Clear();
        (await ute.AnsichtAsync(satzung.Id, A)).Fassungen[0].Entwurf.ShouldBeTrue();
    }
}
