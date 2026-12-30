using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Partner/in oder Kind in die Familie aufnehmen, umziehen, ausziehen, und was der Beitrag daraus macht (UC-212, FA-236).</summary>
public class HaushaltTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19), Frueh = new(2024, 1, 1);
    private static readonly Guid Jonas = Demodaten.Vorfuehrperson;
    private static readonly Postanschrift Hier = new("Testweg 1", "48268", "Greven"), Dort = new("Probeweg 2", "48268", "Greven"), Neu = new("Neuer Weg 3", "48268", "Greven");

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero));

    private HaushaltDienst Dienst(PostgresDatenbank db, Guid? wer = null) => new(db, new FesteAusfuehrung(wer ?? Jonas), Zeit, t.Dienst(db, wer ?? Jonas, Heute));

    private async Task<Guid> MitgliedAsync(PostgresDatenbank db, string vorname, string nachname, int jahrgang, Wohnen wohnen, DateOnly? eintritt = null) =>
        (await t.Dienst(db, Jonas, Heute).AufnehmenAsync(new(vorname, nachname, new(jahrgang, 3, 3), Geschlecht.OhneAngabe, eintritt ?? Frueh, Mitgliedsstatus.Aktiv, [], wohnen), A)).PersonId;

    private static Task<Guid> HaushaltAsync(PostgresDatenbank db, Guid person, DateOnly tag) =>
        db.Gueltig<Haushaltsmitgliedschaft>(tag).Where(h => h.PersonId == person && h.Hauptwohnung).Select(h => h.HaushaltId).SingleAsync(A);

    private static async Task<bool> ZusammenAsync(PostgresDatenbank db, Guid a, Guid b, DateOnly tag)
    {
        var ihre = await db.Gueltig<Haushaltsmitgliedschaft>(tag).Where(h => h.PersonId == a || h.PersonId == b).ToListAsync(A);
        return ihre.GroupBy(h => h.HaushaltId).Any(g => g.Select(h => h.PersonId).Distinct().Count() == 2);
    }

    public static TheoryData<string, Haushaltsrolle, int, bool> Lagen =>
        [.. from lage in new[] { "neu", "ohne Haushalt", "allein", "mit anderen", "ausgetreten" }
            from rolle in Enum.GetValues<Haushaltsrolle>()
            from tage in new[] { -500, 0, 60 }
            from ohne in new[] { false, true }
            select (lage, rolle, tage, ohne)];

    /// <summary>„Es soll immer möglich sein, einen Partner oder ein Kind in eine Familie aufzunehmen!“ (Klaus, 30.12.2026)</summary>
    [Theory]
    [MemberData(nameof(Lagen))]
    public async Task Aufnehmen_gelingt_in_jeder_Lage(string lage, Haushaltsrolle rolle, int tage, bool beiOhneHaushalt)
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ab = Heute.AddDays(tage);
        var nachname = $"L{Guid.NewGuid():N}"[..12];
        var bei = await MitgliedAsync(db, "Bei", nachname, 1985, beiOhneHaushalt ? Wohnen.Unbekannt : Wohnen.Eigener(Hier));
        // Auch ein volljähriges Kind
        var jahrgang = rolle == Haushaltsrolle.Kind && lage != "allein" ? 2015 : 1990;
        Guid? person = lage == "neu" ? null : await MitgliedAsync(db, "Neu", nachname, jahrgang, lage == "ohne Haushalt" ? Wohnen.Unbekannt : Wohnen.Eigener(Dort));
        Guid? bleibt = lage == "mit anderen" ? await MitgliedAsync(db, "Bleibt", nachname, 1960, Wohnen.Im(await HaushaltAsync(db, person!.Value, Heute))) : null;
        if (lage == "ausgetreten")
        {
            await t.Dienst(db, Jonas, Heute).AustretenAsync(person!.Value, new(2025, 1, 1), null, A);
        }

        var ergebnis = await Dienst(db).AufnehmenAsync(new(bei, rolle, ab)
        {
            PersonId = person, Neu = person is null ? new("Neu", nachname, new(jahrgang, 3, 3)) : null, Anschrift = beiOhneHaushalt ? Neu : null,
        }, A);

        (await ZusammenAsync(db, bei, ergebnis.Wert, ab)).ShouldBeTrue();
        (await ZusammenAsync(db, bei, ergebnis.Wert, ab.AddDays(-1))).ShouldBeFalse();
        // Genau eine Hauptwohnung vorher (sofern es sie gab) und nachher
        (await db.Gueltig<Haushaltsmitgliedschaft>(ab).CountAsync(h => h.PersonId == ergebnis.Wert, A)).ShouldBe(1);
        (await db.Gueltig<Haushaltsmitgliedschaft>(ab.AddDays(-1)).CountAsync(h => h.PersonId == ergebnis.Wert, A)).ShouldBe(lage is "neu" or "ohne Haushalt" ? 0 : 1);
        if (bleibt is { } b)
        {
            (await Dienst(db).AnsichtAsync(b, ab, A)).ShouldHaveSingleItem().Personen.ShouldHaveSingleItem().PersonId.ShouldBe(b);
        }

        ergebnis.Folgeschritte.Schritte.Any(s => s.Adresse == $"mitglieder/aufnehmen?person={ergebnis.Wert}").ShouldBe(lage is "neu" or "ausgetreten");
    }

    [Fact]
    public async Task Ohne_Haushalt_braucht_es_eine_Anschrift_oder_ausdruecklich_unbekannt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var bei = await MitgliedAsync(db, "Ohne", "Anschrift", 1985, Wohnen.Unbekannt);
        var einzug = new Einzug(bei, Haushaltsrolle.Erwachsen, Heute) { Neu = new("Mit", "Anschrift") };
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).AufnehmenAsync(einzug, A))).Grundcode.ShouldBe("ANSCHRIFT_FEHLT");
        var ergebnis = await Dienst(db).AufnehmenAsync(einzug with { AnschriftUnbekannt = true }, A);
        ergebnis.Folgeschritte.Schritte.ShouldContain(s => s.Text.StartsWith("Anschrift eintragen", StringComparison.Ordinal));
        (await Dienst(db).AnsichtAsync(bei, Heute, A)).Single().ShouldSatisfyAllConditions(h => h.Anschrift.ShouldBeNull(), h => h.Personen.Count.ShouldBe(2));

        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).AufnehmenAsync(einzug with { Neu = null, PersonId = ergebnis.Wert }, A))).Grundcode.ShouldBe("SCHON_IM_HAUSHALT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).AufnehmenAsync(einzug with { Neu = null, PersonId = bei }, A))).Grundcode.ShouldBe("DIESELBE_PERSON");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).AufnehmenAsync(einzug with { Rolle = Haushaltsrolle.Kind }, A))).Grundcode.ShouldBe("GEBURT_FEHLT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).AufnehmenAsync(new(bei, Haushaltsrolle.Kind, new(2026, 5, 1)) { Neu = new("Zu", "Frueh", new(2026, 6, 1)) }, A))).Grundcode.ShouldBe("EINZUG_VOR_GEBURT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, bei).AufnehmenAsync(einzug, A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, bei).UmziehenAsync(bei, Neu, Heute, true, abbruch: A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, bei).AnsichtAsync(bei, Heute, A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
    }

    [Fact]
    public async Task Kind_mit_zwei_Zuhause_hat_immer_nur_eine_Hauptwohnung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (mutter, vater) = (await MitgliedAsync(db, "Mutter", "Zwei", 1985, Wohnen.Eigener(Hier)), await MitgliedAsync(db, "Vater", "Zwei", 1984, Wohnen.Eigener(Dort)));
        var kind = await MitgliedAsync(db, "Kind", "Zwei", 2016, Wohnen.Im(await HaushaltAsync(db, mutter, Heute)));
        var (bei1, bei2) = (await HaushaltAsync(db, mutter, Heute), await HaushaltAsync(db, vater, Heute));
        async Task<(Guid, bool)[]> StandAsync(DateOnly tag) => [.. (await Dienst(db).AnsichtAsync(kind, tag, A)).Select(h => (h.HaushaltId, h.Hauptwohnung))];

        DateOnly erst = new(2025, 3, 1), dann = new(2025, 9, 1), zuletzt = new(2026, 3, 1);
        await Dienst(db).AufnehmenAsync(new(vater, Haushaltsrolle.Kind, erst) { PersonId = kind, Wohnart = Wohnart.AuchHier }, A);
        (await StandAsync(erst)).ShouldBe([(bei1, true), (bei2, false)]);
        await Dienst(db).AufnehmenAsync(new(vater, Haushaltsrolle.Kind, dann) { PersonId = kind, Wohnart = Wohnart.UeberwiegendHier }, A);
        (await StandAsync(dann)).ShouldBe([(bei2, true), (bei1, false)]);
        await Dienst(db).AufnehmenAsync(new(mutter, Haushaltsrolle.Kind, zuletzt) { PersonId = kind }, A);
        (await StandAsync(zuletzt)).ShouldBe([(bei1, true)]);
        // Frühere Stände bleiben
        (await StandAsync(dann.AddDays(-1))).ShouldBe([(bei1, true), (bei2, false)]);
        (await StandAsync(erst.AddDays(-1))).ShouldBe([(bei1, true)]);
        // Der Haushalt allein bedeutet kein Sorgerecht
        (await db.Q<Sorgebeziehung>().AnyAsync(s => s.KindId == kind, A)).ShouldBeFalse();
    }

    [Fact]
    public async Task Sperre_verlangt_Bestaetigung_mit_Grund_und_nennt_keine_Anschrift()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (bei, kind) = (await MitgliedAsync(db, "Gesperrt", "Sperrtest", 1985, Wohnen.Eigener(Hier)), await MitgliedAsync(db, "Kind", "Sperrtest", 2016, Wohnen.Eigener(Dort)));
        var familie = new FamilienDienst(db, new FesteAusfuehrung(Jonas), Zeit, t.Dienst(db, Jonas, Heute));
        await familie.SperreSetzenAsync(kind, bei, Sperrart.Kontaktsperre, Heute.AddDays(-10), null, A);

        foreach (var einzug in new Einzug[] { new(bei, Haushaltsrolle.Kind, Heute) { PersonId = kind }, new(kind, Haushaltsrolle.Erwachsen, Heute) { PersonId = bei } })
        {
            var fehler = await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).AufnehmenAsync(einzug, A));
            fehler.Grundcode.ShouldBe("SPERRE_BESTAETIGEN");
            fehler.Message.ShouldNotContain("weg", Case.Insensitive);
        }

        var trotzdem = new Einzug(bei, Haushaltsrolle.Kind, Heute) { PersonId = kind, TrotzSperre = true };
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).AufnehmenAsync(trotzdem, A))).Grundcode.ShouldBe("GRUND_FEHLT");
        await Dienst(db).AufnehmenAsync(trotzdem with { Grund = "Beschluss aufgehoben, Schreiben folgt" }, A);
        (await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == kind).Select(h => h.ErfasstDurch.Grund).SingleAsync(A)).ShouldBe("Beschluss aufgehoben, Schreiben folgt");
        (await db.Gueltig<Sperre>(Heute).AnyAsync(s => s.KindId == kind, A)).ShouldBeTrue();
    }

    [Fact]
    public async Task Heirat_mit_Kind_Name_und_neuer_Anschrift_dann_zuruecknehmen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (sie, er) = (await MitgliedAsync(db, "Ina", "Ledig", 1988, Wohnen.Eigener(Hier)), await MitgliedAsync(db, "Olli", "Gemeinsam", 1986, Wohnen.Eigener(Dort)));
        var tochter = await MitgliedAsync(db, "Tochter", "Ledig", 2017, Wohnen.Im(await HaushaltAsync(db, sie, Heute)));
        var tag = new DateOnly(2026, 6, 13);
        await Dienst(db).AufnehmenAsync(new(er, Haushaltsrolle.Erwachsen, tag) { PersonId = sie, Mit = [tochter], Nachname = "Gemeinsam", Ziel = Haushaltsziel.MitUmzug, Anschrift = Neu }, A);

        var nachher = (await Dienst(db).AnsichtAsync(er, tag, A)).Single();
        nachher.Anschrift.ShouldBe(Neu);
        nachher.Personen.Select(p => p.PersonId).ShouldBe([er, sie, tochter], ignoreOrder: true);
        nachher.Personen.Single(p => p.PersonId == tochter).Rolle.ShouldBe(Haushaltsrolle.Kind);
        var akten = t.Dienst(db, Jonas, Heute);
        (await akten.AkteAsync(sie, tag, A))!.Name!.ShouldSatisfyAllConditions(n => n.Anzeigename.ShouldBe("Ina Gemeinsam"), n => n.Geburtsname.ShouldBe("Ledig"));
        // Sicht zum Tag davor: alter Name, alte Anschrift, alter Haushalt
        var davor = (await akten.AkteAsync(sie, tag.AddDays(-1), A))!;
        (davor.Name!.Anzeigename, davor.Anschrift).ShouldBe(("Ina Ledig", Hier));
        // Jede erwachsene Person zahlt weiter selbst
        (await Zahlerregel.ZahlerAsync(db, Heute, [sie, er], A)).ShouldBe(new Dictionary<Guid, Guid> { [sie] = sie, [er] = er }, ignoreOrder: true);

        var vorgang = await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Where(h => h.PersonId == sie).Select(h => h.ErfasstDurchId).SingleAsync(A);
        await using var danach = t.Neu();
        await new Aenderungsprotokoll(danach, new FesteAusfuehrung(Jonas), Zeit).ZuruecknehmenAsync(vorgang, "Falsche Person", A);
        await using var neu = t.Neu();
        (await ZusammenAsync(neu, sie, er, Heute)).ShouldBeFalse();
        (await ZusammenAsync(neu, sie, tochter, Heute)).ShouldBeTrue();
        (await t.Dienst(neu, Jonas, Heute).AkteAsync(er, Heute, A))!.Anschrift.ShouldBe(Dort);
        (await t.Dienst(neu, Jonas, Heute).AkteAsync(sie, Heute, A))!.Name!.Nachname.ShouldBe("Ledig");
    }

    [Fact]
    public async Task Trennung_mit_Kindern_und_die_neue_Anschrift_der_anderen_bleibt_verborgen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var bleibt = await MitgliedAsync(db, "Bleibt", "Trennung", 1985, Wohnen.Eigener(Hier));
        var haus = await HaushaltAsync(db, bleibt, Heute);
        var geht = await MitgliedAsync(db, "Geht", "Trennung", 1986, Wohnen.Im(haus));
        var (gross, klein, dritt) = (await MitgliedAsync(db, "Gross", "Trennung", 2012, Wohnen.Im(haus)), await MitgliedAsync(db, "Klein", "Trennung", 2018, Wohnen.Im(haus)), await MitgliedAsync(db, "Dritt", "Trennung", 2015, Wohnen.Im(haus)));
        var tag = new DateOnly(2026, 9, 1);
        await Dienst(db).UmziehenAsync(geht, null, tag, false, new Dictionary<Guid, Wohnart> { [klein] = Wohnart.UeberwiegendHier, [dritt] = Wohnart.AuchHier }, "Trennung", A);

        var neu = (await Dienst(db).AnsichtAsync(geht, tag, A)).ShouldHaveSingleItem();
        neu.Anschrift.ShouldBeNull();
        neu.Personen.Select(p => (p.PersonId, p.Hauptwohnung)).ShouldBe([(geht, true), (klein, true), (dritt, false)], ignoreOrder: true);
        (await Dienst(db).AnsichtAsync(gross, tag, A)).ShouldHaveSingleItem().Personen.Select(p => (p.PersonId, p.Hauptwohnung)).ShouldBe([(bleibt, true), (gross, true), (klein, false), (dritt, true)], ignoreOrder: true);
        (await ZusammenAsync(db, bleibt, geht, tag.AddDays(-1))).ShouldBeTrue();

        // Danach zieht der Rest um: In der Akte von „Geht“ steht nur, was dort galt, solange die Person dort lebte.
        await Dienst(db).UmziehenAsync(bleibt, Neu, tag.AddMonths(1), true, abbruch: A);
        await Dienst(db).UmziehenAsync(geht, Dort, tag.AddMonths(2), true, abbruch: A);
        var historie = (await t.Dienst(db, Jonas, Heute).AkteAsync(geht, Heute, A))!.Historie.Where(h => h.Angabe == "Anschrift des Haushalts").Select(h => h.Wert).ToList();
        historie.ShouldContain(h => h.StartsWith("Testweg 1", StringComparison.Ordinal));
        historie.ShouldContain(h => h.StartsWith("Probeweg 2", StringComparison.Ordinal));
        historie.ShouldNotContain(h => h.StartsWith("Neuer Weg 3", StringComparison.Ordinal));
        (await t.Dienst(db, Jonas, Heute).AkteAsync(klein, Heute, A))!.Historie.ShouldContain(h => h.Angabe == "Haushalt" && h.Wert.Contains("zweites Zuhause", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(45)]
    public async Task Einzugstag_berichtigen_verschiebt_beide_Haushalte_fuer_alle_aus_dem_Vorgang(int tage)
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (bei, person) = (await MitgliedAsync(db, "Bei", "Datum", 1985, Wohnen.Eigener(Hier)), await MitgliedAsync(db, "Falsch", "Datum", 1986, Wohnen.Eigener(Dort)));
        var kind = await MitgliedAsync(db, "Kind", "Datum", 2015, Wohnen.Im(await HaushaltAsync(db, person, Heute)));
        DateOnly tag = new(2026, 5, 1), richtig = tag.AddDays(tage);
        await Dienst(db).AufnehmenAsync(new(bei, Haushaltsrolle.Erwachsen, tag) { PersonId = person, Mit = [kind] }, A);
        var haus = await HaushaltAsync(db, bei, Heute);
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).EinzugBerichtigenAsync(person, haus, tag, richtig, " ", A))).Grundcode.ShouldBe("GRUND_FEHLT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db).EinzugBerichtigenAsync(person, haus, tag, Frueh.AddDays(-1), "zu früh", A))).Grundcode.ShouldBe("DATUM_UNMOEGLICH");
        await Dienst(db).EinzugBerichtigenAsync(person, haus, tag, richtig, "Zahlendreher", A);
        foreach (var p in new[] { person, kind })
        {
            (await ZusammenAsync(db, bei, p, richtig)).ShouldBeTrue();
            (await ZusammenAsync(db, bei, p, richtig.AddDays(-1))).ShouldBeFalse();
            foreach (var x in new[] { richtig.AddDays(-1), richtig, tag, tag.AddDays(-1) })
            {
                (await db.Gueltig<Haushaltsmitgliedschaft>(x).CountAsync(h => h.PersonId == p, A)).ShouldBe(1);
            }
        }

        (await db.Q<Haushaltsmitgliedschaft>().CountAsync(h => h.PersonId == person && h.ErsetztDurchId == null && h.Erfassungsart == Erfassungsart.Korrektur, A)).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Frueherer_Einzug_laesst_einen_spaeter_eingetragenen_Wechsel_stehen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (erst, dann, wer) = (await MitgliedAsync(db, "Erst", "Folge", 1985, Wohnen.Eigener(Hier)), await MitgliedAsync(db, "Dann", "Folge", 1985, Wohnen.Eigener(Dort)), await MitgliedAsync(db, "Wer", "Folge", 1990, Wohnen.Eigener(Neu)));
        DateOnly spaeter = new(2026, 6, 1), frueher = new(2025, 6, 1);
        await Dienst(db).AufnehmenAsync(new(dann, Haushaltsrolle.Erwachsen, spaeter) { PersonId = wer }, A);
        var ergebnis = await Dienst(db).AufnehmenAsync(new(erst, Haushaltsrolle.Erwachsen, frueher) { PersonId = wer }, A);
        ergebnis.Folgeschritte.Meldung.ShouldContain("01.06.2026");
        (await ZusammenAsync(db, erst, wer, spaeter.AddDays(-1))).ShouldBeTrue();
        (await ZusammenAsync(db, erst, wer, spaeter)).ShouldBeFalse();
        (await ZusammenAsync(db, dann, wer, spaeter)).ShouldBeTrue();
    }

    [Fact]
    public async Task Kind_ohne_Mitgliedschaft_wird_spaeter_Mitglied_und_bleibt_dieselbe_Person()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var mutter = await MitgliedAsync(db, "Mama", "Spaeter", 1990, Wohnen.Eigener(Hier));
        var geburt = new DateOnly(2020, 4, 4);
        var kind = (await Dienst(db).AufnehmenAsync(new(mutter, Haushaltsrolle.Kind, Frueh) { Neu = new("Baby", "Spaeter", geburt), Sorge = new(true, Sorgeart.AlleinigesSorgerecht) }, A)).Wert;
        (await Familienrechte.ZustellberechtigteAsync(db, Heute, [kind], A))[kind].ShouldBe([mutter]);
        var d = t.Dienst(db, Jonas, Heute);
        (await d.VielleichtSchonDaAsync("Baby", "Spaeter", geburt, A))!.PersonId.ShouldBe(kind);
        var aufnahme = new Aufnahme("Baby", "Spaeter", geburt, Geschlecht.Weiblich, Heute, Mitgliedsstatus.Aktiv, [], Wohnen.WieBisher, PersonId: kind);
        (await d.AufnehmenAsync(aufnahme, A)).PersonId.ShouldBe(kind);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.AufnehmenAsync(aufnahme, A))).Grundcode.ShouldBe("SCHON_MITGLIED");
        (await db.Gueltig<Personenname>(Heute).CountAsync(n => n.Nachname == "Spaeter", A)).ShouldBe(2);
        (await db.Gueltig<Personenkern>(Heute).SingleAsync(k => k.PersonId == kind, A)).Geschlecht.ShouldBe(Geschlecht.Weiblich);
        (await ZusammenAsync(db, mutter, kind, Heute)).ShouldBeTrue();

        // Austritt und Wiedereintritt: dieselbe Mitgliedsnummer
        var nummer = await db.Q<Mitgliedsnummer>().Where(n => n.PersonId == kind).Select(n => n.Nummer).SingleAsync(A);
        await d.AustretenAsync(kind, Heute.AddDays(30), null, A);
        await d.AufnehmenAsync(aufnahme with { Eintritt = Heute.AddDays(60) }, A);
        (await db.Q<Mitgliedsnummer>().Where(n => n.PersonId == kind).Select(n => n.Nummer).SingleAsync(A)).ShouldBe(nummer);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.AufnehmenAsync(new Aufnahme("Kein", "Haushalt", geburt, Geschlecht.Weiblich, Heute, Mitgliedsstatus.Aktiv, [], Wohnen.WieBisher), A))).Grundcode.ShouldBe("ANSCHRIFT_FEHLT");
    }

    // ---- Beitrag: Familienhöchstbetrag im Halbjahr 120,00 €; Erwachsene 60,00 €, Kinder 30,00 € ----

    private static async Task<(BeitragsDienst Kasse, Guid Vorstand)> KasseAsync(PostgresDatenbank db)
    {
        async Task<Guid> Wer(string kennung) => await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var wer = new FesteAusfuehrung(await Wer("bernd.albers"));
        return (new(db, wer, Zeit, new ZahlungsDienst(db, wer, Zeit, new Postausgang(db, wer, Zeit))), await Wer("ute.hoffmann"));
    }

    private static long Summe(Beitragsvorschau v, IReadOnlyCollection<Guid> personen, bool? nachberechnet = null) =>
        v.Zahler.SelectMany(z => z.Posten).Select(p => p.Posten).Where(p => personen.Contains(p.PersonId) && (nachberechnet is null || nachberechnet == p.LeistungAb is not null)).Sum(p => p.BetragCent);

    [Theory]
    [InlineData("2027-07-01", 15000, 12000)]   // zum Ersten des Zeitraums: gilt sofort
    [InlineData("2027-03-15", 15000, 12000)]   // mitten im Zeitraum: gilt ab dem nächsten
    [InlineData("2027-01-01", 12000, 12000)]
    public async Task Familienhoechstbetrag_nach_der_Heirat_ab_dem_naechsten_Stichtag(string heirat, long erstesHalbjahr, long zweitesHalbjahr)
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (sie, er) = (await MitgliedAsync(db, "Rita", "Beitrag", 1988, Wohnen.Eigener(Hier)), await MitgliedAsync(db, "Paul", "Beitrag", 1986, Wohnen.Eigener(Dort)));
        var kind = await MitgliedAsync(db, "Kim", "Beitrag", 2017, Wohnen.Im(await HaushaltAsync(db, sie, Heute)));
        // Kim ist minderjährig und braucht jemanden, der zahlt
        await new FamilienDienst(db, new FesteAusfuehrung(Jonas), Zeit, t.Dienst(db, Jonas, Heute)).SorgeSetzenAsync(kind, sie, Sorgeart.AlleinigesSorgerecht, Frueh, null, A);
        var (kasse, _) = await KasseAsync(db);
        Summe(await kasse.VorschauAsync(new(2027, 1, 1), A), [sie, er, kind]).ShouldBe(15000);

        await Dienst(db).AufnehmenAsync(new(er, Haushaltsrolle.Erwachsen, DateOnly.Parse(heirat, System.Globalization.CultureInfo.InvariantCulture)) { PersonId = sie, Mit = [kind] }, A);
        Summe(await kasse.VorschauAsync(new(2027, 1, 1), A), [sie, er, kind]).ShouldBe(erstesHalbjahr);
        Summe(await kasse.VorschauAsync(new(2027, 7, 1), A), [sie, er, kind]).ShouldBe(zweitesHalbjahr);

        // Ein Kind ohne Mitgliedschaft ändert den Beitrag nicht.
        await Dienst(db).AufnehmenAsync(new(er, Haushaltsrolle.Kind, new(2026, 12, 1)) { Neu = new("Baby", "Beitrag", new(2026, 12, 1)) }, A);
        Summe(await kasse.VorschauAsync(new(2027, 7, 1), A), [sie, er, kind]).ShouldBe(zweitesHalbjahr);
    }

    [Fact]
    public async Task Kind_mit_zwei_Zuhause_zaehlt_nur_in_der_Familie_der_Hauptwohnung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var a = new List<Guid> { await MitgliedAsync(db, "A1", "Doppelt", 1985, Wohnen.Eigener(Hier)) };
        a.Add(await MitgliedAsync(db, "A2", "Doppelt", 1985, Wohnen.Im(await HaushaltAsync(db, a[0], Heute))));
        var b = new List<Guid> { await MitgliedAsync(db, "B1", "Doppelt", 1985, Wohnen.Eigener(Dort)) };
        b.Add(await MitgliedAsync(db, "B2", "Doppelt", 1985, Wohnen.Im(await HaushaltAsync(db, b[0], Heute))));
        // Erwachsenes Kind, zahlt selbst: 60 €
        var kind = await MitgliedAsync(db, "Kind", "Doppelt", 2005, Wohnen.Im(await HaushaltAsync(db, a[0], Heute)));
        await Dienst(db).AufnehmenAsync(new(b[0], Haushaltsrolle.Kind, Heute) { PersonId = kind, Wohnart = Wohnart.AuchHier }, A);
        var (kasse, _) = await KasseAsync(db);
        var v = await kasse.VorschauAsync(new(2027, 1, 1), A);
        (Summe(v, [.. a, kind]), Summe(v, b)).ShouldBe((12000, 12000));
        v.Zahler.SelectMany(z => z.Posten).Count(p => p.Posten.PersonId == kind && p.Posten.Art == Positionsart.Grundbeitrag).ShouldBe(1);
    }

    [Fact]
    public async Task Rueckwirkend_erfasste_Heirat_und_Trennung_verrechnet_der_naechste_Lauf()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var transaktion = await db.Database.BeginTransactionAsync(A);   // wird nicht übernommen
        var (sie, er) = (await MitgliedAsync(db, "Rita", "Rueck", 1988, Wohnen.Eigener(Hier)), await MitgliedAsync(db, "Paul", "Rueck", 1986, Wohnen.Eigener(Dort)));
        var dritt = await MitgliedAsync(db, "Drei", "Rueck", 2004, Wohnen.Im(await HaushaltAsync(db, er, Heute)));
        Guid[] alle = [sie, er, dritt];
        var (kasse, ute) = await KasseAsync(db);
        DateOnly erstes = new(2035, 1, 1), zweites = new(2035, 7, 1), drittes = new(2036, 1, 1);
        Summe(await kasse.VorschauAsync(erstes, A), alle).ShouldBe(18000);
        await Beitragslaufhilfe.AbrechnenAsync(db, kasse, ute, erstes, A);

        // Geheiratet am 20.12.2034, erst nach dem Lauf gemeldet: 180 € statt 120 € gefordert, 60 € zurück
        await Dienst(db).AufnehmenAsync(new(er, Haushaltsrolle.Erwachsen, new(2034, 12, 20)) { PersonId = sie }, A);
        var v = await kasse.VorschauAsync(zweites, A);
        (Summe(v, alle, false), Summe(v, alle, true)).ShouldBe((12000, -6000));
        await Beitragslaufhilfe.AbrechnenAsync(db, kasse, ute, zweites, A);
        Summe(await kasse.VorschauAsync(zweites, A), alle).ShouldBe(0);

        // Trennung zum 30.06.2035, ebenfalls zu spät gemeldet: im 2. Halbjahr fehlen 60 €, im ersten bleibt alles
        await Dienst(db).UmziehenAsync(sie, Neu, new(2035, 6, 30), false, abbruch: A);
        v = await kasse.VorschauAsync(drittes, A);
        (Summe(v, alle, false), Summe(v, alle, true)).ShouldBe((18000, 6000));
        v.Zahler.SelectMany(z => z.Posten).Where(p => alle.Contains(p.Posten.PersonId) && p.Posten.LeistungAb is not null).ShouldAllBe(p => p.Posten.LeistungAb == zweites);
    }

    [Fact]
    public async Task Spaeterer_Eintritt_zaehlt_mit_dem_Haushalt_am_Eintrittstag()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var a = await MitgliedAsync(db, "A", "Eintritt", 1985, Wohnen.Eigener(Hier));
        var b = await MitgliedAsync(db, "B", "Eintritt", 1985, Wohnen.Im(await HaushaltAsync(db, a, Heute)));
        // Noch kein Mitglied, wohnt erst allein, zieht im März dazu und tritt im April ein: 3 Monate, 30 €
        var c = (await Dienst(db).AufnehmenAsync(new(a, Haushaltsrolle.Kind, new(2027, 3, 1)) { Neu = new("C", "Eintritt", new(2000, 1, 1)) }, A)).Wert;
        var vorgang = db.NeuerVorgang("Testdaten", new FesteAusfuehrung(Jonas), Zeit);
        var allein = Haushalte.Anlegen(db, "Eintritt", Dort, Frueh, vorgang);
        db.Add(Zeitachse.Erfassen(new Haushaltsmitgliedschaft { HaushaltId = allein, PersonId = c, Rolle = Haushaltsrolle.Erwachsen }, Frueh, new(2027, 3, 1), vorgang));
        await db.SaveChangesAsync(A);
        await t.Dienst(db, Jonas, Heute).AufnehmenAsync(new Aufnahme("C", "Eintritt", new(2000, 1, 1), Geschlecht.OhneAngabe, new(2027, 4, 1), Mitgliedsstatus.Aktiv, [], Wohnen.WieBisher, PersonId: c), A);
        var (kasse, _) = await KasseAsync(db);
        // 60 + 60 + 30 € und 10 € Aufnahmegebühr, gedeckelt auf 120 € plus Aufnahmegebühr
        Summe(await kasse.VorschauAsync(new(2027, 1, 1), A), [a, b, c]).ShouldBe(13000);
    }

    [Fact]
    public async Task Demofamilie_zeigt_Heirat_Umzug_und_Geburt_unabhaengig_vom_Starttag()
    {
        t.SicherstellenOderUeberspringen();
        foreach (var tag in new DateOnly[] { new(2027, 1, 1), new(2027, 8, 31) })
        {
            var name = $"vereinperfekt_test_familie_{Guid.NewGuid():N}"[..48];
            var verbindung = new Npgsql.NpgsqlConnectionStringBuilder(Testdatenbank.Grundverbindung) { Database = name, Pooling = false }.ConnectionString;
            await using var eigene = Testdatenbank.Neu(verbindung);
            try
            {
                await DatenbankInitialisierung.InitialisierenAsync(eigene, beiAbweichungNeuAnlegen: true, abbruch: A);
                await Demodaten.EinspielenAsync(eigene, tag, Testdatenbank.Feldschutz, abbruch: A);
                var (heirat, umzug, geburt) = Demodaten.Familientage(tag);
                Task<Guid> Wer(string vorname, DateOnly am) => eigene.Gueltig<Personenname>(am).Where(n => n.Vorname == vorname && n.Nachname == "Reuter").Select(n => n.PersonId).SingleAsync(A);
                var (malte, nele) = (await Wer("Malte", tag), await Wer("Nele", tag));
                var d = new HaushaltDienst(eigene, new FesteAusfuehrung(Jonas), Zeit, t.Dienst(eigene, Jonas, Heute));
                async Task<string> StandAsync(Guid p, DateOnly am) => (await d.AnsichtAsync(p, am, A)).Single() is var h ? $"{h.Anschrift!.Strasse}: {string.Join(", ", h.Personen.Select(x => x.Name))}" : "";
                (await StandAsync(nele, heirat.AddDays(-1))).ShouldBe("Rosenweg 4: Nele Hagemann");
                (await StandAsync(nele, heirat)).ShouldBe("Birkenweg 9: Malte Reuter, Nele Reuter, Lotte Reuter");
                (await StandAsync(malte, umzug)).ShouldBe("Am Mühlenbach 17: Malte Reuter, Nele Reuter, Lotte Reuter");
                (await StandAsync(malte, geburt)).ShouldBe("Am Mühlenbach 17: Malte Reuter, Nele Reuter, Lotte Reuter, Emil Reuter");

                // Im Halbjahr der Heirat noch einzeln, ab dem nächsten gedeckelt
                var halbjahr = new DateOnly(heirat.Year, heirat.Month < 7 ? 1 : 7, 1);
                Guid[] familie = [malte, nele, await Wer("Lotte", tag)];
                var (kasse, _) = await KasseAsync(eigene);
                (Summe(await kasse.VorschauAsync(halbjahr, A), familie, false), Summe(await kasse.VorschauAsync(halbjahr.AddMonths(6), A), familie, false)).ShouldBe((16800, 12000));
            }
            finally
            {
                await eigene.Database.EnsureDeletedAsync(A);
            }
        }
    }
}

