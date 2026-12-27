using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>„Antwortet selbst“ (UC-506, FA-506).</summary>
public partial class AntwortTests
{
    private SelbstantwortDienst Selbst(PostgresDatenbank db, Guid ich) =>
        new(db, new FesteAusfuehrung(ich), new LaufendeZeit(Um(Heute)), t.Dienst(db, ich, Heute), new(db, new FesteAusfuehrung(ich), new LaufendeZeit(Um(Heute)), Testdatenbank.Feldschutz));

    [Fact]
    public async Task Kind_antwortet_selbst_sobald_ein_Elternteil_es_einschaltet_und_Eltern_bleiben_im_Bild()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var (jonas, anna, kerstin, ute) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"), await AlsAsync(db, "kerstin.overbeck"), await AlsAsync(db, "ute.hoffmann"));
        var (mats, gast) = (await KindAsync(db, "Mats"), await AlsAsync(db, null));

        // Vorgabe: ab 12 Jahren, und ohne Erklärung der Eltern antworten nur sie, egal wie alt das Kind ist
        Domain.Verein.Profilvorlage.Fuer(Vereinsart.Sport).SelbstantwortAb.ShouldBe(12);
        // Mats ist neun: erst ab dem Alter im Vereinsprofil
        var stand = (await Selbst(db, anna.Ich).MeineKinderAsync(A)).Single(k => k.KindId == mats);
        (stand.Aktiv, stand.Einschalten.Grundcode).ShouldBe((false, "ZU_JUNG"));
        (await GrundcodeAsync(() => Selbst(db, anna.Ich).SetzenAsync(mats, true, A))).ShouldBe("ZU_JUNG");
        await new VereinsprofilDienst(db, new FesteAusfuehrung(ute.Ich), new LaufendeZeit(Um(Heute))).AendernAsync(Vereinsart.Sport, 16, null, null, null, Heute, selbstantwortAb: 9, abbruch: A);
        (await GrundcodeAsync(() => Selbst(db, kerstin.Ich).SetzenAsync(mats, true, A))).ShouldBe("KEINE_BEFUGNIS");
        (await t.Auswaerts(db, mats).AntwortendAsync(mats, A)).ShouldBeEmpty();
        (await Selbst(db, anna.Ich).SetzenAsync(mats, true, A)).Meldung.ShouldContain("antwortet ab jetzt selbst");
        // Das andere Elternteil und das Kind erfahren es
        (await db.Q<Postausgangseintrag>().Where(e => e.Anlass == "Familie").Select(e => e.EmpfaengerPersonId!.Value).ToListAsync(A)).ShouldBe([jonas.Ich, mats], ignoreOrder: true);

        // Eigener Link für das Kind, die Eltern bekommen ihn weiter
        var termin = await TerminAsync(db, gruppe, Tag);
        await jonas.Zusagen.EinladenAsync(gruppe, [termin.ToString()], null, Tag.AddDays(-1), false, A);
        var vonMats = (await CodesAsync(db, jonas.Post, mats)).Distinct().Single();
        var vonAnna = (await CodesAsync(db, jonas.Post, anna.Ich)).Distinct().Single();
        var seite = await gast.Antwort.SeiteAsync(vonMats, A);
        seite.Fuer.ShouldBeNull();
        await gast.Antwort.AntwortenAsync(vonMats, seite.Termin.EinladungId, Antwort.Zusage, true, A);

        // Ändert ein Elternteil die Antwort, erfährt es das Kind; wer die eigene Antwort ändert, bekommt nichts
        async Task<List<Guid>> InformiertAsync() => await db.Q<Postausgangseintrag>().Where(e => e.Betreff == "Ihre Antwort wurde geändert").OrderBy(e => e.Vorgang.Zeitpunkt).Select(e => e.EmpfaengerPersonId!.Value).ToListAsync(A);
        (await gast.Antwort.SeiteAsync(vonAnna, A)).Termin.Antwort.ShouldBe(Antwort.Zusage);
        await gast.Antwort.AntwortenAsync(vonAnna, seite.Termin.EinladungId, Antwort.Absage, false, A);
        (await InformiertAsync()).ShouldBe([mats]);
        var kind = new AnwesenheitDienst(db, new FesteAusfuehrung(mats), new LaufendeZeit(Um(Heute, 12)), t.Turniere(db, mats), t.Auswaerts(db, mats), jonas.Post);
        await kind.AntwortenAsync(termin, mats, Antwort.Zusage, null, A);
        await kind.AntwortenAsync(termin, mats, Antwort.Absage, null, A);
        (await InformiertAsync()).ShouldBe([mats, anna.Ich]);
        (await GrundcodeAsync(() => kind.AntwortenAsync(termin, anna.Ich, Antwort.Zusage, null, A))).ShouldBe("KEINE_BEFUGNIS");

        // Nur Zu- und Absagen: Mitfahrten, Schichten, Beiträge und Abwesenheiten bleiben bei den Eltern
        (await t.Auswaerts(db, mats).VertreteneAsync(mats, A)).ShouldBeEmpty();

        // Eine Sperre gegen einen Elternteil nimmt dem Kind nichts
        var v = Vorgang.Neu("Test", Um(Heute), Kanal.Verwaltung);
        db.AddRange(v, Zeitachse.Erfassen(new Sperre { KindId = mats, GesperrtePersonId = anna.Ich, Art = Sperrart.Kontaktsperre }, Heute, null, v));
        await db.SaveChangesAsync(A);
        (await GrundcodeAsync(() => gast.Antwort.SeiteAsync(vonAnna, A))).ShouldBe("LINK_UNGUELTIG");
        (await gast.Antwort.SeiteAsync(vonMats, A)).Termin.Antwort.ShouldBe(Antwort.Absage);

        // Jeder Elternteil holt es zurück; der Link des Kindes gilt dann nicht mehr
        await Selbst(db, jonas.Ich).SetzenAsync(mats, false, A);
        (await GrundcodeAsync(() => gast.Antwort.SeiteAsync(vonMats, A))).ShouldBe("LINK_UNGUELTIG");
        (await GrundcodeAsync(() => kind.AntwortenAsync(termin, mats, Antwort.Zusage, null, A))).ShouldBe("KEINE_BEFUGNIS");
    }
}
