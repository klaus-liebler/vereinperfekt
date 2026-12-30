using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Laeufe;
using VereinPerfekt.Application.Live;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Laeufe;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Laufevents mit offener Anmeldung (Modul 23).</summary>
public partial class LaufTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly DateOnly Lauftag = Heute.AddDays(30);

    private static readonly OeffentlicheAdresse Adresse = new("https://verein.example.org");

    private sealed record Dienste(VeranstaltungsDienst V, LaufDienst L, LaufmeldeDienst M, LaufergebnisDienst E, ZahlungsDienst Z, DuplizierDienst D, BeitragsDienst BD, BestellDienst B, LaufausgabeDienst A, LaufrechnungDienst R);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static FesteZeit Am(DateOnly tag, int stunde = 9) => new(new DateTimeOffset(tag.ToDateTime(new(stunde, 0)), TimeSpan.Zero));

    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string? kennung, DateOnly? tag = null)
    {
        Guid? person = kennung is null ? null : await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (wer, zeit) = (new FesteAusfuehrung(person), Am(tag ?? Heute));
        var post = new Postausgang(db, wer, zeit);
        var v = new VeranstaltungsDienst(db, wer, zeit, t.Turniere(db, person), post);
        var l = new LaufDienst(db, wer, zeit, v, new());
        var z = new ZahlungsDienst(db, wer, zeit, post);
        var b = new BestellDienst(db, zeit, post, new(db, wer, zeit, []), Adresse);
        var m = new LaufmeldeDienst(db, wer, zeit, b, z, l, new());
        return new(v, l, m, new(db, wer, zeit, l, m, new(), new PdfErzeuger(), Adresse), z, new(db, wer, zeit, v, Testdatenbank.Feldschutz), new(db, wer, zeit, z), b, new(db, zeit), new(db, wer, zeit, m, new PdfErzeuger()));
    }

    private static DateTimeOffset Uhr(DateOnly tag, int stunde) => new(tag.ToDateTime(new(stunde, 0)), TimeSpan.Zero);

    private static Laufangaben Angaben(bool offen = true) => new("Volkslauf", offen ? Uhr(Heute, 8) : null, Uhr(Lauftag.AddDays(-2), 20), "Start auf eigene Verantwortung.", "Parkplatz am Start, barrierefreies WC");

    private static Wettbewerbsangaben Strecke(string name, int von, int bis, int? hoechstzahl = null, int? cent = null, int? ab = null, int? jahrgangBis = null, bool zeit = true) =>
        new(name, new(10, 0), hoechstzahl, von, bis, ab, jahrgangBis, zeit, null, "Asphalt, flach", cent is { } c ? [new(null, null, c), new(null, 17, c / 2), new(Heute.AddDays(5), null, c - 200)] : []);

    /// <summary>Lauf mit offener Anmeldung; liefert Veranstaltung, Lauf, öffentlichen Code und die Wettbewerbe in der Reihenfolge der Angaben.</summary>
    private async Task<(Guid Veranstaltung, Guid Lauf, string Code, List<Guid> W)> LaufAsync(PostgresDatenbank db, string name, params Wettbewerbsangaben[] wettbewerbe)
    {
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == "SC26 Greven").Select(e => e.EinheitId).SingleAsync(A);
        var v = (await jonas.V.AnlegenAsync(new(verein, name, "Stadion", Lauftag, new(10, 0)), A)).Id;
        var id = (await jonas.L.AnlegenAsync(v, Angaben(false), A)).Id;
        foreach (var w in wettbewerbe)
        {
            await jonas.L.WettbewerbSpeichernAsync(id, null, w, A);
        }

        await jonas.L.AendernAsync(id, Angaben(), A);
        var zeilen = (await jonas.L.AnsichtAsync(id, A)).Wettbewerbe;
        return (v, id, LiveVerteiler.Code(id), wettbewerbe.Select(w => zeilen.Single(z => z.Angaben.Name == w.Name).Id).ToList());
    }

    private static Startwunsch Start(Guid w, string name, int jahr = 1990, Laufwertung wertung = Laufwertung.Frauen, bool oeffentlich = false, Startart art = Startart.ZuFuss, Begleitwunsch? begleitung = null) =>
        new(w, name, "Beispiel", jahr, wertung, art, "LG Auental", oeffentlich, false, begleitung);

    private static Meldeentwurf Meldung(string mail, params Startwunsch[] starts) => new("Mara Beispiel", $"{mail}@verein.example.org", null, starts, true, true);

    [GeneratedRegex("/lauf/start/([0-9a-f]{64})")]
    private static partial Regex Link();

    private static async Task<List<string>> MailsAsync(PostgresDatenbank db, string mail) =>
        await db.Q<Postausgangseintrag>().Where(p => p.Adresse == $"{mail}@verein.example.org").OrderBy(p => p.Vorgang.Zeitpunkt).ThenBy(p => p.Id).Select(p => p.Text).ToListAsync(A);

    [Fact]
    public async Task Nummer_kommt_nach_dem_Startgeld_und_die_Mail_fuehrt_zur_eigenen_Seite()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (_, lauf, code, w) = await LaufAsync(db, "Lauf Geld", Strecke("10 km", 101, 120, cent: 1200), Strecke("Bambini", 1, 20, ab: 2019, zeit: false));
        var gast = await AlsAsync(db, null);

        var info = (await gast.M.InfoAsync(code, A))!;
        (info.Offen.Erlaubt, info.Wettbewerbe.Count, info.Barrierefreiheit).ShouldBe((true, 2, "Parkplatz am Start, barrierefreies WC"));
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, Meldung("geld", Start(w[0], "Mara")) with { Zustimmung = false }, A))).ShouldBe("ZUSTIMMUNG");
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, Meldung("geld", Start(w[0], "Kind", 2012)) with { Erziehungsberechtigt = false }, A))).ShouldBe("NUR_ELTERN");
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, Meldung("geld", Start(w[1], "Mara")), A))).ShouldBe("JAHRGANG");
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, Meldung("geld", Start(w[0], "Mara")) with { Mail = "keine" }, A))).ShouldBe("MAIL");

        // Frühbucher 10 € und Jugend 6 €: je Person der günstigste Preis, eine Forderung; die Begleitung kostet nichts.
        var meine = (await gast.M.AnmeldenAsync(code, Meldung("geld", Start(w[0], "Mara", begleitung: new("Guido", "Guide", 1980)), Start(w[0], "Kim", 2010)), A)).Wert;
        var seite = (await gast.M.MeineAsync(meine, A))!;
        var (forderung, ueberweisung) = seite.Startgeld.ShouldHaveSingleItem();
        (forderung.BetragCent, forderung.ZahlerPersonId, forderung.Zahler).ShouldBe((1600, null, "Mara Beispiel"));
        ueberweisung!.Verwendungszweck.ShouldBe($"Bestellung RE{forderung.Nummer}");
        seite.Starts.Count.ShouldBe(3);
        seite.Starts.ShouldAllBe(s => s.Nummer == null);
        (await gast.M.AbgleichenAsync(lauf, A)).ShouldBe(0);

        var mail = (await MailsAsync(db, "geld")).ShouldHaveSingleItem();
        mail.ShouldContain("Start auf eigene Verantwortung.");
        mail.ShouldNotContain("Mara");   // die Adresse ist ungeprüft
        (await gast.M.MeineAsync(Link().Match(mail).Groups[1].Value, A)).ShouldNotBeNull();

        var bernd = await AlsAsync(db, "bernd.albers");
        (await bernd.Z.ForderungenAsync(false, A)).Single(f => f.Id == forderung.Id).Zahler.ShouldBe("Mara Beispiel");
        await bernd.Z.ZahlungEintragenAsync(forderung.Id, Zahlungsart.Ueberweisung, 1600, Heute, abbruch: A);
        (await gast.M.AbgleichenAsync(lauf, A)).ShouldBe(2);
        seite = (await gast.M.MeineAsync(meine, A))!;
        seite.Starts.Select(s => s.Nummer).Order(StringComparer.Ordinal).ShouldBe(["101", "101 B", "102"]);
        (await MailsAsync(db, "geld")).Count.ShouldBe(2);
        (await gast.M.AbgleichenAsync(lauf, A)).ShouldBe(0);   // nichts doppelt

        // Abmelden nach der Zahlung: kein Storno, die Nummer wird nicht neu vergeben
        (await gast.M.AbmeldenAsync(meine, seite.Starts.Single(s => s.Nummer == "101").Id, A)).Meldung.ShouldContain("schon gezahlt");
        (await gast.M.MeineAsync(meine, A))!.Starts.ShouldHaveSingleItem().Nummer.ShouldBe("102");
        (await GrundcodeAsync(() => gast.M.AbmeldenAsync(new('a', 64), seite.Starts[0].Id, A))).ShouldBe("LINK_UNGUELTIG");
    }

    [Fact]
    public async Task Voller_Wettbewerb_fuehrt_auf_die_Warteliste_und_rueckt_der_Reihe_nach_vor()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (_, lauf, code, w) = await LaufAsync(db, "Lauf Warteliste", Strecke("5 km", 1, 5, hoechstzahl: 2, cent: 1000));

        // Ansturm: acht Anmeldungen zugleich auf zwei Plätze
        var alle = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            await using var eigene = t.Neu();
            return (await (await AlsAsync(eigene, null)).M.AnmeldenAsync(code, Meldung($"warte{i}", Start(w[0], $"Person{i}")), A)).Wert;
        }));
        var gast = await AlsAsync(db, null);
        (await gast.M.InfoAsync(code, A))!.Wettbewerbe[0].Frei.ShouldBe(0);
        var seiten = new List<(string Code, Meinstart Start)>();
        foreach (var c in alle)
        {
            seiten.Add((c, (await gast.M.MeineAsync(c, A))!.Starts.Single()));
        }

        seiten.Count(s => !s.Start.Warteliste).ShouldBe(2);
        (await gast.M.AbgleichenAsync(lauf, A)).ShouldBe(0);

        // Unbezahlt abmelden storniert das Startgeld; der Platz geht an die Warteliste und nicht an eine neue Anmeldung.
        var frei = seiten.First(s => !s.Start.Warteliste);
        (await gast.M.AbmeldenAsync(frei.Code, frei.Start.Id, A)).Meldung.ShouldContain("nichts zu zahlen");
        (await gast.M.MeineAsync(frei.Code, A))!.Startgeld.ShouldBeEmpty();
        var spaet = (await (await AlsAsync(db, null, Heute.AddDays(1))).M.AnmeldenAsync(code, Meldung("spaet", Start(w[0], "Später")), A)).Wert;
        (await gast.M.MeineAsync(spaet, A))!.Starts.Single().Warteliste.ShouldBeTrue();
        var spaeter = await AlsAsync(db, null, Heute.AddDays(10));
        (await spaeter.M.AbgleichenAsync(lauf, A)).ShouldBe(1);
        (await gast.M.MeineAsync(spaet, A))!.Starts.Single().Warteliste.ShouldBeTrue();
        var nachgerueckt = new List<Meineanmeldung>();
        foreach (var s in seiten.Where(s => s.Start.Warteliste))
        {
            if ((await gast.M.MeineAsync(s.Code, A))! is { } m && !m.Starts.Single().Warteliste)
            {
                nachgerueckt.Add(m);
            }
        }

        nachgerueckt.ShouldHaveSingleItem().Startgeld.ShouldHaveSingleItem().Forderung.BetragCent.ShouldBe(800);   // Preis vom Tag der Anmeldung
        (await (await AlsAsync(db, "jonas.brinkmann")).L.AnsichtAsync(lauf, A)).Wettbewerbe.Select(z => (z.Angemeldet, z.Warteliste)).ShouldBe([(2, 6)]);
    }

    [Fact]
    public async Task Leitung_meldet_nach_vergibt_Nummern_und_exportiert_ohne_Kontaktdaten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (v, lauf, code, w) = await LaufAsync(db, "Lauf Leitung", Strecke("5 km", 1, 3, cent: 500), Strecke("Walking", 10, 12, zeit: false));
        var (jonas, lena) = (await AlsAsync(db, "jonas.brinkmann", Lauftag), await AlsAsync(db, "lena.kemper", Lauftag));
        (await GrundcodeAsync(() => lena.L.TeilnehmendeAsync(lauf, A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        (await GrundcodeAsync(() => jonas.L.WettbewerbSpeichernAsync(lauf, null, Strecke("Staffel", 12, 20), A))).ShouldBe("NUMMERN_UEBERSCHNEIDEN");
        (await GrundcodeAsync(() => jonas.L.WettbewerbSpeichernAsync(lauf, null, Strecke("Staffel", 30, 40, hoechstzahl: 20), A))).ShouldBe("NUMMERNKREIS");
        (await GrundcodeAsync(() => jonas.M.AnmeldenAsync(code, Meldung("spaet2", Start(w[0], "Zu", 1990)), A))).ShouldBe("MELDESCHLUSS");

        await jonas.M.NachmeldenAsync(lauf, Meldung("x", Start(w[0], "=SUMME(A1)") with { Verein = "TV; Auental" }, Start(w[1], "Walda")) with { Mail = null }, A);
        await jonas.M.NachmeldenAsync(lauf, Meldung("x", Start(w[0], "=SUMME(A1)")) with { Mail = null }, A);
        var liste = await jonas.L.TeilnehmendeAsync(lauf, A);
        liste.Count(z => z.Doppelt).ShouldBe(2);
        liste.Single(z => z.Wettbewerb == "Walking").Nummer.ShouldBe("10");   // kostenlos, also sofort
        var erste = liste.Single(z => z.Doppelt && z.Verein == "TV; Auental");
        (erste.Startgeld, erste.Nummer).ShouldBe((Startgeldstand.Offen, ""));
        (await GrundcodeAsync(() => jonas.L.AusgabeAsync(erste.Id, true, A))).ShouldBe("KEINE_NUMMER");
        await jonas.M.NummerVergebenAsync(lauf, erste.Id, 3, A);
        (await GrundcodeAsync(() => jonas.M.NummerVergebenAsync(lauf, liste.Single(z => z.Doppelt && z.Id != erste.Id).Id, 3, A))).ShouldBe("NUMMER");
        await jonas.L.AusgabeAsync(erste.Id, true, A);
        var csv = Encoding.UTF8.GetString(await jonas.L.ZeitnahmelisteAsync(lauf, A));
        csv.ShouldContain("3;Beispiel;'=SUMME(A1);1990;W;\"TV; Auental\";5 km;W35");
        csv.ShouldNotContain("Mara");
        (await GrundcodeAsync(() => jonas.L.WettbewerbStreichenAsync(lauf, w[1], A))).ShouldBe("HAT_MELDUNGEN");

        // Duplizieren: Struktur ja, Anmeldungen nein, die Anmeldung bleibt zu
        var neu = (await jonas.D.DuplizierenAsync(v, "Lauf Leitung 2027", Lauftag.AddDays(365), A)).Id;
        var kopie = await db.Q<Lauf>().SingleAsync(l => l.VeranstaltungId == neu, A);
        var a = await jonas.L.AnsichtAsync(kopie.Id, A);
        (a.Angaben.MeldungAb, a.Angaben.Meldeschluss, a.Wettbewerbe.Sum(z => z.Angemeldet)).ShouldBe((null, Angaben().Meldeschluss.AddDays(365), 0));
        a.Wettbewerbe[0].Angaben.Preise.ShouldContain(new Preisangabe(Heute.AddDays(370), null, 300));
    }

    [Fact]
    public async Task Ergebnisse_Urkunden_und_was_oeffentlich_ist()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (_, lauf, code, w) = await LaufAsync(db, "Lauf Ergebnis", Strecke("5 km", 1, 50), Strecke("Bambini", 100, 120, ab: 2019));
        var gast = await AlsAsync(db, null);
        var meine = (await gast.M.AnmeldenAsync(code, Meldung("lauf", Start(w[0], "Anke", oeffentlich: true), Start(w[0], "Berta", begleitung: new("Guido", "Guide", 1980)), Start(w[0], "Kind", 2016, oeffentlich: true),
            Start(w[0], "Rolli", 1985, Laufwertung.Offen, art: Startart.Rollstuhl), Start(w[1], "Mini", 2020)), A)).Wert;
        var nummern = (await gast.M.MeineAsync(meine, A))!.Starts.Where(s => !s.Begleitung).ToDictionary(s => s.Name.Split(' ')[0], s => s.Nummer!);
        string Zeile(string name, string wert) => $"{nummern[name]};{wert}";
        var text = $"Startnummer;Zeit\n{Zeile("Anke", "25:00")}\n{Zeile("Berta", "24:10,4")}\n{Zeile("Kind", "23:00")}\n{Zeile("Rolli", "19:59")}\n{Zeile("Mini", "im Ziel")}";
        var jonas = await AlsAsync(db, "jonas.brinkmann", Lauftag);
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "jonas.brinkmann")).E.EintragenAsync(lauf, text, null, A))).ShouldBe("NOCH_NICHT");
        (await GrundcodeAsync(() => jonas.E.EintragenAsync(lauf, text + "\n999;20:00", null, A))).ShouldBe("ZEILEN_FEHLERHAFT");
        (await jonas.E.PruefenAsync(lauf, $"{text}\n{Zeile("Anke", "nix")}", A)).Last().Fehler.ShouldNotBeNull();
        await jonas.E.EintragenAsync(lauf, text, null, A);

        var rangliste = await jonas.E.RanglisteAsync(lauf, w[0], A);
        rangliste.Where(z => z.Startart == Startart.ZuFuss).Select(z => (z.Wer, z.Gesamt, z.Platz, z.Ergebnis)).ShouldBe([("Kind Beispiel", 1, 1, "23:00"), ("Berta Beispiel", 2, 1, "24:11"), ("Anke Beispiel", 3, 2, "25:00")]);
        rangliste.Single(z => z.Startart == Startart.Rollstuhl).Gesamt.ShouldBe(1);

        // Öffentlich: Namen nur mit Einwilligung; das Kind läuft mit, aber ohne Platz und Zeit; niemand verrät die Begleitung
        var wettbewerb = await db.Q<Laufwettbewerb>().SingleAsync(x => x.Id == w[0], A);
        var oeffentlich = await LaufergebnisDienst.ZeilenAsync(db, wettbewerb, Lauftag.Year, true, A);
        oeffentlich.Where(z => z.Startart == Startart.ZuFuss).Select(z => (z.Wer, z.Gesamt, z.Ergebnis)).ShouldBe([($"Startnr. {nummern["Berta"]}", 2, "24:11"), ("Anke Beispiel", 3, "25:00"), ("Kind Beispiel", null, "im Ziel")]);

        // Live-Seite: ganze Wertung und Klasse getrennt, Namenssuche nur mit Einwilligung, Kinderlauf ohne Rangliste
        var live = (await Laufzuschnitt.DatenAsync(db, lauf, A)).Pakete.ToDictionary(p => p.Key, p => Encoding.UTF8.GetString(p.Value));
        live.Keys.Order(StringComparer.Ordinal).ShouldBe(["name-b", "nr-0", "start", "w1-frauen", "w1-rollstuhl-x", "w1-w35", "w1-wu12", "w2-alle"]);
        live["w1-frauen"].ShouldNotContain("Kind");
        live["name-b"].ShouldNotContain("Berta");
        live.Values.ShouldAllBe(p => !p.Contains("23:00") && !p.Contains("Berta") && !p.Contains("Guid") && !p.Contains("2016"));

        // Urkunden erst nach der Freigabe
        var anke = int.Parse(nummern["Anke"], null);
        (await GrundcodeAsync(() => gast.E.UrkundeAsync(code, anke, 1990, A))).ShouldBe("KEINE_URKUNDE");
        await jonas.E.FreigebenAsync(lauf, w[0], true, A);
        var pdf = Encoding.Latin1.GetString(await gast.E.UrkundeAsync(code, anke, 1990, A));
        pdf.ShouldStartWith("%PDF-");
        pdf.ShouldContain("/Image");   // der QR-Code ist wirklich drin
        (await gast.E.UrkundeAsync(code, int.Parse(nummern["Kind"], null), 2016, A)).Length.ShouldBeGreaterThan(1000);   // ohne Platz und Zeit
        (await GrundcodeAsync(() => gast.E.UrkundeAsync(code, anke, 1991, A))).ShouldBe("KEINE_URKUNDE");
        (await GrundcodeAsync(() => gast.E.UrkundeAsync(code, int.Parse(nummern["Berta"], null), 1990, A))).ShouldBe("KEINE_URKUNDE");   // ohne Einwilligung nur über den Link
        var starts = (await gast.M.MeineAsync(meine, A))!.Starts;
        var berta = starts.Single(s => s.Name == "Berta Beispiel");
        (await gast.E.UrkundeAsync(meine, berta.ErgebnisId!.Value, A)).Length.ShouldBeGreaterThan(1000);
        starts.Single(s => s.Name == "Mini Beispiel").ErgebnisId.ShouldBeNull();   // Bambini noch nicht freigegeben
        (await gast.E.EchtheitAsync(berta.ErgebnisId!.Value, A)).ShouldBe(new Urkundenpruefung(true, "Volkslauf", Lauftag, "5 km", $"Startnr. {nummern["Berta"]}", "24:11", "Platz 1 in W35, Platz 2 der Frauen"));

        // Korrektur braucht einen Grund und macht die alte Urkunde ungültig
        (await GrundcodeAsync(() => jonas.E.EintragenAsync(lauf, Zeile("Berta", "26:00"), null, A))).ShouldBe("GRUND_FEHLT");
        await (await AlsAsync(db, "jonas.brinkmann", Lauftag.AddDays(1))).E.EintragenAsync(lauf, Zeile("Berta", "26:00"), "Chip vertauscht", A);
        (await gast.E.EchtheitAsync(berta.ErgebnisId.Value, A))!.Gueltig.ShouldBeFalse();
        (await gast.M.MeineAsync(meine, A))!.Starts.Single(s => s.Id == berta.Id).Ergebnis.ShouldBe("26:00");

        // Widerruf wirkt sofort; nach der Frist bleiben nur Namen mit Einwilligung
        await gast.M.NamensfreigabeAsync(meine, starts.Single(s => s.Name == "Kind Beispiel").Id, null, A);
        (await LaufergebnisDienst.ZeilenAsync(db, wettbewerb, Lauftag.Year, true, A)).Count(z => z.MitName).ShouldBe(1);
        await (await AlsAsync(db, null, Lauftag.AddDays(91))).B.AlteLoeschenAsync(A);
        await using var danach = t.Neu();
        (await danach.Q<Laufstart>().Where(s => s.Nachname != null && danach.Q<Laufwettbewerb>().Any(x => x.Id == s.LaufwettbewerbId && x.LaufId == lauf)).Select(s => s.Vorname).ToListAsync(A)).ShouldBe(["Anke"]);
        (await danach.Q<Bestellung>().SingleAsync(m => danach.Q<Laufstart>().Any(s => s.BestellungId == m.Id && danach.Q<Laufwettbewerb>().Any(x => x.Id == s.LaufwettbewerbId && x.LaufId == lauf)), A)).Mail.ShouldBeNull();
        (await MailsAsync(danach, "lauf")).ShouldBeEmpty();
        (await (await AlsAsync(danach, null)).M.MeineAsync(meine, A)).ShouldBeNull();
    }

    private static Uebertragung Neue(string name, int jahr, bool oeffentlich = false) => new(name, "Neu", jahr, Laufwertung.Maenner, Startart.ZuFuss, null, true, oeffentlich);

    [Fact]
    public async Task Rabattcode_Kontingent_und_Spende_bestimmen_das_Startgeld()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var strecke = Strecke("5 km", 1, 50) with { Preise = [new(null, null, 1000), new(null, null, 600, 2)] };
        var (_, lauf, code, w) = await LaufAsync(db, "Lauf Rabatt", strecke);
        var (jonas, gast) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, null));
        await jonas.L.RabattAnlegenAsync(lauf, new("schule26", "Schulen", 50, null, 2, null), A);
        (await GrundcodeAsync(() => jonas.L.RabattAnlegenAsync(lauf, new("SCHULE26", null, 10, null, null, null), A))).ShouldNotBeNullOrEmpty();

        // Zwei Plätze zu 6 €, der dritte zu 10 €
        var meine = (await gast.M.AnmeldenAsync(code, Meldung("kontingent", Start(w[0], "Anke"), Start(w[0], "Berta"), Start(w[0], "Cora")), A)).Wert;
        (await gast.M.MeineAsync(meine, A))!.Startgeld.ShouldHaveSingleItem().Forderung.BetragCent.ShouldBe(2200);

        // Ein Spendenaufschlag geht nur, wenn die Ausschreibung einen Zweck nennt; er ist kein Startgeld
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, Meldung("spende", Start(w[0], "Dora")) with { SpendeCent = 500 }, A))).ShouldNotBeNullOrEmpty();
        await jonas.L.AendernAsync(lauf, Angaben() with { Spendenzweck = "Schwimmkurse" }, A);
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, Meldung("falsch", Start(w[0], "Dora")) with { Rabattcode = "FALSCH99" }, A))).ShouldNotBeNullOrEmpty();
        var mitCode = (await gast.M.AnmeldenAsync(code, Meldung("rabatt", Start(w[0], "Dora")) with { Rabattcode = " schule26 ", SpendeCent = 500 }, A)).Wert;
        var f = (await gast.M.MeineAsync(mitCode, A))!.Startgeld.ShouldHaveSingleItem().Forderung;
        f.BetragCent.ShouldBe(1000);
        (await db.Q<Forderungsposition>().Where(p => p.ForderungId == f.Id).OrderBy(p => p.Art).Select(p => p.Art).ToListAsync(A)).ShouldBe([Positionsart.Startgeld, Positionsart.Spendenaufschlag], ignoreOrder: true);

        // Nur noch ein Startplatz mit diesem Code; danach ist er verbraucht, beendet gilt er gar nicht mehr
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, Meldung("zuviel", Start(w[0], "Emma"), Start(w[0], "Frida")) with { Rabattcode = "SCHULE26" }, A))).ShouldNotBeNullOrEmpty();
        var zeile = (await jonas.L.AnsichtAsync(lauf, A)).Rabatte.ShouldHaveSingleItem();
        zeile.Genutzt.ShouldBe(1);
        await jonas.L.RabattBeendenAsync(lauf, zeile.Id, A);
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, Meldung("beendet", Start(w[0], "Emma")) with { Rabattcode = "SCHULE26" }, A))).ShouldNotBeNullOrEmpty();
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper")).L.RabattAnlegenAsync(lauf, new("LENA2026", null, 10, null, null, null), A))).ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Ummelden_behaelt_Gezahltes_und_gibt_die_alte_Nummer_nicht_neu_aus()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (_, lauf, code, w) = await LaufAsync(db, "Lauf Ummelden", Strecke("5 km", 1, 50) with { Preise = [new(null, null, 600)] }, Strecke("10 km", 101, 150) with { Preise = [new(null, null, 1000)] },
            Strecke("Voll", 201, 210, hoechstzahl: 1), Strecke("Bambini", 301, 310, ab: 2019));
        var (gast, bernd) = (await AlsAsync(db, null), await AlsAsync(db, "bernd.albers"));
        await gast.M.AnmeldenAsync(code, Meldung("voll", Start(w[2], "Vera")), A);
        var meine = (await gast.M.AnmeldenAsync(code, Meldung("um", Start(w[0], "Mara", begleitung: new("Guido", "Guide", 1980))), A)).Wert;
        var f = (await gast.M.MeineAsync(meine, A))!.Startgeld.Single().Forderung;
        await bernd.Z.ZahlungEintragenAsync(f.Id, Zahlungsart.Ueberweisung, 600, Heute, abbruch: A);
        await gast.M.AbgleichenAsync(lauf, A);
        var mara = (await gast.M.MeineAsync(meine, A))!.Starts.Single(s => !s.Begleitung);
        mara.Nummer.ShouldBe("1");

        (await GrundcodeAsync(() => gast.M.UmmeldenAsync(meine, mara.Id, w[2], A))).ShouldBe("VOLL");
        (await GrundcodeAsync(() => gast.M.UmmeldenAsync(meine, mara.Id, w[3], A))).ShouldBe("JAHRGANG");
        (await GrundcodeAsync(() => gast.M.UmmeldenAsync(meine, mara.Id, w[0], A))).ShouldBe("UMMELDUNG");
        (await gast.M.UmmeldenAsync(meine, mara.Id, w[1], A)).Meldung.ShouldContain("4,00");
        var danach = (await gast.M.MeineAsync(meine, A))!;
        danach.Starts.ShouldAllBe(s => s.Wettbewerb == "10 km" && s.Nummer == null);   // die Begleitung zieht mit
        danach.Startgeld.Sum(x => x.Forderung.OffenCent).ShouldBe(400);

        // Nach der Nachzahlung kommt eine Nummer aus dem neuen Kreis; die alte bleibt verbraucht
        foreach (var x in danach.Startgeld.Where(x => x.Forderung.OffenCent > 0))
        {
            await bernd.Z.ZahlungEintragenAsync(x.Forderung.Id, Zahlungsart.Ueberweisung, x.Forderung.OffenCent, Heute, abbruch: A);
        }

        await gast.M.AbgleichenAsync(lauf, A);
        (await gast.M.MeineAsync(meine, A))!.Starts.Single(s => !s.Begleitung).Nummer.ShouldBe("101");
        var naechste = (await gast.M.AnmeldenAsync(code, Meldung("naechste", Start(w[0], "Nora")), A)).Wert;
        await bernd.Z.ZahlungEintragenAsync((await gast.M.MeineAsync(naechste, A))!.Startgeld.Single().Forderung.Id, Zahlungsart.Ueberweisung, 600, Heute, abbruch: A);
        await gast.M.AbgleichenAsync(lauf, A);
        (await gast.M.MeineAsync(naechste, A))!.Starts.Single().Nummer.ShouldBe("2");

        // Zurück in den günstigeren Wettbewerb: nichts nachzuzahlen, die Kasse entscheidet über den Rest
        (await gast.M.UmmeldenAsync(meine, mara.Id, w[0], A)).Meldung.ShouldContain("zu viel");
        (await gast.M.MeineAsync(meine, A))!.Startgeld.Sum(x => x.Forderung.OffenCent).ShouldBe(0);

        // Nach dem Meldeschluss nur noch die Leitung
        var spaet = await AlsAsync(db, null, Lauftag.AddDays(-1));
        (await GrundcodeAsync(() => spaet.M.UmmeldenAsync(meine, mara.Id, w[1], A))).ShouldBe("MELDESCHLUSS");
        await (await AlsAsync(db, "jonas.brinkmann", Lauftag.AddDays(-1))).M.UmmeldenAsync(lauf, mara.Id, w[1], A);
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper")).M.UmmeldenAsync(lauf, mara.Id, w[0], A))).ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Uebertragen_braucht_neue_Zustimmung_und_nimmt_die_alte_Einwilligung_nicht_mit()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (_, lauf, code, w) = await LaufAsync(db, "Lauf Tausch", Strecke("5 km", 1, 50) with { Preise = [new(null, null, 1000), new(null, 17, 400)] });
        var (gast, bernd) = (await AlsAsync(db, null), await AlsAsync(db, "bernd.albers"));
        var meine = (await gast.M.AnmeldenAsync(code, Meldung("tausch", Start(w[0], "Kim", 2012, oeffentlich: true)), A)).Wert;
        var vorher = (await gast.M.MeineAsync(meine, A))!;
        await bernd.Z.ZahlungEintragenAsync(vorher.Startgeld.Single().Forderung.Id, Zahlungsart.Ueberweisung, 400, Heute, abbruch: A);
        await gast.M.AbgleichenAsync(lauf, A);
        var id = vorher.Starts.Single().Id;

        (await GrundcodeAsync(() => gast.M.UebertragenAsync(meine, id, Neue("Ole", 1990) with { Zustimmung = false }, A))).ShouldBe("ZUSTIMMUNG");
        (await gast.M.UebertragenAsync(meine, id, Neue("Lia", 2013), A)).Meldung.ShouldNotContain("zu zahlen");   // Jugend bleibt Jugend
        (await gast.M.UebertragenAsync(meine, id, Neue("Ole", 1990), A)).Meldung.ShouldContain("6,00");
        var danach = (await gast.M.MeineAsync(meine, A))!;
        var start = danach.Starts.Single();
        (start.Name, start.Nummer, start.NameOeffentlich, start.Geburtsjahr).ShouldBe(("Ole Neu", "1", null, 1990));
        danach.Startgeld.Sum(x => x.Forderung.OffenCent).ShouldBe(600);
        (await GrundcodeAsync(() => gast.M.UebertragenAsync(new string('b', 64), id, Neue("Eva", 1990), A))).ShouldBe("LINK_UNGUELTIG");
    }

    [Fact]
    public async Task Gruppe_kommt_per_Tabelle_mit_Pruefung_und_Rechnung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (_, _, code, w) = await LaufAsync(db, "Lauf Gruppe", Strecke("5 km", 1, 50) with { Preise = [new(null, null, 1000), new(null, 17, 400)] }, Strecke("Bambini", 101, 150, ab: 2019));
        var gast = await AlsAsync(db, null);
        static byte[] Datei(params string[] zeilen) => Encoding.UTF8.GetBytes(string.Join("\n", zeilen.Prepend("Vorname;Nachname;Geburtsjahr;Geschlecht;Strecke;Klasse")));

        var falsch = await gast.M.GruppePruefenAsync(code, "klasse.csv", Datei("Ada;Eins;2012;w;5 km;7b", "Ben;Zwei;;m;5 km;7b", "Cem;Drei;2012;?;Marathon;7b", "Ada;Eins;2012;w;5 km;7b", "Dan;Vier;2012;m;Bambini;7b"), null, A);
        falsch.Fehlerfrei.ShouldBeFalse();
        falsch.Zeilen.Select(z => z.Fehler is null).ShouldBe([true, false, false, false, false]);
        (await GrundcodeAsync(() => gast.M.GruppePruefenAsync(code, "leer.csv", "Name;Alter\nA;3"u8.ToArray(), null, A))).ShouldBe("SPALTEN");
        (await GrundcodeAsync(() => gast.M.GruppePruefenAsync(code, "x.xlsx", "PKkaputt"u8.ToArray(), null, A))).ShouldBe("DATEI_UNLESBAR");

        // Die Vorlage selbst ist lesbar, ihre Beispielzeilen zählen nicht
        (await GrundcodeAsync(async () => await gast.M.GruppePruefenAsync(code, "vorlage.xlsx", (await gast.M.GruppenvorlageAsync(code, A))!, null, A))).ShouldBe("DATEI_LEER");

        var gut = await gast.M.GruppePruefenAsync(code, "klasse.csv", Datei([.. Enumerable.Range(1, 24).Select(i => $"Kind{i};Muster;14.03.2012;{(i % 2 == 0 ? "w" : "m")};5 km;7b"), "Lea;Lehrkraft;1985;w;5 km;7b"]), null, A);
        (gut.Fehlerfrei, gut.SummeCent).ShouldBe((true, (24 * 400) + 1000));
        var starts = gut.Zeilen.Select(z => z.Start!).ToList();
        starts[0].Geburtsjahr.ShouldBe(2012);
        (await GrundcodeAsync(() => gast.M.AnmeldenAsync(code, new("Schule am Bach", "schule@verein.example.org", null, starts, true, true), A))).ShouldNotBeNullOrEmpty();   // die normale Anmeldung bleibt klein
        (await GrundcodeAsync(() => gast.M.GruppeAnmeldenAsync(code, new("Schule am Bach", "schule@verein.example.org", null, starts, true, false), A))).ShouldBe("NUR_ELTERN");
        var meine = (await gast.M.GruppeAnmeldenAsync(code, new("Schule am Bach", "schule@verein.example.org", null, starts, true, true), A)).Wert;
        var seite = (await gast.M.MeineAsync(meine, A))!;
        var f = seite.Startgeld.ShouldHaveSingleItem().Forderung;
        (seite.Starts.Count, f.BetragCent).ShouldBe((25, 10_600));

        (await GrundcodeAsync(() => gast.R.RechnungAsync(meine, f.Id, A))).ShouldBe("ANSCHRIFT_FEHLT");
        await gast.R.AnschriftAsync(meine, "Schule am Bach", new("Bachweg 1", "48268", "Greven"), A);
        var (name, pdf) = await gast.R.RechnungAsync(meine, f.Id, A);
        name.ShouldBe($"Rechnung-RE{f.Nummer}.pdf");
        Encoding.Latin1.GetString(pdf).ShouldStartWith("%PDF-");
        (await GrundcodeAsync(() => gast.R.RechnungAsync(new('c', 64), f.Id, A))).ShouldBe("LINK_UNGUELTIG");
    }

    [Fact]
    public async Task Startunterlagen_gibt_ein_Handy_ohne_Konto_aus()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (_, lauf, code, w) = await LaufAsync(db, "Lauf Ausgabe", Strecke("5 km", 1, 50, cent: 1000), Strecke("Frei", 101, 150));
        var (gast, jonas) = (await AlsAsync(db, null), await AlsAsync(db, "jonas.brinkmann"));
        var meine = (await gast.M.AnmeldenAsync(code, Meldung("abholen", Start(w[1], "Mara", begleitung: new("Guido", "Guide", 1980)), Start(w[0], "Offen")), A)).Wert;
        var seite = (await gast.M.MeineAsync(meine, A))!;
        (await GrundcodeAsync(async () => await (await AlsAsync(db, "lena.kemper")).L.AusgabeLinkAsync(lauf, A))).ShouldNotBeNullOrEmpty();
        var link = await jonas.L.AusgabeLinkAsync(lauf, A);

        (await gast.A.NameAsync(link, A)).ShouldBe("Volkslauf");
        (await gast.A.NameAsync("falsch", A)).ShouldBeNull();
        var treffer = (await gast.A.SuchenAsync(link, seite.Abholcode, A)).Starts;
        treffer.Count.ShouldBe(3);
        treffer.Single(s => s.Name == "Offen Beispiel").Hindernis!.ShouldContain("Startgeld");
        (await gast.A.SuchenAsync(link, "101", A)).Starts.Select(s => s.Nummer).ShouldBe(["101", "101 B"], ignoreOrder: true);
        (await gast.A.SuchenAsync(link, "BEISPIEL", A)).Starts.Count.ShouldBe(2);
        (await gast.A.SuchenAsync(link, "Beisp", A)).Starts.ShouldBeEmpty();   // kein Blättern in den Namen
        (await gast.A.SuchenAsync(link, LaufausgabeDienst.Abholcode(Guid.NewGuid()), A)).Text.ShouldNotBeNull();

        var mara = treffer.Single(s => s.Nummer == "101");
        (await GrundcodeAsync(() => gast.A.AusgebenAsync(link, treffer.Select(s => s.Id).ToList(), true, A))).ShouldBe("NICHT_BEREIT");
        await gast.A.AusgebenAsync(link, [mara.Id], true, A);
        (await GrundcodeAsync(() => gast.A.AusgebenAsync(link, [mara.Id], true, A))).ShouldBe("SCHON_ABGEHOLT");
        (await GrundcodeAsync(() => gast.M.UmmeldenAsync(meine, mara.Id, w[0], A))).ShouldBe("SCHON_AUSGEGEBEN");
        await gast.A.AusgebenAsync(link, [mara.Id], false, A);
        (await gast.A.SuchenAsync(link, "101", A)).Starts.ShouldAllBe(s => s.Um == null);

        // Ein neuer Link macht den alten ungültig; nach dem Lauftag gilt keiner mehr
        var neu = await jonas.L.AusgabeLinkAsync(lauf, A);
        (await GrundcodeAsync(() => gast.A.SuchenAsync(link, "101", A))).ShouldBe("LINK_UNGUELTIG");
        (await (await AlsAsync(db, null, Lauftag)).A.NameAsync(neu, A)).ShouldNotBeNull();
        (await (await AlsAsync(db, null, Lauftag.AddDays(1))).A.NameAsync(neu, A)).ShouldBeNull();
    }

    [Fact]
    public async Task Absage_geht_an_alle_Angemeldeten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (v, _, code, w) = await LaufAsync(db, "Lauf Absage", Strecke("5 km", 1, 50));
        var gast = await AlsAsync(db, null);
        await gast.M.AnmeldenAsync(code, Meldung("absage", Start(w[0], "Mara")), A);
        (await (await AlsAsync(db, "jonas.brinkmann")).V.AbsagenAsync(v, "Unwetter", A)).Meldung.ShouldContain("Gäste benachrichtigt: 1");
        (await MailsAsync(db, "absage")).Last().ShouldContain("Unwetter");
        (await gast.M.InfoAsync(code, A))!.Offen.Grundcode.ShouldBe("ABGESAGT");
    }
}
