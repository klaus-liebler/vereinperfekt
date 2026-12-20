using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Abmelden, Zusagen und Anwesenheit. Jeder Test läuft in einer Transaktion, die er nicht abschließt.</summary>
public class AnwesenheitDienstTests(Testdatenbank t)
{
    private static readonly DateOnly Start = Testdatenbank.Turniertag;
    private static readonly DateOnly Trainingstag = Start.AddDays(10);   // Demodaten: E-Jugend 17:00–18:30, Inklusionsteam 17:30–19:00

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static Task<Guid> VornameAsync(PostgresDatenbank db, string vorname) => db.Gueltig<Personenname>(Start).Where(n => n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Start).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private static async Task<Terminschluessel> TerminAsync(PostgresDatenbank db, string gruppe, DateOnly? tag = null)
    {
        var e = await EinheitAsync(db, gruppe);
        return new(await db.Q<Regeltermin>().Where(r => r.EinheitId == e).Select(r => r.Id).SingleAsync(A), tag ?? Trainingstag);
    }

    /// <summary>Dienst zu einer Uhrzeit (Weltzeit, vormittags unkritisch) an einem Tag.</summary>
    private async Task<AnwesenheitDienst> DienstAsync(PostgresDatenbank db, string kennung, DateOnly? tag = null, int stunde = 9)
    {
        var person = await PersonAsync(db, kennung);
        var zeit = new LaufendeZeit(new DateTimeOffset((tag ?? Start).ToDateTime(new TimeOnly(stunde, 0)), TimeSpan.Zero));
        return new(db, new FesteAusfuehrung(person), zeit, t.Turniere(db, person), t.Auswaerts(db, person));
    }

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public async Task Alle_sind_dabei_bis_die_Mutter_abmeldet_Fremde_duerfen_nicht_und_sehen_nichts()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (termin, noah) = (await TerminAsync(db, "Fußball E-Jugend"), await VornameAsync(db, "Noah"));
        var mutter = await DienstAsync(db, "kerstin.overbeck");

        var vorher = await mutter.TeilnahmeAsync(termin, A);
        (vorher.Zusagepflicht, vorher.Meine.Single().Antwort, vorher.Liste.Count, vorher.Erfassen.Erlaubt).ShouldBe((false, null, 0, false));
        await mutter.AntwortenAsync(termin, noah, Antwort.Absage, " Familienfeier ", A);
        await mutter.AntwortenAsync(termin, noah, Antwort.Absage, "Familienfeier", A);   // noch einmal dasselbe: keine zweite Zeile
        (await db.Q<Rueckmeldung>().CountAsync(r => r.PersonId == noah && r.GruppenterminId != null, A)).ShouldBe(1);

        var leitung = await (await DienstAsync(db, "jonas.brinkmann")).TeilnahmeAsync(termin, A);
        (leitung.Abgemeldet, leitung.Dabei).ShouldBe((1, leitung.Liste.Count(z => z.Rolle == Anwesenheitsrolle.Teilnehmend) - 1));
        leitung.Liste.Single(z => z.PersonId == noah).Bemerkung.ShouldBe("Familienfeier");

        var fremd = await DienstAsync(db, "derya.yilmaz");
        (await GrundcodeAsync(() => fremd.AntwortenAsync(termin, noah, Antwort.Zusage, null, A))).ShouldBe("KEINE_BEFUGNIS");
        var sicht = await fremd.TeilnahmeAsync(termin, A);
        (sicht.Meine.Count, sicht.Liste.Count).ShouldBe((0, 0));

        await mutter.AntwortenAsync(termin, noah, Antwort.Zusage, null, A);   // kommt doch: die letzte Antwort gilt
        (await mutter.TeilnahmeAsync(termin, A)).Meine.Single().Antwort.ShouldBe(Antwort.Zusage);

