using CorePerfect.Ressourcen;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Repertoire;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Einladungen zu Proben und Aufführungen, Antwort mit einem Klick und Besetzungsprüfung (UC-710 bis UC-714).</summary>
public partial class AntwortTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;
    private static readonly DateOnly Tag = Heute.AddDays(10);   // Training der E-Jugend
    private static readonly OeffentlicheAdresse Adresse = new("https://verein.example.org");

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private sealed record Dienste(ZusagenDienst Zusagen, AntwortDienst Antwort, Postausgang Post, BesetzungDienst Besetzung, PushaboDienst Push, AnwesenheitDienst Anwesenheit, VeranstaltungsDienst V, Guid Ich);

    [GeneratedRegex(@"https://verein\.example\.org/antwort/([^\s?]+)(?=\s)")]
    private static partial Regex Link();

    private static DateTimeOffset Um(DateOnly tag, int stunde = 9) => new(tag.ToDateTime(new(stunde, 0)), TimeSpan.Zero);

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private static Task<Guid> KindAsync(PostgresDatenbank db, string vorname) => db.Gueltig<Personenname>(Heute).Where(n => n.Vorname == vorname).Select(n => n.PersonId).SingleAsync(A);

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    /// <param name="kennung">Leer = ohne Anmeldung.</param>
    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string? kennung, DateTimeOffset? jetzt = null)
    {
        Guid? ich = kennung is null ? null : await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var zeit = new LaufendeZeit(jetzt ?? Um(Heute));
        var wer = new FesteAusfuehrung(ich);
        var (turniere, auswaerts, post) = (t.Turniere(db, ich), t.Auswaerts(db, ich, jetzt), new Postausgang(db, wer, zeit, Testdatenbank.Feldschutz));
        var anwesenheit = new AnwesenheitDienst(db, wer, zeit, turniere, auswaerts, post);
        return new(new(db, wer, zeit, turniere, post, Testdatenbank.Feldschutz, Adresse), new(db, wer, zeit, auswaerts, anwesenheit, turniere, post), post, new(db, wer, zeit, turniere), new(db, wer, zeit, post, null),
            anwesenheit, new(db, wer, zeit, turniere, post), ich ?? default);
    }

    private static async Task<Terminschluessel> TerminAsync(PostgresDatenbank db, Guid gruppe, DateOnly tag) => new(await db.Q<Regeltermin>().Where(r => r.EinheitId == gruppe).Select(r => r.Id).SingleAsync(A), tag);

    /// <summary>Codes in den wartenden Mails an diese Person, in der Reihenfolge der Mail; danach gelten sie als verschickt.</summary>
    private static async Task<List<string>> CodesAsync(PostgresDatenbank db, Postausgang post, Guid empfaenger)
    {
        var ids = await db.Q<Postausgangseintrag>().Where(e => e.EinladungId != null && e.EmpfaengerPersonId == empfaenger && e.Weg == Zustellweg.Mail).Select(e => e.Id).ToListAsync(A);
        var mails = (await post.WartendeAsync([Zustellweg.Mail], 5000, A)).Where(s => ids.Contains(s.Id)).ToList();
        foreach (var m in mails)
        {
            await post.FesthaltenAsync(m, "Test", new(true, null), A);
        }

        return mails.SelectMany(m => Link().Matches(m.Text).Select(x => x.Groups[1].Value)).ToList();
    }

    [Fact]
    public async Task Ein_Klick_aus_der_Mail_genuegt_auch_ohne_Anmeldung_und_laesst_sich_spaeter_aendern()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var (jonas, kerstin, gast) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"), await AlsAsync(db, null));
        var noah = await KindAsync(db, "Noah");
        var termin = (await TerminAsync(db, gruppe, Tag)).ToString();
        var spaeter = (await TerminAsync(db, gruppe, Tag.AddDays(7))).ToString();

        (await GrundcodeAsync(() => kerstin.Zusagen.EinladenAsync(gruppe, [termin], null, Tag, false, A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        (await GrundcodeAsync(() => jonas.Zusagen.EinladenAsync(gruppe, [termin], null, Tag.AddDays(1), false, A))).ShouldBe("ANTWORTFRIST");
        await jonas.Zusagen.EinladenAsync(gruppe, [termin, spaeter], "Bitte Hallenschuhe mitbringen", Tag.AddDays(-1), false, A);
        (await GrundcodeAsync(() => jonas.Zusagen.EinladenAsync(gruppe, [termin], null, Tag, false, A))).ShouldBe("SCHON_EINGELADEN");

        // Im Postausgang steht nie ein Code
        var eintrag = await db.Q<Postausgangseintrag>().Where(e => e.EinladungId != null && e.EmpfaengerPersonId == kerstin.Ich).SingleAsync(A);
        eintrag.Text.ShouldContain("{{antwort:");
        var codes = await CodesAsync(db, jonas.Post, kerstin.Ich);
        codes.Distinct().Count().ShouldBe(2);
        (await db.Q<Zugangslink>().AsNoTracking().Where(l => l.PersonId == kerstin.Ich && l.Art == Zugangslinkart.Antwort).ToListAsync(A)).ShouldAllBe(l => l.CodeGeschuetzt == null);

        var seite = await gast.Antwort.SeiteAsync(codes[0], A);
        (seite.Fuer, seite.Termin.Antwort, seite.Termin.Text, seite.Weitere.Count).ShouldBe(("Noah", null, "Bitte Hallenschuhe mitbringen", 1));
        (await gast.Antwort.AntwortenAsync(codes[0], seite.Termin.EinladungId, Antwort.Zusage, true, A)).ShouldBe(Antwort.Zusage);
        (await gast.Antwort.AntwortenAsync(codes[0], seite.Termin.EinladungId, Antwort.Zusage, true, A)).ShouldBe(Antwort.Zusage);   // noch einmal: nichts Neues
        (await db.Q<Rueckmeldung>().CountAsync(r => r.PersonId == noah && r.GruppenterminId == seite.Termin.Ziel.GruppenterminId, A)).ShouldBe(1);

        // Kalenderdatei mit derselben Kennung wie im Abo
        var ics = await gast.Antwort.KalenderAsync(codes[0], seite.Termin.EinladungId, A);
        ics.Split("\r\n").Single(z => z.StartsWith("UID:")).ShouldContain($"{seite.Termin.Ziel.Kennung:N}");

        await gast.Antwort.HinweisAsync(codes[0], seite.Termin.EinladungId, "Kommt etwas später", A);
        (await gast.Antwort.AllenZusagenAsync(codes[0], A)).ShouldBe(1);
        (await gast.Antwort.AntwortenAsync(codes[0], seite.Termin.EinladungId, Antwort.Absage, false, A)).ShouldBe(Antwort.Absage);
        var stand = await jonas.Zusagen.TerminAsync(gruppe, termin, A);
        var zeile = stand.Personen.Single(p => p.PersonId == noah);
        (zeile.Antwort, zeile.Bemerkung, zeile.Benachrichtigt).ShouldBe((Antwort.Absage, "Kommt etwas später", true));
        (await kerstin.Anwesenheit.TeilnahmeAsync(await TerminAsync(db, gruppe, Tag), A)).Meine.Single().Antwort.ShouldBe(Antwort.Absage);

        // Neu gefragt: die alte Antwort gilt nicht mehr
        await jonas.Zusagen.EinladenAsync(gruppe, [termin], null, Tag, true, A);
        (await jonas.Zusagen.TerminAsync(gruppe, termin, A)).Personen.Single(p => p.PersonId == noah).Antwort.ShouldBeNull();

        // Falsche Codes, fremde Termine und Termine, die schon begonnen haben
        (await GrundcodeAsync(() => gast.Antwort.SeiteAsync("falsch", A))).ShouldBe("LINK_UNGUELTIG");
        (await GrundcodeAsync(() => gast.Antwort.AntwortenAsync(codes[0], Guid.NewGuid(), Antwort.Zusage, false, A))).ShouldBe("LINK_UNGUELTIG");
        var danach = await AlsAsync(db, null, Um(Tag, 20));
        (await GrundcodeAsync(() => danach.Antwort.AntwortenAsync(codes[0], seite.Termin.EinladungId, Antwort.Zusage, false, A))).ShouldBe("BEGONNEN");
    }

    [Fact]
    public async Task Gegensaetzliche_Klicks_eines_Pruefprogramms_lassen_die_Frage_offen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var (jonas, kerstin, gast) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"), await AlsAsync(db, null));
        var termin = (await TerminAsync(db, gruppe, Tag)).ToString();
        await jonas.Zusagen.EinladenAsync(gruppe, [termin], null, Tag.AddDays(-1), false, A);
        var code = (await CodesAsync(db, jonas.Post, kerstin.Ich)).Distinct().Single();
        var id = (await gast.Antwort.SeiteAsync(code, A)).Termin.EinladungId;
        await gast.Antwort.AntwortenAsync(code, id, Antwort.Zusage, true, A);
        (await gast.Antwort.AntwortenAsync(code, id, Antwort.Absage, true, A)).ShouldBeNull();
        (await gast.Antwort.SeiteAsync(code, A)).Termin.Zweifel.ShouldBeTrue();
        // Der bewusste Klick auf der Seite zählt immer
        (await gast.Antwort.AntwortenAsync(code, id, Antwort.Zusage, false, A)).ShouldBe(Antwort.Zusage);
    }

    [Fact]
    public async Task Jeder_waehlt_Mitteilung_Mail_oder_beides_und_ohne_Antwort_kommt_die_Mail_nach()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var (jonas, kerstin) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        (await kerstin.Push.WunschAsync(A)).ShouldBeNull();
        await kerstin.Push.WunschSetzenAsync(Zustellwahl.Mitteilung, A);
        (await kerstin.Push.WunschAsync(A)).ShouldBe(Zustellwahl.Mitteilung);
        var vorgang = db.AutomatikVorgang("Testdaten", "Test", new FesteZeit(Um(Heute)));
        var abo = new Pushabo { PersonId = kerstin.Ich, Endpunkt = $"https://push.example.org/{Guid.NewGuid():N}", P256dh = "x", Auth = "y", Geraet = "Testgerät" };
        abo.AngelegtVon(vorgang);
        db.Add(abo);
        await db.SaveChangesAsync(A);

        await jonas.Zusagen.EinladenAsync(gruppe, [(await TerminAsync(db, gruppe, Tag)).ToString()], null, Tag.AddDays(-1), false, A);
        Task<int> MailsAsync() => db.Q<Postausgangseintrag>().CountAsync(e => e.EmpfaengerPersonId == kerstin.Ich && e.EinladungId != null && e.Weg == Zustellweg.Mail, A);
        (await MailsAsync()).ShouldBe(0);
        var push = (await jonas.Post.WartendeAsync([Zustellweg.Push], 100, A)).Single(s => s.Anlass == "Termineinladung");
        push.Text.ShouldNotContain("Noah");
        push.Link!.ShouldStartWith("antwort/");
        push.Aktionen.ShouldBeEmpty();   // für das Kind: erst die Seite, damit klar ist, für wen
        await jonas.Post.FesthaltenAsync(push, "Test", new(true, null), A);

        await (await AlsAsync(db, null, Um(Heute, 15))).Zusagen.LaufAsync(A);
        (await MailsAsync()).ShouldBe(0);
        var morgen = await AlsAsync(db, null, Um(Heute.AddDays(1), 10));
        await morgen.Zusagen.LaufAsync(A);
        (await MailsAsync()).ShouldBe(1);
        await morgen.Zusagen.LaufAsync(A);
        (await MailsAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Gruppe_laedt_von_selbst_ein_und_erinnert_einmal_vor_der_Frist()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var (jonas, kerstin) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        await jonas.Zusagen.VorherSetzenAsync(gruppe, 5, A);
        await jonas.Anwesenheit.ZusagepflichtSetzenAsync(gruppe, true, A);
        Task<int> AnzahlAsync(string anlass) => db.Q<Postausgangseintrag>().CountAsync(e => e.EmpfaengerPersonId == kerstin.Ich && e.Anlass == anlass && db.Q<Einladung>().Any(x => x.Id == e.EinladungId && x.GruppenterminId != null), A);

        await (await AlsAsync(db, null, Um(Tag.AddDays(-5), 3))).Zusagen.LaufAsync(A);   // nachts nicht
        (await AnzahlAsync("Termineinladung")).ShouldBe(0);
        var lauf = (await AlsAsync(db, null, Um(Tag.AddDays(-5)))).Zusagen;
        await lauf.LaufAsync(A);
        await lauf.LaufAsync(A);
        (await AnzahlAsync("Termineinladung")).ShouldBe(1);
        (await jonas.Zusagen.AnsichtAsync(gruppe, A)).Termine.Single(z => z.Ziel.Datum == Tag).AntwortBis.ShouldBe(Tag.AddDays(-1));

        lauf = (await AlsAsync(db, null, Um(Tag.AddDays(-2)))).Zusagen;
        await lauf.LaufAsync(A);
        await lauf.LaufAsync(A);
        await (await AlsAsync(db, null, Um(Tag.AddDays(-1)))).Zusagen.LaufAsync(A);
        (await AnzahlAsync("Erinnerung an Einladung")).ShouldBe(1);
    }

    [Fact]
    public async Task Besetzungspruefung_zeigt_Luecken_je_Stueck_und_schlaegt_Einspringer_vor()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var (jonas, gast) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, null));
        await jonas.Anwesenheit.ZusagepflichtSetzenAsync(gruppe, true, A);
        await jonas.Besetzung.PostenAnlegenAsync(gruppe, "Räuber\nKasper", A);
        await jonas.Besetzung.AbschnitteAnlegenAsync(gruppe, "1. Szene\n2. Szene", A);
        var a = await jonas.Besetzung.AnsichtAsync(gruppe, A);
        var (kasper, raeuber) = (a.Posten[0].Id, a.Posten[1].Id);
        var (noah, mats) = (await KindAsync(db, "Noah"), await KindAsync(db, "Mats"));
        await jonas.Besetzung.BesetzenAsync(raeuber, noah, Besetzungsart.Erstbesetzung, A);
        await jonas.Besetzung.BesetzenAsync(kasper, mats, Besetzungsart.Erstbesetzung, A);
        await jonas.Besetzung.BesetzenAsync(raeuber, mats, Besetzungsart.KannUebernehmen, A);
        await jonas.Besetzung.AbschnittBesetzenAsync(a.Abschnitte[0].Id, [raeuber], A);
        await jonas.Besetzung.AbschnittBesetzenAsync(a.Abschnitte[1].Id, [raeuber, kasper], A);
        var termin = await TerminAsync(db, gruppe, Tag);
        await jonas.Besetzung.PlanenAsync(termin, [a.Abschnitte[0].Id, a.Abschnitte[1].Id], A);
        await jonas.Zusagen.EinladenAsync(gruppe, [termin.ToString()], null, Tag.AddDays(-1), false, A);

        async Task<Postenpruefung> RaeuberAsync(int szene) => (await jonas.Zusagen.TerminAsync(gruppe, termin.ToString(), A)).Besetzung[szene].Posten.Single(p => p.PostenId == raeuber);
        (await RaeuberAsync(0)).Stand.Offen.ShouldBe(1);
        await jonas.Anwesenheit.AntwortenAsync(termin, noah, Antwort.Absage, null, A);
        await jonas.Anwesenheit.AntwortenAsync(termin, mats, Antwort.Zusage, null, A);
        var fehlt = await RaeuberAsync(0);
        (fehlt.Stand.Stufe, fehlt.Vorschlaege.Single().PersonId).ShouldBe((Bedarfsstufe.Fehlt, mats));
        (await jonas.Zusagen.AnsichtAsync(gruppe, A)).Termine.Single(z => z.Ziel.Datum == Tag).Stufen[raeuber].ShouldBe(Bedarfsstufe.Fehlt);

        // Einspringen gilt nur in dieser Szene
        (await GrundcodeAsync(() => jonas.Zusagen.EinspringenAsync(gruppe, kasper, noah, a.Abschnitte[1].Id, null, A))).ShouldBe("NICHT_MOEGLICH");
        await jonas.Zusagen.EinspringenAsync(gruppe, raeuber, mats, a.Abschnitte[0].Id, null, A);
        (await RaeuberAsync(0)).Stand.Zugesagt.ShouldBe(1);
        (await RaeuberAsync(1)).Stand.Zugesagt.ShouldBe(0);

        // Bedarf allgemein und abweichend in einer Szene
        (await GrundcodeAsync(() => jonas.Besetzung.BedarfSetzenAsync(raeuber, 3, 2, null, A))).ShouldBe("BEDARF_UNGUELTIG");
        await jonas.Besetzung.BedarfSetzenAsync(raeuber, 2, null, null, A);
        (await RaeuberAsync(0)).Stand.Stufe.ShouldBe(Bedarfsstufe.Fehlt);
        await jonas.Besetzung.BedarfSetzenAsync(raeuber, 1, null, a.Abschnitte[0].Id, A);
        (await RaeuberAsync(0)).Stand.Stufe.ShouldNotBe(Bedarfsstufe.Fehlt);

        // Aushilfe ohne Mitgliedschaft: eigener Link, zählt für ihren Posten
        await jonas.Zusagen.AushilfeEinladenAsync(gruppe, termin.ToString(), kasper, null, "Rosa", "Aushilf", "rosa@verein.example.org", null, A);
        var rosa = (await jonas.Zusagen.TerminAsync(gruppe, termin.ToString(), A)).Personen.Single(p => p.Aushilfe);
        (rosa.Name, rosa.Rolle, rosa.Antwort).ShouldBe(("Rosa Aushilf", "Kasper", null));
        var code = (await CodesAsync(db, jonas.Post, rosa.PersonId)).Distinct().Single();
        var seite = await gast.Antwort.SeiteAsync(code, A);
        (seite.Fuer, seite.Termin.Rolle).ShouldBe((null, "Kasper"));
        await gast.Antwort.AntwortenAsync(code, seite.Termin.EinladungId, Antwort.Zusage, true, A);
        (await jonas.Zusagen.TerminAsync(gruppe, termin.ToString(), A)).Besetzung[1].Posten.Single(p => p.PostenId == kasper).Stand.Zugesagt.ShouldBe(2);
    }

    [Fact]
    public async Task Auffuehrung_ohne_Antwort_heisst_nicht_dabei_und_eine_spaete_Absage_erfaehrt_die_Leitung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Tischtennis");
        var (jonas, lena, gast) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "lena.kemper"), await AlsAsync(db, null));
        var tag = Heute.AddDays(20);
        var fest = new Veranstaltung { EinheitId = gruppe, Name = "Sommerkonzert", Ort = "Musikpavillon", ErsterTag = tag, Beginn = new(19, 0) };
        var punkt = new Programmpunkt { VeranstaltungId = fest.Id, Art = Programmart.Konzert, Titel = "Sommerkonzert", Beginn = new(19, 0) };
        var vorgang = db.AutomatikVorgang("Testdaten", "Test", new FesteZeit(Um(Heute)));
        fest.AngelegtVon(vorgang);
        punkt.AngelegtVon(vorgang);
        db.AddRange(fest, punkt);
        await db.SaveChangesAsync(A);
        var ziel = $"p{punkt.Id:N}";

        await lena.Zusagen.EinladenAsync(gruppe, [ziel], null, tag.AddDays(-5), false, A);
        var ansicht = await lena.Zusagen.TerminAsync(gruppe, ziel, A);
        ansicht.Zusagepflicht.ShouldBeTrue();
        ansicht.Offen.ShouldBe(ansicht.Personen.Count);
        var links = await db.Q<Zugangslink>().Where(l => l.Art == Zugangslinkart.Antwort && l.PersonId == l.FuerPersonId && l.PersonId != lena.Ich).ToListAsync(A);
        var wer = links[0].PersonId!.Value;
        var code = (await CodesAsync(db, lena.Post, wer)).Distinct().First();
        var id = (await gast.Antwort.SeiteAsync(code, A)).Termin.EinladungId;
        await gast.Antwort.AntwortenAsync(code, id, Antwort.Zusage, true, A);
        Task<int> MeldungenAsync() => db.Q<Postausgangseintrag>().CountAsync(e => e.Betreff == "Antwort geändert", A);
        (await MeldungenAsync()).ShouldBe(0);
        await gast.Antwort.AntwortenAsync(code, id, Antwort.Absage, false, A);
        (await MeldungenAsync()).ShouldBe(1);

        // Drei Tage vorher geht die geltende Antwort hinaus, einmal
        var vorher = (await AlsAsync(db, null, Um(tag.AddDays(-3)))).Zusagen;
        await vorher.LaufAsync(A);
        await vorher.LaufAsync(A);
        var mail = await db.Q<Postausgangseintrag>().Where(e => e.Anlass == "Termin steht bevor" && e.EmpfaengerPersonId == wer).SingleAsync(A);
        mail.Text.ShouldContain("Ihre Antwort: abgesagt");
    }
}
