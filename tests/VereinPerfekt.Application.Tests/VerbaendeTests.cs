using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verbaende;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Verbände, Ehrungen und Statistik (Modul 17): Zahlen zum Stichtag, Meldungen mit dem Wissen von damals, Ehrungsregeln, Geburtstage mit Einwilligung.</summary>
public class VerbaendeTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit(DateOnly tag) => new(new DateTimeOffset(tag.ToDateTime(new(9, 0)), TimeSpan.Zero));

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    [Fact]
    public void Ehrung_mit_und_ohne_Unterbrechung()
    {
        (DateOnly, DateOnly?)[] zeiten = [(new(1990, 1, 1), new(2000, 1, 1)), (new(2000, 1, 1), new(2005, 1, 1)), (new(2010, 1, 1), null)];
        Ehrungsregeln.ErreichtAm(zeiten, 10, false).ShouldBe(new(2020, 1, 1));
        Ehrungsregeln.ErreichtAm(zeiten, 10, true).ShouldBe(new(2000, 1, 1));
        Ehrungsregeln.ErreichtAm(zeiten, 25, true)!.Value.Year.ShouldBe(2020);   // 15 Jahre vorher, fünf Jahre Pause
        Ehrungsregeln.ErreichtAm([(new(1990, 1, 1), new(2005, 1, 1))], 25, true).ShouldBeNull();
        GeburtstagsDienst.Naechster(new(2012, 2, 29), new(2027, 1, 5)).ShouldBe(new(2027, 2, 28));
        GeburtstagsDienst.Naechster(new(2012, 1, 2), new(2027, 12, 30)).ShouldBe(new(2028, 1, 2));
    }

    [Fact]
    public async Task Vorschlag_Ehrung_und_Urkunde()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var mitglieder = t.Dienst(db, jonas, Heute);
        var dienst = new EhrungsDienst(db, new FesteAusfuehrung(jonas), Zeit(Heute), mitglieder);
        var (treu, _) = await mitglieder.AufnehmenAsync(new Aufnahme("Hedwig", "Treu", new(1950, 5, 1), Geschlecht.Weiblich, new(1977, 3, 1), Mitgliedsstatus.Passiv, [], Wohnen.Unbekannt), A);
        var (weg, _) = await mitglieder.AufnehmenAsync(new Aufnahme("Horst", "Weg", new(1950, 5, 1), Geschlecht.Maennlich, new(1977, 9, 1), Mitgliedsstatus.Passiv, [], Wohnen.Unbekannt), A);
        await mitglieder.AustretenAsync(weg, new(2027, 7, 1), null, A);
        var liste = await dienst.VorschlaegeAsync(2027, A);
        var v = liste.Single(x => x.PersonId == treu);
        (v.Regel.Jahre, v.Am, v.Verliehen).ShouldBe((50, new(2027, 3, 1), null));
        liste.ShouldNotContain(x => x.PersonId == weg);   // am Jahrestag schon ausgetreten
        (await dienst.VorschlaegeAsync(2028, A)).ShouldNotContain(x => x.PersonId == treu);
        liste.ShouldContain(x => x.Regel.Rolle == Rolle.Kassenwart);   // Bernd Albers, 15 Jahre im Amt
        var id = (await dienst.VerleihenAsync(treu, v.Regel.Id, null, Heute, A)).Wert;
        (await GrundcodeAsync(() => dienst.VerleihenAsync(treu, v.Regel.Id, null, Heute, A))).ShouldBe("SCHON_GEEHRT");
        var erneut = await dienst.VorschlaegeAsync(2027, A);
        erneut.Single(x => x.PersonId == treu).ShouldSatisfyAllConditions(x => x.Verliehen.ShouldBe(Heute), x => x.Id.ShouldBe(v.Id));   // Schlüssel der Zeile bleibt
        erneut.Select(x => x.Id).ShouldBeUnique();
        (await dienst.UrkundeAsync(id, A)).ShouldSatisfyAllConditions(u => u.Name.ShouldBe("Hedwig Treu"), u => u.Jahre.ShouldBe(50));
        await dienst.RegelBeendenAsync(v.Regel.Id, A);
        (await dienst.VorschlaegeAsync(2027, A)).ShouldNotContain(x => x.PersonId == treu);
        (await dienst.VerlieheneAsync(treu, A)).Single().Anlass.ShouldBe("50 Jahre Mitgliedschaft");
        await dienst.ZuruecknehmenAsync(id, A);
        (await dienst.VerlieheneAsync(treu, A)).ShouldBeEmpty();
        var lena = await PersonAsync(db, "lena.kemper");
        (await GrundcodeAsync(() => new EhrungsDienst(db, new FesteAusfuehrung(lena), Zeit(Heute), t.Dienst(db, lena, Heute)).VorschlaegeAsync(2027, A))).ShouldBe("NICHT_VERWALTEND");
    }

    [Fact]
    public async Task Bestandsmeldung_bleibt_wie_gemeldet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var mitglieder = t.Dienst(db, jonas, Heute);
        VerbandsDienst Dienst(DateOnly tag) => new(db, new FesteAusfuehrung(jonas), Zeit(tag), mitglieder);
        var sportbund = (await Dienst(Heute).VerbaendeAsync(A)).First(z => z.IstVerein).VerbandId;
        DateOnly stichtag = new(Heute.Year, 1, 1);
        var vorher = await Dienst(Heute).BestandAsync(sportbund, stichtag, A);
        vorher.Zahlen.Where(z => z.Fachcode is null).Sum(z => z.Summe).ShouldBe(vorher.Gesamt - vorher.OhneAlter);
        await Dienst(Heute).GemeldetAsync(sportbund, stichtag, A);

        // Nachträglich bekannt gewordenes Mitglied: neue Zahl, alte Meldung unverändert
        await t.Dienst(db, jonas, Heute.AddDays(1)).AufnehmenAsync(new Aufnahme("Kim", "Nachtrag", new(2001, 5, 1), Geschlecht.OhneAngabe, new(Heute.Year - 1, 3, 1), Mitgliedsstatus.Aktiv, [], Wohnen.Unbekannt), A);
        var danach = await Dienst(Heute.AddDays(2)).BestandAsync(sportbund, stichtag, A);
        (danach.Gesamt, danach.OhneFachverband).ShouldBe((vorher.Gesamt + 1, vorher.OhneFachverband + 1));
        (await Dienst(Heute.AddDays(2)).MeldungenAsync(A))[0].Gesamt.ShouldBe(vorher.Gesamt);

        var xml = XDocument.Parse(Encoding.UTF8.GetString((await Dienst(Heute.AddDays(2)).XmlAsync(sportbund, stichtag, A)).Inhalt).TrimStart('\uFEFF'));
        xml.Root!.Name.LocalName.ShouldBe("Mitglieder");
        xml.Root.Element("Verein")!.Element("Nummer")!.Value.ShouldBe("900123");
        xml.Root.Elements("Zahlen").Where(z => z.Element("Typ")!.Value == "A").Sum(z => (int)z.Element("AnzahlM")! + (int)z.Element("AnzahlW")! + (int)z.Element("AnzahlD")!).ShouldBe(danach.Gesamt);
        xml.Root.Elements("Zahlen").Where(z => z.Element("Typ")!.Value == "B").Select(z => z.Element("Fachverband")!.Value).Distinct().ShouldBe(["901", "902", "903"]);

        // Ausnahme von WK-1212 nur für die Meldedatei: Sie enthält kleine Zahlen genau, die Anzeige verdeckt sie
        var genau = xml.Root.Elements("Zahlen").SelectMany(z => new[] { (int)z.Element("AnzahlM")!, (int)z.Element("AnzahlW")!, (int)z.Element("AnzahlD")! }).ToList();
        genau.ShouldContain(n => n > 0 && n < Kleingruppen.Personen);
        var (anzeige, _) = VerbandsDienst.Anzeige(danach);
        anzeige.Count.ShouldBeLessThan(danach.Zahlen.Count);   // Jahrgänge zu Altersgruppen zusammengefasst
        anzeige.Where(z => z.Fachcode == null && z.Summe != null).Sum(z => z.Summe!.Value).ShouldBeLessThanOrEqualTo(danach.Gesamt);
        anzeige.SelectMany(z => new[] { z.Weiblich, z.Maennlich, z.Divers, z.Summe }).ShouldAllBe(n => n == null || n == 0 || n >= Kleingruppen.Personen);

        // Der Fachverband bekommt nur seine Abteilung, ohne Vereinsnummer gibt es keine XML-Datei
        var fach = (await Dienst(Heute).VerbaendeAsync(A)).First(z => z.Fachcode == "903").VerbandId;
        (await Dienst(Heute).BestandAsync(fach, stichtag, A)).ShouldSatisfyAllConditions(b => b.Gesamt.ShouldBeLessThan(vorher.Gesamt), b => b.Zahlen.ShouldAllBe(z => z.Fachcode == null));
        (await GrundcodeAsync(() => Dienst(Heute).XmlAsync(fach, stichtag, A))).ShouldBe("VEREINSNUMMER_FEHLT");
    }

    [Fact]
    public async Task Auswertung_zaehlt_Statuswechsel_nicht_als_Austritt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var mitglieder = t.Dienst(db, jonas, Heute);
        var dienst = new StatistikDienst(db, Zeit(Heute), mitglieder);
        var vorher = await StatistikDienst.RechnenAsync(db, Heute, Heute, A);
        var (neu, _) = await mitglieder.AufnehmenAsync(new Aufnahme("Rita", "Kurz", new(1990, 5, 1), Geschlecht.Weiblich, new(Heute.Year - 2, 2, 1), Mitgliedsstatus.Aktiv, [], Wohnen.Unbekannt), A);
        await mitglieder.AustretenAsync(neu, new(Heute.Year - 1, 12, 31), null, A);
        var s = await StatistikDienst.RechnenAsync(db, Heute, Heute, A);
        (s.Gesamt, s.Alter.Sum(z => z.Summe) + s.OhneAlter).ShouldBe((vorher.Gesamt, s.Gesamt));
        s.Entwicklung.Count.ShouldBe(StatistikDienst.Jahre);
        s.Entwicklung[^1].Bestand.ShouldBe(s.Gesamt);
        (s.Entwicklung[^3].Eintritte, s.Entwicklung[^2].Austritte, s.Entwicklung[^1].Austritte).ShouldBe((vorher.Entwicklung[^3].Eintritte + 1, vorher.Entwicklung[^2].Austritte + 1, vorher.Entwicklung[^1].Austritte));
        s.Entwicklung.Zip(s.Entwicklung.Skip(1)).ShouldAllBe(p => p.Second.Bestand >= 0);
        s.Anwesenheit.ShouldAllBe(z => z.Quote == null || (z.Quote >= 0 && z.Quote <= 100));
        s.Anwesenheit.ShouldNotBeEmpty();

        // Was die Seite zeigt (WK-1212): keine Gruppe unter 5, und keine verdeckte Zahl aus einer Summe zurückrechenbar
        var zeigt = await dienst.AuswertenAsync(Heute, A);
        int?[] alle = [.. zeigt.Alter.SelectMany(z => new[] { z.Summe, z.Weiblich, z.Maennlich, z.Divers }), .. zeigt.Status.Select(x => x.Anzahl), .. zeigt.Abteilungen.Select(x => x.Anzahl),
            .. zeigt.Entwicklung.SelectMany(j => new[] { j.Eintritte, j.Austritte }), zeigt.OhneAlter];
        alle.ShouldAllBe(n => n == null || n == 0 || n >= Kleingruppen.Personen);
        zeigt.Alter.Select(z => z.Summe).Append(zeigt.OhneAlter).Count(n => n == null).ShouldNotBe(1);
        zeigt.Alter.Where(z => z.Summe != null).ShouldAllBe(z => new[] { z.Weiblich, z.Maennlich, z.Divers }.Count(n => n == null) != 1);
        zeigt.Anwesenheit.ShouldAllBe(z => (z.Quote == null) == (z.ImSchnitt == null));
        zeigt.Entwicklung.ShouldAllBe(j => (j.Eintritte == null) == (j.Austritte == null));   // sonst über den Bestand des Vorjahres zurückrechenbar
    }

    [Theory]
    [InlineData(new[] { 12, 3, 7, 0 }, true, new[] { false, true, true, false })]
    [InlineData(new[] { 12, 3, 1 }, true, new[] { false, true, true })]
    [InlineData(new[] { 12, 3, 7 }, false, new[] { false, true, false })]
    [InlineData(new[] { 3, 0, 0 }, true, new[] { true, false, false })]
    [InlineData(new[] { 5, 20 }, true, new[] { false, false })]
    public void Kleine_Gruppen_werden_auch_gegen_Summen_verdeckt(int[] werte, bool summe, bool[] erwartet) =>
        Kleingruppen.Verdeckt(werte, summe).ShouldBe(erwartet);

    [Fact]
    public async Task Geburtstag_nur_mit_Einwilligung_und_ein_Gruss()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, anna) = (await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "anna.brinkmann"));
        var mats = (await db.Gueltig<Personenname>(Heute).SingleAsync(n => n.Vorname == "Mats" && n.Nachname == "Brinkmann", A)).PersonId;
        var geburt = (await db.Gueltig<Personenkern>(Heute).SingleAsync(k => k.PersonId == mats, A)).Geburtsdatum;
        var tag = GeburtstagsDienst.Naechster(geburt, Heute);
        GeburtstagsDienst Dienst(Guid wer, DateOnly am) => new(db, new FesteAusfuehrung(wer), Zeit(am), new(db, new FesteAusfuehrung(wer), Zeit(am)));
        (await Dienst(jonas, tag).AnsichtAsync(A)).Bald.ShouldContain(g => g.PersonId == mats && g.Tag == tag);
        (await GrundcodeAsync(() => Dienst(jonas, tag.AddDays(-3)).GruessenAsync(mats, "Hallo", A))).ShouldBe("ZU_FRUEH");
        await Dienst(jonas, tag).GruessenAsync(mats, "Alles Gute!", A);
        (await db.Q<Postausgangseintrag>().CountAsync(e => e.Anlass == "Geburtstag" && e.EmpfaengerPersonId == mats, A)).ShouldBe(0);   // geht an die Eltern
        (await GrundcodeAsync(() => Dienst(jonas, tag).GruessenAsync(mats, "Alles Gute!", A))).ShouldBe("SCHON_GEGRUESST");
        await Dienst(anna, tag).SetzenAsync(mats, false, A);
        (await Dienst(jonas, tag).AnsichtAsync(A)).Bald.ShouldNotContain(g => g.PersonId == mats);
        (await GrundcodeAsync(() => Dienst(anna, tag).SetzenAsync(jonas, true, A))).ShouldBe("KEINE_BEFUGNIS");
    }
}
