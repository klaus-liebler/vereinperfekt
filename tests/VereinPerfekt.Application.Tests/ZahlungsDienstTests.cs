using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Mandate, Einzug, Rückgabe und Zahlung von der Freigabe bis „bezahlt“, mit den Demodaten im zweiten Halbjahr 2027.</summary>
public class ZahlungsDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<(BeitragsDienst Beitraege, ZahlungsDienst Zahlungen)> DiensteAsync(PostgresDatenbank db, string kennung, DateOnly heute)
    {
        var wer = new FesteAusfuehrung(await PersonAsync(db, kennung));
        var zeit = new FesteZeit(new DateTimeOffset(heute.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        var zahlungen = new ZahlungsDienst(db, wer, zeit, new Postausgang(db, wer, zeit));
        return (new(db, wer, zeit, zahlungen), zahlungen);
    }

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public async Task Vom_Beitragslauf_ueber_Einzug_und_Rueckgabe_bis_bezahlt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        DateOnly juli = new(2027, 7, 1), faellig = new(2027, 8, 2);
        var (beitraege, _) = await DiensteAsync(db, "bernd.albers", juli);
        (await GrundcodeAsync(() => beitraege.VorlegenAsync(juli, new(2027, 7, 10), A))).ShouldBe("FRIST_ZU_KURZ");
        var (lauf, _) = await beitraege.VorlegenAsync(juli, faellig, A);
        var (freigabe, _) = await DiensteAsync(db, "ute.hoffmann", juli);
        await freigabe.FreigebenAsync(lauf, (await freigabe.LaufAsync(lauf, A))!.Vorschau!.Pruefwert, A);

        // Vorankündigung: mit Mandat der Einzug (IBAN verdeckt), ohne Mandat die Bitte um Überweisung; eine Mail je zahlende Person.
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var ute = await PersonAsync(db, "ute.hoffmann");
        var elif = await db.Gueltig<Personenname>(juli).Where(n => n.Vorname == "Elif" && n.Nachname == "Demir").Select(n => n.PersonId).SingleAsync(A);
        var mails = (await db.Q<Postausgangseintrag>().Where(p => p.Betreff.EndsWith("Beitrag 2. Halbjahr 2027")).ToListAsync(A)).ToDictionary(p => p.EmpfaengerPersonId!.Value, p => p.Text);
        mails[jonas].ShouldSatisfyAllConditions(m => m.ShouldContain("am 02.08.2027"), m => m.ShouldContain("DE… 2051"), m => m.ShouldContain("VP-00001"),
            m => m.ShouldNotContain("DE02120300000000202051"), m => m.ShouldContain("120,00 €"));
        mails[elif].ShouldSatisfyAllConditions(m => m.ShouldContain("DE89 3704 0044 0532 0130 00"), m => m.ShouldNotContain("Studium"));

        // Ein Mandat, das erst nach der Beitragsmail kommt, muss erst angekündigt werden.
        var (_, kasse) = await DiensteAsync(db, "bernd.albers", new(2027, 7, 20));
        (await GrundcodeAsync(() => kasse.MandatErfassenAsync(elif, new("Elif Demir", "DE02120300000000202052", null, new(2027, 7, 10)), A))).ShouldBe("IBAN_UNGUELTIG");
        await kasse.MandatErfassenAsync(elif, new("Elif Demir", "DE75 5121 0800 1245 1261 99", null, new(2027, 7, 10)), A);
        var (am, vorschau) = await kasse.EinzugVorschauAsync(new(2027, 8, 1), A);
        am.ShouldBe(faellig);
        vorschau.Where(f => f.Hindernis is null).Select(f => f.Zahler).ShouldBe(["Brinkmann, Jonas", "Hoffmann, Ute"], ignoreOrder: true);
        vorschau.Single(f => f.ZahlerPersonId == elif).Hindernis.ShouldBe("noch nicht angekündigt, Einzug frühestens am 03.08.2027");
        vorschau.ShouldContain(f => f.Hindernis == "kein Mandat");
        (await GrundcodeAsync(() => kasse.EinzugErstellenAsync(new(2027, 8, 1), A))).ShouldBe("AUSFUEHRUNG_UNGUELTIG");

        var (einzug, _) = await kasse.EinzugErstellenAsync(am, A);
        var rJonas = (await kasse.ForderungenAsync(false, A)).Single(f => f.ZahlerPersonId == jonas && f.Faellig == faellig);
        rJonas.Stand.ShouldBe(Forderungsstand.ImEinzug);
        (await GrundcodeAsync(() => kasse.EinzugErstellenAsync(am, A))).ShouldBe("NICHTS_EINZUZIEHEN");
        (await GrundcodeAsync(() => kasse.ZahlungEintragenAsync(rJonas.Id, Zahlungsart.Ueberweisung, 12000, new(2027, 7, 20), null, A))).ShouldBe("IM_EINZUG");
        (await GrundcodeAsync(() => beitraege.StornierenAsync(rJonas.Id, "Test", A))).ShouldBe("SCHON_GEZAHLT");

        // Datei: zweimal dieselbe, beide Mandate zum ersten Mal genutzt; nur die Kasse bekommt sie.
        var (_, vorstand) = await DiensteAsync(db, "ute.hoffmann", new(2027, 7, 20));
        (await GrundcodeAsync(() => vorstand.DateiAsync(einzug, A))).ShouldBe("NICHT_KASSENWART");
        var (_, datei) = await kasse.DateiAsync(einzug, A);
        (await kasse.DateiAsync(einzug, A)).Inhalt.ShouldBe(datei);
        var xml = XDocument.Parse(Encoding.UTF8.GetString(datei)).Root!;
        string[] Werte(XElement wurzel, string name) => wurzel.Descendants(wurzel.Name.Namespace + name).Select(e => e.Value).ToArray();
        xml.Name.NamespaceName.ShouldBe("urn:iso:std:iso:20022:tech:xsd:pain.008.001.08");
        Werte(xml, "SeqTp").ShouldBe(["FRST"]);
        Werte(xml, "CtrlSum").ShouldBe(["192.00", "192.00"]);
        Werte(xml, "InstdAmt").ShouldBe(["120.00", "72.00"], ignoreOrder: true);
        Werte(xml, "ReqdColltnDt").ShouldBe(["2027-08-02"]);
        Werte(xml, "MndtId").ShouldBe(["VP-00001", "VP-00002"], ignoreOrder: true);

        // Gutschrift, Rückgabe, Teilzahlung, Rest
        (await GrundcodeAsync(() => kasse.EinzugBuchenAsync(einzug, new(2027, 7, 20), A))).ShouldBe("NOCH_NICHT");
        (_, kasse) = await DiensteAsync(db, "bernd.albers", new(2027, 8, 10));
        await kasse.EinzugBuchenAsync(einzug, new(2027, 8, 3), A);
        (await GrundcodeAsync(() => kasse.EinzugVerwerfenAsync(einzug, A))).ShouldBe("SCHON_GEBUCHT");
        var zeileUte = (await kasse.EinzugAsync(einzug, A))!.Lastschriften.Single(l => l.ZahlerPersonId == ute);
        await kasse.RueckgabeBuchenAsync(zeileUte.Id, new(2027, 8, 6), "Konto nicht gedeckt", A);
        (await GrundcodeAsync(() => kasse.RueckgabeBuchenAsync(zeileUte.Id, new(2027, 8, 6), null, A))).ShouldBe("NICHT_GEBUCHT");
        async Task<OffeneForderung> Aktuell(Guid zahler) => (await kasse.ForderungenAsync(true, A)).Single(f => f.ZahlerPersonId == zahler && f.Faellig == faellig);
        (await Aktuell(jonas)).Stand.ShouldBe(Forderungsstand.Bezahlt);
        var rUte = await Aktuell(ute);
        (rUte.Stand, rUte.Hindernis).ShouldBe((Forderungsstand.Zurueckgegeben, "Lastschrift mit diesem Mandat wurde zurückgegeben"));

        // Freundlich erinnern, mit den Kosten der Bank als eigener Forderung, die nie vom zurückgegebenen Konto geholt wird
        (await GrundcodeAsync(() => vorstand.ErinnernAsync(rUte.Id, new(2027, 8, 24), 0, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => kasse.ErinnernAsync(rUte.Id, new(2027, 8, 12), 0, A))).ShouldBe("FRIST_UNGUELTIG");
        (await GrundcodeAsync(() => kasse.ErinnernAsync(rUte.Id, new(2027, 8, 24), 2001, A))).ShouldBe("KOSTEN_UNGUELTIG");
        (await GrundcodeAsync(() => kasse.ErinnernAsync(rJonas.Id, new(2027, 8, 24), 0, A))).ShouldBe("NICHTS_ZU_ERINNERN");
        db.ChangeTracker.Clear();
        await kasse.ErinnernAsync(rUte.Id, new(2027, 8, 24), 350, A);
        (await GrundcodeAsync(() => kasse.ErinnernAsync(rUte.Id, new(2027, 8, 24), 0, A))).ShouldBe("FRIST_LAEUFT");
        ((await Aktuell(ute)).Erinnerungen, (await Aktuell(ute)).ErinnertBis).ShouldBe((1, new DateOnly(2027, 8, 24)));
        var kosten = (await kasse.ForderungenAsync(false, A)).Single(f => f.ZahlerPersonId == ute && f.Faellig == new DateOnly(2027, 8, 24));
        (kosten.OffenCent, kosten.Hindernis).ShouldBe((350L, "Lastschrift mit diesem Mandat wurde zurückgegeben"));
        (await db.Q<Postausgangseintrag>().SingleAsync(p => p.EmpfaengerPersonId == ute && p.Betreff.EndsWith("Zahlungserinnerung"), A)).Text
            .ShouldSatisfyAllConditions(m => m.ShouldContain("72,00 €"), m => m.ShouldContain("3,50 €"), m => m.ShouldContain("vertraulich"));
        await kasse.ZahlungEintragenAsync(rUte.Id, Zahlungsart.Ueberweisung, 5000, new(2027, 8, 9), null, A);
        (await GrundcodeAsync(() => kasse.ZahlungEintragenAsync(rUte.Id, Zahlungsart.Bar, 2201, new(2027, 8, 9), null, A))).ShouldBe("BETRAG_UNGUELTIG");
        var vereinskasse = await db.Q<Barkasse>().Where(k => k.Name == "Vereinskasse").Select(k => k.Id).SingleAsync(A);
        await kasse.ZahlungEintragenAsync(rUte.Id, Zahlungsart.Bar, 2200, new(2027, 8, 9), vereinskasse, A);
        (await Aktuell(ute)).Stand.ShouldBe(Forderungsstand.Bezahlt);

        // Nach einer Erstattung wieder offen: zweiter Einzug mit Folgelastschrift (Jonas) und Erstlastschrift (Elif, mit eigener Ankündigung)
        await kasse.ZahlungEintragenAsync(rJonas.Id, Zahlungsart.Ueberweisung, -12000, new(2027, 8, 10), null, A);
        var (zweiter, _) = await kasse.EinzugErstellenAsync(new(2027, 8, 24), A);
        xml = XDocument.Parse(Encoding.UTF8.GetString((await kasse.DateiAsync(zweiter, A)).Inhalt)).Root!;
        xml.Descendants(xml.Name.Namespace + "PmtInf").Select(p => (Werte(p, "SeqTp")[0], Werte(p, "CtrlSum")[0])).ShouldBe([("FRST", "36.00"), ("RCUR", "120.00")]);
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == elif && p.Text.Contains("36,00 € für Beitrag RE") && p.Text.Contains("24.08.2027"), A)).ShouldBe(1);
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == jonas && p.Text.Contains("24.08.2027"), A)).ShouldBe(0);
        (await kasse.DateiAsync(einzug, A)).Inhalt.ShouldBe(datei);   // die erste Datei bleibt, wie sie war

        // Verworfen: wieder offen. Nach 36 Monaten ohne Nutzung ist das Mandat verfallen; ein widerrufenes fehlt.
        await kasse.EinzugVerwerfenAsync(zweiter, A);
        (await GrundcodeAsync(() => kasse.DateiAsync(zweiter, A))).ShouldBe("EINZUG_VERWORFEN");
        (await Aktuell(elif)).Stand.ShouldBe(Forderungsstand.Offen);
        var spaeter = (await DiensteAsync(db, "bernd.albers", new(2030, 9, 2))).Zahlungen;
        (await spaeter.ForderungenAsync(false, A)).Single(f => f.ZahlerPersonId == elif && f.Faellig == faellig).Hindernis.ShouldBe("Mandat verfallen (36 Monate nicht genutzt)");
        await kasse.MandatWiderrufenAsync(elif, A);
        (await Aktuell(elif)).Hindernis.ShouldBe("kein Mandat");
    }

    [Fact]
    public async Task Vereinskonto_prueft_und_nur_die_Kasse_aendert()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        DateOnly heute = new(2026, 12, 19);
        var (_, kasse) = await DiensteAsync(db, "bernd.albers", heute);
        var gut = new Kontoentwurf("SC26 Greven e. V.", "DE89370400440532013000", null, "DE98ZZZ09999999999", 14);
        (await GrundcodeAsync(() => kasse.KontoAendernAsync(gut with { Iban = "DE88370400440532013000" }, A))).ShouldBe("IBAN_UNGUELTIG");
        (await GrundcodeAsync(() => kasse.KontoAendernAsync(gut with { GlaeubigerId = "DE97ZZZ09999999999" }, A))).ShouldBe("GLAEUBIGER_ID_UNGUELTIG");
        (await GrundcodeAsync(() => kasse.KontoAendernAsync(gut with { VorankuendigungTage = 0 }, A))).ShouldBe("FRIST_UNGUELTIG");
        var (_, vorstand) = await DiensteAsync(db, "ute.hoffmann", heute);
        (await vorstand.KontoAsync(A))!.GlaeubigerId.ShouldBe("DE98ZZZ09999999999");
        (await GrundcodeAsync(() => vorstand.KontoAendernAsync(gut, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(async () => await vorstand.MandatAsync(await PersonAsync(db, "jonas.brinkmann"), A))).ShouldBe("NICHT_KASSENWART");
        var (_, fremd) = await DiensteAsync(db, "lena.kemper", heute);
        (await GrundcodeAsync(() => fremd.ForderungenAsync(false, A))).ShouldBe("KEINE_KASSE");
    }
}
