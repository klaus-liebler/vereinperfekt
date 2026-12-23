using Microsoft.EntityFrameworkCore;
using CorePerfect.Ablage;
using CorePerfect.Ablauf;
using VereinPerfekt.Application.Ablage;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Ablage;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Dateiablage (UC-1803). Jeder Test läuft in einer Transaktion, die er nicht abschließt.</summary>
public class AblageTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Start = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<AblageDienst> DienstAsync(PostgresDatenbank db, string kennung, int tage = 0) =>
        new(db, new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A)), new LaufendeZeit(new DateTimeOffset(Start.AddDays(tage).ToDateTime(new(9, 0)), TimeSpan.Zero)));

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Start).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private static Ablagedatei Text(string name, string inhalt) => new(name, System.Text.Encoding.UTF8.GetBytes(inhalt));

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public async Task Leitung_legt_ab_Gruppe_und_Eltern_lesen_Fremde_nicht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (nina, mutter, fremd) = (await DienstAsync(db, "nina.rolfes"), await DienstAsync(db, "derya.yilmaz"), await DienstAsync(db, "kerstin.overbeck"));
        var team = await EinheitAsync(db, "Inklusionsteam Fußball");
        await nina.HochladenAsync(team, [Text("Fahrplan.txt", "eins")], A);
        await nina.OrdnerAnlegenAsync(team, "Nur Leitung", true, A);
        var intern = (await nina.AblageAsync(team, A)).Unterordner.ShouldHaveSingleItem();
        await nina.OrdnerAnlegenAsync(intern.Id, "Darunter", false, A);
        var darunter = (await nina.AblageAsync(intern.Id, A)).Unterordner.ShouldHaveSingleItem();
        darunter.Vertraulich.ShouldBeTrue();   // geerbt
        await nina.HochladenAsync(darunter.Id, [Text("Geheim.txt", "x")], A);

        var sicht = await mutter.AblageAsync(team, A);
        var datei = sicht.Dateien.ShouldHaveSingleItem();
        (sicht.Ordner!.Schreiben, sicht.Unterordner.Count, sicht.Ziele.Count).ShouldBe((false, 0, 0));
        (await mutter.OeffnenAsync(datei.Id, null, A)).Medientyp.ShouldBe("text/plain");
        (await mutter.AblageAsync(null, A)).Unterordner.ShouldContain(o => o.Art == "Verein");   // liest auch oben mit
        (await GrundcodeAsync(() => mutter.HochladenAsync(team, [Text("a.txt", "a")], A))).ShouldBe("KEINE_BEFUGNIS");
        (await GrundcodeAsync(() => mutter.AblageAsync(darunter.Id, A))).ShouldBe("UNBEKANNT");
        var geheim = (await nina.AblageAsync(darunter.Id, A)).Dateien.ShouldHaveSingleItem().Id;
        (await GrundcodeAsync(() => mutter.OeffnenAsync(geheim, null, A))).ShouldBe("UNBEKANNT");
        (await mutter.AlleAsync(A)).Select(d => d.Name).ShouldBe(["Fahrplan.txt"]);

        (await GrundcodeAsync(() => fremd.AblageAsync(team, A))).ShouldBe("UNBEKANNT");
        (await GrundcodeAsync(() => fremd.OeffnenAsync(datei.Id, null, A))).ShouldBe("UNBEKANNT");
        var lena = await DienstAsync(db, "lena.kemper");
        (await GrundcodeAsync(() => lena.HochladenAsync(team, [Text("a.txt", "a")], A))).ShouldBe("UNBEKANNT");   // leitet eine andere Abteilung
        (await (await DienstAsync(db, "ute.hoffmann")).AblageAsync(darunter.Id, A)).Ordner!.Schreiben.ShouldBeTrue();   // Vorstand
    }

    [Fact]
    public async Task Versionen_Papierkorb_und_endgueltiges_Loeschen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var nina = await DienstAsync(db, "nina.rolfes");
        var team = await EinheitAsync(db, "Inklusionsteam Fußball");
        await nina.HochladenAsync(team, [Text("Plan.txt", "eins")], A);
        await nina.HochladenAsync(team, [Text("PLAN.txt", "zwei")], A);
        await nina.HochladenAsync(team, [Text("Plan.txt", "zwei")], A);   // unverändert: keine dritte Version
        var d = (await nina.AblageAsync(team, A)).Dateien.ShouldHaveSingleItem();
        (d.Version, d.Von).ShouldBe((2, "Nina Rolfes"));
        System.Text.Encoding.UTF8.GetString((await nina.OeffnenAsync(d.Id, 1, A)).Inhalt).ShouldBe("eins");
        (await nina.VersionenAsync(d.Id, A)).Select(v => v.Nummer).ShouldBe([2, 1]);

        await nina.InPapierkorbAsync(d.Id, A);
        var mutter = await DienstAsync(db, "derya.yilmaz");
        (await GrundcodeAsync(() => mutter.OeffnenAsync(d.Id, null, A))).ShouldBe("UNBEKANNT");
        await nina.HochladenAsync(team, [Text("Plan.txt", "neu")], A);
        await nina.WiederherstellenAsync(d.Id, A);
        (await nina.AblageAsync(team, A)).Dateien.Select(x => x.Name).ShouldBe(["Plan.txt", "Plan (zurückgeholt).txt"], ignoreOrder: true);

        await nina.InPapierkorbAsync(d.Id, A);
        (await (await DienstAsync(db, "nina.rolfes", 29)).PapierkorbLeerenAsync(A)).ShouldBe(0);
        (await (await DienstAsync(db, "nina.rolfes", 31)).PapierkorbLeerenAsync(A)).ShouldBe(1);
        (await db.Q<Dateiversion>().AnyAsync(v => v.DateiId == d.Id, A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Ordner_umbenennen_verschieben_und_nur_leer_entfernen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var nina = await DienstAsync(db, "nina.rolfes");
        var team = await EinheitAsync(db, "Inklusionsteam Fußball");
        await nina.OrdnerAnlegenAsync(team, "Saison", false, A);
        (await GrundcodeAsync(() => nina.OrdnerAnlegenAsync(team, "saison", false, A))).ShouldBe("NAME_VERGEBEN");
        var ordner = (await nina.AblageAsync(team, A)).Unterordner.Single().Id;
        await nina.OrdnerUmbenennenAsync(ordner, "Saison 2027", A);
        (await GrundcodeAsync(() => nina.OrdnerUmbenennenAsync(team, "Anders", A))).ShouldBe("OBERSTER_ORDNER");

        await nina.HochladenAsync(ordner, [Text("Kader.txt", "a"), Text("Alt.txt", "b")], A);
        (await GrundcodeAsync(() => nina.OrdnerEntfernenAsync(ordner, A))).ShouldBe("ORDNER_NICHT_LEER");
        var dateien = (await nina.AblageAsync(ordner, A)).Dateien;
        await nina.DateiAendernAsync(dateien.Single(d => d.Name == "Kader.txt").Id, "Aufgebot", team, A);
        await nina.InPapierkorbAsync(dateien.Single(d => d.Name == "Alt.txt").Id, A);
        await nina.OrdnerEntfernenAsync(ordner, A);
        var oben = await nina.AblageAsync(team, A);
        (oben.Unterordner.Count, oben.Dateien.Single().Name, oben.ImPapierkorb).ShouldBe((0, "Aufgebot.txt", 1));   // Gelöschtes bleibt zurückholbar
        (await GrundcodeAsync(async () => await nina.DateiAendernAsync(oben.Dateien[0].Id, "x", await EinheitAsync(db, "Tischtennis"), A))).ShouldBe("UNBEKANNT");
    }
}
