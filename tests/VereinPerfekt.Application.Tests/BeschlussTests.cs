using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Protokoll, Beschlusssammlung und Umlaufbeschluss (UC-1206 bis UC-1208, UC-1304).</summary>
public class BeschlussTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Tag = Testdatenbank.Turniertag.AddDays(100);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<(SitzungsDienst Sitzung, ProtokollDienst Protokoll, BeschlussDienst Beschluesse, VersammlungsDienst Vorbereitung)> DiensteAsync(PostgresDatenbank db, string kennung, DateOnly tag, int stunde)
    {
        var (wer, zeit) = (new FesteAusfuehrung(await PersonAsync(db, kennung)), new FesteZeit(new DateTimeOffset(tag.ToDateTime(new(stunde, 0)), TimeSpan.Zero)));
        var (post, sitzung) = (new Postausgang(db, wer, zeit), new SitzungsDienst(db, wer, zeit, new Versammlungsereignisse(), new(db, Testdatenbank.Feldschutz)));
        return (sitzung, new(db, wer, zeit, sitzung, new PdfErzeuger()), new(db, wer, zeit, post), new(db, wer, zeit, post, new PdfErzeuger()));
    }

    private async Task<(BeschlussaufgabenDienst Dienst, AufgabenDienst Aufgaben)> AufgabenAsync(PostgresDatenbank db, string kennung, DateOnly tag)
    {
        var person = await PersonAsync(db, kennung);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(new DateTimeOffset(tag.ToDateTime(new(9, 0)), TimeSpan.Zero)));
        var post = new Postausgang(db, wer, zeit);
        var aufgaben = new AufgabenDienst(db, wer, zeit, new(db, wer, zeit, t.Turniere(db, person), post), post);
        return (new(new(db, wer, zeit, post), aufgaben), aufgaben);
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

        // Unterschreiben auf dem Bildschirm: genau die gelesene Fassung, die Person selbst oder auf dem Gerät der Leitung
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        stand.Unterschriften.Select(x => (x.PersonId, x.Am is null, x.Darf)).ShouldBe([(u, true, true), (b, true, true)]);
        (await GrundcodeAsync(() => spaeter.Protokoll.UnterschreibenAsync(id, u, stand.FertigAm!.Value.AddDays(-1), png, A))).ShouldBe("NICHT_UNTERSCHREIBEN");
        (await GrundcodeAsync(() => spaeter.Protokoll.UnterschreibenAsync(id, u, stand.FertigAm!.Value, [1, 2], A))).ShouldBe("BILD_UNGUELTIG");
        await spaeter.Protokoll.UnterschreibenAsync(id, u, stand.FertigAm!.Value, png, A);
        (await GrundcodeAsync(() => spaeter.Protokoll.UnterschreibenAsync(id, u, stand.FertigAm!.Value, png, A))).ShouldBe("NICHT_UNTERSCHREIBEN");
        var vorher = await db.Q<Versammlungsprotokoll>().Where(p => p.VersammlungId == id).OrderByDescending(p => p.Id).Select(p => p.Inhalt).FirstAsync(A);
        (await spaeter.Protokoll.UnterschreibenAsync(id, b, stand.FertigAm!.Value, png, A)).Meldung.ShouldContain("vollständig");
        (await spaeter.Protokoll.DateiAsync(id, A)).Inhalt.Length.ShouldBeGreaterThan(vorher.Length);
        (await db.Q<Versammlungsprotokoll>().Where(p => p.VersammlungId == id).OrderByDescending(p => p.Id).Select(p => p.Inhalt).FirstAsync(A)).ShouldBe(vorher);   // das Original bleibt
        await spaeter.Sitzung.PunktFuehrenAsync(punkt, Punktstand.Behandelt, "Noch einmal berichtigt.", A);
        (await DiensteAsync(db, "ute.hoffmann", Tag.AddDays(2), 9)).Protokoll.ShouldNotBeNull();
        await (await DiensteAsync(db, "ute.hoffmann", Tag.AddDays(2), 9)).Protokoll.FertigstellenAsync(id, "Noch einmal", A);
        (await spaeter.Protokoll.StandAsync(id, A)).Unterschriften.ShouldAllBe(x => x.Am == null);

        // Aufgabe zur Umsetzung: Wer den Beschluss pflegt, vergibt sie; der Verweis verrät den Wortlaut nicht
        var um = await AufgabenAsync(db, "ute.hoffmann", Tag.AddDays(1));
        await um.Dienst.AnlegenAsync(zeile.Id, "Netze bestellen", b, Tag.AddDays(20), A);
        var dazu = (await um.Dienst.LadenAsync((await spaeter.Beschluesse.LageAsync(abbruch: A)).Beschluesse, A)).JeBeschluss[zeile.Id].ShouldHaveSingleItem();
        (dazu.Angaben.Text, dazu.Angaben.PersonId, dazu.Ziel).ShouldBe(("Netze bestellen", b, new Sprungziel("Beschluss", $"beschluesse#beschluss-{zeile.Id}")));
        (await (await AufgabenAsync(db, "bernd.albers", Tag.AddDays(1))).Aufgaben.KorbAsync(A)).Meine.ShouldContain(x => x.Id == dazu.Id);
        (await GrundcodeAsync(async () => await (await AufgabenAsync(db, "anna.brinkmann", Tag.AddDays(1))).Dienst.AnlegenAsync(zeile.Id, "x", b, null, A))).ShouldBe("KEINE_BEFUGNIS");

        // Den Wortlaut lesen alle Mitglieder, Stimmenzahl, Sitzung und Protokoll nicht; pflegen darf der Vorstand
        var anna = await DiensteAsync(db, "anna.brinkmann", Tag, 20);
        var gelesen = (await anna.Beschluesse.LageAsync(abbruch: A)).Beschluesse.Single(x => x.Id == zeile.Id);
        (gelesen.Text, gelesen.Ergebnis, gelesen.VersammlungId, gelesen.Versammlung, gelesen.Pflegen).ShouldBe(("Der Verein kauft zwei Netze.", null, null, null, false));
        (await GrundcodeAsync(() => anna.Protokoll.DateiAsync(id, A))).ShouldBe("KEINE_VERSAMMLUNG");
        (await GrundcodeAsync(() => anna.Beschluesse.StandSetzenAsync(zeile.Id, Beschlussstand.Erledigt, null, "x", A))).ShouldBe("KEINE_BEFUGNIS");
        (await GrundcodeAsync(() => anna.Beschluesse.NachtragenAsync(vorstand, Tag, "x", null, A))).ShouldBe("NICHT_EINBERUFEN");
        await ute.Beschluesse.NachtragenAsync(vorstand, Tag.AddYears(-3), "Alte Netze bleiben.", null, A);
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
        (await GrundcodeAsync(() => ute.UmlaufStartenAsync(einheiten.Single(e => e.Art == Einheitsart.Verein).EinheitId, "x", null, tag, null, A))).ShouldBe("KEIN_GREMIUM");
        (await GrundcodeAsync(() => ute.UmlaufStartenAsync(vorstand, "x", null, tag.AddDays(-1), null, A))).ShouldBe("ANGABEN_UNVOLLSTAENDIG");

        // Eine Gegenstimme genügt, und der Beschluss ist nicht gefasst
        async Task<Guid> StartenAsync(string text)
        {
            await ute.UmlaufStartenAsync(vorstand, text, "Angebot liegt vor", tag.AddDays(7), null, A);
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

        // Mitglieder lesen ihn, bis er vertraulich wird; aufheben geht nur mit Grund
        async Task<bool> LiestAsync(BeschlussDienst wer, string text) => (await wer.LageAsync(text, abbruch: A)).Beschluesse.Count == 1;
        (await LiestAsync(anna, "Umlauf zwei")).ShouldBeTrue();
        var markiert = new Vertraulichkeitsangabe(Vertraulichkeitsthema.Markiert, null, null);
        (await GrundcodeAsync(() => bernd.VertraulichAsync(b.Id, markiert, null, A))).ShouldBe("KEINE_BEFUGNIS");
        (await GrundcodeAsync(() => anna.VertraulichAsync(b.Id, markiert, null, A))).ShouldBe("KEINE_BEFUGNIS");
        await ute.VertraulichAsync(b.Id, markiert, null, A);
        (await anna.LageAsync(abbruch: A)).Beschluesse.ShouldNotContain(x => x.Id == b.Id);
        (await LiestAsync(bernd, "Umlauf zwei")).ShouldBeTrue();   // gehört zum Gremium
        (await GrundcodeAsync(() => ute.VertraulichAsync(b.Id, null, " ", A))).ShouldBe("TEXT_FEHLT");
        await ute.VertraulichAsync(b.Id, null, "Ist bekannt gegeben", A);
        (await LiestAsync(anna, "Umlauf zwei")).ShouldBeTrue();
        (await db.Q<Vertraulichkeit>().Include(v => v.BeendetDurch).SingleAsync(v => v.BeschlussId == b.Id, A)).BeendetDurch!.Grund.ShouldBe("Ist bekannt gegeben");

        // Mit Person oder persönlichem Thema ist er von Anfang an vertraulich, auch ohne dass jemand daran denkt
        var lena = await PersonAsync(db, "lena.kemper");
        Vertraulichkeitsangabe.Aus(null, lena, null)!.Thema.ShouldBe(Vertraulichkeitsthema.Person);
        Vertraulichkeitsangabe.Aus(null, null, null).ShouldBeNull();
        (await GrundcodeAsync(() => ute.UmlaufStartenAsync(vorstand, "x", null, tag, new(Vertraulichkeitsthema.Person, null, null), A))).ShouldBe("BEZUG_FEHLT");
        (await bernd.AuswahlAsync(A)).Personen.ShouldBeEmpty();   // Namen aller Mitglieder nur für Vorstand und Geschäftsführung
        await ute.UmlaufStartenAsync(vorstand, "Umlauf Honorar", null, tag.AddDays(7), Vertraulichkeitsangabe.Aus(null, lena, null), A);
        var honorar = (await ute.LageAsync(abbruch: A)).Umlaeufe.Single(x => x.Text == "Umlauf Honorar").Id;
        await ute.UmlaufAbstimmenAsync(honorar, Optionsart.Ja, A);
        (await bernd.UmlaufAbstimmenAsync(honorar, Optionsart.Ja, A)).Meldung.ShouldContain("vertraulich");
        (await LiestAsync(anna, "Umlauf Honorar")).ShouldBeFalse();
        (await ute.LageAsync("Umlauf Honorar", abbruch: A)).Beschluesse.ShouldHaveSingleItem().Betrifft.ShouldBe("Lena Kemper");
        await ute.NachtragenAsync(vorstand, tag.AddYears(-1), "Mahnung Altfall", new(Vertraulichkeitsthema.Mahnung, null, null), A);
        (await LiestAsync(anna, "Mahnung Altfall")).ShouldBeFalse();

        // Zurückziehen darf, wer gestartet hat
        var dritter = await StartenAsync("Umlauf drei");
        (await GrundcodeAsync(() => anna.UmlaufBeendenAsync(dritter, true, A))).ShouldBe("NICHT_EINBERUFEN");
        await ute.UmlaufBeendenAsync(dritter, true, A);
        (await ute.LageAsync(abbruch: A)).Umlaeufe.ShouldNotContain(x => x.Id == dritter);
    }

    [Fact]
    public async Task Tagesordnungspunkt_zu_Personen_fuehrt_zu_vertraulichem_Beschluss()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var tag = Tag.AddDays(20);
        var vorstand = await db.Gueltig<Einheitsangaben>(tag).Where(e => e.Name == "Vorstand").Select(e => e.EinheitId).SingleAsync(A);
        var (u, b) = (await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "bernd.albers"));
        var (id, _) = await (await DiensteAsync(db, "ute.hoffmann", tag.AddDays(-10), 9)).Vorbereitung.AnlegenAsync(new(vorstand, "Sitzung zu Personen", tag, new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        var vorher = await DiensteAsync(db, "ute.hoffmann", tag.AddDays(-10), 9);
        await vorher.Vorbereitung.EinladenAsync(id, null, A);
        var ute = await DiensteAsync(db, "ute.hoffmann", tag, 17);
        await ute.Sitzung.EinlassOeffnenAsync(id, A);
        await ute.Sitzung.EintragenAsync(id, u, null, false, A);
        await ute.Sitzung.EintragenAsync(id, b, null, false, A);
        await ute.Sitzung.EroeffnenAsync(id, u, b, A);
        foreach (var (art, titel) in new[] { (Punktart.Antrag, "Punkt offen"), (Punktart.Antrag, "Punkt Ausschluss"), (Punktart.Wahl, "Punkt Jugendleitung") })
        {
            await ute.Sitzung.PunktErgaenzenAsync(id, art, titel, A);
            var punkt = (await ute.Sitzung.AnsichtAsync(id, A)).Punkte.Single(p => p.Titel == titel).Id;
            if (titel == "Punkt Ausschluss")
            {
                var anna0 = await DiensteAsync(db, "anna.brinkmann", tag, 17);
                (await GrundcodeAsync(() => anna0.Beschluesse.PunktVertraulichAsync(punkt, null, "x", A))).ShouldBe("NICHT_EINBERUFEN");
                await ute.Beschluesse.PunktVertraulichAsync(punkt, new(Vertraulichkeitsthema.Ausschluss, null, null), null, A);
                (await ute.Beschluesse.VertraulichePunkteAsync(id, A)).Keys.ShouldBe([punkt]);
                (await anna0.Beschluesse.VertraulichePunkteAsync(id, A)).ShouldBeEmpty();
            }

            await ute.Sitzung.AbstimmungEroeffnenAsync(punkt, new($"Beschluss zu {titel}", Abstimmungsverfahren.Handzeichen, Mehrheit.Einfach, null, [], null, null), A);
            var offen = (await ute.Sitzung.AnsichtAsync(id, A)).OffeneAbstimmung!;
            await ute.Sitzung.AbstimmungBeendenAsync(offen.Id, offen.Optionen.Zip([2, 0, 0]).ToDictionary(x => x.First.Id, x => x.Second), A);
        }

        await ute.Sitzung.SchliessenAsync(id, true, A);
        (await ute.Protokoll.FertigstellenAsync(id, null, A)).Meldung.ShouldContain("übernommen: 3, davon für alle Mitglieder lesbar: 1");
        var anna = await DiensteAsync(db, "anna.brinkmann", tag, 20);
        (await anna.Beschluesse.LageAsync("Beschluss zu Punkt", abbruch: A)).Beschluesse.Select(x => x.Text).ShouldBe(["Beschluss zu Punkt offen"]);
        (await ute.Beschluesse.LageAsync("Beschluss zu Punkt", abbruch: A)).Beschluesse.Count(x => x.Vertraulich is not null).ShouldBe(2);
        var ausschluss = (await ute.Sitzung.AnsichtAsync(id, A)).Punkte.Single(p => p.Titel == "Punkt Ausschluss").Id;
        (await GrundcodeAsync(() => ute.Beschluesse.PunktVertraulichAsync(ausschluss, null, "x", A))).ShouldBe("SCHON_BESCHLOSSEN");
    }
}
