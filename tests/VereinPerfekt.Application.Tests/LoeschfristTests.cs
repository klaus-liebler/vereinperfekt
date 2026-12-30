using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Datenschutz;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Auswertungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Löschen nach Frist: angekündigt, zurückstellbar, nie mehr als angekündigt; Buchführung und Statistik bleiben.</summary>
public class LoeschfristTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2040, 6, 1);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Um(DateOnly tag) => new(new DateTimeOffset(tag.ToDateTime(new(9, 0)), TimeSpan.Zero));

    private static LoeschfristDienst Dienst(PostgresDatenbank db, Guid? person, DateOnly tag)
    {
        var wer = new FesteAusfuehrung(person);
        return new(db, wer, Um(tag), new(db, wer, Um(tag), new PdfErzeuger(), Testdatenbank.Feldschutz, new(db, wer, Um(tag))));
    }

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    [Fact]
    public async Task Kuendigt_an_stellt_zurueck_und_loescht_erst_am_Termin()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (gf, lena, bernd) = (Demodaten.Vorfuehrperson, await PersonAsync(db, "lena.kemper"), await PersonAsync(db, "bernd.albers"));

        // Dazu: eine Einwilligung in den Namen, ein Auswertungslauf und eine Gutschrift, deren Frist noch läuft
        var starts = await (from m in db.Q<Turniermannschaft>() join x in db.Q<Turnier>() on m.TurnierId equals x.Id where x.Einzelturnier && m.PersonId != null select m).AsNoTracking().ToListAsync(A);
        starts.Count.ShouldBeGreaterThan(1);
        var vorgang = Vorgang.Neu("Test", new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), Kanal.Verwaltung);
        var freigabe = new Namensfreigabe { TurniermannschaftId = starts[0].Id, Einwilligung = Einwilligende.Selbst, Fassung = Namensregeln.Fassung };
        var widerruf = new Namensfreigabe { TurniermannschaftId = starts[1].Id };
        var frage = new Auswertungsfrage { Kennzahl = "mitglieder", Zeitraumart = CorePerfect.Auswertung.Zeitraumart.Fest, Von = new(2026, 1, 1), Bis = new(2026, 6, 30) };
        var lauf = new Auswertungslauf { AuswertungsfrageId = frage.Id };
        foreach (var e in new Ereignissatz[] { freigabe, widerruf, frage, lauf })
        {
            e.Durch(vorgang);
        }

        var spaeter = new Stundengutschrift { PersonId = lena, Datum = new(2038, 5, 1), Minuten = 60, Taetigkeit = "Platzpflege" };
        spaeter.AngelegtVon(vorgang);
        // … eine private Spende mit Dank, Doppel und Beleg (Demodaten: nur Firmen) und eine gestrichene Besetzung
        var gestrichen = await db.Q<Domain.Termine.Besetzung>().FirstAsync(b => b.BeendetDurchId == null, A);
        gestrichen.BeendetVon(vorgang);
        var platte = new Sachspende { Tag = new(2026, 5, 2), SpenderPersonId = lena, Bezeichnung = "Netz", Zustand = "neu", WertCent = 4000, Wertermittlung = "Rechnung", Zweck = "Zum Gedenken", NennungErlaubt = true };
        platte.AngelegtVon(vorgang);
        var doppel = new Zuwendungsbestaetigung { Nummer = 900, Tag = new(2026, 6, 1), Inhalt = [1, 2, 3] };
        doppel.AngelegtVon(vorgang);
        db.AddRange(vorgang, freigabe, widerruf, frage, lauf, spaeter, platte, doppel, new Bestaetigungsposition { ZuwendungsbestaetigungId = doppel.Id, SachspendeId = platte.Id });
        await db.SaveChangesAsync(A);
        var (spenden, summe) = (await db.Q<Spende>().CountAsync(A), await db.Q<Buchung>().SumAsync(b => b.BetragCent, A));
        spenden.ShouldBeGreaterThan(0);

        (await Dienst(db, null, Heute).AutomatikAsync(A)).ShouldBe(0);
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena, Heute).PlanAsync(A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
        var plan = await Dienst(db, gf, Heute).PlanAsync(A);
        plan.Select(p => p.Art).ShouldBe(Aufbewahrungsfristen.MitAnkuendigung);
        plan.ShouldAllBe(p => p.Termin == Heute.AddDays(LoeschfristDienst.Vorlauf) && p.Anzahl > 0);
        (await db.Q<Postausgangseintrag>().Where(p => p.Betreff.Contains("werden alte Daten gelöscht")).Select(p => p.Text).FirstAsync(A)).ShouldNotBeNull().ShouldContain("Protokoll der Auswertungen: 1 Eintrag (Frist 365 Tage)");

        // Zurückstellen nur mit Grund und Befugnis; danach ist die Datenart aus dem Plan
        var bis = new DateOnly(2040, 9, 1);
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena, Heute).ZurueckstellenAsync(Aufbewahrungsart.Besetzungen, bis, "Chronik", A))).Grundcode.ShouldBe("NICHT_VERWALTEND");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, gf, Heute).ZurueckstellenAsync(Aufbewahrungsart.Besetzungen, bis, " ", A))).Grundcode.ShouldBe("GRUND_FEHLT");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, gf, Heute).ZurueckstellenAsync(Aufbewahrungsart.Kaderdaten, bis, "Chronik", A))).Grundcode.ShouldBe("OHNE_ANKUENDIGUNG");
        await Dienst(db, gf, Heute.AddDays(1)).ZurueckstellenAsync(Aufbewahrungsart.Besetzungen, bis, "Chronik", A);
        var besetzung = await db.Q<Domain.Termine.Besetzung>().CountAsync(A);

        // Kürzere Frist nach der Ankündigung: Gelöscht wird trotzdem nur, was angekündigt war
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        var kuerzer = Vorgang.Neu("Test", Um(Heute).GetUtcNow(), Kanal.Verwaltung);
        db.Add(kuerzer);
        db.Anwenden(Zeitachse.Setzen<Aufbewahrungsfrist>([], new() { EinheitId = verein, Art = Aufbewahrungsart.Arbeitseinsaetze, Tage = 366 }, Heute, null, kuerzer, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(A);

        (await Dienst(db, null, Heute.AddDays(29)).AutomatikAsync(A)).ShouldBe(0);
        (await db.Q<SepaMandat>().AnyAsync(m => m.Iban == "", A)).ShouldBeFalse();
        (await Dienst(db, null, Heute.AddDays(30)).AutomatikAsync(A)).ShouldBeGreaterThan(0);

        await using var neu = t.Neu();
        (await neu.Q<SepaMandat>().ToListAsync(A)).ShouldAllBe(m => m.Iban == "" && m.Kontoinhaber == "" && m.Bic == null && m.BeendetDurchId != null && m.Referenz != "");
        (await neu.Q<Sachspende>().Where(s => s.OrganisationId == null).ToListAsync(A)).ShouldHaveSingleItem().ShouldSatisfyAllConditions(s => s.WertCent.ShouldBe(4000), s => s.SpenderPersonId.ShouldBeNull(),
            s => s.SpenderGeloeschtDurchId.ShouldNotBeNull(), s => s.Zweck.ShouldBeNull(), s => s.NennungErlaubt.ShouldBeFalse());
        (await neu.Q<Spende>().Where(s => s.OrganisationId == null).ToListAsync(A)).ShouldAllBe(s => s.SpenderPersonId == null && s.SpenderGeloeschtDurchId != null && s.Zweck == null && !s.NennungErlaubt);
        (await neu.Q<Spende>().CountAsync(A), await neu.Q<Buchung>().SumAsync(b => b.BetragCent, A)).ShouldBe((spenden, summe));
        (await neu.Q<Turniermannschaft>().SingleAsync(m => m.Id == starts[0].Id, A)).Name.ShouldBe(starts[0].Name);
        var ohne = await neu.Q<Turniermannschaft>().SingleAsync(m => m.Id == starts[1].Id, A);
        (ohne.Name, ohne.PersonId, ohne.Anzeigename).ShouldBe(("", null, Namensregeln.Startnummer(starts[1].Setzplatz)));
        (await neu.Q<Domain.Termine.Besetzung>().CountAsync(A)).ShouldBe(besetzung);
        (await neu.Q<Schichtzusage>().AnyAsync(A)).ShouldBeFalse();
        (await neu.Q<Stundengutschrift>().SingleAsync(A)).Id.ShouldBe(spaeter.Id);
        (await neu.Q<Auswertungslauf>().AnyAsync(A) || await neu.Q<Auswertungsfrage>().AnyAsync(f => f.Id == frage.Id, A)).ShouldBeFalse();

        // Was darauf aufbaut, sagt es, statt falsch zu rechnen
        BeitragsDienst beitrag = new(neu, new FesteAusfuehrung(bernd), Um(Heute.AddDays(30)), new(neu, new FesteAusfuehrung(bernd), Um(Heute.AddDays(30)), new(neu, new FesteAusfuehrung(bernd), Um(Heute.AddDays(30)))));
        (await Should.ThrowAsync<FachlicherFehler>(() => beitrag.PflichtstundenVorschauAsync(2025, A))).Grundcode.ShouldBe("STUNDEN_GELOESCHT");
        SpendenDienst kasse = new(neu, new FesteAusfuehrung(bernd), Um(Heute.AddDays(30)), new(neu, new FesteAusfuehrung(bernd), Um(Heute.AddDays(30))), new PdfErzeuger());
        (await kasse.AnsichtAsync(2026, A)).Bestaetigungen.Single(b => b.Nummer == 900).Name.ShouldBe("Name nach Frist gelöscht");
        (await Should.ThrowAsync<FachlicherFehler>(() => kasse.DateiAsync(doppel.Id, A))).Grundcode.ShouldBe("DOPPEL_GELOESCHT");

        plan = await Dienst(neu, gf, Heute.AddDays(30)).PlanAsync(A);
        plan.Single(p => p.Art == Aufbewahrungsart.SepaMandate).ZuletztAm.ShouldBe(Heute.AddDays(30));
        var zurueck = plan.Single(p => p.Art == Aufbewahrungsart.Besetzungen);
        (zurueck.ZurueckgestelltBis, zurueck.Grund, zurueck.Termin).ShouldBe((bis, "Chronik", null));
        await Dienst(neu, null, bis).AutomatikAsync(A);
        (await Dienst(neu, gf, bis).PlanAsync(A)).Single(p => p.Art == Aufbewahrungsart.Besetzungen).Termin.ShouldBe(bis.AddDays(LoeschfristDienst.Vorlauf));
    }


    [Fact]
    public void Fristen_haben_Grenzen_und_folgen_der_Vorgabe()
    {
        Aufbewahrungsfristen.Vorgabe.Auswertungen.ShouldBeGreaterThanOrEqualTo(CorePerfect.Auswertung.Auswertungsdienst.Vergleichstage);
        Aufbewahrungsfristen.Spanne(Aufbewahrungsart.Auswertungen).Von.ShouldBe(CorePerfect.Auswertung.Auswertungsdienst.Vergleichstage);
        foreach (var art in Enum.GetValues<Aufbewahrungsart>())
        {
            var (von, bis) = Aufbewahrungsfristen.Spanne(art);
            Aufbewahrungsfristen.Vorgabe.Tage(art).ShouldBeInRange(von, bis);
        }

        foreach (var art in Aufbewahrungsfristen.MitAnkuendigung)
        {
            Aufbewahrungsfristen.Aus([new() { Art = art, Tage = 400 }]).ShouldBe(Aufbewahrungsfristen.Vorgabe.Mit(art, 400));
        }
    }
}
