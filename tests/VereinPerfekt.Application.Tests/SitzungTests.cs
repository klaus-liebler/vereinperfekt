using CorePerfect.Stimmgeheimnis;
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

/// <summary>Durchführung einer Versammlung (Modul 12): Check-in, Quorum, Vollmacht, geheime Abstimmung, Wahl und Ämter.</summary>
public class SitzungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static FesteZeit Zeit(DateOnly tag, int stunde, int minute = 0) => new(new DateTimeOffset(tag.ToDateTime(new(stunde, minute)), TimeSpan.Zero));

    private static async Task<SitzungsDienst> DienstAsync(PostgresDatenbank db, string kennung, DateOnly tag, int stunde = 17, int minute = 0) =>
        new(db, new FesteAusfuehrung(await PersonAsync(db, kennung)), Zeit(tag, stunde, minute), new Versammlungsereignisse(), new(db, Testdatenbank.Feldschutz));

    private static StimmabgabeDienst Abgabe(PostgresDatenbank db) => new(db, TimeProvider.System, new(db, Testdatenbank.Feldschutz));

    private static async Task<VersammlungsDienst> VorbereitungAsync(PostgresDatenbank db, DateOnly tag)
    {
        var (wer, zeit) = (new FesteAusfuehrung(await PersonAsync(db, "ute.hoffmann")), Zeit(tag, 9));
        return new(db, wer, zeit, new Postausgang(db, wer, zeit), new PdfErzeuger());
    }

    private static Abstimmungsentwurf Frage(string text, Abstimmungsverfahren verfahren = Abstimmungsverfahren.Handzeichen, Mehrheit mehrheit = Mehrheit.Einfach) => new(text, verfahren, mehrheit, null, [], null, null);

    private static Dictionary<Guid, int> Zahlen(Abstimmungsansicht a, params int[] zahlen) => a.Optionen.Where(o => o.Waehlbar).Zip(zahlen).ToDictionary(x => x.First.Id, x => x.Second);

    [Fact]
    public async Task Versammlung_mit_Vollmacht_Abstimmung_und_Wahl()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var tag = Heute.AddDays(20);
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        var vorbereitung = await VorbereitungAsync(db, Heute);
        await vorbereitung.RegelAendernAsync(verein, Satzungsregelart.Vollmachten, 1, "§ 10", Heute, A);
        var (id, _) = await vorbereitung.AnlegenAsync(new(verein, "Versammlung mit Wahl", tag, new(19, 0), "Vereinsheim", Versammlungsform.Hybrid, "https://verein.example.org/video"), A);
        await vorbereitung.EinladenAsync(id, null, A);

        var (anna, guenter, lena, derya) = (await PersonAsync(db, "anna.brinkmann"), await PersonAsync(db, "guenter.bussmann"), await PersonAsync(db, "lena.kemper"), await PersonAsync(db, "derya.yilmaz"));
        (await GrundcodeAsync(async () => await (await DienstAsync(db, "ute.hoffmann", Heute)).EinlassOeffnenAsync(id, A))).ShouldBe("NICHT_HEUTE");
        var ute = await DienstAsync(db, "ute.hoffmann", tag);
        var utePerson = await PersonAsync(db, "ute.hoffmann");
        var annaDienst = await DienstAsync(db, "anna.brinkmann", tag);
        (await GrundcodeAsync(() => annaDienst.EinlassOeffnenAsync(id, A))).ShouldBe("NICHT_EINBERUFEN");
        (await GrundcodeAsync(() => annaDienst.AnmeldenAsync(id, "X", false, A))).ShouldBe("KEIN_EINLASS");
        await ute.EinlassOeffnenAsync(id, A);
        var ansicht = await ute.AnsichtAsync(id, A);
        (await annaDienst.AnsichtAsync(id, A)).Einlasscode.ShouldBeNull();
        (await GrundcodeAsync(() => annaDienst.AnmeldenAsync(id, "FALSCH", false, A))).ShouldBe("CODE_FALSCH");
        await annaDienst.AnmeldenAsync(id, ansicht.Einlasscode!.ToLowerInvariant(), false, A);
        (await GrundcodeAsync(() => annaDienst.AnmeldenAsync(id, null, true, A))).ShouldBe("SCHON_DA");
        await (await DienstAsync(db, "derya.yilmaz", tag)).AnmeldenAsync(id, null, true, A);   // online, förderndes Mitglied ohne Stimme

        // Vollmacht: nur an Anwesende und höchstens eine
        (await GrundcodeAsync(() => ute.EintragenAsync(id, guenter, utePerson, false, A))).ShouldBe("VOLLMACHT_UNGUELTIG");
        await ute.EintragenAsync(id, guenter, anna, false, A);
        (await GrundcodeAsync(() => ute.EintragenAsync(id, lena, anna, false, A))).ShouldBe("VOLLMACHT_UNGUELTIG");
        ansicht = await ute.AnsichtAsync(id, A);
        (ansicht.Stimmen, ansicht.Anwesende.Count, ansicht.Anwesende.Single(x => x.PersonId == derya).OhneStimmrecht is null).ShouldBe((2, 3, false));
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(ansicht.Punkte[0].Id, Frage("Zu früh"), A))).ShouldBe("LAEUFT_NICHT");
        await ute.EroeffnenAsync(id, utePerson, lena, A);

        // Mit zwei Stimmen im Saal verriete schon das Ergebnis, wer wie gestimmt hat
        var punkt = ansicht.Punkte[1].Id;
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, Frage("Der Beitrag bleibt gleich.", Abstimmungsverfahren.Elektronisch), A))).ShouldBe("ZU_WENIGE_STIMMEN");
        await ute.AbstimmungEroeffnenAsync(punkt, Frage("Der Beitrag bleibt gleich."), A);
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, Frage("Zweite"), A))).ShouldBe("ABSTIMMUNG_LAEUFT");
        var offen = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        (await GrundcodeAsync(() => ute.SchliessenAsync(id, true, A))).ShouldBe("ABSTIMMUNG_LAEUFT");
        await ute.AbstimmungBeendenAsync(offen.Id, Zahlen(offen, 1, 0, 1), A);

        // Wahl mit drei Bewerbungen um einen Sitz: Stichwahl, Annahme, Amt ab Datum
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, new("Systemverwaltung", Abstimmungsverfahren.Papier, Mehrheit.Einfach, 1, [anna], Rolle.Systemverwaltung, verein), A))).ShouldBe("AMT_UNGUELTIG");
        await ute.EintragenAsync(id, lena, null, false, A);
        await ute.EintragenAsync(id, utePerson, null, false, A);
        await ute.AbstimmungEroeffnenAsync(punkt, new("Kassenprüfung", Abstimmungsverfahren.Papier, Mehrheit.Einfach, 1, [anna, lena, guenter], Rolle.Kassenpruefung, verein), A);
        var wahl = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        wahl.Auswahl.ShouldBeTrue();
        (await GrundcodeAsync(() => ute.AbstimmungBeendenAsync(wahl.Id, Zahlen(wahl, 2, 2, 1, 0), A))).ShouldBe("ZAEHLUNG_PASST_NICHT");
        await ute.AbstimmungBeendenAsync(wahl.Id, Zahlen(wahl, 2, 1, 0, 1), A);
        (await ute.ErgebnisBerichtigenAsync(wahl.Id, Zahlen(wahl, 2, 2, 0, 0), null, A)).Meldung.ShouldContain("Stichwahl");
        var spaet = await DienstAsync(db, "ute.hoffmann", tag, 17, 31);
        (await GrundcodeAsync(() => spaet.ErgebnisBerichtigenAsync(wahl.Id, Zahlen(wahl, 2, 1, 0, 1), null, A))).ShouldBe("TEXT_FEHLT");
        await ute.StichwahlAsync(wahl.Id, A);
        var stich = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        stich.Optionen.Count.ShouldBe(3);
        await ute.AbstimmungBeendenAsync(stich.Id, Zahlen(stich, 1, 3, 0), A);
        var sieger = (await ute.AnsichtAsync(id, A)).Punkte[1].Abstimmungen.Single(x => x.Id == stich.Id).Optionen.Single(o => o.Gewaehlt);
        sieger.Name.ShouldBe("Lena Kemper");
        (await GrundcodeAsync(() => ute.AemterSetzenAsync(stich.Id, tag, [], A))).ShouldBe("AMT_UNGUELTIG");
        await ute.AnnahmeAsync(sieger.Id, true, A);
        (await GrundcodeAsync(async () => await (await DienstAsync(db, "lena.kemper", tag)).AemterSetzenAsync(stich.Id, tag, [], A))).ShouldBe("NICHT_EINBERUFEN");   // Protokoll führen genügt dafür nicht
        await ute.AemterSetzenAsync(stich.Id, tag.AddDays(1), [], A);
        (await db.Gueltig<Funktion>(tag).AnyAsync(f => f.PersonId == lena && f.Rolle == Rolle.Kassenpruefung, A)).ShouldBeFalse();
        (await db.Gueltig<Funktion>(tag.AddDays(1)).AnyAsync(f => f.PersonId == lena && f.Rolle == Rolle.Kassenpruefung && f.EinheitId == verein, A)).ShouldBeTrue();

        // Wer geht, nimmt die Vollmacht mit; die Stimmenzahl früherer Abstimmungen bleibt
        var spaeter = await DienstAsync(db, "ute.hoffmann", tag, 18);
        await spaeter.GegangenAsync(id, (await ute.AnsichtAsync(id, A)).Anwesende.Single(x => x.PersonId == anna).TeilnahmeId, A);
        ansicht = await spaeter.AnsichtAsync(id, A);
        (ansicht.Stimmen, ansicht.Punkte[1].Abstimmungen[^1].Stimmen).ShouldBe((2, 4));

        // Mitschrift durch das Protokoll, Schließen mit Vertagen, vertagte Punkte kommen in die nächste Versammlung
        var protokoll = await DienstAsync(db, "lena.kemper", tag, 18, 5);
        await protokoll.PunktFuehrenAsync(ansicht.Punkte[0].Id, Punktstand.Behandelt, "Begrüßung durch Ute Hoffmann.", A);
        (await GrundcodeAsync(() => protokoll.PunktFuehrenAsync(punkt, Punktstand.Vertagt, null, A))).ShouldBe("SCHON_ABGESTIMMT");
        (await GrundcodeAsync(() => protokoll.SchliessenAsync(id, false, A))).ShouldBe("OFFENE_PUNKTE");
        await protokoll.PunktErgaenzenAsync(id, Punktart.Antrag, "Dringlich: Dach", A);
        (await spaeter.AnsichtAsync(id, A)).Punkte.Single(p => p.Titel == "Dringlich: Dach").ZuSpaet.ShouldBeTrue();
        await protokoll.SchliessenAsync(id, true, A);
        ansicht = await spaeter.AnsichtAsync(id, A);
        (ansicht.Stand, ansicht.Punkte[1].Stand, ansicht.Punkte.Single(p => p.Titel == "Dringlich: Dach").Stand).ShouldBe((Versammlungsstand.Geschlossen, Punktstand.Behandelt, Punktstand.Vertagt));
        (await GrundcodeAsync(() => annaDienst.AnmeldenAsync(id, "X", false, A))).ShouldBe("KEIN_EINLASS");
        var (naechste, schritte) = await (await VorbereitungAsync(db, tag.AddDays(1))).AnlegenAsync(new(verein, "Nächste", tag.AddDays(60), new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        schritte.Meldung.ShouldContain("vertagte Punkte");
        (await (await VorbereitungAsync(db, tag.AddDays(1))).AnsichtAsync(naechste, A)).Punkte.Single(p => p.Titel == "Dringlich: Dach").Vertagt.ShouldBeTrue();
        await vorbereitung.RegelAendernAsync(verein, Satzungsregelart.Vollmachten, 0, null, Heute, A);
    }

    /// <summary>Transaktionsnummern der Zeilen, wie sie jemand mit Zugriff auf die Datenbank sieht.</summary>
    private static async Task<List<string>> SpurenAsync(PostgresDatenbank db, string tabelle, Guid urne) =>
        await db.Database.SqlQuery<string>(System.Runtime.CompilerServices.FormattableStringFactory.Create("SELECT DISTINCT xmin::text AS \"Value\" FROM \"" + tabelle + "\" WHERE \"StimmurneId\" = {0}", urne)).ToListAsync(A);

    [Fact]
    public async Task Geheim_am_Handy_ab_fuenf_Stimmen_und_Aufstellung_nur_auf_Papier()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (vorher, tag) = (Heute.AddDays(80), Heute.AddDays(110));
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        var vorbereitung = await VorbereitungAsync(db, vorher);
        await vorbereitung.RegelAendernAsync(verein, Satzungsregelart.Vollmachten, 1, "§ 10", vorher, A);
        var (id, _) = await vorbereitung.AnlegenAsync(new(verein, "Geheime Versammlung", tag, new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        await vorbereitung.PunktAnlegenAsync(id, Punktart.Aufstellung, "Aufstellung für den Rat", null, A);
        await vorbereitung.EinladenAsync(id, null, A);
        string[] kennungen = ["anna.brinkmann", "lena.kemper", "ute.hoffmann", "bernd.albers"];
        var personen = new Dictionary<string, Guid>();
        foreach (var k in kennungen.Append("guenter.bussmann").Append("derya.yilmaz"))
        {
            personen[k] = await PersonAsync(db, k);
        }

        var (anna, guenter, derya) = (personen["anna.brinkmann"], personen["guenter.bussmann"], personen["derya.yilmaz"]);
        var ute = await DienstAsync(db, "ute.hoffmann", tag);
        await ute.EinlassOeffnenAsync(id, A);
        foreach (var k in kennungen)
        {
            await ute.EintragenAsync(id, personen[k], null, false, A);
        }

        await ute.EintragenAsync(id, derya, null, false, A);
        await ute.EintragenAsync(id, guenter, anna, false, A);
        await ute.EroeffnenAsync(id, personen["ute.hoffmann"], personen["lena.kemper"], A);
        var ansicht = await ute.AnsichtAsync(id, A);
        ansicht.Stimmen.ShouldBe(5);

        // Aufstellung für eine öffentliche Wahl: weder am Handy noch mit Handzeichen
        var aufstellung = ansicht.Punkte.Single(p => p.Art == Punktart.Aufstellung).Id;
        foreach (var verfahren in new[] { Abstimmungsverfahren.Elektronisch, Abstimmungsverfahren.Handzeichen })
        {
            (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(aufstellung, new("Liste", verfahren, Mehrheit.Einfach, 1, [anna, guenter], null, null), A))).ShouldBe("NUR_AUF_PAPIER");
        }

        await ute.AbstimmungEroeffnenAsync(aufstellung, new("Liste", Abstimmungsverfahren.Papier, Mehrheit.Einfach, 1, [anna, guenter], null, null), A);
        await ute.AbstimmungVerwerfenAsync((await ute.AnsichtAsync(id, A)).OffeneAbstimmung!.Id, "Test", A);

        var punkt = ansicht.Punkte[1].Id;
        async Task<(Abstimmungsansicht Offen, Func<string, Guid, Optionsart, Task> Stimmen)> EroeffnenAsync()
        {
            await ute.AbstimmungEroeffnenAsync(punkt, Frage("Der Beitrag bleibt gleich.", Abstimmungsverfahren.Elektronisch), A);
            var o = (await (await DienstAsync(db, "anna.brinkmann", tag)).AnsichtAsync(id, A)).OffeneAbstimmung!;
            return (o, async (wer, fuer, art) =>
            {
                var geraet = new Stimmgeraet(o.Urne!.Schluessel);
                var unterschrift = geraet.Aufdecken(await (await DienstAsync(db, wer, tag)).StimmzettelAusgebenAsync(o.Id, fuer, geraet.Verdeckt, A));
                await Abgabe(db).EinwerfenAsync(o.Urne.Id, geraet.Nummer, unterschrift, [o.Optionen.Single(x => x.Art == art).Id], A);
            });
        }

        // Nur vier Stimmen: Die Zahlen bleiben geheim, die Abstimmung gilt nicht
        var (zuWenig, stimmen) = await EroeffnenAsync();
        foreach (var k in kennungen)
        {
            await stimmen(k, personen[k], Optionsart.Ja);
        }

        (await ute.AbstimmungBeendenAsync(zuWenig.Id, new Dictionary<Guid, int>(), A)).Meldung.ShouldContain("weniger als 5 Stimmen");
        (await ute.AnsichtAsync(id, A)).Punkte[1].Abstimmungen.ShouldBeEmpty();
        (await db.Q<Abstimmungsoption>().AsNoTracking().Where(o => o.AbstimmungId == zuWenig.Id).ToListAsync(A)).ShouldAllBe(o => o.Stimmen == null);
        (await db.Q<Stimmurne>().CountAsync(u => u.AbstimmungId == zuWenig.Id, A) + await db.Q<Stimmvermerk>().CountAsync(v => v.StimmurneId == zuWenig.Urne!.Id, A) + await db.Q<Stimmzettel>().CountAsync(z => z.StimmurneId == zuWenig.Urne!.Id, A)).ShouldBe(0);

        // Fünf Stimmen: eine mit Vollmacht; niemand sieht, wer wie gestimmt hat
        (var offen, stimmen) = await EroeffnenAsync();
        offen.MeineStimmen.Select(m => m.PersonId).ShouldBe([anna, guenter], ignoreOrder: true);
        var annaDienst = await DienstAsync(db, "anna.brinkmann", tag);
        var urne = offen.Urne!.Id;
        var (annas, ja) = (new Stimmgeraet(offen.Urne.Schluessel), offen.Optionen[0].Id);
        var verdeckt = await annaDienst.StimmzettelAusgebenAsync(offen.Id, anna, annas.Verdeckt, A);
        (await annaDienst.StimmzettelAusgebenAsync(offen.Id, anna, annas.Verdeckt, A)).ShouldBe(verdeckt);   // Antwort verloren: dieselbe Unterschrift
        (await GrundcodeAsync(() => annaDienst.StimmzettelAusgebenAsync(offen.Id, anna, new Stimmgeraet(offen.Urne.Schluessel).Verdeckt, A))).ShouldBe("SCHON_AUSGEGEBEN");
        (await GrundcodeAsync(() => ute.StimmzettelAusgebenAsync(offen.Id, personen["ute.hoffmann"], new byte[3], A))).ShouldBe("STIMMZETTEL_UNGUELTIG");
        var annasUnterschrift = annas.Aufdecken(verdeckt);
        (await GrundcodeAsync(() => Abgabe(db).EinwerfenAsync(urne, annas.Nummer, annasUnterschrift, offen.Optionen.Take(2).Select(o => o.Id).ToList(), A))).ShouldBe("STIMMZETTEL_UNGUELTIG");
        (await GrundcodeAsync(() => Abgabe(db).EinwerfenAsync(urne, new byte[32], annasUnterschrift, [ja], A))).ShouldBe("NICHT_BERECHTIGT");
        (await GrundcodeAsync(() => Abgabe(db).EinwerfenAsync(urne, annas.Nummer, verdeckt, [ja], A))).ShouldBe("NICHT_BERECHTIGT");
        (await GrundcodeAsync(() => Abgabe(db).EinwerfenAsync(Guid.NewGuid(), annas.Nummer, annasUnterschrift, [ja], A))).ShouldBe("ABSTIMMUNG_BEENDET");
        (await GrundcodeAsync(() => stimmen("derya.yilmaz", derya, Optionsart.Ja))).ShouldBe("KEIN_STIMMRECHT");
        (await GrundcodeAsync(() => stimmen("guenter.bussmann", guenter, Optionsart.Ja))).ShouldBe("KEIN_STIMMRECHT");
        var ab = new DateTimeOffset(tag.ToDateTime(default), TimeSpan.Zero);
        var vorgaenge = await db.Q<Vorgang>().CountAsync(v => v.Zeitpunkt >= ab, A);
        await Abgabe(db).EinwerfenAsync(urne, annas.Nummer, annasUnterschrift, [ja], A);
        await Abgabe(db).EinwerfenAsync(urne, annas.Nummer, annasUnterschrift, [offen.Optionen[1].Id], A);   // zweimal geschickt: zählt einmal, die erste
        foreach (var k in kennungen.Skip(1))
        {
            await stimmen(k, personen[k], k == "bernd.albers" ? Optionsart.Nein : Optionsart.Ja);
        }

        (await GrundcodeAsync(() => stimmen("anna.brinkmann", anna, Optionsart.Nein))).ShouldBe("SCHON_AUSGEGEBEN");
        await stimmen("anna.brinkmann", guenter, Optionsart.Enthaltung);
        (await db.Q<Vorgang>().CountAsync(v => v.Zeitpunkt >= ab, A)).ShouldBe(vorgaenge);
        offen = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        (offen.Abgegeben, offen.Stimmen, offen.Optionen.All(o => o.Stimmen is null)).ShouldBe((5, 5, true));
        (offen.Urne!.Ausgegeben, offen.Urne.Pruefbar).ShouldBe((5, false));
        (await GrundcodeAsync(() => annaDienst.PruefcodesAsync(offen.Id, A))).ShouldBe("KEINE_STIMMZETTEL");

        // Auch wer die Datenbank liest, findet keine Verbindung: Alle Vermerke stammen aus einer Transaktion, die Stimmzettel aus anderen
        (await SpurenAsync(db, "Stimmvermerk", urne)).Count.ShouldBe(1);
        var spuren = await SpurenAsync(db, "Stimmzettel", urne);
        spuren.Count.ShouldBe(5);
        spuren.Intersect(await SpurenAsync(db, "Stimmvermerk", urne)).ShouldBeEmpty();
        var verspaetet = new Stimmgeraet(offen.Urne.Schluessel);

        await ute.AbstimmungBeendenAsync(offen.Id, new Dictionary<Guid, int>(), A);
        var fertig = (await annaDienst.AnsichtAsync(id, A)).Punkte[1].Abstimmungen.Single();
        fertig.Optionen.Select(o => o.Stimmen).ShouldBe([3, 1, 1]);
        fertig.Ergebnis!.Angenommen.ShouldBeTrue();

        // Nach dem Ende: kein Schlüssel, keine Unterschriften bei Namen, alles neu gemischt in je einer Transaktion
        var rest = await db.Q<Stimmurne>().AsNoTracking().SingleAsync(u => u.Id == urne, A);
        (rest.GeheimerSchluessel, await db.Q<Stimmvermerk>().CountAsync(v => v.StimmurneId == urne && (v.Verdeckt != null || v.Unterschrift != null), A)).ShouldBe((null, 0));
        foreach (var tabelle in new[] { "Stimmvermerk", "Stimmnachweis", "Stimmzettel" })
        {
            (await SpurenAsync(db, tabelle, urne)).Count.ShouldBe(1);
        }

        (await GrundcodeAsync(() => ute.StimmzettelAusgebenAsync(offen.Id, personen["ute.hoffmann"], verspaetet.Verdeckt, A))).ShouldBe("ABSTIMMUNG_BEENDET");
        await Abgabe(db).EinwerfenAsync(urne, annas.Nummer, annasUnterschrift, [ja], A);   // schon gezählt: das Handy bekommt seine Bestätigung

        // Prüfcodes für alle, die da waren; Nachzählung und Datei nur für die Leitung
        var codes = await annaDienst.PruefcodesAsync(offen.Id, A);
        (codes.Count, codes.Contains(Pruefcode.Aus(annas.Nummer)), fertig.Urne!.Pruefbar).ShouldBe((5, true, true));
        (await GrundcodeAsync(() => annaDienst.NachzaehlenAsync(offen.Id, A))).ShouldBe("NICHT_EINBERUFEN");
        (await GrundcodeAsync(() => annaDienst.StimmenDateiAsync(offen.Id, A))).ShouldBe("NICHT_EINBERUFEN");
        var zaehlung = await ute.NachzaehlenAsync(offen.Id, A);
        (zaehlung.Unterschriften, zaehlung.Stand.Ausgegeben, zaehlung.Abweichungen.Count).ShouldBe((5, 5, 0));
        var datei = System.Text.Json.JsonDocument.Parse((await ute.StimmenDateiAsync(offen.Id, A)).Inhalt).RootElement;
        (datei.GetProperty("nachweise").GetArrayLength(), datei.GetProperty("stimmzettel").GetArrayLength()).ShouldBe((5, 5));
        datei.GetRawText().ShouldNotContain("Brinkmann");

        // Wer an der Datenbank dreht, fällt auf
        await db.Q<Stimmkreuz>().Where(k => k.AbstimmungsoptionId == offen.Optionen[1].Id).ExecuteUpdateAsync(k => k.SetProperty(x => x.AbstimmungsoptionId, ja), A);
        await db.Q<Stimmnachweis>().Where(n => n.StimmurneId == urne && n.Nummer == annas.Nummer).ExecuteUpdateAsync(n => n.SetProperty(x => x.Nummer, new byte[32]), A);
        (await ute.NachzaehlenAsync(offen.Id, A)).Abweichungen.Count.ShouldBe(3);   // Unterschrift, Ja, Nein

        // Nach der Frist bleibt nur das Ergebnis
        (await (await DienstAsync(db, "ute.hoffmann", tag.AddDays(364))).AlteStimmzettelLoeschenAsync(A)).ShouldBe(0);
        (await (await DienstAsync(db, "ute.hoffmann", tag.AddDays(367))).AlteStimmzettelLoeschenAsync(A)).ShouldBe(1);
        (await db.Q<Stimmvermerk>().CountAsync(v => v.StimmurneId == urne, A)).ShouldBe(0);
        fertig = (await annaDienst.AnsichtAsync(id, A)).Punkte[1].Abstimmungen.Single();
        (fertig.Urne, fertig.Optionen[0].Stimmen).ShouldBe((null, 3));
        (await GrundcodeAsync(() => ute.ErgebnisBerichtigenAsync(fertig.Id, Zahlen(fertig, 0, 1, 0), "x", A))).ShouldBe("NICHT_BERICHTIGBAR");
        await vorbereitung.RegelAendernAsync(verein, Satzungsregelart.Vollmachten, 0, null, vorher, A);
    }

    [Fact]
    public async Task Wer_entlastet_wird_stimmt_nicht_mit_und_die_Leitung_wechselt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (vorher, tag) = (Heute.AddDays(200), Heute.AddDays(230));
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        var vorbereitung = await VorbereitungAsync(db, vorher);
        await vorbereitung.RegelAendernAsync(verein, Satzungsregelart.Vollmachten, 1, "§ 10", vorher, A);
        var (id, _) = await vorbereitung.AnlegenAsync(new(verein, "Versammlung mit Entlastung", tag, new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        await vorbereitung.PunktAnlegenAsync(id, Punktart.Entlastung, "Entlastung im Test", null, A);
        await vorbereitung.EinladenAsync(id, null, A);
        var (anna, guenter, lena, utePerson, bernd) = (await PersonAsync(db, "anna.brinkmann"), await PersonAsync(db, "guenter.bussmann"), await PersonAsync(db, "lena.kemper"), await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "bernd.albers"));
        var ute = await DienstAsync(db, "ute.hoffmann", tag);
        await ute.EinlassOeffnenAsync(id, A);
        var ansicht = await ute.AnsichtAsync(id, A);
        var berechtigt = (await db.Gueltig<Mitgliedschaft>(tag).Where(m => m.EinheitId == verein && m.Status == Mitgliedsstatus.Aktiv).Select(m => m.PersonId).ToListAsync(A));
        foreach (var p in new[] { anna, lena, utePerson, bernd })
        {
            await ute.EintragenAsync(id, p, null, false, A);
        }

        // Günter ist nicht da und lässt sich von Ute vertreten, die entlastet wird
        await ute.EintragenAsync(id, guenter, utePerson, false, A);
        await ute.EroeffnenAsync(id, utePerson, lena, A);
        var punkt = ansicht.Punkte.Single(p => p.Titel == "Entlastung im Test").Id;
        (await ute.EntlastbareAsync(id, A)).Select(p => p.PersonId).ShouldContain(utePerson);
        (await ute.EntlastbareAsync(id, A)).Select(p => p.PersonId).ShouldContain(bernd);
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, Frage("Entlastung"), A))).ShouldBe("ENTLASTETE_FEHLEN");
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, Frage("Entlastung") with { OhneStimme = [Guid.NewGuid()] }, A))).ShouldBe("AUSSCHLUSS_UNGUELTIG");
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, Frage("Entlastung") with { OhneStimme = [anna, lena, utePerson, bernd] }, A))).ShouldBe("NIEMAND_STIMMT");
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, Frage("Entlastung", Abstimmungsverfahren.Elektronisch) with { OhneStimme = [utePerson, bernd] }, A))).ShouldBe("ZU_WENIGE_STIMMEN");

        // Handzeichen: Nur Anna und Lena zählen
        await ute.AbstimmungEroeffnenAsync(punkt, Frage("Entlastung") with { OhneStimme = [utePerson, bernd] }, A);
        var offen = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        (offen.Stimmen, offen.OhneStimme.Count).ShouldBe((2, 2));
        (await GrundcodeAsync(() => ute.AbstimmungBeendenAsync(offen.Id, Zahlen(offen, 3, 0, 0), A))).ShouldBe("ZAEHLUNG_PASST_NICHT");
        await ute.AbstimmungBeendenAsync(offen.Id, Zahlen(offen, 2, 0, 0), A);

        // Geheim am Handy: Die Sperre greift, bevor es einen Stimmzettel gibt
        var weitere = (await ute.AnsichtAsync(id, A)).Fehlende.Select(p => p.PersonId).Where(berechtigt.Contains).ToList();
        foreach (var p in weitere)
        {
            await ute.EintragenAsync(id, p, null, false, A);
        }

        (await ute.AnsichtAsync(id, A)).Stimmen.ShouldBeGreaterThanOrEqualTo(8);
        await ute.AbstimmungEroeffnenAsync(punkt, Frage("Entlastung geheim", Abstimmungsverfahren.Elektronisch) with { OhneStimme = [utePerson, bernd] }, A);
        offen = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        offen.MeineStimmen.ShouldBeEmpty();   // weder für sich noch für Günter
        var geraet = new Stimmgeraet(offen.Urne!.Schluessel);
        (await GrundcodeAsync(() => ute.StimmzettelAusgebenAsync(offen.Id, utePerson, geraet.Verdeckt, A))).ShouldBe("STIMMVERBOT");
        (await GrundcodeAsync(() => ute.StimmzettelAusgebenAsync(offen.Id, guenter, geraet.Verdeckt, A))).ShouldBe("STIMMVERBOT");
        (await db.Q<Stimmvermerk>().CountAsync(v => v.StimmurneId == offen.Urne.Id, A)).ShouldBe(0);
        await (await DienstAsync(db, "anna.brinkmann", tag)).StimmzettelAusgebenAsync(offen.Id, anna, geraet.Verdeckt, A);
        await ute.AbstimmungVerwerfenAsync(offen.Id, "Test", A);

        // Wahlleitung: Anna darf führen, solange sie die Aufgabe hat
        var annaDienst = await DienstAsync(db, "anna.brinkmann", tag, 18);
        (await GrundcodeAsync(() => annaDienst.PunktErgaenzenAsync(id, Punktart.Antrag, "Test", A))).ShouldBe("NICHT_EINBERUFEN");
        await ute.AufgabeUebertragenAsync(id, Versammlungsaufgabe.Wahlleitung, anna, A);
        (await GrundcodeAsync(() => ute.AufgabeUebertragenAsync(id, Versammlungsaufgabe.Wahlleitung, anna, A))).ShouldBe("SCHON_SO");
        ansicht = await annaDienst.AnsichtAsync(id, A);
        (ansicht.Leiten.Erlaubt, ansicht.Amtierend!.PersonId, ansicht.Leitung).ShouldBe((true, anna, "Ute Hoffmann"));
        await annaDienst.AufgabeUebertragenAsync(id, Versammlungsaufgabe.Wahlleitung, null, A);
        (await annaDienst.AnsichtAsync(id, A)).Leiten.Erlaubt.ShouldBeFalse();
        await ute.AufgabeUebertragenAsync(id, Versammlungsaufgabe.Protokoll, bernd, A);
        await ute.SchliessenAsync(id, true, A);
        var ende = await ute.AnsichtAsync(id, A);
        ende.Aufgaben.Select(x => (x.Aufgabe, x.PersonId, x.Bis is null)).ShouldBe([(Versammlungsaufgabe.Leitung, utePerson, true), (Versammlungsaufgabe.Protokoll, lena, false), (Versammlungsaufgabe.Wahlleitung, anna, false), (Versammlungsaufgabe.Protokoll, bernd, true)]);
        ProtokollDienst.Unterzeichnende(ende).Select(x => x.PersonId).ShouldBe([utePerson, anna, lena, bernd], ignoreOrder: true);
        await vorbereitung.RegelAendernAsync(verein, Satzungsregelart.Vollmachten, 0, null, vorher, A);
    }

    [Fact]
    public async Task Listenwahl_nur_mit_Regel_und_Mindestanteil_als_Hinweis()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (vorher, tag) = (Heute.AddDays(300), Heute.AddDays(330));
        var verein = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        var vorbereitung = await VorbereitungAsync(db, vorher);
        var (id, _) = await vorbereitung.AnlegenAsync(new(verein, "Versammlung mit Listen", tag, new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        await vorbereitung.PunktAnlegenAsync(id, Punktart.Wahl, "Wahl des Beirats", null, A);
        await vorbereitung.EinladenAsync(id, null, A);
        var (anna, guenter, lena, utePerson, bernd) = (await PersonAsync(db, "anna.brinkmann"), await PersonAsync(db, "guenter.bussmann"), await PersonAsync(db, "lena.kemper"), await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "bernd.albers"));
        var ute = await DienstAsync(db, "ute.hoffmann", tag);
        await ute.EinlassOeffnenAsync(id, A);
        foreach (var p in new[] { anna, guenter, lena, utePerson, bernd })
        {
            await ute.EintragenAsync(id, p, null, false, A);
        }

        await ute.EroeffnenAsync(id, utePerson, lena, A);
        var punkt = (await ute.AnsichtAsync(id, A)).Punkte.Single(p => p.Titel == "Wahl des Beirats").Id;
        var entwurf = new Abstimmungsentwurf("Beirat", Abstimmungsverfahren.Papier, Mehrheit.Einfach, 3, [], null, null, Listen: [new("Aufbruch", [guenter, anna]), new("Bewährtes", [bernd, lena])]);
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, entwurf, A))).ShouldBe("KEINE_LISTENWAHL");
        await vorbereitung.RegelAendernAsync(verein, Satzungsregelart.Listenwahl, 1, "§ 11", vorher, A);
        await vorbereitung.RegelAendernAsync(verein, Satzungsregelart.MindestanteilFrauen, 50, "§ 11", vorher, A);
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, entwurf with { Listen = [entwurf.Listen![0]] }, A))).ShouldBe("LISTEN_UNVOLLSTAENDIG");
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, entwurf with { Listen = [new("A", [anna]), new("B", [anna])] }, A))).ShouldBe("BEWERBUNG_FEHLT");
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(punkt, entwurf with { OhneStimme = [utePerson] }, A))).ShouldBe("AUSSCHLUSS_UNGUELTIG");
        await ute.AbstimmungEroeffnenAsync(punkt, entwurf, A);
        var offen = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        (offen.Listenwahl, offen.Auswahl).ShouldBe((true, false));
        offen.Optionen.Where(o => o.Waehlbar).Select(o => o.Name).ShouldBe(["Aufbruch", "Bewährtes", "Enthaltung"]);
        await ute.AbstimmungBeendenAsync(offen.Id, Zahlen(offen, 3, 2, 0), A);   // 3, 2, dann 1 gegen 0,67

        var fertig = (await ute.AnsichtAsync(id, A)).Punkte.Single(p => p.Id == punkt).Abstimmungen.Single();
        fertig.Optionen.Where(o => o.Gewaehlt).Select(o => o.Name).ShouldBe(["Günter Bußmann", "Anna Brinkmann", "Bernd Albers"], ignoreOrder: true);
        fertig.Anteile.ShouldBe([new Anteilsstand("Frauen", 2, 1)]);
        (await (await DienstAsync(db, "anna.brinkmann", tag)).AnsichtAsync(id, A)).Punkte.Single(p => p.Id == punkt).Abstimmungen.Single().Anteile.ShouldBeEmpty();
        await ute.AnnahmeAsync(fertig.Optionen.Single(o => o.Name == "Anna Brinkmann").Id, true, A);

        // Gleiche Höchstzahl um den letzten Sitz: Stichwahl zwischen den Nächsten beider Listen
        await ute.AbstimmungEroeffnenAsync(punkt, entwurf, A);
        offen = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        (await ute.AbstimmungBeendenAsync(offen.Id, Zahlen(offen, 2, 2, 1), A)).Meldung.ShouldContain("Stichwahl");
        await ute.StichwahlAsync(offen.Id, A);
        var stich = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        (stich.Auswahl, stich.Sitze).ShouldBe((true, 1));
        stich.Optionen.Where(o => o.Art == Optionsart.Person).Select(o => o.Name).ShouldBe(["Anna Brinkmann", "Lena Kemper"], ignoreOrder: true);
        foreach (var r in new[] { Satzungsregelart.Listenwahl, Satzungsregelart.MindestanteilFrauen })
        {
            await vorbereitung.RegelAendernAsync(verein, r, 0, null, vorher, A);
        }
    }

    [Fact]
    public async Task Ohne_genug_Stimmen_keine_Abstimmung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var vorstand = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == "Vorstand").Select(e => e.EinheitId).SingleAsync(A);
        var tag = Heute.AddDays(70);
        var vorbereitung = await VorbereitungAsync(db, Heute.AddDays(40));
        await vorbereitung.RegelAendernAsync(vorstand, Satzungsregelart.Beschlussfaehigkeit, 51, null, Heute.AddDays(60), A);
        var (id, _) = await vorbereitung.AnlegenAsync(new(vorstand, "Sitzung", tag, new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        var ute = await DienstAsync(db, "ute.hoffmann", tag);
        (await GrundcodeAsync(() => ute.EinlassOeffnenAsync(id, A))).ShouldBe("NICHT_EINGELADEN");
        await vorbereitung.EinladenAsync(id, null, A);
        await ute.EinlassOeffnenAsync(id, A);
        var (u, b) = (await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "bernd.albers"));
        await ute.EintragenAsync(id, u, null, false, A);
        var anna = await PersonAsync(db, "anna.brinkmann");
        (await GrundcodeAsync(() => ute.EintragenAsync(id, anna, null, false, A))).ShouldBe("KEIN_MITGLIED");
        await ute.EroeffnenAsync(id, u, b, A);
        var a = await ute.AnsichtAsync(id, A);
        (a.Stimmen, a.NoetigeStimmen, a.Beschlussfaehig).ShouldBe((1, 2, false));
        (await GrundcodeAsync(() => ute.AbstimmungEroeffnenAsync(a.Punkte[0].Id, Frage("x"), A))).ShouldBe("NICHT_BESCHLUSSFAEHIG");
        await ute.EintragenAsync(id, b, null, false, A);
        await ute.AbstimmungEroeffnenAsync(a.Punkte[0].Id, Frage("x", mehrheit: Mehrheit.ZweiDrittel), A);
        var offen = (await ute.AnsichtAsync(id, A)).OffeneAbstimmung!;
        (await GrundcodeAsync(() => ute.AbstimmungVerwerfenAsync(offen.Id, "", A))).ShouldBe("TEXT_FEHLT");
        (await ute.AbstimmungBeendenAsync(offen.Id, Zahlen(offen, 1, 1, 0), A)).Meldung.ShouldBe("Abgelehnt.");
        await ute.AbstimmungVerwerfenAsync(offen.Id, "Wortlaut falsch", A);
        (await ute.AnsichtAsync(id, A)).Punkte[0].Abstimmungen.ShouldBeEmpty();
        await vorbereitung.RegelAendernAsync(vorstand, Satzungsregelart.Beschlussfaehigkeit, 0, null, Heute.AddDays(60), A);
    }
}
