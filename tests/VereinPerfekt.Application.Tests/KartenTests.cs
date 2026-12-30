using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Adapters.Mocks;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Karten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Karten;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Kartenverkauf, Abendkasse und Einlass (Modul 15).</summary>
public partial class KartenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly DateOnly Tag = Heute.AddDays(20);

    private static readonly DateTimeOffset Jetzt = new(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero);

    private static readonly DateTimeOffset Beginn = Kartenregeln.Beginn(Tag, new(19, 30));

    private readonly MockZahlungsanbieter anbieter = new();

    private sealed record Dienste(VeranstaltungsDienst V, SaalplanDienst S, KartenDienst K, KartenkaufDienst G, AbendkasseDienst A, EinlassDienst E, OnlinezahlungsDienst O, BuchhaltungsDienst B, BestellDienst D, DuplizierDienst Dup);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string? kennung, DateTimeOffset? um = null)
    {
        Guid? person = kennung is null ? null : await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(um ?? Jetzt));
        var post = new Postausgang(db, wer, zeit);
        var turniere = t.Turniere(db, person);
        var v = new VeranstaltungsDienst(db, wer, zeit, turniere, post);
        var z = new ZahlungsDienst(db, wer, zeit, post);
        var o = new OnlinezahlungsDienst(db, wer, zeit, [anbieter]);
        var d = new BestellDienst(db, zeit, post, o, new("https://verein.example.org"));
        var g = new KartenkaufDienst(db, wer, zeit, d, z, o, new PdfErzeuger());
        var b = new BuchhaltungsDienst(db, wer, zeit);
        return new(v, new(db, wer, zeit, turniere), new(db, wer, zeit, v), g, new(db, wer, zeit, v, g, b), new(db, zeit), o, b, d, new(db, wer, zeit, v, Testdatenbank.Feldschutz));
    }

    private static Uri Zurueck(Guid id) => new($"https://verein.example.org/karten/bestellung/x?zahlung={id}");

    private static Kaufentwurf Kauf(string mail, Zahlweg weg, params Kartenwunsch[] karten) => new("Mara Beispiel", $"{mail}@verein.example.org", weg, karten);

    private static async Task<List<Postausgangseintrag>> MailsAsync(PostgresDatenbank db, string mail) =>
        await db.Q<Postausgangseintrag>().AsNoTracking().Where(p => p.Adresse == $"{mail}@verein.example.org").OrderBy(p => p.Vorgang.Zeitpunkt).ThenBy(p => p.Id).ToListAsync(A);

    [GeneratedRegex(@"/karten/bestellung/(\S+)")]
    private static partial Regex Link();

    private async Task<Guid> PlanAsync(PostgresDatenbank db, string name)
    {
        var s = (await AlsAsync(db, "jonas.brinkmann")).S;
        var id = (await s.AnlegenAsync(name, A)).Id;
        await s.BlockAsync(id, new("Parkett", "1", 2, 6, GangNach: 3), A);
        await s.BlockAsync(id, new("Empore", "A", 1, 4), A);
        return id;
    }

    /// <summary>Offener Verkauf; mit Saalplan „Parkett“ zu 12 € (ermäßigt 8 €) und „Empore“ zu 9 €, sonst freie Platzwahl zu 10 €.</summary>
    private async Task<(Guid Id, string Code, List<Platz> Plaetze, Dictionary<string, Guid> Preis)> VerkaufAsync(PostgresDatenbank db, string name, Guid? plan = null, int kontingent = 5)
    {
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), new FesteZeit(Jetzt));
        var kasse = new Barkasse { Name = $"Kasse {name}" };
        kasse.AngelegtVon(vorgang);
        db.Add(kasse);
        if (await db.Q<Buchungskategorie>().FirstOrDefaultAsync(k => k.Name == "Eintritte" && k.BeendetDurchId == null, A) is not { } kategorie)
        {
            kategorie = new Buchungskategorie { Name = "Eintritte", Sphaere = Sphaere.Zweckbetrieb };
            kategorie.AngelegtVon(vorgang);
            db.Add(kategorie);
        }

        await db.SaveChangesAsync(A);
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == "SC26 Greven").Select(e => e.EinheitId).SingleAsync(A);
        var v = (await jonas.V.AnlegenAsync(new(verein, name, "Auentaler Bühne", Tag, new(19, 30)), A)).Id;
        var angaben = new Verkaufsangaben(name, new(19, 30), new(18, 30), plan, plan is null ? kontingent : null, null, Beginn.AddHours(-2), true, 30, kategorie.Id, kasse.Id, null, "Höranlage im Parkett");
        var id = (await jonas.K.AnlegenAsync(v, angaben, A)).Id;
        (await GrundcodeAsync(() => jonas.K.AendernAsync(id, angaben with { VerkaufAb = Jetzt.AddDays(-1) }, A))).ShouldBe("PREIS_FEHLT");
        var gruppen = (await jonas.K.AnsichtAsync(id, A)).Gruppen.ToDictionary(g => g.Name, g => g.Id);
        await jonas.K.PreiseSpeichernAsync(id, plan is null
            ? [new(null, Kartenart.Normal, "Eintritt", 1000), new(null, Kartenart.Begleitung, "Begleitperson", 0), new(null, Kartenart.Freikarte, "Ehrengast", 0)]
            : [new(gruppen["Parkett"], Kartenart.Normal, "Erwachsene", 1200), new(gruppen["Parkett"], Kartenart.Ermaessigt, "Schüler", 800), new(gruppen["Empore"], Kartenart.Normal, "Erwachsene", 900), new(null, Kartenart.Begleitung, "Begleitperson", 0)], A);
        await jonas.K.AendernAsync(id, angaben with { VerkaufAb = Jetzt.AddDays(-1) }, A);
        var preise = await db.Q<Kartenpreis>().Where(p => p.KartenverkaufId == id && p.BeendetDurchId == null).ToListAsync(A);
        return (id, LiveVerteiler.Code(id), plan is null ? [] : [.. (await jonas.S.AnsichtAsync(plan.Value, A)).Plaetze],
            preise.ToDictionary(p => p.PlatzgruppeId is { } g && g == gruppen["Empore"] ? $"Empore {p.Name}" : p.Name, p => p.Id));
    }

    [Fact]
    public async Task Saalplan_entsteht_aus_Bloecken_und_jede_Reihe_gibt_es_einmal()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var plan = await PlanAsync(db, "Saal Block");
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var a = await jonas.S.AnsichtAsync(plan, A);
        a.Plaetze.Count.ShouldBe(16);
        a.Plaetze.Where(p => p.Reihe == "2").Select(p => p.X).ShouldBe([0, 1, 2, 4, 5, 6]);
        a.Plaetze.Where(p => p.Reihe == "A").ShouldAllBe(p => p.Y == 3);   // eine Zeile Abstand zum Parkett
        (await GrundcodeAsync(() => jonas.S.BlockAsync(plan, new("Parkett", "2", 1, 3), A))).ShouldBe("REIHE_DOPPELT");
        (await GrundcodeAsync(() => jonas.S.BlockAsync(plan, new("Parkett", "3", 1, 3, GangNach: 3), A))).ShouldBe("BLOCK_UNGUELTIG");
        await jonas.S.PlaetzeAendernAsync(plan, [a.Plaetze[0].Id], Platzart.Rollstuhl, true, A);
        await jonas.S.PlaetzeEntfernenAsync(plan, [a.Plaetze[1].Id], A);
        a = await jonas.S.AnsichtAsync(plan, A);
        (a.Plaetze.Count, a.Plaetze[0].Art, a.Plaetze[0].AmAusgang).ShouldBe((15, Platzart.Rollstuhl, true));
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "anna.brinkmann")).S.ListeAsync(A))).ShouldBe("KEINE_TURNIERLEITUNG");
    }

    [Fact]
    public async Task Online_bezahlt_heisst_Karten_mit_Code_und_Mail()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (id, code, plaetze, preis) = await VerkaufAsync(db, "Konzert Online", await PlanAsync(db, "Saal Online"));
        await (await AlsAsync(db, "bernd.albers")).O.SchaltenAsync(Zahlungszweck.Ticket, Onlinezahlart.PayPal, anbieter.Name, true, A);
        var vorher = (await (await AlsAsync(db, "bernd.albers")).B.JahrAsync(Heute.Year, A)).Zeilen.FirstOrDefault(z => z.Kategorie == "Eintritte")?.EinnahmenCent ?? 0;
        var gast = await AlsAsync(db, null);
        var angebot = (await gast.G.AngebotAsync(code, A))!;
        (angebot.Frei, angebot.Offen.Erlaubt, angebot.Zahlwege.Contains(Zahlweg.Online)).ShouldBe((16, true, true));

        // Falscher Bereich, doppelter Platz, Begleitung allein, Adresse ohne Punkt
        (await GrundcodeAsync(() => gast.G.BestellenAsync(code, Kauf("online", Zahlweg.Online, new Kartenwunsch(plaetze[0].Id, preis["Empore Erwachsene"])), A))).ShouldBe("PREIS_UNBEKANNT");
        (await GrundcodeAsync(() => gast.G.BestellenAsync(code, Kauf("online", Zahlweg.Online, new Kartenwunsch(plaetze[0].Id, preis["Erwachsene"]), new Kartenwunsch(plaetze[0].Id, preis["Schüler"])), A))).ShouldBe("PLATZ_FEHLT");
        (await GrundcodeAsync(() => gast.G.BestellenAsync(code, Kauf("online", Zahlweg.Online, new Kartenwunsch(plaetze[0].Id, preis["Begleitperson"])), A))).ShouldBe("AUSWAHL");
        (await GrundcodeAsync(() => gast.G.BestellenAsync(code, Kauf("online", Zahlweg.Online) with { Mail = "a@b" }, A))).ShouldBe("MAIL");

        var seite = (await gast.G.BestellenAsync(code, Kauf("online", Zahlweg.Online, new Kartenwunsch(plaetze[0].Id, preis["Erwachsene"]), new Kartenwunsch(plaetze[1].Id, preis["Schüler"])), A)).Wert;
        (await db.Q<Bestellung>().CountAsync(b => b.Mail == "online@verein.example.org", A)).ShouldBe(1);   // abgelehnte Versuche hinterlassen nichts
        (await MailsAsync(db, "online")).ShouldBeEmpty();   // erst mit den Karten
        var m = (await gast.G.MeineAsync(seite, A))!;
        (m.Karten.Count(k => k.Code is null), m.FreiAb, m.Offen.Single().Forderung.OffenCent).ShouldBe((2, Jetzt.AddMinutes(15), 2000));
        (await GrundcodeAsync(() => gast.G.PdfAsync(seite, A))).ShouldBe("KEINE_KARTEN");
        (await gast.G.AngebotAsync(code, A))!.Belegt.Count.ShouldBe(2);
        (await GrundcodeAsync(() => gast.G.BestellenAsync(code, Kauf("zweite", Zahlweg.VorOrt, new Kartenwunsch(plaetze[1].Id, preis["Schüler"])), A))).ShouldBe("PLATZ_VERGEBEN");

        // Zahlung läuft: länger gehalten, aber nicht abbestellbar
        var referenz = (await gast.G.BezahlenAsync(seite, Onlinezahlart.PayPal, Zurueck, A)).Segments[^1];
        anbieter.Auftrag(referenz)!.Verwendungszweck.ShouldStartWith("Bestellung RE");
        (await GrundcodeAsync(() => gast.G.AbbestellenAsync(seite, abbruch: A))).ShouldBe("ZAHLUNG_LAEUFT");
        await (await AlsAsync(db, null, Jetzt.AddMinutes(30))).G.AbgleichenAsync(A);
        (await gast.G.MeineAsync(seite, A))!.Karten.ShouldAllBe(k => !k.Ungueltig);

        anbieter.Setzen(referenz, Anbieterstand.Bezahlt);
        await gast.O.MeldungAsync(anbieter.Name, referenz, A);
        await gast.O.MeldungAsync(anbieter.Name, "tr_unbekannt", A);
        m = (await gast.G.MeineAsync(seite, A))!;
        (m.Karten.Count(k => k.Code is not null), m.FreiAb, m.Offen.Count, m.Abbestellen.Grundcode).ShouldBe((2, null, 0, "BEZAHLT"));
        m.Karten[1].Art.ShouldBe("ermäßigt");   // ohne Grund (Q-26)
        var mail = (await MailsAsync(db, "online")).ShouldHaveSingleItem();
        mail.Text.ShouldNotContain("Mara");
        (await gast.G.MeineAsync(Link().Match(mail.Text).Groups[1].Value, A)).ShouldNotBeNull();
        Encoding.Latin1.GetString(await gast.G.PdfAsync(seite, A)).ShouldContain("/Image");
        await gast.G.AbgleichenAsync(A);   // nichts mehr zu tun
        (await MailsAsync(db, "online")).Count.ShouldBe(1);

        // Jahresrechnung: Eintritt in der Kategorie des Verkaufs, nicht bei den Beiträgen
        var eintritte = (await (await AlsAsync(db, "bernd.albers")).B.JahrAsync(Heute.Year, A)).Zeilen.Single(z => z.Kategorie == "Eintritte");
        (eintritte.Sphaere, eintritte.EinnahmenCent).ShouldBe((Sphaere.Zweckbetrieb, vorher + 2000));
        (await (await AlsAsync(db, "jonas.brinkmann")).K.AnsichtAsync(id, A)).Stand.ShouldBe(new(16, 2, 0, 0, 2000));
    }

    [Fact]
    public async Task Unbezahlte_Plaetze_werden_frei_und_spaetes_Geld_geht_nicht_verloren()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (id, code, plaetze, preis) = await VerkaufAsync(db, "Konzert Spät", await PlanAsync(db, "Saal Spät"));
        await (await AlsAsync(db, "bernd.albers")).O.SchaltenAsync(Zahlungszweck.Ticket, Onlinezahlart.PayPal, anbieter.Name, true, A);
        var gast = await AlsAsync(db, null);
        async Task<(string Seite, string Referenz)> BeginnenAsync(string mail, Guid platz)
        {
            var seite = (await gast.G.BestellenAsync(code, Kauf(mail, Zahlweg.Online, new Kartenwunsch(platz, preis["Erwachsene"])), A)).Wert;
            return (seite, (await gast.G.BezahlenAsync(seite, Onlinezahlart.PayPal, Zurueck, A)).Segments[^1]);
        }

        var ohne = (await gast.G.BestellenAsync(code, Kauf("ohne", Zahlweg.Online, new Kartenwunsch(plaetze[0].Id, preis["Erwachsene"])), A)).Wert;
        var frei = await BeginnenAsync("platzfrei", plaetze[1].Id);
        var weg = await BeginnenAsync("platzweg", plaetze[2].Id);
        var spaeter = await AlsAsync(db, null, Jetzt.AddMinutes(61));
        await spaeter.G.AbgleichenAsync(A);
        (await gast.G.AngebotAsync(code, A))!.Belegt.ShouldBeEmpty();
        (await GrundcodeAsync(() => spaeter.G.BezahlenAsync(ohne, Onlinezahlart.PayPal, Zurueck, A))).ShouldBe("NICHTS_OFFEN");
        await spaeter.G.BestellenAsync(code, Kauf("schneller", Zahlweg.VorOrt, new Kartenwunsch(plaetze[2].Id, preis["Erwachsene"])), A);

        // Das Geld kommt doch noch: Ist der Platz frei, gilt er wieder; sonst gibt es genau eine Nachricht, und die Leitung sieht die Erstattung
        anbieter.Setzen(frei.Referenz, Anbieterstand.Bezahlt);
        anbieter.Setzen(weg.Referenz, Anbieterstand.Bezahlt);
        await spaeter.G.AbgleichenAsync(A);
        await spaeter.G.AbgleichenAsync(A);
        var wieder = (await spaeter.G.MeineAsync(frei.Seite, A))!.Karten.Single();
        (wieder.Ungueltig, wieder.Code is not null).ShouldBe((false, true));
        (await spaeter.G.MeineAsync(weg.Seite, A))!.Karten.Single().Ungueltig.ShouldBeTrue();
        (await MailsAsync(db, "platzweg")).ShouldHaveSingleItem().Betreff.ShouldContain("zu spät");
        (await MailsAsync(db, "ohne")).ShouldBeEmpty();
        var zeilen = await (await AlsAsync(db, "jonas.brinkmann")).K.BestellungenAsync(id, A);
        zeilen.Where(z => z.ZuErstattenCent > 0).ShouldHaveSingleItem().ZuErstattenCent.ShouldBe(1200);
        zeilen.ShouldNotContain(z => z.Mail == "ohne@verein.example.org");

        // Beim Anbieter abgebrochen: Platz frei, keine offene Forderung
        var (_, abgebrochen) = await BeginnenAsync("abbruch", plaetze[4].Id);
        anbieter.Setzen(abgebrochen, Anbieterstand.Abgebrochen);
        await (await AlsAsync(db, null, Jetzt.AddMinutes(16))).G.AbgleichenAsync(A);
        var bestellung = await db.Q<Bestellung>().Where(b => b.Mail == "abbruch@verein.example.org").Select(b => b.Id).SingleAsync(A);
        (await db.Q<Forderung>().CountAsync(f => f.BestellungId == bestellung && !db.Q<Forderungsstorno>().Any(s => s.ForderungId == f.Id), A)).ShouldBe(0);
        (await db.Q<Karte>().CountAsync(k => k.BestellungId == bestellung && k.BeendetDurchId == null, A)).ShouldBe(0);
    }

    [Fact]
    public async Task Reservierung_mit_Frist_Teilabbestellung_und_Begleitperson()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (_, code, _, preis) = await VerkaufAsync(db, "Fest Reserviert", kontingent: 4);
        var gast = await AlsAsync(db, null);
        (await GrundcodeAsync(() => gast.G.BestellenAsync(code, Kauf("res", Zahlweg.VorOrt, new Kartenwunsch(null, preis["Ehrengast"])), A))).ShouldBe("PREIS_UNBEKANNT");
        var seite = (await gast.G.BestellenAsync(code, Kauf("res", Zahlweg.VorOrt, new(null, preis["Eintritt"]), new(null, preis["Eintritt"]), new(null, preis["Begleitperson"])), A)).Wert;
        (await MailsAsync(db, "res")).ShouldHaveSingleItem().Text.ShouldContain("19:00 Uhr am 12.06.2026");
        (await GrundcodeAsync(() => gast.G.BestellenAsync(code, Kauf("voll", Zahlweg.VorOrt, new(null, preis["Eintritt"]), new(null, preis["Eintritt"])), A))).ShouldBe("AUSVERKAUFT");

        var m = (await gast.G.MeineAsync(seite, A))!;
        m.Offen.Single().Forderung.BetragCent.ShouldBe(2000);
        await gast.G.AbbestellenAsync(seite, m.Karten[0].Id, A);
        (await gast.G.MeineAsync(seite, A))!.Offen.Single().Forderung.BetragCent.ShouldBe(1000);   // neu gefordert, der Rest bleibt
        (await gast.G.AngebotAsync(code, A))!.Frei.ShouldBe(2);

        await (await AlsAsync(db, null, Beginn.AddMinutes(-31))).G.AbgleichenAsync(A);
        (await gast.G.AngebotAsync(code, A))!.Frei.ShouldBe(2);
        await (await AlsAsync(db, null, Beginn.AddMinutes(-30))).G.AbgleichenAsync(A);
        (await gast.G.AngebotAsync(code, A))!.Frei.ShouldBe(4);
        (await MailsAsync(db, "res")).Last().Betreff.ShouldContain("verfallen");
        (await gast.G.MeineAsync(seite, A))!.Offen.ShouldBeEmpty();
        (await (await AlsAsync(db, null, Beginn.AddHours(-1))).G.AngebotAsync(code, A))!.Offen.Grundcode.ShouldBe("VERKAUF_VORBEI");
    }

    [Fact]
    public async Task Ansturm_verkauft_keinen_Platz_doppelt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (id, code, plaetze, preis) = await VerkaufAsync(db, "Konzert Ansturm", await PlanAsync(db, "Saal Ansturm"));
        var versuche = await Task.WhenAll(Enumerable.Range(0, 12).Select(async i =>
        {
            await using var eigene = t.Neu();
            try
            {
                await (await AlsAsync(eigene, null)).G.BestellenAsync(code, Kauf($"sturm{i}", Zahlweg.VorOrt, new(plaetze[3].Id, preis["Erwachsene"]), new(plaetze[4 + i % 2].Id, preis["Erwachsene"])), A);
                return true;
            }
            catch (FachlicherFehler f) when (f.Grundcode == "PLATZ_VERGEBEN")
            {
                return false;
            }
        }));
        versuche.Count(v => v).ShouldBe(1);
        (await db.Q<Karte>().CountAsync(k => k.KartenverkaufId == id && k.BeendetDurchId == null, A)).ShouldBe(2);
        // Auch am Dienst vorbei nimmt die Datenbank den Platz nicht zweimal an
        var da = await db.Q<Karte>().AsNoTracking().FirstAsync(k => k.KartenverkaufId == id && k.BeendetDurchId == null, A);
        var doppelt = new Karte { BestellungId = da.BestellungId, KartenverkaufId = id, KartenpreisId = da.KartenpreisId, PlatzId = da.PlatzId };
        doppelt.AngelegtVon(db.NeuerVorgang("Test", new FesteAusfuehrung(null), new FesteZeit(Jetzt)));
        db.Add(doppelt);
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(A));
    }

    [Fact]
    public async Task Abendkasse_verkauft_loest_ein_gibt_zurueck_und_zaehlt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (id, code, _, preis) = await VerkaufAsync(db, "Fest Kasse", kontingent: 20);
        var seite = (await (await AlsAsync(db, null)).G.BestellenAsync(code, Kauf("abholen", Zahlweg.VorOrt, new(null, preis["Eintritt"]), new(null, preis["Eintritt"])), A)).Wert;

        // Lena hilft an der Kasse: nur am Tag ihrer Schicht
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var lenaId = await db.Q<Zugang>().Where(z => z.Kennung == "lena.kemper").Select(z => z.PersonId).SingleAsync(A);
        var v = await db.Q<Kartenverkauf>().Where(k => k.Id == id).Select(k => k.VeranstaltungId).SingleAsync(A);
        var abend = Beginn.AddHours(-1);
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper", abend)).A.AnsichtAsync(id, A))).ShouldBe("KEINE_KASSENSCHICHT");
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), new FesteZeit(Jetzt));
        var schicht = new Schicht { VeranstaltungId = v, Titel = "Abendkasse", Beginn = new(18, 0), Ende = new(20, 0), Qualifikation = Qualifikation.Kasse };
        var zusage = new Schichtzusage { SchichtId = schicht.Id, PersonId = lenaId };
        schicht.AngelegtVon(vorgang);
        zusage.AngelegtVon(vorgang);
        db.AddRange(schicht, zusage);
        await db.SaveChangesAsync(A);
        (await (await AlsAsync(db, "lena.kemper")).A.DarfAsync(id, A)).ShouldBeFalse();
        var lena = await AlsAsync(db, "lena.kemper", abend);

        var bon = await lena.A.VerkaufenAsync(id, new([new(null, preis["Eintritt"]), new(null, preis["Begleitperson"]), new(null, preis["Ehrengast"])], Zahlungsart.Bar, GegebenCent: 2000), A);
        (bon.SummeCent, bon.RueckgeldCent, bon.Karten.Count(k => k.Code is not null)).ShouldBe((1000, 1000, 3));
        (await GrundcodeAsync(() => lena.A.VerkaufenAsync(id, new([new(null, preis["Eintritt"])], Zahlungsart.Bar, GegebenCent: 500), A))).ShouldBe("ZU_WENIG");
        var karte = await lena.A.VerkaufenAsync(id, new([new(null, preis["Eintritt"]), new(null, preis["Eintritt"]), new(null, preis["Eintritt"])], Zahlungsart.Karte), A);
        (await lena.A.PdfAsync(id, karte.BestellungId, A)).Length.ShouldBeGreaterThan(1000);

        var ansicht = await lena.A.AnsichtAsync(id, A);
        (ansicht.BarCent, ansicht.KarteCent, ansicht.Stand.Frei).ShouldBe((1000, 3000, 12));   // der abgelehnte Verkauf hat nichts hinterlassen
        var offen = ansicht.Offene.ShouldHaveSingleItem();
        offen.Name.ShouldBe("Mara Beispiel");
        (await lena.A.EinloesenAsync(id, offen.Id, Zahlungsart.Bar, 2000, abbruch: A)).RueckgeldCent.ShouldBe(0);
        (await (await AlsAsync(db, null)).G.MeineAsync(seite, A))!.Karten.ShouldAllBe(k => k.Code != null);
        (await GrundcodeAsync(() => lena.A.EinloesenAsync(id, offen.Id, Zahlungsart.Bar, null, abbruch: A))).ShouldBe("SCHON_BEZAHLT");

        // Eine von drei mit Karte bezahlten bar zurück: Die Kasse hat 10 € weniger, keine Forderung bleibt offen
        (await lena.A.StornierenAsync(id, karte.BestellungId, [karte.Karten[0].Id], "verklickt", true, A)).Meldung.ShouldContain("10,00 € bar zurückgeben");
        (await lena.A.AnsichtAsync(id, A)).BarCent.ShouldBe(2000);
        (await jonas.K.BestellungenAsync(id, A)).ShouldAllBe(z => z.OffenCent == 0 && z.ZuErstattenCent == 0);
        (await GrundcodeAsync(() => lena.A.StornierenAsync(id, karte.BestellungId, [karte.Karten[1].Id], " ", true, A))).ShouldBe("TEXT_FEHLT");

        var (differenz, schritte) = await lena.A.AbschliessenAsync(id, new Dictionary<int, int> { [1000] = 1, [500] = 1 }, A);
        differenz.ShouldBe(-500);
        schritte.Meldung.ShouldContain("zu wenig");
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper", Beginn.AddDays(2))).A.AnsichtAsync(id, A))).ShouldBe("KEINE_KASSENSCHICHT");
    }

    [Fact]
    public async Task Einlass_entwertet_jede_Karte_einmal_auch_nachgesendet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (id, _, _, preis) = await VerkaufAsync(db, "Fest Einlass");
        var (andere, _, _, anderer) = await VerkaufAsync(db, "Fest Anderes");
        var jonas = await AlsAsync(db, "jonas.brinkmann", Beginn.AddHours(-1));
        var karten = (await jonas.A.VerkaufenAsync(id, new([new(null, preis["Eintritt"]), new(null, preis["Eintritt"])], Zahlungsart.Bar), A)).Karten;
        var fremd = (await jonas.A.VerkaufenAsync(andere, new([new(null, anderer["Eintritt"])], Zahlungsart.Bar), A)).Karten.Single();
        var alt = await jonas.K.EinlassLinkAsync(id, A);
        var link = await jonas.K.EinlassLinkAsync(id, A);
        (await jonas.E.ListeAsync(alt, A)).ShouldBeNull();   // der neue löst den alten ab
        var liste = (await jonas.E.ListeAsync(link, A))!;
        liste.Karten.Select(k => k.Hash).ShouldBe(karten.Select(k => Kartenregeln.Hash(k.Code!)));

        var sendung = new Geraetesendung(Guid.NewGuid(), TimeSpan.FromMinutes(12));
        var getippt = karten[0].Code!.ToLowerInvariant().Replace("-", "", StringComparison.Ordinal);
        (await jonas.E.EinlassenAsync(link, getippt, sendung, A)).Ergebnis.ShouldBe(Einlassergebnis.Eingelassen);
        (await jonas.E.EinlassenAsync(link, karten[0].Code, sendung, A)).Ergebnis.ShouldBe(Einlassergebnis.Eingelassen);   // dieselbe Sendung noch einmal
        (await jonas.E.EinlassenAsync(link, karten[0].Code, new(Guid.NewGuid(), TimeSpan.Zero), A)).Ergebnis.ShouldBe(Einlassergebnis.SchonDrin);
        (await jonas.E.EinlassenAsync(link, fremd.Code, null, A)).Ergebnis.ShouldBe(Einlassergebnis.AndereVeranstaltung);
        (await jonas.E.EinlassenAsync(link, "AAAA-AAAA-AAAA", null, A)).Ergebnis.ShouldBe(Einlassergebnis.Ungueltig);
        (await db.Q<Vorgang>().SingleAsync(x => x.Id == sendung.Kennung, A)).Grund!.ShouldContain("12 Minuten später");
        await jonas.A.StornierenAsync(id, karten[1].BestellungId, [karten[1].Id], "krank", true, A);
        (await jonas.E.EinlassenAsync(link, karten[1].Code, null, A)).Ergebnis.ShouldBe(Einlassergebnis.Ungueltig);
        (await GrundcodeAsync(() => jonas.A.StornierenAsync(id, karten[0].BestellungId, [karten[0].Id], "zu spät", true, A))).ShouldBe("KARTE_UNGUELTIG");
        (await GrundcodeAsync(() => jonas.E.EinlassenAsync("falsch", karten[0].Code, null, A))).ShouldBe("LINK_UNGUELTIG");

        // Irrtum am Gerät, auch doppelt gesendet; danach gilt die Karte wieder. Später nimmt ihn die Kasse zurück.
        await jonas.E.ZuruecknehmenAsync(link, new(Guid.NewGuid(), TimeSpan.Zero), A);
        (await jonas.E.ListeAsync(link, A))!.Karten.Single().Drin.ShouldBeTrue();   // fremde Kennung ändert nichts
        await jonas.E.ZuruecknehmenAsync(link, sendung, A);
        await jonas.E.ZuruecknehmenAsync(link, sendung, A);
        (await jonas.E.EinlassenAsync(link, karten[0].Code, null, A)).Ergebnis.ShouldBe(Einlassergebnis.Eingelassen);
        await jonas.A.EinlassZuruecknehmenAsync(id, karten[0].Id, A);
        (await GrundcodeAsync(() => jonas.A.EinlassZuruecknehmenAsync(id, karten[0].Id, A))).ShouldBe("NICHT_DRIN");
        (await jonas.E.ListeAsync(link, A))!.Karten.Single().Drin.ShouldBeFalse();
        (await db.Q<Vorgang>().CountAsync(x => x.Art == "Einlass zurückgenommen", A)).ShouldBe(2);
    }

    private async Task<VorverkaufDienst> VorverkaufAsync(PostgresDatenbank db, string? kennung)
    {
        Guid? person = kennung is null ? null : await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (d, wer, zeit) = (await AlsAsync(db, kennung), new FesteAusfuehrung(person), new FesteZeit(Jetzt));
        return new(db, wer, zeit, d.K, d.G, new(db, wer, zeit, new(db, wer, zeit)));
    }

    [Fact]
    public async Task Vorverkaufsstelle_verkauft_bis_zum_Kontingent_und_rechnet_ab()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (id, _, _, preis) = await VerkaufAsync(db, "Fest Vorverkauf", kontingent: 20);
        var (jonas, laden) = (await VorverkaufAsync(db, "jonas.brinkmann"), await VorverkaufAsync(db, null));
        (await GrundcodeAsync(async () => await (await VorverkaufAsync(db, "anna.brinkmann")).AnlegenAsync(id, "Bäckerei Körner", 3, A))).ShouldNotBeEmpty();
        var alt = (await jonas.AnlegenAsync(id, "Bäckerei Körner", 3, A)).Wert;
        (await GrundcodeAsync(() => jonas.AnlegenAsync(id, "bäckerei körner", 3, A))).ShouldBe("STELLE_DOPPELT");
        var stelle = (await jonas.ListeAsync(id, A)).Single();
        var code = (await jonas.NeuerLinkAsync(stelle.Id, A)).Wert;
        (await laden.AnsichtAsync(alt, A)).ShouldBeNull();

        var karte = new Kartenwunsch(null, preis["Eintritt"]);
        (await GrundcodeAsync(() => laden.VerkaufenAsync(code, [new(null, preis["Ehrengast"])], A))).ShouldBe("PREIS_UNBEKANNT");
        (await GrundcodeAsync(() => laden.VerkaufenAsync(code, [karte, karte, karte, karte], A))).ShouldBe("KONTINGENT_LEER");
        var erster = (await laden.VerkaufenAsync(code, [karte, karte], A)).Wert;
        (await laden.PdfAsync(code, erster, A)).Length.ShouldBeGreaterThan(1000);
        var zweiter = (await laden.VerkaufenAsync(code, [karte], A)).Wert;
        var a = (await laden.AnsichtAsync(code, A))!;
        (a.Frei, a.NichtAbgerechnetCent, a.Verkaeufe.Count).ShouldBe((0, 3000L, 2));
        await laden.StornierenAsync(code, zweiter, A);
        (await GrundcodeAsync(() => jonas.BeendenAsync(stelle.Id, A))).ShouldBe("NICHT_ABGERECHNET");

        // Die Automatik gibt nichts frei, die Liste der Leitung zeigt den Stand.
        var leitung = await AlsAsync(db, "jonas.brinkmann");
        await leitung.G.AbgleichenAsync(A);
        var zeile = (await leitung.K.BestellungenAsync(id, A)).Single();
        (zeile.Name, zeile.NichtAbgerechnet, zeile.OffenCent).ShouldBe(("Bäckerei Körner", true, 0L));

        await jonas.AbrechnenAsync(stelle.Id, false, A);
        (await GrundcodeAsync(() => jonas.AbrechnenAsync(stelle.Id, false, A))).ShouldBe("NICHTS_ABZURECHNEN");
        (await GrundcodeAsync(() => laden.StornierenAsync(code, erster, A))).ShouldBe("VERKAUF_UNBEKANNT");
        a = (await laden.AnsichtAsync(code, A))!;
        (a.NichtAbgerechnetCent, a.Rechnungen.Single().Forderung.OffenCent, a.Rechnungen[0].Ueberweisung is not null).ShouldBe((0L, 2000L, true));
        (await jonas.ListeAsync(id, A)).Single().OffenCent.ShouldBe(2000);

        // Danach sammelt die Stelle neu; bar abgerechnet ist gleich bezahlt.
        await laden.VerkaufenAsync(code, [karte], A);
        await jonas.AbrechnenAsync(stelle.Id, true, A);
        (await laden.AnsichtAsync(code, A))!.Rechnungen.Count.ShouldBe(1);
        var stand = (await leitung.K.AnsichtAsync(id, A)).Stand;
        (stand.Ausgestellt, stand.EingenommenCent).ShouldBe((3, 1000L));
        await jonas.BeendenAsync(stelle.Id, A);
        (await laden.AnsichtAsync(code, A)).ShouldBeNull();
    }

    [Fact]
    public async Task Absage_Duplikat_Preiswechsel_und_Loeschfrist()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (id, code, plaetze, preis) = await VerkaufAsync(db, "Konzert Ende", await PlanAsync(db, "Saal Ende"));
        var gast = await AlsAsync(db, null);
        var seite = (await gast.G.BestellenAsync(code, Kauf("ende", Zahlweg.Ueberweisung, new Kartenwunsch(plaetze[0].Id, preis["Erwachsene"])), A)).Wert;
        (await gast.G.MeineAsync(seite, A))!.Offen.Single().Ueberweisung!.Verwendungszweck.ShouldStartWith("Bestellung RE");
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        (await GrundcodeAsync(() => jonas.S.PlaetzeEntfernenAsync(plaetze[0].SaalplanId, [plaetze[0].Id], A))).ShouldBe("PLATZ_VERKAUFT");
        (await GrundcodeAsync(() => jonas.K.StreichenAsync(id, A))).ShouldBe("HAT_KARTEN");

        // Neue Preise gelten für neue Karten; die verkaufte behält ihren
        var ansicht = await jonas.K.AnsichtAsync(id, A);
        await jonas.K.PreiseSpeichernAsync(id, [.. ansicht.Preise.Select(p => p with { BetragCent = p.BetragCent + (p.Art == Kartenart.Normal ? 300 : 0) })], A);
        (await gast.G.MeineAsync(seite, A))!.Karten.Single().BetragCent.ShouldBe(1200);
        (await GrundcodeAsync(() => gast.G.BestellenAsync(code, Kauf("alt", Zahlweg.VorOrt, new Kartenwunsch(plaetze[1].Id, preis["Erwachsene"])), A))).ShouldBe("PREIS_UNBEKANNT");
        (await GrundcodeAsync(() => jonas.K.PreiseSpeichernAsync(id, [.. ansicht.Preise.Where(p => p.PlatzgruppeId != ansicht.Gruppen[0].Id)], A))).ShouldBe("PREIS_FEHLT");
        db.ChangeTracker.Clear();

        var neu = (await jonas.Dup.DuplizierenAsync(ansicht.VeranstaltungId, "Konzert Ende II", Tag.AddDays(364), A)).Id;
        var kopie = await db.Q<Kartenverkauf>().AsNoTracking().SingleAsync(k => k.VeranstaltungId == neu, A);
        (kopie.VerkaufAb, kopie.SaalplanId, await db.Q<Karte>().CountAsync(k => k.KartenverkaufId == kopie.Id, A), await db.Q<Kartenpreis>().CountAsync(p => p.KartenverkaufId == kopie.Id, A))
            .ShouldBe((null, plaetze[0].SaalplanId, 0, 4));
        (await jonas.Dup.VorjahrAsync(neu, A))!.Hinweise.ShouldContain(h => h.Text.Contains("Kartenverkauf „Konzert Ende“ ist noch zu", StringComparison.Ordinal));

        (await jonas.V.AbsagenAsync(ansicht.VeranstaltungId, "Unwetter", A)).Meldung.ShouldContain("Gäste benachrichtigt: 1");
        (await gast.G.MeineAsync(seite, A))!.Abgesagt.ShouldBeTrue();
        var danach = await AlsAsync(db, null, Beginn.AddDays(200));
        await danach.D.AlteLoeschenAsync(A);
        (await MailsAsync(db, "ende")).ShouldBeEmpty();
        (await danach.G.MeineAsync(seite, A)).ShouldBeNull();
        (await db.Q<Karte>().CountAsync(k => k.KartenverkaufId == id, A)).ShouldBe(1);   // die Karte bleibt für die Buchhaltung, ohne Namen
    }
}
