using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Adapters.Mocks;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Eigene Beiträge mit GiroCode und Online-Zahlung über den Testanbieter. Jeder Test fordert einen eigenen Betrag ohne Beitragslauf.</summary>
public class OnlinezahlungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly FesteZeit Zeit = new(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));

    private readonly MockZahlungsanbieter mock = new();

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static Uri Rueckkehr(Guid id) => new($"https://verein.example.org/beitraege?zahlung={id}");

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private async Task<(ZahlungsDienst Zahlungen, OnlinezahlungsDienst Online)> DiensteAsync(PostgresDatenbank db, string? kennung)
    {
        var wer = new FesteAusfuehrung(kennung is null ? null : await PersonAsync(db, kennung));
        return (new(db, wer, Zeit, new Postausgang(db, wer, Zeit)), new(db, wer, Zeit, [mock]));
    }

    private static async Task<Guid> ForderungAsync(PostgresDatenbank db, string kennung, long cent)
    {
        var person = await PersonAsync(db, kennung);
        var f = new Forderung { Nummer = (await db.Q<Forderung>().MaxAsync(x => (int?)x.Nummer, A) ?? 0) + 1, ZahlerPersonId = person, Faellig = new(2027, 1, 15) };
        f.Durch(db.NeuerVorgang("Test", new FesteAusfuehrung(null), Zeit));
        db.Add(f);
        db.Add(new Forderungsposition { ForderungId = f.Id, PersonId = person, Art = Positionsart.Grundbeitrag, BetragCent = cent, Text = "Grundbeitrag" });
        await db.SaveChangesAsync(A);
        return f.Id;
    }

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public async Task Online_bezahlen_bucht_genau_einmal_und_erstattet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var forderung = await ForderungAsync(db, "lena.kemper", 4321);
        var (kasse, kasseOnline) = await DiensteAsync(db, "bernd.albers");
        var (lena, online) = await DiensteAsync(db, "lena.kemper");

        // Ohne Freischaltung geht nichts, und freischalten darf nur die Kasse.
        (await GrundcodeAsync(() => online.BeginnenAsync(forderung, Onlinezahlart.PayPal, Rueckkehr, A))).ShouldBe("ZAHLART_UNMOEGLICH");
        (await GrundcodeAsync(() => online.SchaltenAsync(Zahlungszweck.Beitrag, Onlinezahlart.PayPal, mock.Name, true, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => kasseOnline.SchaltenAsync(Zahlungszweck.Spende, Onlinezahlart.Wero, mock.Name, true, A))).ShouldBe("ZAHLART_UNMOEGLICH");
        await kasseOnline.SchaltenAsync(Zahlungszweck.Beitrag, Onlinezahlart.PayPal, mock.Name, true, A);
        (await online.ZahlartenAsync(Zahlungszweck.Beitrag, A)).ShouldBe([Onlinezahlart.PayPal]);

        // Nur die eigene Forderung; ein zweiter Klick führt zur selben Zahlung.
        var (_, fremd) = await DiensteAsync(db, "petra.lohmann");
        (await GrundcodeAsync(() => fremd.BeginnenAsync(forderung, Onlinezahlart.PayPal, Rueckkehr, A))).ShouldBe("FORDERUNG_UNBEKANNT");
        var seite = await online.BeginnenAsync(forderung, Onlinezahlart.PayPal, Rueckkehr, A);
        (await online.BeginnenAsync(forderung, Onlinezahlart.PayPal, Rueckkehr, A)).ShouldBe(seite);
        var o = await db.Q<Onlinezahlung>().AsNoTracking().SingleAsync(x => x.ForderungId == forderung, A);

        // Abgebrochen: nichts gebucht, ein neuer Versuch bekommt eine neue Zahlung.
        mock.Setzen(o.Referenz!, Anbieterstand.Abgebrochen);
        (await online.AbgleichenAsync(o.Id, A)).ShouldBe(Anbieterstand.Abgebrochen);
        (await online.BeginnenAsync(forderung, Onlinezahlart.PayPal, Rueckkehr, A)).ShouldNotBe(seite);
        o = await db.Q<Onlinezahlung>().AsNoTracking().SingleAsync(x => x.ForderungId == forderung && x.BeendetDurchId == null, A);

        // Bezahlt: gleichzeitige Rückkehr und Abgleich buchen zusammen einmal.
        (await online.AbgleichenAsync(o.Id, A)).ShouldBe(Anbieterstand.Offen);
        mock.Setzen(o.Referenz!, Anbieterstand.Bezahlt);
        await using var db2 = t.Neu();
        var (_, automatik) = await DiensteAsync(db2, null);
        await Task.WhenAll(online.AbgleichenAsync(o.Id, A), automatik.AlleAbgleichenAsync(A));
        (await online.AbgleichenAsync(o.Id, A)).ShouldBe(Anbieterstand.Bezahlt);
        (await db.Q<Zahlung>().Where(z => z.ForderungId == forderung).Select(z => z.BetragCent).ToListAsync(A)).ShouldBe([4321]);
        (await lena.MeineAsync(A)).Single(b => b.Forderung.Id == forderung).Forderung.Stand.ShouldBe(Forderungsstand.Bezahlt);
        (await GrundcodeAsync(() => online.BeginnenAsync(forderung, Onlinezahlart.PayPal, Rueckkehr, A))).ShouldBe("SCHON_BEZAHLT");

        // Erstattung in Teilen, nie mehr als gezahlt
        (await GrundcodeAsync(() => online.ErstattenAsync(o.Id, 100, A))).ShouldBe("NICHT_KASSENWART");
        await kasseOnline.ErstattenAsync(o.Id, 1000, A);
        (await GrundcodeAsync(() => kasseOnline.ErstattenAsync(o.Id, 3322, A))).ShouldBe("BETRAG_UNGUELTIG");
        mock.Erstattet.ShouldBe(1000);
        (await kasse.ForderungenAsync(false, A)).Single(f => f.Id == forderung).OffenCent.ShouldBe(1000);

        (await kasseOnline.ErstattbareAsync(A)).Single(e => e.ForderungId == forderung).RestCent.ShouldBe(3321);
        (await GrundcodeAsync(() => online.ErstattbareAsync(A))).ShouldBe("KEINE_KASSE");

        // Rückbuchung meldet der Anbieter; mehrere Meldungen und der tägliche Abgleich buchen sie einmal
        async Task<long[]> Gebucht() => await db.Q<Zahlung>().Where(z => z.ForderungId == forderung).OrderBy(z => z.Id).Select(z => z.BetragCent).ToArrayAsync(A);
        mock.Zurueckbuchen(o.Referenz!, 3321);
        await using var db3 = t.Neu();
        var (_, meldung) = await DiensteAsync(db3, null);   // die Meldung kommt ohne Anmeldung
        await Task.WhenAll(meldung.MeldungAsync(mock.Name, o.Referenz!, A), automatik.BezahlteAbgleichenAsync(A));
        (await automatik.BezahlteAbgleichenAsync(A)).ShouldBe(0);
        (await Gebucht()).ShouldBe([4321, -1000, -3321]);
        (await kasseOnline.ErstattbareAsync(A)).ShouldNotContain(e => e.ForderungId == forderung);

        // Hinweis nur für die Kasse und nur, solange die Forderung offen ist
        async Task<IReadOnlyList<ZuTun>> Hinweis(string kennung) => await OnlinezahlungsDienst.ZuTunAsync(db, new FesteAusfuehrung(await PersonAsync(db, kennung)), new(2026, 12, 19), A);
        (await Hinweis("bernd.albers")).ShouldHaveSingleItem().Text.ShouldContain("wieder offen: RE");
        (await Hinweis("lena.kemper")).ShouldBeEmpty();
        (await db.Q<Zahlung>().Where(z => z.ForderungId == forderung && z.BetragCent == -3321).Select(z => z.Vorgang.Art).SingleAsync(A)).ShouldBe("Online-Zahlung zurückgebucht");

        // Aufgehobene Rückbuchung und gescheiterte Erstattung kommen zurück
        mock.Zurueckbuchen(o.Referenz!, 0);
        mock.ErstattungenScheitern(o.Referenz!);
        (await automatik.BezahlteAbgleichenAsync(A)).ShouldBe(1);
        (await Gebucht()).Sum().ShouldBe(4321);
        (await Hinweis("bernd.albers")).ShouldBeEmpty();

        // Beim Anbieter schon erstattet, die Antwort ging verloren: übernehmen statt noch einmal erstatten
        await mock.ErstattenAsync(o.Referenz!, 500, "verloren", A);
        (await GrundcodeAsync(() => kasseOnline.ErstattenAsync(o.Id, 500, A))).ShouldBe("STAND_GEAENDERT");
        (mock.Erstattet, (await Gebucht()).Sum()).ShouldBe((500, 3821));

        // Kennt der Anbieter die Zahlung nicht mehr als bezahlt, ändert sich nichts von selbst
        mock.Setzen(o.Referenz!, Anbieterstand.Abgebrochen);
        (await automatik.BezahlteAbgleichenAsync(A)).ShouldBe(0);

        await kasseOnline.SchaltenAsync(Zahlungszweck.Beitrag, Onlinezahlart.PayPal, mock.Name, false, A);
        (await online.ZahlartenAsync(Zahlungszweck.Beitrag, A)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Meine_Beitraege_zeigen_Ueberweisung_oder_Einzug_und_nie_fremde()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ohneMandat = await ForderungAsync(db, "petra.lohmann", 1234);
        var mitMandat = await ForderungAsync(db, "ute.hoffmann", 1500);
        var (petra, _) = await DiensteAsync(db, "petra.lohmann");
        var b = (await petra.MeineAsync(A)).Single(x => x.Forderung.Id == ohneMandat);
        b.Ueberweisung.ShouldNotBeNull().GiroCode.ShouldBe(
            $"BCD\n002\n1\nSCT\n\nSC26 Greven e. V.\nDE89370400440532013000\nEUR12.34\n\n\nBeitrag RE{b.Forderung.Nummer}");
        (await petra.MeineAsync(A)).ShouldNotContain(x => x.Forderung.Id == mitMandat);
        var (ute, _) = await DiensteAsync(db, "ute.hoffmann");
        var u = (await ute.MeineAsync(A)).Single(x => x.Forderung.Id == mitMandat);
        (u.Ueberweisung, u.Konto).ShouldBe((null, "DE… 5030"));
        var (niemand, _) = await DiensteAsync(db, null);
        (await GrundcodeAsync(() => niemand.MeineAsync(A))).ShouldBe("KEIN_ZUGRIFF");

        // Storniert verschwindet sie hier und stört den Einzug der anderen Tests nicht.
        var storno = new Forderungsstorno { ForderungId = mitMandat };
        storno.Durch(db.NeuerVorgang("Test", new FesteAusfuehrung(null), Zeit));
        db.Add(storno);
        await db.SaveChangesAsync(A);
        (await ute.MeineAsync(A)).ShouldNotContain(x => x.Forderung.Id == mitMandat);
    }
}
