using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Protokoll, Beschlusssammlung und Umlaufbeschluss (UC-1206 bis UC-1208, UC-1304).</summary>
[Collection("Finanzen")]
public class BeschlussTests(Testdatenbank t)
{
    private static readonly DateOnly Tag = Testdatenbank.Turniertag.AddDays(100);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<(SitzungsDienst Sitzung, ProtokollDienst Protokoll, BeschlussDienst Beschluesse, VersammlungsDienst Vorbereitung)> DiensteAsync(PostgresDatenbank db, string kennung, DateOnly tag, int stunde)
    {
        var (wer, zeit) = (new FesteAusfuehrung(await PersonAsync(db, kennung)), new FesteZeit(new DateTimeOffset(tag.ToDateTime(new(stunde, 0)), TimeSpan.Zero)));
        var (post, sitzung) = (new Postausgang(db, wer, zeit), new SitzungsDienst(db, wer, zeit, new Versammlungsereignisse()));
        return (sitzung, new(db, wer, zeit, sitzung, new PdfErzeuger()), new(db, wer, zeit, post), new(db, wer, zeit, post, new PdfErzeuger()));
    }

    [Fact]
    public async Task Protokoll_und_Beschlusssammlung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var vorstand = await db.Gueltig<Einheitsangaben>(Tag).Where(e => e.Name == "Vorstand").Select(e => e.EinheitId).SingleAsync(A);
        var (u, b) = (await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "bernd.albers"));
        var (id, _) = await (await DiensteAsync(db, "ute.hoffmann", Tag.AddDays(-10), 9)).Vorbereitung.AnlegenAsync(new(vorstand, "Sitzung mit Protokoll", Tag, new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        await (await DiensteAsync(db, "ute.hoffmann", Tag.AddDays(-10), 9)).Vorbereitung.EinladenAsync(id, null, A);
        var ute = await DiensteAsync(db, "ute.hoffmann", Tag, 17);
        await ute.Sitzung.EinlassOeffnenAsync(id, A);
        await ute.Sitzung.EintragenAsync(id, u, null, false, A);
        await ute.Sitzung.EintragenAsync(id, b, null, false, A);
        await ute.Sitzung.EroeffnenAsync(id, u, b, A);
        await ute.Sitzung.PunktErgaenzenAsync(id, Punktart.Antrag, "Neue Netze", A);
        var punkt = (await ute.Sitzung.AnsichtAsync(id, A)).Punkte.Single(p => p.Titel == "Neue Netze").Id;
        foreach (var (text, ja) in new[] { ("Der Verein kauft zwei Netze.", 2), ("Der Verein kauft drei Netze.", 0) })
        {
            await ute.Sitzung.AbstimmungEroeffnenAsync(punkt, new(text, Abstimmungsverfahren.Handzeichen, Mehrheit.Einfach, null, [], null, null), A);
            var offen = (await ute.Sitzung.AnsichtAsync(id, A)).OffeneAbstimmung!;
            await ute.Sitzung.AbstimmungBeendenAsync(offen.Id, offen.Optionen.Zip([ja, 2 - ja, 0]).ToDictionary(x => x.First.Id, x => x.Second), A);
        }

        (await GrundcodeAsync(() => ute.Protokoll.FertigstellenAsync(id, null, A))).ShouldBe("LAEUFT_NOCH");
        await ute.Sitzung.SchliessenAsync(id, true, A);
        // Begrüßung und Verschiedenes werden nie vertagt
        (await ute.Sitzung.AnsichtAsync(id, A)).Punkte.Where(p => p.Art is Punktart.Formalie or Punktart.Verschiedenes).ShouldAllBe(p => p.Stand == Punktstand.Behandelt);
        (await GrundcodeAsync(() => ute.Protokoll.DateiAsync(id, A))).ShouldBe("KEIN_PROTOKOLL");
        var bernd = await DiensteAsync(db, "bernd.albers", Tag, 20);
        await bernd.Sitzung.PunktFuehrenAsync(punkt, Punktstand.Behandelt, "Bernd Albers berichtet über die alten Netze.", A);
        (await GrundcodeAsync(() => bernd.Sitzung.PunktFuehrenAsync(punkt, Punktstand.Vertagt, "x", A))).ShouldBe("LAEUFT_NICHT");

        (await bernd.Protokoll.FertigstellenAsync(id, null, A)).Meldung.ShouldContain("übernommen: 1");
        var erste = (await ute.Protokoll.DateiAsync(id, A)).Inhalt;
        Encoding.ASCII.GetString(erste, 0, 5).ShouldBe("%PDF-");
        var zeile = (await ute.Beschluesse.LageAsync("zwei netze", abbruch: A)).Beschluesse.ShouldHaveSingleItem();
        (zeile.Text, zeile.Datum, zeile.Ergebnis, zeile.Stand, zeile.VersammlungId).ShouldBe(("Der Verein kauft zwei Netze.", Tag, "Ja 2, Nein 0, Enthaltung 0", Beschlussstand.Gilt, id));
        (await ute.Beschluesse.LageAsync("drei Netze", abbruch: A)).Beschluesse.ShouldBeEmpty();

        // Berichtigung braucht einen Grund, überschreibt nichts und übernimmt nichts doppelt
        (await GrundcodeAsync(() => ute.Protokoll.FertigstellenAsync(id, " ", A))).ShouldBe("TEXT_FEHLT");
        var spaeter = await DiensteAsync(db, "ute.hoffmann", Tag.AddDays(1), 9);
        await spaeter.Sitzung.PunktFuehrenAsync(punkt, Punktstand.Behandelt, "Berichtigt.", A);
        (await spaeter.Protokoll.StandAsync(id, A)).Veraltet.ShouldBeTrue();
        await spaeter.Protokoll.FertigstellenAsync(id, "Text ergänzt", A);
        var stand = await spaeter.Protokoll.StandAsync(id, A);
        (stand.Veraltet, stand.Beschluesse).ShouldBe((false, 1));
        (await db.Q<Versammlungsprotokoll>().CountAsync(p => p.VersammlungId == id, A)).ShouldBe(2);
        var abstimmung = await db.Q<Beschluss>().Where(x => x.Id == zeile.Id).Select(x => x.AbstimmungId!.Value).SingleAsync(A);
        (await GrundcodeAsync(() => spaeter.Sitzung.ErgebnisBerichtigenAsync(abstimmung, new Dictionary<Guid, int>(), "x", A))).ShouldBe("SCHON_BESCHLOSSEN");
        (await GrundcodeAsync(() => spaeter.Sitzung.AbstimmungVerwerfenAsync(abstimmung, "x", A))).ShouldNotBeNull();

        // Vorstandsbeschlüsse und das Protokoll sehen nicht alle Mitglieder; pflegen darf der Vorstand
        var anna = await DiensteAsync(db, "anna.brinkmann", Tag, 20);
        (await anna.Beschluesse.LageAsync(abbruch: A)).Beschluesse.ShouldNotContain(x => x.Id == zeile.Id);
        (await GrundcodeAsync(() => anna.Protokoll.DateiAsync(id, A))).ShouldBe("KEINE_VERSAMMLUNG");
        (await GrundcodeAsync(() => anna.Beschluesse.StandSetzenAsync(zeile.Id, Beschlussstand.Erledigt, null, "x", A))).ShouldBe("KEINE_BEFUGNIS");
        (await GrundcodeAsync(() => anna.Beschluesse.NachtragenAsync(vorstand, Tag, "x", A))).ShouldBe("NICHT_EINBERUFEN");
        await ute.Beschluesse.NachtragenAsync(vorstand, Tag.AddYears(-3), "Alte Netze bleiben.", A);
        var alt = (await ute.Beschluesse.LageAsync("Alte Netze", abbruch: A)).Beschluesse.ShouldHaveSingleItem();
        (await GrundcodeAsync(() => ute.Beschluesse.StandSetzenAsync(zeile.Id, Beschlussstand.Ersetzt, alt.Id, "x", A))).ShouldBe("ERSATZ_FEHLT");   // älter
        await ute.Beschluesse.StandSetzenAsync(alt.Id, Beschlussstand.Ersetzt, zeile.Id, "Neue Netze", A);
        (await GrundcodeAsync(() => ute.Beschluesse.StandSetzenAsync(zeile.Id, Beschlussstand.Ersetzt, zeile.Id, "x", A))).ShouldBe("ERSATZ_FEHLT");
        (await ute.Beschluesse.LageAsync("Alte Netze", true, A)).Beschluesse.ShouldBeEmpty();
    }

    [Fact]
    public async Task Umlaufbeschluss_braucht_alle_Stimmen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var tag = Tag.AddDays(5);
        var einheiten = await db.Gueltig<Einheitsangaben>(tag).ToListAsync(A);
        var vorstand = einheiten.Single(e => e.Name == "Vorstand").EinheitId;
        var (ute, bernd, anna) = ((await DiensteAsync(db, "ute.hoffmann", tag, 9)).Beschluesse, (await DiensteAsync(db, "bernd.albers", tag, 10)).Beschluesse, (await DiensteAsync(db, "anna.brinkmann", tag, 10)).Beschluesse);
        (await GrundcodeAsync(() => ute.UmlaufStartenAsync(einheiten.Single(e => e.Art == Einheitsart.Verein).EinheitId, "x", null, tag, A))).ShouldBe("KEIN_GREMIUM");
        (await GrundcodeAsync(() => ute.UmlaufStartenAsync(vorstand, "x", null, tag.AddDays(-1), A))).ShouldBe("ANGABEN_UNVOLLSTAENDIG");

        // Eine Gegenstimme genügt, und der Beschluss ist nicht gefasst
        async Task<Guid> StartenAsync(string text)
        {
            await ute.UmlaufStartenAsync(vorstand, text, "Angebot liegt vor", tag.AddDays(7), A);
            return (await ute.LageAsync(abbruch: A)).Umlaeufe.Single(x => x.Text == text).Id;
        }

        var erster = await StartenAsync("Umlauf eins");
        (await anna.LageAsync(abbruch: A)).Umlaeufe.ShouldBeEmpty();
        (await GrundcodeAsync(() => anna.UmlaufAbstimmenAsync(erster, Optionsart.Ja, A))).ShouldBe("KEIN_STIMMRECHT");
        (await BeschlussDienst.OhneMeineStimmeAsync(db, await PersonAsync(db, "bernd.albers"), tag, A)).ShouldBe(1);
        await ute.UmlaufAbstimmenAsync(erster, Optionsart.Nein, A);
        (await bernd.UmlaufAbstimmenAsync(erster, Optionsart.Ja, A)).Meldung.ShouldContain("nicht gefasst");
        (await GrundcodeAsync(() => ute.UmlaufAbstimmenAsync(erster, Optionsart.Ja, A))).ShouldBe("UMLAUF_BEENDET");
        (await ute.LageAsync("Umlauf eins", abbruch: A)).Beschluesse.ShouldBeEmpty();

        // Die Stimme lässt sich ändern; stimmen alle zu, steht der Beschluss in der Sammlung
        var zweiter = await StartenAsync("Umlauf zwei");
        await ute.UmlaufAbstimmenAsync(zweiter, Optionsart.Nein, A);
        await ute.UmlaufAbstimmenAsync(zweiter, Optionsart.Ja, A);
        (await bernd.UmlaufAbstimmenAsync(zweiter, Optionsart.Ja, A)).Meldung.ShouldContain("steht in der Sammlung");
        var b = (await bernd.LageAsync("Umlauf zwei", abbruch: A)).Beschluesse.ShouldHaveSingleItem();
        (b.Umlauf, b.Datum, b.Ergebnis).ShouldBe((true, tag, "Ja 2, Nein 0, Enthaltung 0"));

        // Vorstandsbeschlüsse sehen Mitglieder erst nach der Veröffentlichung, und dann ohne Stimmenzahl
        (b.Veroeffentlicht, b.Veroeffentlichen).ShouldBe((false, false));   // Kasse gehört zum Gremium, veröffentlicht aber nicht
        (await anna.LageAsync("Umlauf zwei", abbruch: A)).Beschluesse.ShouldBeEmpty();
        (await GrundcodeAsync(() => bernd.VeroeffentlichenAsync(b.Id, true, A))).ShouldBe("KEINE_BEFUGNIS");
        (await GrundcodeAsync(() => anna.VeroeffentlichenAsync(b.Id, true, A))).ShouldBe("KEINE_BEFUGNIS");
        await ute.VeroeffentlichenAsync(b.Id, true, A);
        var gelesen = (await anna.LageAsync("Umlauf zwei", abbruch: A)).Beschluesse.ShouldHaveSingleItem();
        (gelesen.Ergebnis, gelesen.Pflegen, gelesen.Veroeffentlichen, gelesen.Veroeffentlicht).ShouldBe((null, false, false, true));
        (await db.Q<Vorgang>().CountAsync(v => v.Art == "Beschluss für Mitglieder veröffentlicht", A)).ShouldBe(1);
        await ute.VeroeffentlichenAsync(b.Id, false, A);
        (await anna.LageAsync("Umlauf zwei", abbruch: A)).Beschluesse.ShouldBeEmpty();

        // Zurückziehen darf, wer gestartet hat
        var dritter = await StartenAsync("Umlauf drei");
        (await GrundcodeAsync(() => anna.UmlaufBeendenAsync(dritter, true, A))).ShouldBe("NICHT_EINBERUFEN");
        await ute.UmlaufBeendenAsync(dritter, true, A);
        (await ute.LageAsync(abbruch: A)).Umlaeufe.ShouldNotContain(x => x.Id == dritter);
    }
}
