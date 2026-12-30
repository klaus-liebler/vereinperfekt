using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>
/// Beitragslauf mit den Demodaten. Jeder Test nimmt ein eigenes Halbjahr oder rollt zurück, damit sich die Tests nicht stören; andere Testklassen
/// legen währenddessen Mitglieder an, deshalb zählen hier nur die Familien der Demodaten.
/// </summary>
public class BeitragsDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<Guid> MitNameAsync(PostgresDatenbank db, string vorname, string nachname) =>
        await db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == vorname && n.Nachname == nachname).Select(n => n.PersonId).SingleAsync(A);

    private static async Task<BeitragsDienst> DienstAsync(PostgresDatenbank db, string kennung)
    {
        var wer = new FesteAusfuehrung(await PersonAsync(db, kennung));
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        return new(db, wer, zeit, new ZahlungsDienst(db, wer, zeit, new Postausgang(db, wer, zeit)));
    }

    private static long Fuer(Beitragsvorschau v, string mitglied) =>
        v.Zahler.SelectMany(z => z.Posten).Where(p => p.Mitglied == mitglied).Sum(p => p.Posten.BetragCent);

    [Fact]
    public async Task Rechte_Kasse_fuehrt_Vorstand_liest_andere_nichts()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        (await (await DienstAsync(db, "bernd.albers")).DarfFuehrenAsync(A)).Erlaubt.ShouldBeTrue();
        var vorstand = await DienstAsync(db, "ute.hoffmann");
        (await vorstand.DarfLesenAsync(A)).Erlaubt.ShouldBeTrue();
        // Den Grund einer Ermäßigung sieht nur die Kasse (Q-26).
        (await Should.ThrowAsync<FachlicherFehler>(async () => await vorstand.PersonAsync(await MitNameAsync(db, "Elif", "Demir"), A))).Grundcode.ShouldBe("NICHT_KASSENWART");
        foreach (var kennung in new[] { "lena.kemper", "petra.lohmann", "anna.brinkmann" })
        {
            var fremd = await DienstAsync(db, kennung);
            (await Should.ThrowAsync<FachlicherFehler>(() => fremd.VorschauAsync(Heute, A))).Grundcode.ShouldBe("KEINE_KASSE");
            (await Should.ThrowAsync<FachlicherFehler>(() => fremd.VorlegenAsync(Heute, Heute, A))).Grundcode.ShouldBe("NICHT_KASSENWART");
        }
    }

    [Fact]
    public async Task Trockenlauf_rechnet_Alter_Status_Abteilung_Familie_und_speichert_nichts()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = await DienstAsync(db, "bernd.albers");
        var v = await dienst.VorschauAsync(new(2027, 2, 1), A);
        (v.Zeitraum.Von, v.Zeitraum.Bis, v.Zeitraum.Text).ShouldBe((new(2027, 1, 1), new(2027, 6, 30), "1. Halbjahr 2027"));

        // Jonas zahlt für sich, Anna (eingetragen) und beide Kinder: 60 + 60 + 12 + 30 + 30 + 6 = 198 €, gedeckelt auf 120 € im Halbjahr.
        var jonas = v.Zahler.Single(z => z.Name == "Brinkmann, Jonas");
        jonas.Posten.Select(p => p.Mitglied).Distinct().ShouldBe(["Brinkmann, Jonas", "Brinkmann, Anna", "Brinkmann, Ida", "Brinkmann, Mats"]);
        jonas.Posten.Where(p => p.Posten.Art != Positionsart.FamilieHoechstens).Sum(p => p.Posten.BetragCent).ShouldBe(19800);
        jonas.SummeCent.ShouldBe(12000);
        Fuer(v, "Demir, Elif").ShouldBe((6000 + 1200) / 2);     // Studium 50 %
        Fuer(v, "Wöstmann, Jan").ShouldBe(2400);                // passiv
        Fuer(v, "Albers, Bernd").ShouldBe(0);                   // Ehrenmitglied
        v.Zahler.Any(z => z.Name == "Yilmaz, Derya" && z.Posten.Any(p => p.Mitglied == "Yilmaz, Emir")).ShouldBeTrue();
        v.Abweichungen.ShouldContain(a => a.Name == "Feldkamp, Lukas" && a.Text == "niemand bekannt, der zahlt");
        v.Zahler.SelectMany(z => z.Posten).ShouldAllBe(p => !p.Posten.Text.Contains("Studium"));

        // Olaf ist zum Jahresende 2025 ausgetreten: im ersten Halbjahr 2025 dabei, 2026 nicht mehr.
        Fuer(await dienst.VorschauAsync(new(2025, 3, 1), A), "Kortmann, Olaf").ShouldBe(6000);
        Fuer(await dienst.VorschauAsync(new(2026, 3, 1), A), "Kortmann, Olaf").ShouldBe(0);
        // Ida ist zum 01.09.2025 eingetreten: vier angefangene Monate und Aufnahmegebühr.
        (await dienst.VorschauAsync(new(2025, 12, 1), A)).Zahler.SelectMany(z => z.Posten).Where(p => p.Mitglied == "Brinkmann, Ida" && p.Posten.Art != Positionsart.FamilieHoechstens)
            .Select(p => (p.Posten.Text, p.Posten.BetragCent)).ShouldBe([("Grundbeitrag, 4 Monate", 2000L), ("Schach, 4 Monate", 400L), ("Aufnahmegebühr", 1000L)]);
        (await dienst.LaeufeAsync(A)).ShouldNotContain(l => l.Zeitraum == "1. Halbjahr 2027");
        (await Should.ThrowAsync<FachlicherFehler>(() => dienst.VorschauAsync(new(2024, 12, 31), A))).Grundcode.ShouldBe("KEINE_ORDNUNG");
    }

    [Fact]
    public async Task Vier_Augen_Forderungen_Nachlauf_und_Storno()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var kasse = await DienstAsync(db, "bernd.albers");
        var vorstand = await DienstAsync(db, "ute.hoffmann");
        DateOnly halbjahr = new(2028, 1, 1), faellig = new(2028, 2, 1);
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.VorlegenAsync(halbjahr, Heute.AddDays(-1), A))).Grundcode.ShouldBe("FAELLIG_VERGANGEN");

        // Verworfener Lauf: nichts gefordert, danach geht ein neuer; zwei offene gleichzeitig gehen nicht.
        var (erster, _) = await kasse.VorlegenAsync(halbjahr, faellig, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.VorlegenAsync(halbjahr, faellig, A))).Grundcode.ShouldBe("LAUF_OFFEN");
        await kasse.VerwerfenAsync(erster, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => vorstand.FreigebenAsync(erster, "", A))).Grundcode.ShouldBe("LAUF_ERLEDIGT");

        var (id, _) = await kasse.VorlegenAsync(halbjahr, faellig, A);
        var gesehen = (await vorstand.LaufAsync(id, A))!;
        gesehen.DarfFreigeben.Erlaubt.ShouldBeTrue();
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.FreigebenAsync(id, gesehen.Vorschau!.Pruefwert, A))).Grundcode.ShouldBe("VIER_AUGEN");

        // Ändert sich zwischen Ansehen und Freigeben etwas, wird nicht freigegeben.
        var hannah = await MitNameAsync(db, "Hannah", "Ostendorf");
        var ute = await PersonAsync(db, "ute.hoffmann");
        await kasse.ZahlerSetzenAsync(hannah, ute, A);
        (await Should.ThrowAsync<FachlicherFehler>(() => vorstand.FreigebenAsync(id, gesehen.Vorschau!.Pruefwert, A))).Grundcode.ShouldBe("ZWISCHENZEITLICH_GEAENDERT");
        db.ChangeTracker.Clear();

        var neu = (await vorstand.LaufAsync(id, A))!.Vorschau!;
        await vorstand.FreigebenAsync(id, neu.Pruefwert, A);
        var lauf = (await kasse.LaufAsync(id, A))!;
        lauf.Lauf.ShouldSatisfyAllConditions(l => l.Stand.ShouldBe(Laufstand.Freigegeben), l => l.FreigegebenVon.ShouldBe("Hoffmann, Ute"),
            l => l.SummeCent.ShouldBe(neu.SummeCent), l => l.Forderungen.ShouldBe(neu.Zahler.Count));
        lauf.Forderungen.Select(f => f.Nummer).ShouldBe(Enumerable.Range(lauf.Forderungen[0].Nummer, lauf.Forderungen.Count));
        var jonas = lauf.Forderungen.Single(f => f.Zahler == "Brinkmann, Jonas");
        (jonas.SummeCent, jonas.Faellig).ShouldBe((12000, faellig));

        // Nachlauf: Die Familie ist abgerechnet und taucht nicht noch einmal auf; nach einem Storno wieder vollständig.
        Fuer(await kasse.VorschauAsync(halbjahr, A), "Brinkmann, Jonas").ShouldBe(0);
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.StornierenAsync(jonas.Id, " ", A))).Grundcode.ShouldBe("GRUND_FEHLT");
        (await Should.ThrowAsync<FachlicherFehler>(() => vorstand.StornierenAsync(jonas.Id, "falsch", A))).Grundcode.ShouldBe("NICHT_KASSENWART");
        await kasse.StornierenAsync(jonas.Id, "Falscher Zahler", A);
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.StornierenAsync(jonas.Id, "noch einmal", A))).Grundcode.ShouldBe("SCHON_STORNIERT");
        (await kasse.VorschauAsync(halbjahr, A)).Zahler.Single(z => z.Name == "Brinkmann, Jonas").SummeCent.ShouldBe(12000);
        (await kasse.LaufAsync(id, A))!.Lauf.SummeCent.ShouldBe(neu.SummeCent - 12000);
    }

    [Fact]
    public async Task Rueckwirkende_Aenderungen_verrechnet_der_naechste_Lauf()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var transaktion = await db.Database.BeginTransactionAsync(A);   // wird nicht übernommen
        var kasse = await DienstAsync(db, "bernd.albers");
        var (elif, ute) = (await MitNameAsync(db, "Elif", "Demir"), await PersonAsync(db, "ute.hoffmann"));
        DateOnly erstes = new(2034, 1, 1), zweites = new(2034, 7, 1);
        long Von(Beitragsvorschau v, bool nach) => v.Zahler.SelectMany(z => z.Posten).Where(p => p.Posten.PersonId == elif && p.Posten.LeistungAb is not null == nach).Sum(p => p.Posten.BetragCent);
        async Task AbrechnenAsync(DateOnly tag)
        {
            var v = await kasse.VorschauAsync(tag, A);
            var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(ute), TimeProvider.System);
            var lauf = new Beitragslauf { Von = v.Zeitraum.Von, Bis = v.Zeitraum.Bis, Faellig = v.Zeitraum.Bis };
            lauf.AngelegtVon(vorgang);
            (lauf.FreigegebenDurch, lauf.FreigegebenDurchId) = (vorgang, vorgang.Id);
            db.Add(lauf);
            var nummer = await db.Q<Forderung>().MaxAsync(f => (int?)f.Nummer, A) ?? 0;
            foreach (var z in v.Zahler)
            {
                var f = new Forderung { Nummer = ++nummer, ZahlerPersonId = z.PersonId, Faellig = lauf.Faellig, BeitragslaufId = lauf.Id };
                f.Durch(vorgang);
                db.Add(f);
                db.AddRange(z.Posten.Select(p => new Forderungsposition { ForderungId = f.Id, PersonId = p.Posten.PersonId, EinheitId = p.Posten.EinheitId, Art = p.Posten.Art, BetragCent = p.Posten.BetragCent, Text = p.Posten.Text, LeistungAb = p.Posten.LeistungAb }));
            }

            await db.SaveChangesAsync(A);
        }

        await AbrechnenAsync(erstes);
        (await kasse.VorschauAsync(erstes, A)).Zahler.ShouldBeEmpty();

        // Ermäßigung nachträglich eingetragen: im selben Halbjahr nur ein Guthaben, im nächsten abgezogen und danach erledigt
        await kasse.ErmaessigungSetzenAsync(elif, Ermaessigungsart.Haertefall, 50, erstes, new(2034, 6, 30), A);
        var nachlauf = await kasse.VorschauAsync(erstes, A);
        nachlauf.Zahler.ShouldBeEmpty();
        nachlauf.Hinweise.ShouldContain(h => h.PersonId == elif && h.Text.StartsWith("Guthaben", StringComparison.Ordinal));
        var naechster = await kasse.VorschauAsync(zweites, A);
        (Von(naechster, false), Von(naechster, true)).ShouldBe((7200, -3600));
        naechster.Zahler.SelectMany(z => z.Posten).Where(p => p.Posten.LeistungAb is not null).ShouldAllBe(p => p.Posten.PersonId == elif && p.Posten.Text == "Ermäßigung, Nachberechnung 1. Halbjahr 2034");
        await AbrechnenAsync(zweites);
        (await kasse.VorschauAsync(zweites, A)).ShouldSatisfyAllConditions(v => v.Zahler.ShouldBeEmpty(), v => v.Hinweise.ShouldNotContain(h => h.PersonId == elif));
    }

    [Fact]
    public async Task Auskunft_im_Online_Antrag_ohne_Anmeldung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var wer = new FesteAusfuehrung(null);
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        var dienst = new BeitragsDienst(db, wer, zeit, new ZahlungsDienst(db, wer, zeit, new Postausgang(db, wer, zeit)));
        var schach = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == "Schach").Select(e => e.EinheitId).SingleAsync(A);
        var b = (await dienst.AuskunftAsync(9, [schach], A))!;
        b.Zeilen.Select(z => (z.Text, z.BetragCent)).ShouldBe([("Grundbeitrag", 6000L), ("Schach", 1200L)]);
        (b.JahresbetragCent, b.AufnahmegebuehrCent, b.FamilieHoechstensCent).ShouldBe((7200, 1000, 24000));
        b.Ermaessigt.Single(e => e.Grund == "Studium").JahresbetragCent.ShouldBe(3600);
        b.Ermaessigt.ShouldNotContain(e => e.Grund == "Härtefall");
        (await dienst.AuskunftAsync(30, [], A))!.JahresbetragCent.ShouldBe(12000);
        (await dienst.AuskunftAsync(-1, [], A)).ShouldBeNull();
    }

    [Fact]
    public async Task Ermaessigung_laeuft_ab_und_Saetze_gelten_ab_Datum()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var kasse = await DienstAsync(db, "bernd.albers");
        await using var transaktion = await db.Database.BeginTransactionAsync(A);   // wird nicht übernommen
        var sophie = await MitNameAsync(db, "Sophie", "Terhorst");
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.ErmaessigungSetzenAsync(sophie, Ermaessigungsart.Ausbildung, null, new(2030, 1, 1), null, A))).Grundcode.ShouldBe("ABLAUF_FEHLT");
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.ErmaessigungSetzenAsync(sophie, Ermaessigungsart.Haertefall, null, new(2030, 1, 1), new(2031, 1, 1), A))).Grundcode.ShouldBe("PROZENT_UNGUELTIG");
        await kasse.ErmaessigungSetzenAsync(sophie, Ermaessigungsart.Haertefall, 75, new(2030, 1, 1), new(2030, 6, 30), A);
        Fuer(await kasse.VorschauAsync(new(2030, 1, 1), A), "Terhorst, Sophie").ShouldBe(1500);
        var danach = await kasse.VorschauAsync(new(2030, 7, 1), A);
        Fuer(danach, "Terhorst, Sophie").ShouldBe(6000);
        danach.Hinweise.ShouldContain(h => h.Name == "Terhorst, Sophie");

        // Neue Altersstufe ab 2031, vorher bleibt alles beim Alten
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        await kasse.SatzSetzenAsync(verein, Mitgliedsstatus.Aktiv, 18, 15000, new(2031, 1, 1), A);
        Fuer(await kasse.VorschauAsync(new(2030, 7, 1), A), "Terhorst, Sophie").ShouldBe(6000);
        Fuer(await kasse.VorschauAsync(new(2031, 1, 1), A), "Terhorst, Sophie").ShouldBe(7500);
        await kasse.ZahlerSetzenAsync(sophie, await PersonAsync(db, "ute.hoffmann"), A);
        (await kasse.PersonAsync(sophie, A))!.Zahler.ShouldBe("Hoffmann, Ute");
        (await Should.ThrowAsync<FachlicherFehler>(async () => await kasse.ZahlerSetzenAsync(sophie, await MitNameAsync(db, "Mats", "Brinkmann"), A))).Grundcode.ShouldBe("ZAHLER_MINDERJAEHRIG");
    }

    [Fact]
    public async Task Ermaessigung_gilt_fuer_die_gewaehlten_Beitragsteile_ab_Datum_auch_im_Haertefall()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var kasse = await DienstAsync(db, "bernd.albers");
        await using var transaktion = await db.Database.BeginTransactionAsync(A);   // wird nicht übernommen
        var elif = await MitNameAsync(db, "Elif", "Demir");
        // Ohne Festlegung gelten alle Teile: 60 € Grundbeitrag und 12 € Abteilung im Halbjahr, Studium 50 %
        (await kasse.OrdnungAsync(new(2026, 1, 1), A)).Ermaessigungen.ShouldAllBe(r => r.Teile.Count == 3);
        long Elif(Beitragsvorschau v) => v.Zahler.SelectMany(z => z.Posten).Where(p => p.Posten.PersonId == elif).Sum(p => p.Posten.BetragCent);
        Elif(await kasse.VorschauAsync(new(2027, 1, 1), A)).ShouldBe(3600);

        await kasse.ErmaessigungRegelnAsync(Ermaessigungsart.Studium, 50, [Beitragsteil.Grundbeitrag], new(2027, 1, 1), A);
        Elif(await kasse.VorschauAsync(new(2027, 1, 1), A)).ShouldBe(3000 + 1200);
        Elif(await kasse.VorschauAsync(new(2026, 1, 1), A)).ShouldBe(3600);      // vorher unverändert
        var regel = (await kasse.OrdnungAsync(new(2027, 1, 1), A)).Ermaessigungen.Single(r => r.Art == Ermaessigungsart.Studium);
        (regel.Prozent, regel.Teile.Single()).ShouldBe((50, Beitragsteil.Grundbeitrag));

        await kasse.ErmaessigungSetzenAsync(elif, Ermaessigungsart.Haertefall, 100, new(2029, 1, 1), new(2029, 12, 31), A);
        await kasse.ErmaessigungRegelnAsync(Ermaessigungsart.Haertefall, 0, [Beitragsteil.Abteilungen], new(2029, 1, 1), A);
        Elif(await kasse.VorschauAsync(new(2029, 1, 1), A)).ShouldBe(6000);
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.ErmaessigungRegelnAsync(Ermaessigungsart.Studium, 50, [], new(2027, 1, 1), A))).Grundcode.ShouldBe("TEIL_FEHLT");
        var vorstand = await DienstAsync(db, "ute.hoffmann");
        (await Should.ThrowAsync<FachlicherFehler>(() => vorstand.ErmaessigungRegelnAsync(Ermaessigungsart.Studium, 50, [Beitragsteil.Grundbeitrag], new(2027, 1, 1), A)))
            .Grundcode.ShouldBe("NICHT_KASSENWART");
    }
}