        (await GrundcodeAsync(async () => await (await DienstAsync(db, "kerstin.overbeck", Trainingstag, 17)).AntwortenAsync(termin, noah, Antwort.Absage, null, A))).ShouldBe("BEGONNEN");
        (await GrundcodeAsync(async () => await mutter.AntwortenAsync(await TerminAsync(db, "Fußball E-Jugend", Start.AddDays(3)), noah, Antwort.Absage, null, A))).ShouldBe("FAELLT_AUS");
    }

    [Fact]
    public async Task Gruppe_mit_Zusagepflicht_zaehlt_nur_wer_zusagt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var eJugend = await EinheitAsync(db, "Fußball E-Jugend");
        var (termin, noah) = (await TerminAsync(db, "Fußball E-Jugend"), await VornameAsync(db, "Noah"));
        (await GrundcodeAsync(async () => await (await DienstAsync(db, "kerstin.overbeck")).ZusagepflichtSetzenAsync(eJugend, true, A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        var leitung = await DienstAsync(db, "jonas.brinkmann");
        await leitung.ZusagepflichtSetzenAsync(eJugend, true, A);
        await (await DienstAsync(db, "kerstin.overbeck")).AntwortenAsync(termin, noah, Antwort.Zusage, null, A);

        var a = await (await DienstAsync(db, "jonas.brinkmann", Trainingstag, 18)).TeilnahmeAsync(termin, A);
        (a.Zusagepflicht, a.Dabei, a.Offen > 0).ShouldBe((true, 1, true));
        a.Liste.Single(z => z.PersonId == noah).Vorschlag.ShouldBe(Anwesenheitsstand.Anwesend);
        a.Liste.Where(z => z.Rolle == Anwesenheitsrolle.Teilnehmend && z.PersonId != noah).ShouldAllBe(z => z.Vorschlag == Anwesenheitsstand.Fehlt);

        await leitung.ZusagepflichtSetzenAsync(eJugend, false, A);
        (await leitung.TeilnahmeAsync(termin, A)).Zusagepflicht.ShouldBeFalse();
    }

    [Fact]
    public async Task Anwesenheit_mit_Begleitung_und_Stunden_Uebersicht_nur_fuer_die_Leitung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var team = await EinheitAsync(db, "Inklusionsteam Fußball");
        var (termin, emir, tim) = (await TerminAsync(db, "Inklusionsteam Fußball"), await VornameAsync(db, "Emir"), await VornameAsync(db, "Tim"));
        (await GrundcodeAsync(async () => await (await DienstAsync(db, "nina.rolfes")).ErfassenAsync(termin, [], A))).ShouldBe("NOCH_NICHT");

        var nina = await DienstAsync(db, "nina.rolfes", Trainingstag, 18);
        var ich = await PersonAsync(db, "nina.rolfes");
        var vorher = await nina.TeilnahmeAsync(termin, A);
        var begleitung = vorher.Liste.Single(z => z.PersonId == tim);
        (begleitung.Rolle, begleitung.Vorschlag, begleitung.Zusatz!.StartsWith("begleitet Emir", StringComparison.Ordinal)).ShouldBe((Anwesenheitsrolle.Begleitung, null, true));
        vorher.Liste.Single(z => z.PersonId == ich).Minuten.ShouldBe(90);
        (await nina.UebersichtAsync(team, abbruch: A)).Offen.ShouldContain(o => o.Schluessel == termin);

        await nina.ErfassenAsync(termin, [new(emir, Anwesenheitsstand.Anwesend), new(tim, Anwesenheitsstand.Anwesend), new(ich, Anwesenheitsstand.Anwesend, 105)], A);
        (await nina.ErfassenAsync(termin, [new(emir, Anwesenheitsstand.Anwesend)], A)).Meldung.ShouldContain("nichts geändert");
        (await GrundcodeAsync(() => nina.ErfassenAsync(termin, [new(emir, null)], A))).ShouldBe("STAND_FEHLT");
        (await GrundcodeAsync(() => nina.ErfassenAsync(termin, [new(Guid.NewGuid(), Anwesenheitsstand.Anwesend)], A))).ShouldBe("EINGABE_UNGUELTIG");

        var u = await nina.UebersichtAsync(team, Trainingstag, Trainingstag, A);
        (u.Termine, u.Teilnehmende.Single().Da, u.Teilnehmende.Single().Prozent, u.Begleitung.Single().Da, u.Leitung.Single().Minuten).ShouldBe((1, 1, 100, 1, 105));
        u.Offen.ShouldNotContain(o => o.Schluessel == termin);
        await nina.ErfassenAsync(termin, [new(emir, Anwesenheitsstand.Entschuldigt), new(ich, Anwesenheitsstand.Fehlt, 105)], A);   // Korrektur
        u = await nina.UebersichtAsync(team, Trainingstag, Trainingstag, A);
        (u.Teilnehmende.Single().Da, u.Teilnehmende.Single().Entschuldigt, u.Leitung.Single().Minuten).ShouldBe((0, 1, 0));

        // Die Mutter sieht den Stand ihres Kindes, aber weder Liste noch Übersicht
        var mutter = await DienstAsync(db, "derya.yilmaz", Trainingstag, 19);
        var sicht = await mutter.TeilnahmeAsync(termin, A);
        (sicht.Meine.Single().Stand, sicht.Liste.Count).ShouldBe((Anwesenheitsstand.Entschuldigt, 0));
        (await GrundcodeAsync(() => mutter.UebersichtAsync(team, abbruch: A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        (await GrundcodeAsync(() => mutter.ErfassenAsync(termin, [new(emir, Anwesenheitsstand.Anwesend)], A))).ShouldBe("KEINE_GRUPPENLEITUNG");
    }

    [Fact]
    public async Task Nach_der_Frist_verschwinden_Anwesenheit_und_Rueckmeldungen_der_Termin_bleibt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (termin, noah) = (await TerminAsync(db, "Fußball E-Jugend"), await VornameAsync(db, "Noah"));
        var mutter = await DienstAsync(db, "kerstin.overbeck");
        await mutter.AntwortenAsync(termin, noah, Antwort.Absage, "Hinweis", A);
        await mutter.AntwortenAsync(termin, noah, Antwort.Zusage, null, A);
        await (await DienstAsync(db, "jonas.brinkmann", Trainingstag, 18)).ErfassenAsync(termin, [new(noah, Anwesenheitsstand.Anwesend)], A);
        var zeile = await db.Q<Gruppentermin>().SingleAsync(g => g.RegelterminId == termin.Id && g.Datum == Trainingstag, A);
        var vorgaenge = await db.Q<Rueckmeldung>().Where(r => r.GruppenterminId == zeile.Id).Select(r => r.VorgangId).ToListAsync(A);

        await (await DienstAsync(db, "jonas.brinkmann", Trainingstag.AddDays(365))).AlteLoeschenAsync(A);
        (await db.Q<Anwesenheit>().CountAsync(x => x.GruppenterminId == zeile.Id, A)).ShouldBe(1);
        (await (await DienstAsync(db, "jonas.brinkmann", Trainingstag.AddDays(366))).AlteLoeschenAsync(A)).ShouldBeGreaterThanOrEqualTo(3);
        (await db.Q<Anwesenheit>().CountAsync(x => x.GruppenterminId == zeile.Id, A) + await db.Q<Rueckmeldung>().CountAsync(r => r.GruppenterminId == zeile.Id, A)).ShouldBe(0);
        (await db.Q<Gruppentermin>().AnyAsync(g => g.Id == zeile.Id, A)).ShouldBeTrue();
        (await db.Q<Vorgang>().CountAsync(v => vorgaenge.Contains(v.Id), A)).ShouldBe(1);   // nur der, mit dem die Terminzeile entstand
        (await db.Q<Rueckmeldung>().AnyAsync(r => r.AuswaertsteilnahmeId != null, A)).ShouldBeTrue();   // Auswärtsturniere haben eine andere Grundlage
    }
}
