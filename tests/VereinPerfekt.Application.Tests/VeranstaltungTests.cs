using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Veranstaltung als Rahmen, Programm, Checkliste und Aufgabenkorb (Modul 14, FA-1805).</summary>
public class VeranstaltungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;
    private static readonly FesteZeit Zeit = new(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero));

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private async Task<(VeranstaltungsDienst V, AufgabenDienst A)> AlsAsync(PostgresDatenbank db, string kennung)
    {
        var person = await PersonAsync(db, kennung);
        var wer = new FesteAusfuehrung(person);
        var v = new VeranstaltungsDienst(db, wer, Zeit, t.Turniere(db, person), new Postausgang(db, wer, Zeit));
        return (v, new(db, wer, Zeit, v, new Postausgang(db, wer, Zeit)));
    }

    private async Task<Guid> AnlegenAsync(PostgresDatenbank db, string kennung, string einheit, string name) =>
        (await (await AlsAsync(db, kennung)).V.AnlegenAsync(new(await EinheitAsync(db, einheit), name, "Vereinsheim", Heute.AddDays(40), new(15, 0)), A)).Id;

    [Fact]
    public async Task Rahmen_Programm_Leitung_und_Absage()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna, lena) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"), await AlsAsync(db, "lena.kemper"));
        var verein = await EinheitAsync(db, "SC26 Greven");
        (await GrundcodeAsync(() => anna.V.AnlegenAsync(new(verein, "Privatfest", "Garten", Heute.AddDays(3), null), A))).ShouldBe("NICHT_ANLEGEN");
        (await GrundcodeAsync(() => jonas.V.AnlegenAsync(new(verein, "Gestern", "Heim", Heute.AddDays(-1), null), A))).ShouldBe("TAG_UNGUELTIG");
        var id = await AnlegenAsync(db, "jonas.brinkmann", "SC26 Greven", "Herbstfest Test");

        (await anna.V.ListeAsync(A)).Kommende.Single(z => z.Id == id).Leite.ShouldBeFalse();
        (await GrundcodeAsync(() => anna.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Konzert, "Band", new(18, 0), null, null), A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        await jonas.V.LeitungBenennenAsync(id, await PersonAsync(db, "anna.brinkmann"), A);
        (await GrundcodeAsync(() => jonas.V.LeitungBenennenAsync(id, Guid.CreateVersion7(), A))).ShouldBe("PERSON_PASST_NICHT");
        await anna.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Konzert, "Band", new(18, 0), new(23, 0), "Terrasse"), A);
        (await GrundcodeAsync(() => anna.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Konzert, "Band", null, new(23, 0), null), A))).ShouldBe("PROGRAMMPUNKT_UNVOLLSTAENDIG");
        var punkt = (await lena.V.AnsichtAsync(id, A)).Programm.ShouldHaveSingleItem();
        (punkt.Titel, punkt.Art).ShouldBe(("Band", "Konzert"));
        await anna.V.ProgrammpunktEntfernenAsync(punkt.Id, A);
        await jonas.V.LeitungBeendenAsync(id, await PersonAsync(db, "anna.brinkmann"), A);
        (await anna.V.LeitenAsync(id, A)).Erlaubt.ShouldBeFalse();

        (await GrundcodeAsync(() => jonas.V.AbsagenAsync(id, " ", A))).ShouldBe("TEXT_FEHLT");
        await jonas.V.AbsagenAsync(id, "Sturmwarnung", A);
        var ansicht = await jonas.V.AnsichtAsync(id, A);
        (ansicht.Abgesagt, ansicht.Leiten.Erlaubt, ansicht.Programm.Count).ShouldBe((true, false, 0));
        (await GrundcodeAsync(() => jonas.V.AendernAsync(id, ansicht.Angaben, A))).ShouldBe("ABGESAGT");
    }

    [Fact]
    public async Task Ueberfaelliges_wird_erst_angemahnt_und_geht_dann_an_den_Vorstand()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (lena, ute, jonas) = (await AlsAsync(db, "lena.kemper"), await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "jonas.brinkmann"));
        var anna = await PersonAsync(db, "lena.kemper");
        Aufgabenentwurf Neu(string text, DateOnly frist, Guid? wer, Rolle? rolle = null) => new(null, null, null, text, null, frist, rolle, wer);
        await jonas.A.AnlegenAsync(Neu("Verzug gestern", Heute.AddDays(-1), anna), A);
        await jonas.A.AnlegenAsync(Neu("Verzug lange", Heute.AddDays(-7), anna), A);
        await lena.A.AnlegenAsync(Neu("Verzug privat", Heute.AddDays(-30), anna), A);

        async Task<List<string>> LiegtAsync(AufgabenDienst d) => (await d.KorbAsync(A)).Weitergegeben.Select(z => z.Angaben.Text).Where(x => x.StartsWith("Verzug", StringComparison.Ordinal)).ToList();
        (await LiegtAsync(ute.A)).ShouldBe(["Verzug lange"]);
        (await LiegtAsync(lena.A)).ShouldBeEmpty();

        (await jonas.A.VerzugMeldenAsync(A)).ShouldBeGreaterThanOrEqualTo(3);
        (await jonas.A.VerzugMeldenAsync(A)).ShouldBe(0);
        var gestern = await db.Q<Aufgabe>().SingleAsync(a => a.Text == "Verzug gestern", A);
        (gestern.ErinnertDurchId is not null, gestern.WeitergegebenDurchId is null).ShouldBe((true, true));
        (await db.Q<Aufgabe>().SingleAsync(a => a.Text == "Verzug privat", A)).ErinnertDurchId.ShouldBeNull();

        // Neue Frist durch den Vorstand: weg von der Liste, und die nächste Überschreitung zählt neu
        var lange = (await ute.A.KorbAsync(A)).Weitergegeben.Single(z => z.Angaben.Text == "Verzug lange");
        await ute.A.AendernAsync(lange.Id, lange.Angaben with { FesteFrist = Heute.AddDays(3) }, A);
        (await LiegtAsync(ute.A)).ShouldBeEmpty();
        (await db.Q<Aufgabe>().SingleAsync(a => a.Id == lange.Id, A)).WeitergegebenDurchId.ShouldBeNull();

        var protokoll = new Aenderungsprotokoll(db, new FesteAusfuehrung(await PersonAsync(db, "ute.hoffmann")), Zeit);
        (await protokoll.HeuteAutomatischAsync(A)).ShouldNotBeNull().ShouldContain(l => l.Was == "An überfällige Aufgaben erinnert");
        (await new Aenderungsprotokoll(db, new FesteAusfuehrung(anna), Zeit).HeuteAutomatischAsync(A)).ShouldBeNull();
    }

    [Fact]
    public async Task Gremiensitzung_sehen_nur_Mitglieder_des_Gremiums_und_die_Leitung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var id = await AnlegenAsync(db, "ute.hoffmann", "Vorstand", "Klausur Test");
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper")).V.AnsichtAsync(id, A))).ShouldBe("NICHT_SICHTBAR");
        (await (await AlsAsync(db, "lena.kemper")).V.ListeAsync(A)).Kommende.ShouldNotContain(z => z.Id == id);
        (await (await AlsAsync(db, "bernd.albers")).V.AnsichtAsync(id, A)).Angaben.Name.ShouldBe("Klausur Test");
        // Wer dort eine Aufgabe hat, sieht den Rahmen, aber nur die eigene Aufgabe
        var ute = await AlsAsync(db, "ute.hoffmann");
        await ute.A.AnlegenAsync(new(id, null, Veranstaltungsebene.Catering, "Kaffee kochen", 0, null, null, await PersonAsync(db, "lena.kemper")), A);
        await ute.A.AnlegenAsync(new(id, null, Veranstaltungsebene.Finanzen, "Raum bezahlen", 2, null, null, null), A);
        var lena = await AlsAsync(db, "lena.kemper");
        (await lena.V.AnsichtAsync(id, A)).Waehlbar.ShouldBeEmpty();
        (await lena.A.ChecklisteAsync(id, A)).Zeilen.ShouldHaveSingleItem().Angaben.Text.ShouldBe("Kaffee kochen");
    }

    [Fact]
    public async Task Checkliste_mit_relativen_Fristen_Korb_und_Abhaken()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, bernd, lena) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "bernd.albers"), await AlsAsync(db, "lena.kemper"));
        var id = await AnlegenAsync(db, "jonas.brinkmann", "SC26 Greven", "Checkliste Test");
        await jonas.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Konzert, "Band", new(18, 0), null, null), A);
        var punkt = (await jonas.V.AnsichtAsync(id, A)).Programm[0].Id;
        async Task<Guid> Neu(string text, int? tage, Rolle? rolle = null, Guid? person = null, Guid? p = null)
        {
            await jonas.A.AnlegenAsync(new(id, p, Veranstaltungsebene.Organisation, text, tage, null, rolle, person), A);
            return (await jonas.A.ChecklisteAsync(id, A)).Zeilen.Single(z => z.Angaben.Text == text).Id;
        }

        var genehmigung = await Neu("Genehmigung", -45);
        var geld = await Neu("Wechselgeld", -30, Rolle.Kassenwart);
        var technik = await Neu("Technik", -14, p: punkt);
        (await GrundcodeAsync(() => jonas.A.AnlegenAsync(new(id, null, null, "Ohne Bereich", null, null, null, null), A))).ShouldBe("EBENE_FEHLT");
        (await GrundcodeAsync(() => jonas.A.AnlegenAsync(new(id, Guid.CreateVersion7(), Veranstaltungsebene.Helfer, "Falscher Punkt", null, null, null, null), A))).ShouldBe("UNBEKANNT");
        (await GrundcodeAsync(() => jonas.A.AnlegenAsync(new(id, null, Veranstaltungsebene.Helfer, "Zwei Fristen", 1, Heute, null, null), A))).ShouldBe("FRIST_UNGUELTIG");

        var liste = await jonas.A.ChecklisteAsync(id, A);
        liste.Zeilen.Select(z => (z.Angaben.Text, z.Frist, z.Ueberfaellig, z.Punkt)).ShouldBe(
            [("Genehmigung", Heute.AddDays(-5), true, null), ("Wechselgeld", Heute.AddDays(10), false, null), ("Technik", Heute.AddDays(26), false, "Band")]);
        liste.Fortschritt.ShouldHaveSingleItem().ShouldBe(new(Veranstaltungsebene.Organisation, 0, 3));

        // Verlegen: die Fristen wandern mit
        var angaben = (await jonas.V.AnsichtAsync(id, A)).Angaben;
        await jonas.V.AendernAsync(id, angaben with { Datum = Heute.AddDays(42) }, A);
        (await jonas.A.ChecklisteAsync(id, A)).Zeilen[0].Frist.ShouldBe(Heute.AddDays(-3));

        // Korb der Rolle: nur die Kasse sieht ihn, übernimmt und hakt ab
        (await lena.A.KorbAsync(A)).Koerbe.ShouldNotContain(z => z.Id == geld);
        (await GrundcodeAsync(() => lena.A.ErledigtAsync(geld, true, A))).ShouldBe("UNBEKANNT");
        (await bernd.A.KorbAsync(A)).Koerbe.ShouldContain(z => z.Id == geld);
        await bernd.A.UebernehmenAsync(geld, A);
        (await GrundcodeAsync(() => jonas.A.UebernehmenAsync(geld, A))).ShouldBe("SCHON_VERGEBEN");
        (await GrundcodeAsync(() => bernd.A.EntfernenAsync(geld, A))).ShouldBe("NICHT_AENDERN");
        await bernd.A.AbgebenAsync(geld, A);
        await bernd.A.UebernehmenAsync(geld, A);
        await bernd.A.ErledigtAsync(geld, true, A);
        var zeile = (await jonas.A.ChecklisteAsync(id, A)).Zeilen.Single(z => z.Id == geld);
        (zeile.Erledigt, zeile.ErledigtVon).ShouldBe((true, "Bernd Albers"));
        (await bernd.A.KorbAsync(A)).Meine.ShouldNotContain(z => z.Id == geld);
        await jonas.A.ErledigtAsync(geld, false, A);
        (await bernd.A.KorbAsync(A)).Meine.ShouldContain(z => z.Id == geld);

        await jonas.A.VerschiebenAsync(technik, -1, A);
        (await jonas.A.ChecklisteAsync(id, A)).Zeilen.Select(z => z.Id).ShouldBe([genehmigung, technik, geld]);

        // Gestrichener Programmpunkt nimmt seine Aufgaben mit; eine Absage leert die Körbe
        await jonas.V.ProgrammpunktEntfernenAsync(punkt, A);
        (await jonas.A.ChecklisteAsync(id, A)).Zeilen.Select(z => z.Id).ShouldBe([genehmigung, geld]);
        await jonas.V.AbsagenAsync(id, "Regen", A);
        (await bernd.A.KorbAsync(A)).Meine.ShouldNotContain(z => z.Id == geld);
        (await GrundcodeAsync(() => jonas.A.EntfernenAsync(genehmigung, A))).ShouldBe("UNBEKANNT");
    }

    [Fact]
    public async Task Allgemeine_Aufgabe_zuweisen_benachrichtigt_und_bleibt_privat()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (ute, lena, anna) = (await AlsAsync(db, "ute.hoffmann"), await AlsAsync(db, "lena.kemper"), await AlsAsync(db, "anna.brinkmann"));
        var l = await PersonAsync(db, "lena.kemper");
        await ute.A.AnlegenAsync(new(null, null, null, "Schlüssel zählen", null, Heute.AddDays(3), null, l), A);
        var z = (await lena.A.KorbAsync(A)).Meine.Single(x => x.Angaben.Text == "Schlüssel zählen");
        z.Aendern.ShouldBeFalse();
        (await ute.A.KorbAsync(A)).Vergeben.ShouldContain(x => x.Id == z.Id && x.Person == "Lena Kemper");
        (await GrundcodeAsync(() => anna.A.ErledigtAsync(z.Id, true, A))).ShouldBe("UNBEKANNT");
        (await GrundcodeAsync(() => lena.A.AbgebenAsync(z.Id, A))).ShouldBe("KEIN_KORB");

        // Wer keine Funktion hat, plant nur für sich selbst
        (await GrundcodeAsync(() => anna.A.AnlegenAsync(new(null, null, null, "Für Lena", null, null, null, l), A))).ShouldBe("NUR_FUER_SICH");
        await anna.A.AnlegenAsync(new(null, null, null, "Kuchen backen", null, null, null, await PersonAsync(db, "anna.brinkmann")), A);
        (await anna.A.KorbAsync(A)).Meine.ShouldContain(x => x.Angaben.Text == "Kuchen backen");
        await lena.A.ErledigtAsync(z.Id, true, A);
        (await ute.A.KorbAsync(A)).Vergeben.Single(x => x.Id == z.Id).ErledigtVon.ShouldBe("Lena Kemper");
    }
}
