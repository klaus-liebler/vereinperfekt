using Microsoft.EntityFrameworkCore;
using CorePerfect.Ablauf;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Abwesenheit einmal melden (UC-709). Jeder Test läuft in einer Transaktion, die er nicht abschließt.</summary>
public class AbwesenheitTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Start = Testdatenbank.Turniertag;
    private static readonly DateOnly Trainingstag = Start.AddDays(10);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private sealed record Dienste(Guid Ich, AbwesenheitDienst Abwesenheit, VertretungDienst Vertretung, AufgabenDienst Aufgaben, HeuteDienst Heute);

    private async Task<Dienste> DiensteAsync(PostgresDatenbank db, string? kennung, DateTimeOffset? jetzt = null)
    {
        Guid? angemeldet = kennung is null ? null : await PersonAsync(db, kennung);   // null = Automatik
        var ich = angemeldet ?? default;
        var zeit = new LaufendeZeit(jetzt ?? new DateTimeOffset(Start.ToDateTime(new(9, 0)), TimeSpan.Zero));
        var (wer, turniere, auswaerts) = (new FesteAusfuehrung(angemeldet), t.Turniere(db, angemeldet), t.Auswaerts(db, angemeldet));
        var post = new Postausgang(db, wer, zeit);
        var veranstaltungen = new VeranstaltungsDienst(db, wer, zeit, turniere, post);
        var aufgaben = new AufgabenDienst(db, wer, zeit, veranstaltungen, post);
        var vertretung = new VertretungDienst(db, wer, zeit, turniere, post);
        var heute = new HeuteDienst(db, wer, zeit, auswaerts, t.Dienst(db, ich, Start), null!, aufgaben, null!, post);
        return new(ich, new(db, wer, zeit, heute, auswaerts, new(db, wer, zeit, turniere, auswaerts, post), new(db, wer, zeit, auswaerts, new(db, wer, zeit, turniere, auswaerts, post), turniere, post), new(db, wer, zeit, veranstaltungen, auswaerts, post), aufgaben, vertretung, post, turniere), vertretung, aufgaben, heute);
    }

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public async Task Mutter_meldet_das_Kind_einmal_ab_und_nimmt_es_wieder_zurueck()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var mutter = await DiensteAsync(db, "kerstin.overbeck");
        var noah = await db.Gueltig<Personenname>(Start).Where(n => n.Vorname == "Noah").Select(n => n.PersonId).SingleAsync(A);
        var (von, bis) = (Trainingstag.AddDays(-1), Trainingstag.AddDays(8));

        var vorschau = await mutter.Abwesenheit.AbwesenheitVorschauAsync([noah], von, bis, A);
        vorschau.Termine.Count(x => x.Folge == Abwesenheitsfolge.Absagen).ShouldBeGreaterThanOrEqualTo(2);
        vorschau.Fragbar.ShouldBeEmpty();
        (await db.Q<Abwesenheit>().AnyAsync(A)).ShouldBeFalse();   // die Vorschau ändert nichts

        await mutter.Abwesenheit.AbwesenheitMeldenAsync(new([noah], von, bis, null, true, []), A);
        var termine = (await mutter.Heute.TermineAsync(mutter.Ich, von, bis, A)).Where(x => x.Art == Terminart.Training && x.Ausfall is null).ToList();
        termine.ShouldNotBeEmpty();
        termine.SelectMany(x => x.Personen).Where(p => p.PersonId == noah).ShouldAllBe(p => p.Antwort == Antwort.Absage);
        (await GrundcodeAsync(() => mutter.Abwesenheit.AbwesenheitVorschauAsync([noah], bis, bis.AddDays(3), A))).ShouldBe("SCHON_GEMELDET");

        var fremd = await DiensteAsync(db, "derya.yilmaz");
        (await GrundcodeAsync(() => fremd.Abwesenheit.AbwesenheitVorschauAsync([noah], von, bis, A))).ShouldBe("KEINE_BEFUGNIS");
        var zeile = (await mutter.Abwesenheit.MeineAbwesenheitenAsync(A)).Zeilen.ShouldHaveSingleItem();
        zeile.Abgesagt.ShouldBe(vorschau.Termine.Count(x => x.Folge == Abwesenheitsfolge.Absagen));
        (await GrundcodeAsync(() => fremd.Abwesenheit.AbwesenheitZurueckziehenAsync(zeile.Id, A))).ShouldBe("UNBEKANNT");

        await mutter.Abwesenheit.AbwesenheitZurueckziehenAsync(zeile.Id, A);
        (await mutter.Heute.TermineAsync(mutter.Ich, von, bis, A)).Where(x => x.Art == Terminart.Training && x.Ausfall is null).SelectMany(x => x.Personen).Where(p => p.PersonId == noah)
            .ShouldAllBe(p => p.Antwort == Antwort.Zusage);
        (await mutter.Abwesenheit.MeineAbwesenheitenAsync(A)).Zeilen.ShouldBeEmpty();
    }

    [Fact]
    public async Task Vertretungen_werden_der_Reihe_nach_gefragt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (nina, lena, petra) = (await DiensteAsync(db, "nina.rolfes"), await DiensteAsync(db, "lena.kemper"), await DiensteAsync(db, "petra.lohmann"));
        var jonas = await PersonAsync(db, "jonas.brinkmann");
        var vorschau = await nina.Abwesenheit.AbwesenheitVorschauAsync([nina.Ich], Trainingstag, Trainingstag, A);
        vorschau.Termine.Single(x => x.Folge == Abwesenheitsfolge.Vertreten).Titel.ShouldContain("Inklusionsteam");
        var ensembles = new[] { await PersonAsync(db, "ute.hoffmann"), await db.Q<Personenname>().Where(p => p.Vorname == "Sophie").Select(p => p.PersonId).FirstAsync(A) };
        vorschau.Fragbar.Select(f => f.Id).ShouldBe([lena.Ich, petra.Ich, .. ensembles], ignoreOrder: true);   // Jonas leitet zur selben Zeit die E-Jugend
        (await GrundcodeAsync(() => nina.Abwesenheit.AbwesenheitMeldenAsync(new([nina.Ich], Trainingstag, Trainingstag, null, true, [jonas]), A))).ShouldBe("NICHT_FRAGBAR");

        await nina.Abwesenheit.AbwesenheitMeldenAsync(new([nina.Ich], Trainingstag, Trainingstag, null, true, [lena.Ich, petra.Ich]), A);
        async Task<List<Guid>> GefragtAsync() => await db.Q<Vertretungsanfrage>().Where(a => a.AbwesenheitId != null).OrderBy(a => a.Id).Select(a => a.PersonId).ToListAsync(A);
        (await GefragtAsync()).ShouldBe([lena.Ich]);
        (await nina.Vertretung.WeiterfragenAsync(A)).ShouldBe(0);   // Lena hat noch Zeit

        var e = await db.Gueltig<Einheitsangaben>(Start).Where(x => x.Name == "Inklusionsteam Fußball").Select(x => x.EinheitId).SingleAsync(A);
        var termin = new Terminschluessel(await db.Q<Regeltermin>().Where(r => r.EinheitId == e).Select(r => r.Id).SingleAsync(A), Trainingstag);
        (await lena.Vertretung.AnsichtAsync(termin, A)).Meine!.Von.ShouldBe("Nina Rolfes");
        await lena.Vertretung.AntwortenAsync(termin, Antwort.Absage, A);
        (await GefragtAsync()).ShouldBe([lena.Ich, petra.Ich]);   // sofort weiter, nicht erst zur vollen Stunde

        // Keine Antwort: Nach der Wartezeit ist die Reihe zu Ende, Nina und die Abteilungsleitung erfahren es genau einmal
        var spaeter = await DiensteAsync(db, "nina.rolfes", new DateTimeOffset(Start.AddDays(2).ToDateTime(new(9, 0)), TimeSpan.Zero));
        await spaeter.Vertretung.WeiterfragenAsync(A);
        await spaeter.Vertretung.WeiterfragenAsync(A);
        (await db.Q<Postausgangseintrag>().Where(p => p.Betreff == "Noch keine Vertretung" && p.Weg == Zustellweg.Mail).Select(p => p.EmpfaengerPersonId).ToListAsync(A)).ShouldBe([nina.Ich, petra.Ich], ignoreOrder: true);
        (await VertretungDienst.OhneVertretungAsync(db, petra.Ich, new LaufendeZeit(new DateTimeOffset(Start.AddDays(2).ToDateTime(new(9, 0)), TimeSpan.Zero)), A)).ShouldHaveSingleItem().Text.ShouldContain("Inklusionsteam");

        // Petra darf auch spät noch zusagen; „doch da“ sagt ihr ab
        await petra.Vertretung.AntwortenAsync(termin, Antwort.Zusage, A);
        var zeile = (await nina.Abwesenheit.MeineAbwesenheitenAsync(A)).Zeilen.ShouldHaveSingleItem();
        zeile.Vertretungen.ShouldHaveSingleItem().Name.ShouldBe("Petra Lohmann");
        await nina.Abwesenheit.AbwesenheitZurueckziehenAsync(zeile.Id, A);
        (await db.Q<Postausgangseintrag>().AnyAsync(p => p.EmpfaengerPersonId == petra.Ich && p.Betreff == "Vertretung nicht mehr nötig", A)).ShouldBeTrue();
        (await db.Q<Vertretungsanfrage>().AnyAsync(a => a.AbwesenheitId != null && a.BeendetDurchId == null, A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Aufgaben_sieht_so_lange_auch_die_Vertretung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (nina, lena) = (await DiensteAsync(db, "nina.rolfes"), await DiensteAsync(db, "lena.kemper"));
        await nina.Aufgaben.AnlegenAsync(new(null, null, null, "Bälle aufpumpen", null, Start.AddDays(3), null, nina.Ich), A);
        async Task<Aufgabenzeile?> BeiLenaAsync(Dienste d) => (await d.Aufgaben.KorbAsync(A)).Meine.SingleOrDefault(z => z.Angaben.Text == "Bälle aufpumpen");
        (await BeiLenaAsync(lena)).ShouldBeNull();

        await nina.Abwesenheit.AbwesenheitMeldenAsync(new([nina.Ich], Start, Start.AddDays(1), lena.Ich, true, []), A);
        var z = (await BeiLenaAsync(lena)).ShouldNotBeNull();
        (z.InVertretung, z.Meine, z.Abhaken, z.Person).ShouldBe((true, false, true, "Nina Rolfes"));
        (await BeiLenaAsync(await DiensteAsync(db, "lena.kemper", new DateTimeOffset(Start.AddDays(2).ToDateTime(new(9, 0)), TimeSpan.Zero)))).ShouldBeNull();   // danach wie vorher
        await lena.Aufgaben.ErledigtAsync(z.Id, true, A);
        (await db.Q<Aufgabe>().SingleAsync(a => a.Id == z.Id, A)).PersonId.ShouldBe(nina.Ich);
    }

    [Fact]
    public async Task Spaeter_angelegte_Termine_sagt_die_Automatik_ab_ausser_jemand_hat_selbst_geantwortet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var mutter = await DiensteAsync(db, "kerstin.overbeck");
        var noah = await db.Gueltig<Personenname>(Start).Where(n => n.Vorname == "Noah").Select(n => n.PersonId).SingleAsync(A);
        var (von, bis) = (Trainingstag.AddDays(-1), Trainingstag.AddDays(8));
        await mutter.Abwesenheit.AbwesenheitMeldenAsync(new([noah], von, bis, null, true, []), A);
        var gruppe = await db.Gueltig<Einheitsangaben>(Start).Where(e => db.Gueltig<Mitgliedschaft>(Start).Any(m => m.PersonId == noah && m.EinheitId == e.EinheitId) && e.Art != Einheitsart.Verein
            && db.Q<Regeltermin>().Any(r => r.EinheitId == e.EinheitId)).Select(e => e.EinheitId).FirstAsync(A);
        async Task<Gruppentermin> ZusatzAsync(DateOnly tag)
        {
            var g = new Gruppentermin { EinheitId = gruppe, Datum = tag, Beginn = new(7, 0), Ende = new(8, 0) };
            g.AngelegtVon(db.NeuerVorgang("Test", new FesteAusfuehrung(null), new LaufendeZeit(new DateTimeOffset(Start.ToDateTime(new(9, 0)), TimeSpan.Zero))));
            db.Add(g);
            await db.SaveChangesAsync(A);
            return g;
        }

        async Task<Rueckmeldung?> LetzteAsync(Gruppentermin g) => await db.Q<Rueckmeldung>().Include(r => r.Vorgang).Where(r => r.GruppenterminId == g.Id && r.PersonId == noah).OrderByDescending(r => r.Id).FirstOrDefaultAsync(A);
        var (neu, doch, danach) = (await ZusatzAsync(Trainingstag.AddDays(1)), await ZusatzAsync(Trainingstag.AddDays(2)), await ZusatzAsync(bis.AddDays(1)));
        await new AnwesenheitDienst(db, new FesteAusfuehrung(mutter.Ich), new LaufendeZeit(new DateTimeOffset(Start.ToDateTime(new(9, 30)), TimeSpan.Zero)), t.Turniere(db, mutter.Ich), t.Auswaerts(db, mutter.Ich),
            new Postausgang(db, new FesteAusfuehrung(mutter.Ich), new LaufendeZeit(new DateTimeOffset(Start.ToDateTime(new(9, 30)), TimeSpan.Zero)))).AntwortenAsync(new(doch.Id, null), noah, Antwort.Zusage, null, A);

        var nachts = await DiensteAsync(db, null, new DateTimeOffset(Start.AddDays(1).ToDateTime(new(2, 0)), TimeSpan.Zero));
        (await nachts.Abwesenheit.NachtraeglichAbsagenAsync(A)).ShouldBe(0);
        var automatik = await DiensteAsync(db, null, new DateTimeOffset(Start.AddDays(1).ToDateTime(new(9, 0)), TimeSpan.Zero));
        (await automatik.Abwesenheit.NachtraeglichAbsagenAsync(A)).ShouldBe(1);
        (await automatik.Abwesenheit.NachtraeglichAbsagenAsync(A)).ShouldBe(0);
        var absage = (await LetzteAsync(neu)).ShouldNotBeNull();
        (absage.Antwort, absage.Vorgang.Kanal, absage.Vorgang.HandelndePersonId).ShouldBe((Antwort.Absage, Kanal.Automatik, null));
        absage.Vorgang.Regel.ShouldNotBeNullOrEmpty();
        (await LetzteAsync(doch))!.Antwort.ShouldBe(Antwort.Zusage);
        (await LetzteAsync(danach)).ShouldBeNull();

        await mutter.Abwesenheit.AbwesenheitZurueckziehenAsync(absage.AbwesenheitId!.Value, A);
        (await LetzteAsync(neu))!.Antwort.ShouldBe(Antwort.Zusage);
        await ZusatzAsync(Trainingstag.AddDays(3));
        (await automatik.Abwesenheit.NachtraeglichAbsagenAsync(A)).ShouldBe(0);   // „doch da“
    }

    [Fact]
    public async Task Aus_dem_Zeitraum_verlegt_loest_die_Absage_und_sagt_Bescheid()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var mutter = await DiensteAsync(db, "kerstin.overbeck");
        var noah = await db.Gueltig<Personenname>(Start).Where(n => n.Vorname == "Noah").Select(n => n.PersonId).SingleAsync(A);
        var (von, bis) = (Trainingstag.AddDays(-1), Trainingstag.AddDays(8));
        await mutter.Abwesenheit.AbwesenheitMeldenAsync(new([noah], von, bis, null, true, []), A);
        var absagen = await db.Q<Rueckmeldung>().Where(r => r.AbwesenheitId != null && r.GruppenterminId != null && r.PersonId == noah).OrderBy(r => r.Id).ToListAsync(A);
        var (verlegt, bleibt) = (absagen[0].GruppenterminId!.Value, absagen[1].GruppenterminId!.Value);
        async Task VerlegenAsync(Guid id, DateOnly tag)
        {
            var g = await db.Q<Gruppentermin>().SingleAsync(x => x.Id == id, A);
            g.NeuesDatum = tag;
            g.GeaendertVon(db.NeuerVorgang("Test", new FesteAusfuehrung(null), new LaufendeZeit(new DateTimeOffset(Start.AddDays(1).ToDateTime(new(8, 30)), TimeSpan.Zero))));
            await db.SaveChangesAsync(A);
        }

        await VerlegenAsync(verlegt, bis.AddDays(3));
        await VerlegenAsync(bleibt, bis);
        var zeit = new LaufendeZeit(new DateTimeOffset(Start.AddDays(1).ToDateTime(new(9, 0)), TimeSpan.Zero));
        (await Abwesenheitsverlegung.LoesenAsync(db, new Postausgang(db, new FesteAusfuehrung(null), zeit), zeit, verlegt, A)).ShouldBe(1);
        (await Abwesenheitsverlegung.LoesenAsync(db, new Postausgang(db, new FesteAusfuehrung(null), zeit), zeit, null, A)).ShouldBe(0);   // nur einmal, und innen verlegt bleibt abgesagt
        async Task<Rueckmeldung> LetzteAsync(Guid id) => await db.Q<Rueckmeldung>().Where(r => r.GruppenterminId == id && r.PersonId == noah).OrderByDescending(r => r.Id).FirstAsync(A);
        (await LetzteAsync(verlegt)).Antwort.ShouldBeNull();
        (await LetzteAsync(bleibt)).Antwort.ShouldBe(Antwort.Absage);
        (await db.Q<Postausgangseintrag>().AnyAsync(p => p.EmpfaengerPersonId == mutter.Ich && p.Betreff == "Termin verlegt: Abmeldung gilt nicht mehr", A)).ShouldBeTrue();
        (await mutter.Abwesenheit.MeineAbwesenheitenAsync(A)).Zeilen.ShouldHaveSingleItem().Abgesagt.ShouldBe(await db.Q<Rueckmeldung>().CountAsync(r => r.AbwesenheitId != null, A) - 1);

        // Zurück in den Zeitraum: wieder abgesagt
        await VerlegenAsync(verlegt, bis);
        await (await DiensteAsync(db, null, new DateTimeOffset(Start.AddDays(1).ToDateTime(new(10, 0)), TimeSpan.Zero))).Abwesenheit.NachtraeglichAbsagenAsync(A);
        (await LetzteAsync(verlegt)).Antwort.ShouldBe(Antwort.Absage);
    }

    [Fact]
    public async Task Leitung_meldet_ein_Kind_von_ihrer_Gruppe_ab_und_die_Mutter_nimmt_es_zurueck()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (mutter, leitung, fremd) = (await DiensteAsync(db, "kerstin.overbeck"), await DiensteAsync(db, "ute.hoffmann"), await DiensteAsync(db, "derya.yilmaz"));
        var noah = await db.Gueltig<Personenname>(Start).Where(n => n.Vorname == "Noah").Select(n => n.PersonId).SingleAsync(A);
        var gruppe = await db.Gueltig<Einheitsangaben>(Start).Where(e => db.Gueltig<Mitgliedschaft>(Start).Any(m => m.PersonId == noah && m.EinheitId == e.EinheitId) && e.Art != Einheitsart.Verein
            && db.Q<Regeltermin>().Any(r => r.EinheitId == e.EinheitId)).Select(e => e.EinheitId).FirstAsync(A);
        var (von, bis) = (Trainingstag.AddDays(-1), Trainingstag.AddDays(8));
        (await GrundcodeAsync(() => fremd.Abwesenheit.VonGruppeAbmeldenAsync(gruppe, noah, von, bis, A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        (await GrundcodeAsync(() => fremd.Abwesenheit.GruppenabmeldungenAsync(gruppe, A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        (await GrundcodeAsync(() => leitung.Abwesenheit.VonGruppeAbmeldenAsync(gruppe, fremd.Ich, von, bis, A))).ShouldBe("NICHT_IN_GRUPPE");

        var termine = await leitung.Abwesenheit.GruppentermineAsync(gruppe, von, bis, A);
        termine.Count.ShouldBeGreaterThan(0);
        await leitung.Abwesenheit.VonGruppeAbmeldenAsync(gruppe, noah, von, bis, A);
        (await GrundcodeAsync(() => leitung.Abwesenheit.VonGruppeAbmeldenAsync(gruppe, noah, bis, bis, A))).ShouldBe("SCHON_GEMELDET");
        var zeile = (await leitung.Abwesenheit.GruppenabmeldungenAsync(gruppe, A)).Zeilen.ShouldHaveSingleItem();
        (zeile.PersonId, zeile.Abgesagt).ShouldBe((noah, termine.Count));
        (await db.Q<Postausgangseintrag>().AnyAsync(p => p.EmpfaengerPersonId == mutter.Ich && p.Betreff.EndsWith(": abgemeldet"), A)).ShouldBeTrue();

        // Meldet die Mutter zusätzlich selbst und nimmt es zurück, bleibt die Abmeldung der Leitung bestehen
        await mutter.Abwesenheit.AbwesenheitMeldenAsync(new([noah], von, bis, null, true, []), A);
        var eigene = (await mutter.Abwesenheit.MeineAbwesenheitenAsync(A)).Zeilen;
        eigene.Count.ShouldBe(2);
        await mutter.Abwesenheit.AbwesenheitZurueckziehenAsync(eigene.Single(z => z.Id != zeile.Id).Id, A);
        (await leitung.Abwesenheit.GruppenabmeldungenAsync(gruppe, A)).Zeilen.ShouldHaveSingleItem().Abgesagt.ShouldBe(termine.Count);

        (await GrundcodeAsync(() => fremd.Abwesenheit.AbwesenheitZurueckziehenAsync(zeile.Id, A))).ShouldBe("UNBEKANNT");
        await mutter.Abwesenheit.AbwesenheitZurueckziehenAsync(zeile.Id, A);
        (await leitung.Abwesenheit.GruppenabmeldungenAsync(gruppe, A)).Zeilen.ShouldBeEmpty();
        (await db.Q<Rueckmeldung>().Where(r => r.PersonId == noah && r.GruppenterminId != null).ToListAsync(A)).GroupBy(r => r.GruppenterminId).ShouldAllBe(g => g.OrderBy(r => r.Id).Last().Antwort == Antwort.Zusage);
    }

    [Fact]
    public async Task Ohne_Haken_bei_Absagen_bleiben_auch_spaetere_Termine_offen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var mutter = await DiensteAsync(db, "kerstin.overbeck");
        var noah = await db.Gueltig<Personenname>(Start).Where(n => n.Vorname == "Noah").Select(n => n.PersonId).SingleAsync(A);
        await mutter.Abwesenheit.AbwesenheitMeldenAsync(new([noah], Trainingstag, Trainingstag.AddDays(8), null, false, []), A);
        (await (await DiensteAsync(db, null)).Abwesenheit.NachtraeglichAbsagenAsync(A)).ShouldBe(0);
    }
}