/// <summary>Beitragslauf ohne Vier Augen festschreiben, für Tests zu Nachberechnungen.</summary>
internal static class Beitragslaufhilfe
{
    public static async Task AbrechnenAsync(PostgresDatenbank db, BeitragsDienst kasse, Guid freigebend, DateOnly tag, CancellationToken abbruch)
    {
        var v = await kasse.VorschauAsync(tag, abbruch);
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(freigebend), TimeProvider.System);
        var lauf = new Beitragslauf { Von = v.Zeitraum.Von, Bis = v.Zeitraum.Bis, Faellig = v.Zeitraum.Bis };
        lauf.AngelegtVon(vorgang);
        (lauf.FreigegebenDurch, lauf.FreigegebenDurchId) = (vorgang, vorgang.Id);
        db.Add(lauf);
        var nummer = await db.Q<Forderung>().MaxAsync(f => (int?)f.Nummer, abbruch) ?? 0;
        foreach (var z in v.Zahler)
        {
            var f = new Forderung { Nummer = ++nummer, ZahlerPersonId = z.PersonId, Faellig = lauf.Faellig, BeitragslaufId = lauf.Id };
            f.Durch(vorgang);
            db.Add(f);
            db.AddRange(z.Posten.Select(p => new Forderungsposition { ForderungId = f.Id, PersonId = p.Posten.PersonId, EinheitId = p.Posten.EinheitId, Art = p.Posten.Art, BetragCent = p.Posten.BetragCent, Text = p.Posten.Text, LeistungAb = p.Posten.LeistungAb }));
        }

        await db.SaveChangesAsync(abbruch);
    }
}
