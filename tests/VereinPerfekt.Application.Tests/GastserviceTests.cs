using Microsoft.EntityFrameworkCore;
using Shouldly;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Infrastructure.Persistenz;
using Xunit;

namespace VereinPerfekt.Application.Tests;

/// <summary>Service für Gäste: Speisekarte, Ruheraum, Fundbüro vor Ort und die vier Hinweise (UC-1411, FA-1415 bis FA-1417).</summary>
public class GastserviceTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private async Task<GastserviceDienst> AlsAsync(PostgresDatenbank db, string? kennung, int tage = 0)
    {
        Guid? person = kennung is null ? null : await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(new DateTimeOffset(Testdatenbank.Turniertag.AddDays(tage).ToDateTime(new(9, 0)), TimeSpan.Zero)));
        return new(db, wer, zeit, new VeranstaltungsDienst(db, wer, zeit, t.Turniere(db, person), new Postausgang(db, wer, zeit)));
    }

    private static Task<Guid> CupAsync(PostgresDatenbank db) => db.Q<Veranstaltung>().Where(v => v.Name == "Hallencup E-Jugend").Select(v => v.Id).SingleAsync(A);

    [Fact]
    public async Task Gaeste_lesen_ohne_Anmeldung_und_nur_die_Leitung_pflegt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var cup = await CupAsync(db);
        var gast = await AlsAsync(db, null);
        var seite = (await gast.SeiteAsync(LiveVerteiler.Code(cup), A)).ShouldNotBeNull();
        seite.Punkte.Select(p => p.Frage).ShouldBe(["Etwas verloren oder gefunden?", "Hunger oder Durst?", "In den Verein eintreten?", "Du oder Dein Kind brauchen etwas Ruhe?"]);
        (await gast.SeiteAsync("0000000000", A)).ShouldBeNull();
        (await (await AlsAsync(db, null, 1)).SeiteAsync(LiveVerteiler.Code(cup), A)).ShouldNotBeNull();
        (await (await AlsAsync(db, null, 2)).SeiteAsync(LiveVerteiler.Code(cup), A)).ShouldBeNull();

        var waffel = seite.Stellen.SelectMany(s => s.Speisen).First(s => !s.Ausverkauft);
        var fremd = await AlsAsync(db, "kerstin.overbeck");
        (await fremd.StellenAsync(cup, A)).ShouldBeNull();
        (await GrundcodeAsync(() => fremd.AusverkauftAsync(waffel.Id, true, A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        (await GrundcodeAsync(() => gast.StelleEntfernenAsync(seite.Stellen[0].Id, A))).ShouldBe("NICHT_ANGEMELDET");

        var leitung = await AlsAsync(db, "jonas.brinkmann");
        await leitung.AusverkauftAsync(waffel.Id, true, A);
        (await gast.SeiteAsync(LiveVerteiler.Code(cup), A))!.Stellen.SelectMany(s => s.Speisen).Single(s => s.Id == waffel.Id).Ausverkauft.ShouldBeTrue();
    }

    [Fact]
    public async Task Menue_und_Ruheraum_erscheinen_nur_wenn_eingetragen_und_Eingaben_werden_geprueft()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var cup = await CupAsync(db);
        var leitung = await AlsAsync(db, "jonas.brinkmann");
        var ruhe = (await leitung.StellenAsync(cup, A))!.Single(s => s.Angaben.Art == Servicestellenart.Ruheraum);
        var stand = (await leitung.StellenAsync(cup, A))!.First(s => s.Angaben.Art == Servicestellenart.Verkauf);
        (await GrundcodeAsync(() => leitung.StelleAnlegenAsync(cup, new(Servicestellenart.Verkauf, "Eis", " ", null, null, null, null), A))).ShouldBe("STELLE_UNVOLLSTAENDIG");
        (await GrundcodeAsync(() => leitung.SpeiseAnlegenAsync(stand.Id, new("Eis", -1, Kostform.Vegan, null), A))).ShouldBe("SPEISE_UNVOLLSTAENDIG");
        (await GrundcodeAsync(() => leitung.SpeiseAnlegenAsync(ruhe.Id, new("Eis", 100, Kostform.Vegan, null), A))).ShouldBe("KEIN_STAND");
        (await GrundcodeAsync(() => leitung.StelleAendernAsync(stand.Id, stand.Angaben with { Art = Servicestellenart.Ruheraum }, A))).ShouldBe("SPEISEN_VORHANDEN");

        await leitung.StelleEntfernenAsync(ruhe.Id, A);
        (await GastserviceDienst.PunkteAsync(db, cup, A)).Select(p => p.Ruf).ShouldBe(["Hier Fundbüro!", "Hier unser Menü!", "Hier Antrag ausfüllen!"]);
        var auswaerts = await db.Q<Veranstaltung>().Where(v => v.OrganisationId != null).Select(v => v.Id).FirstAsync(A);
        (await GastserviceDienst.PunkteAsync(db, auswaerts, A)).ShouldBeEmpty();
    }
}
