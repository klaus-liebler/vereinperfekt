using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Adapters.Mocks;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Startgeld für Turniere (FA-819): einschalten, melden, zahlen, zurückziehen, erlassen, löschen.</summary>
public class TurnierstartgeldTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private readonly MockZahlungsanbieter mock = new();

    private sealed record Dienste(StartgeldDienst S, MeldeDienst M, TurnierDienst T, ZahlungsDienst Z, OnlinezahlungsDienst O, BestellDienst B);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Uri Rueckkehr(Guid id) => new($"https://verein.example.org/meldung/x?zahlung={id}");

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private Dienste Als(PostgresDatenbank db, Guid? person, int tage = 0)
    {
        var (wer, uhr) = (new FesteAusfuehrung(person), new FesteZeit(new DateTimeOffset(Heute.AddDays(tage).ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero)));
        var post = new Postausgang(db, wer, uhr);
        var (z, o, turniere) = (new ZahlungsDienst(db, wer, uhr, post), new OnlinezahlungsDienst(db, wer, uhr, [mock]), t.Turniere(db, person));
        var b = new BestellDienst(db, uhr, post, o, new("https://verein.example.org"));
        return new(new(db, turniere, z, o, b, wer, uhr, new()), t.Meldungen(db, person), turniere, z, o, b);
    }

    private static async Task<(Guid Turnier, string Code)> TurnierAsync(Dienste leitung, bool einzel = false)
    {
        var einheit = (await leitung.T.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (id, _) = await leitung.T.AnlegenAsync(new TurnierEntwurf("Startgeldtest", einheit.EinheitId, Heute.AddDays(30), new TimeOnly(10, 0), "Halle", Regelwerk.Fussball, Gruppen: 1, Einzelturnier: einzel,
            Ausschreibung: new Kaderregeln(null, null, null, false, Kaderangabe.Keine)), A);
        return (id, (await leitung.M.EinladenAsync(id, "FC Wiesenau", A)).Wert["meldung/".Length..]);
    }

    [Fact]
    public async Task Vorgabe_ist_kostenlos_und_nur_die_Leitung_schaltet_ein()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (leitung, gast) = (Als(db, Demodaten.Vorfuehrperson), Als(db, null));
        var (id, code) = await TurnierAsync(leitung);

        await gast.M.MannschaftMeldenAsync(code, "FC Wiesenau E1", abbruch: A);
        var portal = (await gast.S.PortalAsync(code, A)).ShouldNotBeNull();
        (portal.BetragCent, portal.Forderungen.Count).ShouldBe((null, 0));
        (await gast.S.PortalAsync("FALSCH", A)).ShouldBeNull();

        var anna = Als(db, await PersonAsync(db, "anna.brinkmann"));
        (await GrundcodeAsync(() => anna.S.SetzenAsync(id, 3500, true, A))).ShouldBe("KEINE_TURNIERLEITUNG");
        (await GrundcodeAsync(() => gast.S.SetzenAsync(id, 3500, true, A))).ShouldBe("NICHT_ANGEMELDET");
        (await GrundcodeAsync(() => leitung.S.SetzenAsync(id, -1, false, A))).ShouldBe("BETRAG_UNGUELTIG");
        (await GrundcodeAsync(() => leitung.S.FordernAsync(leitung.M.UebersichtAsync(id, A).Result[0].MannschaftId, A))).ShouldBe("KEIN_STARTGELD");

        // Einschalten allein fordert von Gemeldeten nichts; mit Nachfordern schon, aber nur von Gästen und nur einmal.
        await leitung.S.SetzenAsync(id, 3500, false, A);
        (await gast.S.PortalAsync(code, A))!.Forderungen.ShouldBeEmpty();
        await leitung.T.MannschaftMeldenAsync(id, "SC26 Eigene", "SC26 Greven", abbruch: A);
        (await leitung.S.SetzenAsync(id, 3500, true, A)).Meldung.ShouldContain("35,00");
        (await leitung.S.SetzenAsync(id, 3500, true, A)).Meldung.ShouldNotContain("gefordert");
        (await leitung.M.UebersichtAsync(id, A)).Select(k => (k.Eigene, k.Startgeld)).ShouldBe([(false, Startgeldstand.Offen), (true, Startgeldstand.Frei)]);

        // Preisänderung: Der Beleg behält seinen Betrag.
        await leitung.S.SetzenAsync(id, 5000, true, A);
        (await gast.S.PortalAsync(code, A))!.Forderungen.ShouldHaveSingleItem().Forderung.BetragCent.ShouldBe(3500);
    }

    [Fact]
    public async Task Gastverein_zahlt_per_Ueberweisung_oder_online_und_zieht_zurueck()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (leitung, gast, kasse) = (Als(db, Demodaten.Vorfuehrperson), Als(db, null), Als(db, await PersonAsync(db, "bernd.albers")));
        var (id, code) = await TurnierAsync(leitung);
        await leitung.S.SetzenAsync(id, 3500, false, A);

        (await gast.M.MannschaftMeldenAsync(code, "FC Wiesenau E1", abbruch: A)).Meldung.ShouldContain("35,00");
        await gast.M.MannschaftMeldenAsync(code, "FC Wiesenau E2", abbruch: A);
        await gast.M.MannschaftMeldenAsync(code, "FC Wiesenau E3", abbruch: A);
        var portal = (await gast.S.PortalAsync(code, A))!;
        portal.Forderungen.Count.ShouldBe(3);
        portal.Forderungen.ShouldAllBe(f => f.Forderung.Faellig == Heute.AddDays(14) && f.Ueberweisung != null);
        (await db.Q<Bestellung>().CountAsync(b => db.Q<Forderung>().Any(f => f.BestellungId == b.Id
            && db.Q<Forderungsposition>().Any(p => p.ForderungId == f.Id && db.Q<Turniermannschaft>().Any(m => m.Id == p.TurniermannschaftId && m.TurnierId == id))), A)).ShouldBe(1);

        // Die Kasse sieht den Verein als Zahler, auch ohne Ansprechperson.
        (await kasse.Z.ForderungenAsync(abbruch: A)).Count(f => f.Zahler == "FC Wiesenau").ShouldBe(3);

        // Freiwilliger Kontakt bekommt die Zahlungsinfo; Mannschaftsnamen stehen nicht in der Mail.
        (await GrundcodeAsync(() => gast.S.KontaktAsync(code, "Uwe", "keine-adresse", A))).ShouldBe("KONTAKT_UNGUELTIG");
        await gast.S.KontaktAsync(code, "Uwe Trainer", "uwe@verein.example.org", A);
        var mail = await db.Q<Postausgangseintrag>().SingleAsync(p => p.Adresse == "uwe@verein.example.org", A);
        mail.Text.ShouldContain($"/meldung/{code}");
        mail.Text.ShouldContain("35,00");
        mail.Text.ShouldNotContain("Wiesenau E");

        // E1 überwiesen, E2 online
        var (erste, zweite) = (portal.Forderungen[0].Forderung, portal.Forderungen[1].Forderung);
        await kasse.Z.ZahlungEintragenAsync(erste.Id, Zahlungsart.Ueberweisung, 3500, Heute, abbruch: A);
        await kasse.O.SchaltenAsync(Zahlungszweck.Startgeld, Onlinezahlart.PayPal, mock.Name, true, A);
        (await GrundcodeAsync(() => gast.S.BezahlenAsync("FALSCH", zweite.Id, Onlinezahlart.PayPal, Rueckkehr, A))).ShouldBe("LINK_UNGUELTIG");
        (await GrundcodeAsync(() => gast.S.BezahlenAsync(Demodaten.DemoMeldecode, zweite.Id, Onlinezahlart.PayPal, Rueckkehr, A))).ShouldBe("FORDERUNG_UNBEKANNT");
        await gast.S.BezahlenAsync(code, zweite.Id, Onlinezahlart.PayPal, Rueckkehr, A);
        var o = await db.Q<Onlinezahlung>().AsNoTracking().SingleAsync(x => x.ForderungId == zweite.Id, A);
        mock.Setzen(o.Referenz!, Anbieterstand.Bezahlt);
        await gast.O.AbgleichenAsync(o.Id, A);
        var mannschaften = (await gast.M.PortalAsync(code, A))!.Mannschaften;
        mannschaften.Select(m => m.Startgeld).ShouldBe([Startgeldstand.Bezahlt, Startgeldstand.Bezahlt, Startgeldstand.Offen]);

        // Unbezahlt zurückziehen storniert, bezahlt bleibt stehen; die Mannschaft verschwindet überall, der Beleg behält seinen Bezug.
        (await gast.M.MannschaftZurueckziehenAsync(code, mannschaften[2].MannschaftId, A)).Meldung.ShouldNotContain("gezahlt");
        (await gast.M.MannschaftZurueckziehenAsync(code, mannschaften[0].MannschaftId, A)).Meldung.ShouldContain("schon gezahlt");
        (await gast.S.PortalAsync(code, A))!.Forderungen.Select(f => f.Forderung.Nummer).ShouldBe([erste.Nummer, zweite.Nummer]);
        (await leitung.T.AnsichtAsync(id, A)).Mannschaften.Select(m => m.Name).ShouldBe(["FC Wiesenau E2"]);
        (await db.Q<Turniermannschaft>().CountAsync(m => m.TurnierId == id && m.BeendetDurchId != null, A)).ShouldBe(2);

        // Derselbe Name darf wieder gemeldet werden, die Startnummer nicht.
        await gast.M.MannschaftMeldenAsync(code, "FC Wiesenau E3", abbruch: A);
        (await leitung.T.AnsichtAsync(id, A)).Mannschaften.Select(m => m.Setzplatz).ShouldBe([2, 4]);
    }

    [Fact]
    public async Task Leitung_erlaesst_und_fordert_nach_und_eine_gemeinsame_Forderung_wird_geteilt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (leitung, gast, kasse) = (Als(db, Demodaten.Vorfuehrperson), Als(db, null), Als(db, await PersonAsync(db, "bernd.albers")));
        var (id, code) = await TurnierAsync(leitung, einzel: true);
        await gast.M.MannschaftMeldenAsync(code, "Ada Beispiel", abbruch: A);
        await gast.M.MannschaftMeldenAsync(code, "Ben Beispiel", abbruch: A);
        await leitung.T.MannschaftMeldenAsync(id, "Cem Beispiel", "", abbruch: A);
        await leitung.S.SetzenAsync(id, 800, true, A);

        // Eine Forderung für den Verein, eine für die Person ohne Verein; im Einzelturnier steht kein Name im Beleg.
        var f = (await gast.S.PortalAsync(code, A))!.Forderungen.ShouldHaveSingleItem().Forderung;
        f.BetragCent.ShouldBe(1600);
        (await db.Q<Forderungsposition>().Where(p => p.ForderungId == f.Id).Select(p => p.Text).ToListAsync(A)).ShouldAllBe(x => !x.Contains("Beispiel"));
        (await kasse.Z.ForderungenAsync(abbruch: A)).ShouldContain(x => x.Zahler == "Cem Beispiel" && x.BetragCent == 800);

        var ada = (await leitung.M.UebersichtAsync(id, A)).Single(k => k.Name == "Ada Beispiel");
        (await GrundcodeAsync(() => leitung.S.ErlassenAsync(ada.MannschaftId, " ", A))).ShouldBe("GRUND_FEHLT");
        (await GrundcodeAsync(() => gast.S.ErlassenAsync(ada.MannschaftId, "x", A))).ShouldBe("NICHT_ANGEMELDET");
        db.ChangeTracker.Clear();
        await leitung.S.ErlassenAsync(ada.MannschaftId, "hilft beim Aufbau", A);
        (await gast.S.PortalAsync(code, A))!.Forderungen.ShouldHaveSingleItem().Forderung.BetragCent.ShouldBe(800);
        (await leitung.M.UebersichtAsync(id, A)).Select(k => k.Startgeld).ShouldBe([Startgeldstand.Erlassen, Startgeldstand.Offen, Startgeldstand.Offen]);
        (await GrundcodeAsync(() => leitung.S.ErlassenAsync(ada.MannschaftId, "nochmal", A))).ShouldBe("NICHTS_OFFEN");
        db.ChangeTracker.Clear();

        await leitung.S.FordernAsync(ada.MannschaftId, A);
        (await GrundcodeAsync(() => leitung.S.FordernAsync(ada.MannschaftId, A))).ShouldBe("SCHON_GEFORDERT");
        db.ChangeTracker.Clear();

        // Gezahltes erlässt niemand, das ist eine Erstattung der Kasse.
        var offen = (await gast.S.PortalAsync(code, A))!.Forderungen;
        offen.Count.ShouldBe(2);
        await kasse.Z.ZahlungEintragenAsync(offen[1].Forderung.Id, Zahlungsart.Ueberweisung, 300, Heute, abbruch: A);
        (await GrundcodeAsync(() => leitung.S.ErlassenAsync(ada.MannschaftId, "doch nicht", A))).ShouldBe("SCHON_GEZAHLT");
        db.ChangeTracker.Clear();

        // Zurückgezogen: Der Name der Person ist weg.
        var ben = (await leitung.M.UebersichtAsync(id, A)).Single(k => k.Name == "Ben Beispiel");
        await gast.M.MannschaftZurueckziehenAsync(code, ben.MannschaftId, A);
        (await db.Q<Turniermannschaft>().AsNoTracking().SingleAsync(m => m.Id == ben.MannschaftId, A)).Name.ShouldBe("Startnr. 2");
    }

    [Fact]
    public async Task Leitung_zieht_zurueck_auch_nach_der_Auslosung_und_die_Endrunde_geht_weiter()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (leitung, gast) = (Als(db, Demodaten.Vorfuehrperson), Als(db, null));
        var einheit = (await leitung.T.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (id, _) = await leitung.T.AnlegenAsync(new TurnierEntwurf("Rückzugstest", einheit.EinheitId, Heute, new TimeOnly(10, 0), "Halle", Regelwerk.Fussball, Gruppen: 2,
            Ausschreibung: new Kaderregeln(null, null, null, false, Kaderangabe.Keine)), A);
        await leitung.S.SetzenAsync(id, 3500, false, A);
        foreach (var n in new[] { "Eins", "Zwei", "Drei", "Vier", "Fünf", "Sechs", "Sieben" })
        {
            await leitung.T.MannschaftMeldenAsync(id, n, $"FC {n}", abbruch: A);
        }

        async Task<Turnieransicht> Stand() => await leitung.T.EigeneAnsichtAsync(id, A);
        async Task Spielen(SpielAnsicht s, Turnieransicht a) =>
            await leitung.T.EintragenAsync(s.Id, a.Mannschaften.Single(m => m.Id == s.Heim).Setzplatz < a.Mannschaften.Single(m => m.Id == s.Gast).Setzplatz ? 5 : 0, 1, abbruch: A);

        // Vor der Auslosung verschwindet nur die Meldung, das offene Startgeld ist storniert.
        var a = await Stand();
        var sieben = a.Mannschaften.Single(m => m.Name == "Sieben").Id;
        (await GrundcodeAsync(() => leitung.M.LeitungZiehtZurueckAsync(sieben, " ", A))).ShouldBe("GRUND_FEHLT");
        (await GrundcodeAsync(() => gast.M.LeitungZiehtZurueckAsync(sieben, "x", A))).ShouldBe("NICHT_ANGEMELDET");
        await leitung.M.LeitungZiehtZurueckAsync(sieben, "krank", A);
        (await Turnierstartgeld.StaendeAsync(db, [sieben], A))[sieben].ShouldNotBe(Startgeldstand.Offen);
        (await db.Q<Turniermannschaft>().Where(m => m.Id == sieben).Select(m => m.BeendetDurch!.Grund).SingleAsync(A)).ShouldBe("krank");

        // In der Gruppenphase entfallen alle Spiele der Mannschaft, auch das gespielte; die Tabelle rechnet ohne sie.
        await leitung.T.AuslosenAsync(id, 7, A);
        a = await Stand();
        a.Spiele.Count.ShouldBe(6);
        await Spielen(a.Spiele[0], a);
        var weg = a.Spiele[0].Gast!.Value;
        var meldung = (await leitung.M.LeitungZiehtZurueckAsync(weg, "Bus defekt", A)).Meldung;
        meldung.ShouldContain("2 Gruppenspiele entfallen");
        meldung.ShouldContain("(hier 1)");
        a = await Stand();
        (a.Spiele.Count, a.Entfallen.Count, a.Mannschaften.Count).ShouldBe((4, 2, 5));
        (await gast.T.AnsichtAsync(id, A)).Entfallen.Select(s => s.Kurztext).ShouldAllBe(x => !x.Contains("Startnr"));
        a.Tabellen.Values.Select(z => z.Count).Order().ShouldBe([2, 3]);
        a.Tabellen.Values.SelectMany(z => z).ShouldAllBe(z => z.Spiele == 0);
        (await GrundcodeAsync(() => leitung.T.EintragenAsync(a.Entfallen[0].Id, 1, 0, abbruch: A))).ShouldBe("ENTFAELLT");
        var allein = a.Tabellen.Values.Single(z => z.Count == 2)[0].Teilnehmer;
        (await leitung.M.RueckzugsfolgenAsync(allein, A)).Darf.Grundcode.ShouldBe("GRUPPE_ZU_KLEIN");

        foreach (var s in a.Spiele)
        {
            await Spielen(s, a);
        }

        // In der Endrunde kommt die andere Mannschaft kampflos weiter, die Gruppentabelle bleibt.
        await leitung.T.EndrundeBestaetigenAsync(id, A);
        a = await Stand();
        a.Spiele.Concat(a.Entfallen).Select(s => s.Nummer).ShouldBeUnique();
        var halbfinale = a.Spiele.Where(s => s.Stufe == Spielstufe.Endrunde && s.Besetzt).ToList();
        var ausgeschieden = a.Mannschaften.Single(m => halbfinale.All(s => s.Heim != m.Id && s.Gast != m.Id)).Id;
        (await leitung.M.RueckzugsfolgenAsync(ausgeschieden, A)).Darf.Grundcode.ShouldBe("NICHTS_OFFEN");
        var (raus, weiter) = (halbfinale[0].Heim!.Value, halbfinale[0].Gast!.Value);
        (await leitung.M.LeitungZiehtZurueckAsync(raus, "verletzt", A)).Meldung.ShouldContain("gewinnt kampflos");
        a = await Stand();
        a.Tabellen.Values.SelectMany(z => z).ShouldContain(z => z.Teilnehmer == raus);
        await Spielen(halbfinale[1], a);
        a = await Stand();
        a.Phase.ShouldBe(Turnierphase.Endrunde);
        var finale = a.Spiele.Single(s => s.Bezeichnung == "Finale");
        finale.Heim.ShouldBe(weiter);
        a.Entfallen.Count(s => s.Stufe == Spielstufe.Endrunde).ShouldBe(2);   // Halbfinale und Spiel um Platz 3

        // Auch das Finale kann ausfallen: Das Turnier ist dann beendet und hat einen Sieger.
        await leitung.M.LeitungZiehtZurueckAsync(finale.Gast!.Value, "Abreise", A);
        a = await Stand();
        (a.Phase, a.Turniersieger).ShouldBe((Turnierphase.Beendet, (Guid?)weiter));
    }

    [Fact]
    public async Task Kontakt_wird_nach_der_Frist_geloescht_und_eine_Verlegung_erreicht_ihn()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (leitung, gast) = (Als(db, Demodaten.Vorfuehrperson), Als(db, null));
        var (id, code) = await TurnierAsync(leitung);
        await leitung.S.SetzenAsync(id, 3500, false, A);
        (await GrundcodeAsync(() => gast.S.KontaktAsync(code, "Uwe", null, A))).ShouldBe("NICHTS_OFFEN");
        await gast.M.MannschaftMeldenAsync(code, "FC Wiesenau E1", abbruch: A);
        await gast.S.KontaktAsync(code, "Uwe Trainer", "uwe@verein.example.org", A);

        var veranstaltung = await db.Q<Turnier>().Where(x => x.Id == id).Select(x => x.VeranstaltungId).SingleAsync(A);
        var (wer, uhr) = (new FesteAusfuehrung(Demodaten.Vorfuehrperson), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero)));
        (await BestellDienst.AlleBenachrichtigenAsync(db, new Postausgang(db, wer, uhr), db.NeuerVorgang("Test", wer, uhr), veranstaltung, "Verlegt", "Neuer Tag.", A)).ShouldBe(1);
        await db.SaveChangesAsync(A);

        await Als(db, null, 31).B.AlteLoeschenAsync(A);
        (await db.Q<Bestellung>().AsNoTracking().AnyAsync(b => b.Mail == "uwe@verein.example.org", A)).ShouldBeTrue();
        await Als(db, null, 30 + 400).B.AlteLoeschenAsync(A);
        db.ChangeTracker.Clear();
        (await db.Q<Bestellung>().AsNoTracking().AnyAsync(b => b.Mail == "uwe@verein.example.org", A)).ShouldBeFalse();
        (await gast.S.PortalAsync(code, A))!.Forderungen.ShouldHaveSingleItem().Forderung.Zahler.ShouldBe("FC Wiesenau");
    }
}
