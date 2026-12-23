using Microsoft.EntityFrameworkCore;
using CorePerfect.Ablauf;
using CorePerfect.Abstimmungen;
using CorePerfect.Stimmgeheimnis;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Umfragen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Umfragen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Umfragen und Terminfindung (UC-407). Jeder Test läuft in einer Transaktion, die er nicht abschließt.</summary>
public class UmfrageTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Start = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static LaufendeZeit Zeit(int tage) => new(new DateTimeOffset(Start.AddDays(tage).ToDateTime(new(9, 0)), TimeSpan.Zero));

    private static UmfrageDienst Dienst(PostgresDatenbank db, Guid? person, int tage = 0)
    {
        var (wer, zeit) = (new FesteAusfuehrung(person), Zeit(tage));
        return new(db, wer, zeit, new Postausgang(db, wer, zeit), new(db, Testdatenbank.Feldschutz));
    }

    private static async Task<UmfrageDienst> DienstAsync(PostgresDatenbank db, string kennung, int tage = 0) => Dienst(db, await PersonAsync(db, kennung), tage);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Start).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Umfrageentwurf Termine(Guid kreis) => new(kreis, "Saisonabschluss", null, Umfrageart.Termin, false, Start.AddDays(3), [], [Start.AddDays(10).ToDateTime(new(18, 0)), Start.AddDays(11).ToDateTime(new(18, 0))]);

    [Fact]
    public async Task Terminfindung_Eltern_antworten_fuers_Kind_Leitung_legt_fest()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (nina, mutter, fremd) = (await DienstAsync(db, "nina.rolfes"), await DienstAsync(db, "derya.yilmaz"), await DienstAsync(db, "kerstin.overbeck"));
        var team = await EinheitAsync(db, "Inklusionsteam Fußball");
        (await GrundcodeAsync(() => mutter.UmfrageAnlegenAsync(Termine(team), A))).ShouldBe("KEINE_BEFUGNIS");
        await nina.UmfrageAnlegenAsync(Termine(team), A);
        var id = (await db.Q<Umfrage>().SingleAsync(u => u.Titel == "Saisonabschluss", A)).Id;
        (await db.Q<Postausgangseintrag>().AnyAsync(p => p.Anlass == "Umfrage", A)).ShouldBeTrue();

        (await mutter.UmfragenAsync(A)).Zeilen.Single(z => z.Id == id).Fehlt.ShouldBeTrue();
        (await UmfrageDienst.ZuTunAsync(db, await PersonAsync(db, "derya.yilmaz"), Start, A)).ShouldContain(z => z.Link == $"umfragen/{id}");
        var blatt = await mutter.UmfrageAsync(id, A);
        var kind = blatt.Personen.ShouldHaveSingleItem();
        (kind.Ich, blatt.Leiten).ShouldBe((false, false));
        var (a, b) = (blatt.Optionen[0].Id, blatt.Optionen[1].Id);
        await mutter.UmfrageBeantwortenAsync(id, kind.Id, new Dictionary<Guid, Umfragewahl> { [a] = Umfragewahl.Ja, [b] = Umfragewahl.Nein }, A);
        await mutter.UmfrageBeantwortenAsync(id, kind.Id, new Dictionary<Guid, Umfragewahl> { [a] = Umfragewahl.Nein, [b] = Umfragewahl.Vielleicht }, A);   // ändern ersetzt
        blatt = await mutter.UmfrageAsync(id, A);
        blatt.Ergebnis.Select(e => (e.Ja, e.Vielleicht, e.Nein, e.Namen.Count)).ShouldBe([(0, 0, 1, 0), (0, 1, 0, 0)]);   // ohne Namen
        blatt.Kopf.Fehlt.ShouldBeFalse();
        (await nina.UmfrageAsync(id, A)).Ergebnis[1].Namen.ShouldHaveSingleItem().Wahl.ShouldBe(Umfragewahl.Vielleicht);

        (await GrundcodeAsync(() => fremd.UmfrageAsync(id, A))).ShouldBe("UNBEKANNT");
        (await GrundcodeAsync(() => mutter.UmfrageBeantwortenAsync(id, Guid.NewGuid(), new Dictionary<Guid, Umfragewahl> { [a] = Umfragewahl.Ja, [b] = Umfragewahl.Ja }, A))).ShouldBe("NICHT_GEFRAGT");
        (await GrundcodeAsync(() => mutter.UmfrageBeendenAsync(id, b, A))).ShouldBe("KEINE_BEFUGNIS");
        await nina.UmfrageBeendenAsync(id, b, A);
        blatt = await mutter.UmfrageAsync(id, A);
        (blatt.Festgelegt, blatt.Kopf.Beendet).ShouldBe((b, true));
        (await GrundcodeAsync(() => mutter.UmfrageBeantwortenAsync(id, kind.Id, new Dictionary<Guid, Umfragewahl> { [a] = Umfragewahl.Ja, [b] = Umfragewahl.Ja }, A))).ShouldBe("UMFRAGE_BEENDET");

        // Löschfrist: alles weg, auch der festgelegte Termin
        (await Dienst(db, null, 800).AlteLoeschenAsync(A)).ShouldBeGreaterThanOrEqualTo(1);
        (await db.Q<Umfrage>().AnyAsync(u => u.Id == id, A)).ShouldBeFalse();
        (await db.Q<Umfrageantwort>().AnyAsync(x => x.PersonId == kind.Id, A)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    public async Task Anonym_zeigt_erst_nach_dem_Ende_und_nur_ab_fuenf_Antworten(int antworten)
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var ute = await DienstAsync(db, "ute.hoffmann");
        var verein = await EinheitAsync(db, "SC26 Greven");
        await ute.UmfrageAnlegenAsync(new(verein, "Neue Trikots?", null, Umfrageart.Auswahl, true, Start.AddDays(3), ["Ja", "Nein"], []), A);
        var id = (await db.Q<Umfrage>().SingleAsync(u => u.Titel == "Neue Trikots?", A)).Id;
        var optionen = (await ute.UmfrageAsync(id, A)).Optionen;

        var zahl = 0;
        foreach (var person in await db.Q<Zugang>().OrderBy(z => z.Kennung).Select(z => z.PersonId).ToListAsync(A))
        {
            var d = Dienst(db, person);
            if (zahl < antworten && (await d.UmfragenAsync(A)).Zeilen.Any(z => z.Id == id) && (await d.UmfrageAsync(id, A)).Personen.FirstOrDefault(p => p.Ich) is { Beantwortet: false })
            {
                var wahl = new Dictionary<Guid, Umfragewahl> { [optionen[zahl++ == 0 ? 1 : 0].Id] = Umfragewahl.Ja };
                (await GrundcodeAsync(() => d.UmfrageBeantwortenAsync(id, person, wahl, A))).ShouldBe("NUR_GEHEIM");
                var geheim = (await d.UmfrageAsync(id, A)).Geheim!;
                var geraet = new Stimmgeraet(geheim.Schluessel);
                var unterschrift = geraet.Aufdecken(await d.StimmzettelAusgebenAsync(id, person, geraet.Verdeckt, A));
                (await GrundcodeAsync(() => d.StimmzettelAusgebenAsync(id, person, new Stimmgeraet(geheim.Schluessel).Verdeckt, A))).ShouldBe("SCHON_AUSGEGEBEN");
                var urne = Guid.Parse(geheim.Adresse["stimme/".Length..]);
                var abgabe = new StimmabgabeDienst(db, Zeit(0), new(db, Testdatenbank.Feldschutz));
                (await GrundcodeAsync(() => abgabe.EinwerfenAsync(urne, geraet.Nummer, unterschrift, [], A))).ShouldBe("ANTWORT_UNGUELTIG");
                await abgabe.EinwerfenAsync(urne, geraet.Nummer, unterschrift, [.. wahl.Keys], A);
                var spaet = new Stimmgeraet(geheim.Schluessel);
                (await GrundcodeAsync(() => new StimmabgabeDienst(db, Zeit(4), new(db, Testdatenbank.Feldschutz)).EinwerfenAsync(urne, spaet.Nummer, new byte[384], [.. wahl.Keys], A))).ShouldBe("NICHT_BERECHTIGT");
            }
        }

        zahl.ShouldBe(antworten);
        (await db.Q<Umfrageantwort>().CountAsync(x => optionen.Select(o => o.Id).Contains(x.UmfragepunktId), A)).ShouldBe(0);   // nirgends namentlich
        var blatt = await ute.UmfrageAsync(id, A);
        (blatt.Ergebnis.Count, blatt.Hinweis is not null, blatt.Kopf.Antworten).ShouldBe((0, true, antworten));

        (await Dienst(db, null, 4).AbschliessenUndErinnernAsync(A)).ShouldBeGreaterThanOrEqualTo(1);
        (await db.Q<Stimmkreuz>().CountAsync(z => z.UmfragepunktId != null, A)).ShouldBe(0);
        var ende = await db.Q<Stimmurne>().AsNoTracking().SingleAsync(u => u.UmfrageId == id, A);
        (ende.GeheimerSchluessel, await db.Q<Stimmzettel>().CountAsync(z => z.StimmurneId == ende.Id, A), await db.Q<Stimmvermerk>().CountAsync(v => v.StimmurneId == ende.Id && v.Verdeckt != null, A)).ShouldBe((null, 0, 0));
        blatt = await (await DienstAsync(db, "ute.hoffmann", 4)).UmfrageAsync(id, A);
        blatt.Ergebnis.Select(e => e.Ja).ShouldBe(antworten == 5 ? [4, 1] : []);
        (blatt.Hinweis is null).ShouldBe(antworten == 5);
        (blatt.Geheim, blatt.Kopf.Antworten).ShouldBe((null, antworten));
        await Dienst(db, null, 800).AlteLoeschenAsync(A);
        (await db.Q<Stimmurne>().AnyAsync(u => u.UmfrageId == id, A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Am_Vortag_wird_einmal_erinnert()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        await (await DienstAsync(db, "nina.rolfes")).UmfrageAnlegenAsync(Termine(await EinheitAsync(db, "Inklusionsteam Fußball")), A);
        await Dienst(db, null, 1).AbschliessenUndErinnernAsync(A);
        var u = await db.Q<Umfrage>().SingleAsync(x => x.Titel == "Saisonabschluss", A);
        u.ErinnertDurchId.ShouldBeNull();
        await Dienst(db, null, 2).AbschliessenUndErinnernAsync(A);
        var vorgang = u.ErinnertDurchId.ShouldNotBeNull();
        await Dienst(db, null, 2).AbschliessenUndErinnernAsync(A);
        u.ErinnertDurchId.ShouldBe(vorgang);
    }
}
