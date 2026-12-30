using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Formulare;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Umfragen;
using VereinPerfekt.Domain.Formulare;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using CorePerfect.Abstimmungen;

namespace VereinPerfekt.Application.Tests;

/// <summary>Freie Formulare (FA-408). Jeder Test läuft in einer Transaktion, die er nicht abschließt.</summary>
public class FormularTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Start = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static LaufendeZeit Zeit(int tage) => new(new DateTimeOffset(Start.AddDays(tage).ToDateTime(new(9, 0)), TimeSpan.Zero));

    private static FormularDienst Dienst(PostgresDatenbank db, Guid? person, int tage = 0)
    {
        var (wer, zeit) = (new FesteAusfuehrung(person), Zeit(tage));
        return new(db, wer, zeit, new Postausgang(db, wer, zeit));
    }

    private static async Task<FormularDienst> DienstAsync(PostgresDatenbank db, string kennung, int tage = 0) => Dienst(db, await PersonAsync(db, kennung), tage);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Start).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Formularentwurf Trikots(Guid kreis, Formularkreis wer = Formularkreis.Mitglieder) => new(kreis, "Trikotbestellung", null, Start.AddDays(3), wer,
        [new(default, "Größe", Feldart.Auswahl, true, ["128", "140", " ", "152"]), new(default, "Name auf dem Trikot", Feldart.Text, false, []), new(default, "Geburtstag", Feldart.Datum, false, [])]);

    [Fact]
    public async Task Eltern_fuellen_aus_Leitung_wertet_aus_Fragen_bleiben()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (nina, mutter, fremd) = (await DienstAsync(db, "nina.rolfes"), await DienstAsync(db, "derya.yilmaz"), await DienstAsync(db, "kerstin.overbeck"));
        var team = await EinheitAsync(db, "Inklusionsteam Fußball");
        (await GrundcodeAsync(() => mutter.AnlegenAsync(Trikots(team), A))).ShouldBe("KEINE_BEFUGNIS");
        var id = (await nina.AnlegenAsync(Trikots(team), A)).Wert;
        (await db.Q<Postausgangseintrag>().AnyAsync(p => p.Anlass == "Formular", A)).ShouldBeTrue();
        (await Dienst(db, null, 1).ErinnernAsync(A)).ShouldBe(0);
        (await Dienst(db, null, 2).ErinnernAsync(A)).ShouldBe(1);
        (await Dienst(db, null, 2).ErinnernAsync(A)).ShouldBe(0);   // nur einmal
        (await mutter.ListeAsync(A)).Zeilen.Single(z => z.Id == id).Fehlt.ShouldBeTrue();
        (await FormularDienst.ZuTunAsync(db, await PersonAsync(db, "derya.yilmaz"), Start, A)).ShouldContain(z => z.Link == $"formulare/{id}");

        var a = await mutter.AnsichtAsync(id, A);
        (a.Leiten, a.Eingang.Count, a.Offen.Count, a.OhneZugang.Count, a.Code).ShouldBe((false, 0, 0, 0, null));
        var kind = a.Personen.ShouldHaveSingleItem();
        a.Fragen[0].Auswahl.ShouldBe(["128", "140", "152"]);
        var (groesse, name) = (a.Fragen[0].Id, a.Fragen[1].Id);
        (await GrundcodeAsync(() => mutter.AntwortenAsync(id, kind.Id, new Dictionary<Guid, string> { [name] = "Elif" }, A))).ShouldBe("ANGABE_FEHLT");
        (await GrundcodeAsync(() => mutter.AntwortenAsync(id, kind.Id, new Dictionary<Guid, string> { [groesse] = "164" }, A))).ShouldBe("ANGABE_FEHLT");
        await mutter.AntwortenAsync(id, kind.Id, new Dictionary<Guid, string> { [groesse] = "128", [name] = "Elif" }, A);
        await (await DienstAsync(db, "derya.yilmaz")).AntwortenAsync(id, kind.Id, new Dictionary<Guid, string> { [groesse] = "140" }, A);   // ändern ersetzt
        (await mutter.AnsichtAsync(id, A)).Personen.Single().Werte.ShouldBe(new Dictionary<Guid, string> { [groesse] = "140" });

        (await GrundcodeAsync(() => fremd.AnsichtAsync(id, A))).ShouldBe("UNBEKANNT");
        (await GrundcodeAsync(() => mutter.AntwortenAsync(id, Guid.NewGuid(), new Dictionary<Guid, string> { [groesse] = "140" }, A))).ShouldBe("NICHT_GEFRAGT");
        (await nina.AnsichtAsync(id, A)).Eingang.ShouldHaveSingleItem().Name.ShouldBe(kind.Name);
        var neu = Trikots(team) with { Titel = "Trikots" };
        await nina.AendernAsync(id, neu, A);
        (await GrundcodeAsync(() => nina.AendernAsync(id, neu with { Fragen = [new(default, "Anders", Feldart.Text, true, [])] }, A))).ShouldBe("SCHON_BEANTWORTET");
        db.ChangeTracker.Clear();
        (await GrundcodeAsync(() => mutter.BeendenAsync(id, A))).ShouldBe("KEINE_BEFUGNIS");
        await nina.BeendenAsync(id, A);
        (await GrundcodeAsync(() => mutter.AntwortenAsync(id, kind.Id, new Dictionary<Guid, string> { [groesse] = "140" }, A))).ShouldBe("FORMULAR_BEENDET");

        await Dienst(db, null, 800).AlteLoeschenAsync(A);
        (await db.Q<Formular>().AnyAsync(f => f.Id == id, A)).ShouldBeFalse();
        (await db.Q<Formularwert>().AnyAsync(w => w.FormularfeldId == groesse, A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Oeffentlich_nur_mit_Code_bis_zur_Frist_und_ohne_Person()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var nina = await DienstAsync(db, "nina.rolfes");
        var id = (await nina.AnlegenAsync(Trikots(await EinheitAsync(db, "Inklusionsteam Fußball"), Formularkreis.NurLink), A)).Wert;
        var code = (await nina.AnsichtAsync(id, A)).Code.ShouldNotBeNull();
        (await (await DienstAsync(db, "derya.yilmaz")).ListeAsync(A)).Zeilen.ShouldNotContain(z => z.Id == id);   // niemand aus der Gruppe ist gefragt
        var gast = Dienst(db, null);
        var seite = (await gast.SeiteAsync(code, A)).ShouldNotBeNull();
        seite.Offen.ShouldBeTrue();
        (await gast.SeiteAsync("falsch", A)).ShouldBeNull();
        var angaben = new Dictionary<Guid, string> { [seite.Fragen[0].Id] = "152", [seite.Fragen[2].Id] = "2015-04-03" };
        await gast.OeffentlichAntwortenAsync(code, angaben, A);
        await gast.OeffentlichAntwortenAsync(code, angaben, A);   // zwei Geschwister
        (await GrundcodeAsync(() => gast.OeffentlichAntwortenAsync(code, new Dictionary<Guid, string>(), A))).ShouldBe("ANGABE_FEHLT");
        (await GrundcodeAsync(() => Dienst(db, null, 4).OeffentlichAntwortenAsync(code, angaben, A))).ShouldBe("FORMULAR_BEENDET");
        var eingang = (await nina.AnsichtAsync(id, A)).Eingang;
        eingang.Select(e => e.Name).ShouldBe([null, null]);
        await nina.AntwortLoeschenAsync(eingang[0].Id, A);
        (await nina.AnsichtAsync(id, A)).Eingang.Count.ShouldBe(1);
        (await GrundcodeAsync(async () => await (await DienstAsync(db, "kerstin.overbeck")).AntwortLoeschenAsync(eingang[1].Id, A))).ShouldBe("UNBEKANNT");
        await nina.EntfernenAsync(id, A);
        (await gast.SeiteAsync(code, A)).ShouldBeNull();
    }

    [Fact]
    public async Task Leitung_traegt_nur_fuer_Mitglieder_ohne_Zugang_ein()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var ute = await PersonAsync(db, "ute.hoffmann");
        var verein = await EinheitAsync(db, "SC26 Greven");
        var formulare = Dienst(db, ute);
        var id = (await formulare.AnlegenAsync(Trikots(verein), A)).Wert;
        var a = await formulare.AnsichtAsync(id, A);
        var ohne = a.OhneZugang[0].Id;
        var werte = new Dictionary<Guid, string> { [a.Fragen[0].Id] = "128" };
        await formulare.AntwortenAsync(id, ohne, werte, A);
        (await formulare.AnsichtAsync(id, A)).OhneZugang.Single(p => p.Id == ohne).Beantwortet.ShouldBeTrue();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        a.OhneZugang.ShouldNotContain(p => p.Id == jonas);
        (await GrundcodeAsync(() => formulare.AntwortenAsync(id, jonas, werte, A))).ShouldBe("NICHT_GEFRAGT");

        // dasselbe bei Umfragen, aber nie bei anonymen
        var (wer, zeit) = (new FesteAusfuehrung(ute), Zeit(0));
        var umfragen = new UmfrageDienst(db, wer, zeit, new Postausgang(db, wer, zeit), new(db, Testdatenbank.Feldschutz));
        foreach (var anonym in new[] { false, true })
        {
            var titel = $"Fest? {anonym}";
            await umfragen.UmfrageAnlegenAsync(new(verein, titel, null, Umfrageart.Auswahl, anonym, Start.AddDays(3), ["Ja", "Nein"], []), A);
            var umfrage = await db.Q<Domain.Umfragen.Umfrage>().Where(u => u.Titel == titel).Select(u => u.Id).SingleAsync(A);
            var blatt = await umfragen.UmfrageAsync(umfrage, A);
            blatt.OhneZugang.Any(p => p.Id == ohne).ShouldBe(!anonym);
            var wahl = new Dictionary<Guid, Umfragewahl> { [blatt.Optionen[0].Id] = Umfragewahl.Ja };
            if (!anonym)
            {
                await umfragen.UmfrageBeantwortenAsync(umfrage, ohne, wahl, A);
                (await umfragen.UmfrageAsync(umfrage, A)).Ergebnis[0].Namen.ShouldHaveSingleItem();
            }
            else
            {
                await Should.ThrowAsync<FachlicherFehler>(() => umfragen.UmfrageBeantwortenAsync(umfrage, ohne, wahl, A));
            }
        }
    }
}
