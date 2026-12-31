using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Repertoire;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Application.Veranstaltungen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Repertoire;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Repertoire (Modul 27): Werke, Teile, Material, Einstudierung und Programmfolge.</summary>
public class RepertoireTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static readonly FesteZeit Zeit = new(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero));

    private sealed record Dienste(WerkDienst Werke, EinstudierungDienst Einstudierung, ProgrammfolgeDienst Folge, VeranstaltungsDienst V, DuplizierDienst D, BesetzungDienst Besetzung, InventarDienst Inventar, AusleiheDienst Leihe);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> EinheitAsync(PostgresDatenbank db, string name) => db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == name).Select(e => e.EinheitId).SingleAsync(A);

    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string kennung)
    {
        var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var wer = new FesteAusfuehrung(person);
        var turniere = t.Turniere(db, person);
        var v = new VeranstaltungsDienst(db, wer, Zeit, turniere, new Postausgang(db, wer, Zeit));
        var inventar = new InventarDienst(db, wer, Zeit);
        return new(new(db, wer, Zeit), new(db, wer, Zeit, turniere), new(db, wer, Zeit, v), v, new(db, wer, Zeit, v, Testdatenbank.Feldschutz), new(db, wer, Zeit, turniere), inventar,
            new(db, wer, Zeit, inventar, turniere, new Postausgang(db, wer, Zeit)));
    }

    private static Werkangaben Marsch(string titel = "Alte Kameraden", params Beitragsangabe[] beitraege) =>
        new(Werkart.Musik, titel, null, 225, 3, "Musikverlag Auental", "MV-1", null, 1999, null, null, null, beitraege);

    private static readonly Beitragsangabe Teike = new(Beitragsart.Komposition, "Teike", "Carl");

    [Fact]
    public async Task Werk_mit_Urhebern_Teilen_und_Material()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, mutter) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        (await GrundcodeAsync(() => mutter.Werke.SpeichernAsync(null, Marsch(), A))).ShouldBe("KEIN_NOTENWART");
        (await GrundcodeAsync(() => jonas.Werke.SpeichernAsync(null, Marsch() with { Schwierigkeit = 7 }, A))).ShouldBe("ANGABEN_UNGUELTIG");

        var id = (await jonas.Werke.SpeichernAsync(null, Marsch(beitraege: [Teike, Teike with { Nachname = "teike", Vorname = "CARL" }, new(Beitragsart.Bearbeitung, "Muster", null)]), A)).Wert;
        var zweites = (await jonas.Werke.SpeichernAsync(null, Marsch("Neue Kameraden", Teike) with { DauerSekunden = null }, A)).Wert;
        (await db.Q<Urheber>().CountAsync(u => u.Nachname == "Teike", A)).ShouldBe(1);
        (await db.Q<Organisation>().CountAsync(o => o.Name == "Musikverlag Auental", A)).ShouldBe(1);
        var z = (await mutter.Werke.AnsichtAsync(id, A)).Zeile;   // lesen dürfen alle
        (z.Urheber, z.Verlag, z.FehlendeAngaben.Count).ShouldBe(("Carl Teike, Muster", "Musikverlag Auental", 0));
        (await jonas.Werke.AnsichtAsync(zweites, A)).Zeile.FehlendeAngaben.ShouldBe(["Dauer"]);

        // Ändern ersetzt die Beiträge vollständig
        await jonas.Werke.SpeichernAsync(id, Marsch(beitraege: [new(Beitragsart.Bearbeitung, "Muster", null)]), A);
        (await jonas.Werke.AnsichtAsync(id, A)).Zeile.FehlendeAngaben.ShouldBe(["Komposition"]);

        await jonas.Werke.TeileAnlegenAsync(id, "1. Trompete\n2. Trompete\n1. trompete\nTuba", "Blech", A);
        var teile = (await jonas.Werke.AnsichtAsync(id, A)).Zeile.Teile;
        teile.Select(x => x.Name).ShouldBe(["1. Trompete", "2. Trompete", "Tuba"]);
        teile.ShouldAllBe(x => x.Fehlt);
        await jonas.Werke.TeilAendernAsync(teile[2].Id, new("Tuba in C", 1, null, true), A);
        teile = (await jonas.Werke.AnsichtAsync(id, A)).Zeile.Teile;
        teile.Select(x => (x.Name, x.Position)).ShouldBe([("Tuba in C", 1), ("1. Trompete", 2), ("2. Trompete", 3)]);
        (await GrundcodeAsync(() => jonas.Werke.TeilAendernAsync(teile[0].Id, new("1. Trompete", 1, null, false), A))).ShouldBe("NAME_VERGEBEN");

        // Nur der ganze Satz zugeordnet: über einzelne Stimmen ist nichts bekannt; ab der ersten Zuordnung fehlt der Rest
        var satz = (await jonas.Inventar.SpeichernAsync(null, new("Notensatz Alte Kameraden", Inventarkategorie.Noten, 40, null, null, null, null, null, "Schrank 1", true, null, null, null), A)).Wert;
        await jonas.Werke.MaterialZuordnenAsync(id, null, satz, 1, Materialform.Normal, A);
        (await jonas.Werke.AnsichtAsync(id, A)).Zeile.Teile.ShouldAllBe(x => x.Vorhanden == null && !x.Fehlt);
        await jonas.Werke.MaterialZuordnenAsync(id, teile[1].Id, satz, 2, Materialform.Normal, A);
        await jonas.Werke.MaterialZuordnenAsync(id, teile[1].Id, satz, 3, Materialform.Normal, A);
        await jonas.Werke.MaterialZuordnenAsync(id, teile[1].Id, satz, 1, Materialform.Grossdruck, A);
        var a = await jonas.Werke.AnsichtAsync(id, A);
        a.Zeile.Teile.Select(x => x.Vorhanden).ShouldBe([0, 4, 0]);
        (await GrundcodeAsync(() => jonas.Werke.MaterialZuordnenAsync(zweites, teile[1].Id, satz, 1, Materialform.Normal, A))).ShouldBe("EINTRAG_UNBEKANNT");
        await jonas.Werke.MaterialLoesenAsync(a.Material.Single(m => m.Form == Materialform.Grossdruck).Id, abbruch: A);
        await jonas.Werke.TeilStreichenAsync(teile[1].Id, A);
        (await jonas.Werke.AnsichtAsync(id, A)).Material.ShouldHaveSingleItem().TeilId.ShouldBeNull();

        // Der übliche Notensatz: jede Stimme gleich oft
        await jonas.Werke.TeileAnlegenAsync(zweites, "Holz:\nFlöte\nOboe (darf fehlen)", null, A);
        await jonas.Werke.MaterialJeTeilAsync(zweites, satz, 2, Materialform.Normal, A);
        var neu = (await jonas.Werke.ListeAsync(A)).Single(w => w.Werk.Id == zweites);
        neu.Teile.Select(x => (x.Name, x.Gruppe, x.DarfFehlen, x.Vorhanden)).ShouldBe([("Flöte", "Holz", false, 2), ("Oboe", "Holz", true, 2)]);
        neu.Materialstand.ShouldBe("vorhanden");

        await jonas.Werke.MaterialLoesenAsync((await jonas.Werke.AnsichtAsync(zweites, A)).Material[0].Id, true, A);
        (await jonas.Werke.AnsichtAsync(zweites, A)).Material.ShouldBeEmpty();
        await jonas.Werke.AusmusternAsync(zweites, "nie gespielt", A);
        (await jonas.Werke.ListeAsync(A)).ShouldNotContain(w => w.Werk.Id == zweites);
        (await jonas.Werke.AnsichtAsync(zweites, A)).Zeile.Werk.Beendet.ShouldBeTrue();
    }

    [Fact]
    public async Task Einzelne_Stimmen_und_Textbuecher_werden_nie_oefter_ausgegeben_als_vorhanden()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, kerstin) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        Task<Guid> Person(string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var (anna, bernd, lena) = (await Person("anna.brinkmann"), await Person("bernd.albers"), await Person("lena.kemper"));
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var werk = (await jonas.Werke.SpeichernAsync(null, Marsch(beitraege: Teike), A)).Wert;
        await jonas.Werke.TeileAnlegenAsync(werk, "1. Trompete\nTuba\nPauke", null, A);
        var teile = (await jonas.Werke.AnsichtAsync(werk, A)).Zeile.Teile;
        async Task<Guid> Stueck(string name) => (await jonas.Inventar.SpeichernAsync(null, new(name, Inventarkategorie.Noten, 1, null, null, null, null, null, null, true, null, null, null), A)).Wert;
        var (satz, buecher) = (await Stueck("Notensatz"), await Stueck("Textbücher"));
        await jonas.Werke.MaterialZuordnenAsync(werk, teile[0].Id, satz, 2, Materialform.Normal, A);
        await jonas.Werke.MaterialZuordnenAsync(werk, teile[1].Id, satz, 1, Materialform.Normal, A);
        await jonas.Werke.MaterialZuordnenAsync(werk, null, buecher, 2, Materialform.Normal, A);

        (await jonas.Leihe.TeilAusgebenAsync(satz, teile[0].Id, anna, null, Heute, A)).Meldung.ShouldContain("Notensatz, 1. Trompete");
        (await GrundcodeAsync(() => jonas.Leihe.TeilAusgebenAsync(satz, teile[0].Id, anna, null, null, A))).ShouldBe("SCHON_GELIEHEN");
        await jonas.Leihe.TeilAusgebenAsync(satz, teile[0].Id, bernd, null, null, A);
        (await GrundcodeAsync(() => jonas.Leihe.TeilAusgebenAsync(satz, teile[0].Id, lena, null, null, A))).ShouldBe("NICHTS_MEHR_DA");
        await jonas.Leihe.TeilAusgebenAsync(satz, teile[1].Id, lena, null, null, A);
        (await GrundcodeAsync(() => jonas.Leihe.TeilAusgebenAsync(satz, teile[2].Id, lena, null, null, A))).ShouldBe("KEIN_MATERIAL");
        (await GrundcodeAsync(() => jonas.Leihe.AusgebenAsync(satz, null, gruppe, null, null, A))).ShouldBe("TEILE_VERLIEHEN");
        (await GrundcodeAsync(() => jonas.Inventar.AusmusternAsync(satz, "weg", A))).ShouldBe("VERLIEHEN");
        (await GrundcodeAsync(() => kerstin.Leihe.TeilAusgebenAsync(satz, teile[0].Id, lena, null, null, A))).ShouldBe("KEIN_GERAETEWART");

        // Textbücher hängen am ganzen Werk: alle Rollen teilen sich die Anzahl
        await jonas.Leihe.TeilAusgebenAsync(buecher, teile[0].Id, anna, null, null, A);
        await jonas.Leihe.TeilAusgebenAsync(buecher, teile[2].Id, lena, null, null, A);
        (await GrundcodeAsync(() => jonas.Leihe.TeilAusgebenAsync(buecher, teile[1].Id, bernd, null, null, A))).ShouldBe("NICHTS_MEHR_DA");

        var z = (await jonas.Inventar.StueckAsync(satz, A)).Zeile;
        (z.Stand, z.Ausleihe).ShouldBe(("teilweise verliehen", null));
        z.Teilausleihen.Select(a => a.Teil).ShouldBe(["1. Trompete", "1. Trompete", "Tuba"]);
        (await kerstin.Leihe.JeWerkAsync(werk, A)).ShouldAllBe(a => a.Wer == null);   // an wen, sehen andere nicht
        var laufend = await jonas.Leihe.JeWerkAsync(werk, A);
        laufend.Count.ShouldBe(5);
        (await jonas.Leihe.VertragAsync(laufend.First(a => a.Teil == "Tuba").Id, A)).Teil.ShouldBe("Tuba");
        await jonas.Leihe.ErinnernAsync(A);
        (await db.Q<Domain.Kommunikation.Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == anna && p.Betreff == "Bitte zurückgeben: Notensatz, 1. Trompete", A)).ShouldBeGreaterThan(0);

        foreach (var a in laufend.Where(a => a.StueckId == satz))
        {
            await jonas.Leihe.ZurueckAsync(a.Id, null, false, A);
        }

        await jonas.Leihe.AusgebenAsync(satz, null, gruppe, null, null, A);
        (await GrundcodeAsync(() => jonas.Leihe.TeilAusgebenAsync(satz, teile[0].Id, anna, null, null, A))).ShouldBe("NICHT_DA");
    }

    [Fact]
    public async Task Einstudierung_liefert_die_Posten_fuer_Probe_und_Auffuehrung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, mutter) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var werk = (await jonas.Werke.SpeichernAsync(null, Marsch(beitraege: Teike), A)).Wert;
        await jonas.Werke.TeileAnlegenAsync(werk, "1. Trompete\nTuba", null, A);
        var teile = (await jonas.Werke.AnsichtAsync(werk, A)).Zeile.Teile;
        await jonas.Besetzung.PostenAnlegenAsync(gruppe, "Trompete\nBass\nPauke", A);
        var b = await jonas.Besetzung.AnsichtAsync(gruppe, A);
        var (bass, pauke, trompete) = (b.Posten[0].Id, b.Posten[1].Id, b.Posten[2].Id);
        await jonas.Besetzung.BesetzenAsync(trompete, b.Mitglieder[0].PersonId, Besetzungsart.Erstbesetzung, A);
        await jonas.Besetzung.BesetzenAsync(trompete, b.Mitglieder[1].PersonId, Besetzungsart.Erstbesetzung, A);

        (await GrundcodeAsync(() => mutter.Einstudierung.EinteilenAsync(gruppe, werk, [], A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        (await GrundcodeAsync(() => jonas.Einstudierung.EinteilenAsync(gruppe, werk, [new(teile[0].Id, Guid.NewGuid())], A))).ShouldBe("EINTRAG_UNBEKANNT");
        await jonas.Einstudierung.EinteilenAsync(gruppe, werk, [new(teile[0].Id, trompete), new(teile[1].Id, pauke)], A);
        await jonas.Einstudierung.EinteilenAsync(gruppe, werk, [new(teile[0].Id, trompete), new(teile[1].Id, bass)], A);
        (await jonas.Einstudierung.EinteilungAsync(gruppe, werk, A)).ShouldBe([new(teile[0].Id, trompete), new(teile[1].Id, bass)], ignoreOrder: true);
        var eigene = teile.Select(x => x.Id).ToList();
        (await db.Q<Postenteil>().CountAsync(x => eigene.Contains(x.WerkteilId), A)).ShouldBe(3);   // Pauke ist beendet, nicht gelöscht
        (await jonas.Werke.AnsichtAsync(werk, A)).Zeile.Teile.Select(x => x.Gebraucht).ShouldBe([2, 0]);

        // Spielbar ist es, sobald der Bass jemanden hat, der nicht schon Trompete spielt
        (await jonas.Werke.AnsichtAsync(werk, A)).Zeile.SpielbarMit.ShouldNotContain("Fußball E-Jugend");
        await jonas.Besetzung.BesetzenAsync(bass, b.Mitglieder[1].PersonId, Besetzungsart.Zweitbesetzung, A);
        (await jonas.Werke.AnsichtAsync(werk, A)).Zeile.SpielbarMit.ShouldContain("Fußball E-Jugend");

        // Das ganze Werk als Abschnitt: Titel und Posten kommen aus dem Repertoire
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), Zeit);
        var abschnitt = new Probenabschnitt { EinheitId = gruppe, WerkId = werk, Position = 1 };
        var szene = new Probenabschnitt { EinheitId = gruppe, WerkId = werk, Titel = "Trio", Position = 2 };
        abschnitt.AngelegtVon(vorgang);
        szene.AngelegtVon(vorgang);
        db.AddRange(abschnitt, szene);
        await db.SaveChangesAsync(A);
        await jonas.Besetzung.AbschnittBesetzenAsync(szene.Id, [bass], A);
        (await GrundcodeAsync(() => jonas.Besetzung.AbschnittBesetzenAsync(abschnitt.Id, [bass], A))).ShouldBe("GANZES_WERK");
        var abschnitte = (await jonas.Besetzung.AnsichtAsync(gruppe, A)).Abschnitte;
        abschnitte.Select(x => (x.Titel, x.GanzesWerk)).ShouldBe([("Alte Kameraden", true), ("Trio", false)]);
        abschnitte[0].Posten.ShouldBe([trompete, bass], ignoreOrder: true);
        abschnitte[1].Posten.ShouldBe([bass]);

        // Aufführung
        var id = (await jonas.V.AnlegenAsync(new(await EinheitAsync(db, "SC26 Greven"), "Konzert", "Halle", Heute.AddDays(30), new(19, 0)), A)).Id;
        await jonas.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Konzert, "Konzert", null, null, null), A);
        await jonas.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Ehrungen, "Ehrungen", null, null, null), A);
        var programm = (await jonas.V.AnsichtAsync(id, A)).Programm;
        var punkt = programm.Single(p => p.Titel == "Konzert").Id;
        (await GrundcodeAsync(() => jonas.Folge.AnfuegenAsync(programm.Single(p => p.Titel == "Ehrungen").Id, new(werk), A))).ShouldBe("KEINE_AUFFUEHRUNG");
        (await GrundcodeAsync(() => mutter.Folge.AnfuegenAsync(punkt, new(werk), A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        (await GrundcodeAsync(() => jonas.Folge.AnfuegenAsync(punkt, new(null), A))).ShouldBe("TEXT_FEHLT");
        await jonas.Folge.AnfuegenAsync(punkt, new(werk, EinheitId: gruppe), A);
        await jonas.Folge.AnfuegenAsync(punkt, new(null, "Pause", 1200), A);
        await jonas.Folge.AnfuegenAsync(punkt, new(null, "Begrüßung"), A);
        var f = await mutter.Folge.AnsichtAsync(punkt, A);
        (f.Pflegen.Erlaubt, f.DauerSekunden, f.OhneDauer).ShouldBe((false, 1425, 1));
        await jonas.Folge.AendernAsync(f.Zeilen[2].Id, new(null, "Begrüßung", 300), 1, A);
        f = await jonas.Folge.AnsichtAsync(punkt, A);
        f.Zeilen.Select(z => z.Titel).ShouldBe(["Begrüßung", "Alte Kameraden", "Pause"]);
        (f.Zeilen[1].Urheber, f.Zeilen[1].Ensemble).ShouldBe(("Carl Teike", "Fußball E-Jugend"));
        (await Werkbesetzung.PostenJeProgrammpunktAsync(db, [punkt], A)).Select(p => (p.WerkId, p.WerkteilId, p.PostenId))
            .ShouldBe([(werk, teile[0].Id, trompete), (werk, teile[1].Id, bass)], ignoreOrder: true);

        // Bestätigtes und Zugaben: „zuletzt aufgeführt“ ja, Duplizieren nein
        await db.Q<Programmfolge>().Where(x => x.WerkId == werk).ExecuteUpdateAsync(s => s.SetProperty(x => x.BestaetigtDurchId, vorgang.Id), A);
        db.ChangeTracker.Clear();
        (await jonas.Werke.AnsichtAsync(werk, A)).Zeile.ZuletztAufgefuehrt.ShouldBe(Heute.AddDays(30));
        (await mutter.Folge.JeWerkAsync(werk, A)).Select(x => (x.Veranstaltung, x.Ensemble, x.Stand)).ShouldBe([("Konzert", "Fußball E-Jugend", "gespielt")]);
        (await GrundcodeAsync(() => jonas.Folge.StreichenAsync(f.Zeilen[1].Id, A))).ShouldBe("SCHON_BESTAETIGT");
        await jonas.Folge.StreichenAsync(f.Zeilen[2].Id, A);
        var kopie = (await jonas.D.DuplizierenAsync(id, "Konzert 2", Heute.AddDays(60), A)).Id;
        var neuerPunkt = (await jonas.V.AnsichtAsync(kopie, A)).Programm.Single(p => p.Titel == "Konzert").Id;
        (await jonas.Folge.AnsichtAsync(neuerPunkt, A)).Zeilen.Select(z => (z.Titel, z.Bestaetigt)).ShouldBe([("Begrüßung", false), ("Alte Kameraden", false)]);
    }

    [Fact]
    public async Task Eine_Notenliste_kommt_mit_Vorschau_hinein_und_laesst_sich_zuruecknehmen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var person = await db.Q<Zugang>().Where(z => z.Kennung == "jonas.brinkmann").Select(z => z.PersonId).SingleAsync(A);
        var liste = new NotenlistenDienst(db, new FesteAusfuehrung(person), Zeit, jonas.Werke);
        var vorhanden = (await jonas.Werke.SpeichernAsync(null, Marsch("Abendruhe", new Beitragsangabe(Beitragsart.Komposition, "Teike", "Carl")), A)).Wert;
        var anfang = (await jonas.Werke.KurzlisteAsync(A)).Count;
        var tabelle = await liste.LesenAsync("noten.csv", System.Text.Encoding.UTF8.GetBytes(
            "Nr;Titel;Komponist;Arr.;Verlag;Dauer;Grad\nA1;abendruhe;Carl Teike;;;3:45;3\nA2;Morgenlied im Tal;Volksweise;Muster, Hans / Eva von Berg (1950);Musterverlag;lang;2,5\nA3;Morgenlied im Tal;Volksweise;;;;\nA4;;Niemand;;;;\nA5;Abendruhe;Hans Muster;;musterverlag;4;9"), A);
        var felder = NotenlistenDienst.Vorschlagen(tabelle);
        felder.ShouldBe([Notenfeld.Lagerplatz, Notenfeld.Titel, Notenfeld.Komponist, Notenfeld.Bearbeiter, Notenfeld.Verlag, Notenfeld.Dauer, Notenfeld.Schwierigkeit]);

        var e = new Listeneinstellungen(felder, Werkart.Musik, true, new Dictionary<int, bool>());
        var p = await liste.PruefenAsync(tabelle, e, A);
        p.Zeilen.Select(z => z.Stand).ShouldBe([Listenstand.Vorhanden, Listenstand.Neu, Listenstand.Vorhanden, Listenstand.Fehler, Listenstand.Neu]);
        p.Zeilen[0].TrefferId.ShouldBe(vorhanden);
        p.Zeilen[1].Urheber.ShouldBe("Volksweise, Hans Muster, Eva von Berg");
        p.Zeilen[1].Hinweise.Single().ShouldContain("„lang“");
        p.Zeilen[4].Angaben.DauerSekunden.ShouldBe(240);
        (await jonas.Werke.KurzlisteAsync(A)).Count.ShouldBe(anfang);   // die Vorschau speichert nichts

        var vorher = await db.Q<Inventarstueck>().CountAsync(s => s.BeendetDurchId == null, A);
        await liste.UebernehmenAsync(tabelle, e with { Entschieden = new Dictionary<int, bool> { [p.Zeilen[2].Nummer] = true } }, A);
        var werke = await jonas.Werke.ListeAsync(A);
        werke.Count.ShouldBe(anfang + 3);
        werke.Count(w => w.Verlag == "Musterverlag").ShouldBe(2);
        (await db.Q<Urheber>().CountAsync(u => u.Nachname == "Muster" && u.Vorname == "Hans", A)).ShouldBe(1);
        (await db.Q<Inventarstueck>().CountAsync(s => s.BeendetDurchId == null, A)).ShouldBe(vorher + 3);
        (await liste.PruefenAsync(tabelle, e, A)).Freigabe.Erlaubt.ShouldBeFalse();   // dieselbe Datei noch einmal

        // Zurücknehmen geht nicht, solange etwas davon geprobt oder verliehen wird
        var lauf = (await liste.LetzteAsync(A)).Single();
        (lauf.Datei, lauf.Werke, lauf.Zurueckgenommen).ShouldBe(("noten.csv", 3, false));
        var werk = werke.First(w => w.Werk.AngelegtDurchId == lauf.Id).Werk.Id;
        var stueck = (await jonas.Werke.AnsichtAsync(werk, A)).Material.Single().StueckId;
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        await jonas.Leihe.AusgebenAsync(stueck, null, gruppe, null, null, A);
        (await GrundcodeAsync(() => liste.ZuruecknehmenAsync(lauf.Id, A))).ShouldBe("IN_GEBRAUCH");
        await jonas.Leihe.ZurueckAsync((await jonas.Leihe.JeWerkAsync(werk, A)).Single().Id, null, false, A);
        await liste.ZuruecknehmenAsync(lauf.Id, A);
        (await jonas.Werke.KurzlisteAsync(A)).Count.ShouldBe(anfang);
        (await db.Q<Inventarstueck>().CountAsync(s => s.BeendetDurchId == null, A)).ShouldBe(vorher);
        (await liste.LetzteAsync(A)).Single().Zurueckgenommen.ShouldBeTrue();
        (await GrundcodeAsync(() => liste.ZuruecknehmenAsync(lauf.Id, A))).ShouldBe("SCHON_ZURUECK");

        var anna = await db.Q<Zugang>().Where(z => z.Kennung == "anna.brinkmann").Select(z => z.PersonId).SingleAsync(A);
        (await GrundcodeAsync(() => new NotenlistenDienst(db, new FesteAusfuehrung(anna), Zeit, new(db, new FesteAusfuehrung(anna), Zeit)).LesenAsync("n.csv", [65], A))).ShouldBe("KEIN_NOTENWART");
    }

    [Fact]
    public async Task Theaterstueck_mit_Vorschlag_Probenplan_und_Programmheft()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, mutter) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        var gruppe = await EinheitAsync(db, "Inklusionsteam Fußball");
        var werk = (await jonas.Werke.SpeichernAsync(null, new(Werkart.Theater, "Der Schatz im Moor", null, 3600, null, null, null, null, null, null, null, null, [new(Beitragsart.Text, "Muster", "Mia")]), A)).Wert;
        await jonas.Werke.TeileAnlegenAsync(werk, "1. Akt:\nRäuberin\n2. Akt:\nMüller\nKind", null, A);
        await jonas.Besetzung.PostenAnlegenAsync(gruppe, "Räuberin\nKind", A);
        var b = await jonas.Besetzung.AnsichtAsync(gruppe, A);
        var (raeuberin, kind) = (b.Posten.Single(p => p.Name == "Räuberin").Id, b.Posten.Single(p => p.Name == "Kind").Id);
        await jonas.Besetzung.BesetzenAsync(raeuberin, b.Mitglieder.Single(m => m.Name == "Clara Ahlers").PersonId, Besetzungsart.Erstbesetzung, A);
        await jonas.Besetzung.BesetzenAsync(kind, b.Mitglieder.Single(m => m.Name == "Emir Yilmaz").PersonId, Besetzungsart.Erstbesetzung, A);

        // Vorschlag über gleiche Namen, bis die Leitung bestätigt
        (await GrundcodeAsync(() => mutter.Einstudierung.AnsichtAsync(gruppe, werk, A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        var x = await jonas.Einstudierung.AnsichtAsync(gruppe, werk, A);
        (x.Vorschlag, x.Einteilung.Count, x.Posten.Single(p => p.Id == raeuberin).Personen.Single()).ShouldBe((true, 2, "Clara Ahlers"));
        (await jonas.Einstudierung.GruppenAsync(werk, A)).Single(g => g.Id == gruppe).Einstudiert.ShouldBeFalse();
        await jonas.Einstudierung.EinteilenAsync(gruppe, werk, x.Einteilung.ToList(), A);
        (await jonas.Einstudierung.AnsichtAsync(gruppe, werk, A)).Vorschlag.ShouldBeFalse();
        (await jonas.Einstudierung.GruppenAsync(werk, A)).Single(g => g.Id == gruppe).Einstudiert.ShouldBeTrue();

        // Abschnitte: Der Akt bringt seine Rollen mit, zweimal eintragen ändert nichts
        (await GrundcodeAsync(() => jonas.Einstudierung.ProbenplanAsync(gruppe, werk, false, " ", A))).ShouldBe("ABSCHNITTE");
        await jonas.Einstudierung.ProbenplanAsync(gruppe, werk, true, "1. Akt\nVerbeugung", A);
        await jonas.Einstudierung.ProbenplanAsync(gruppe, werk, true, "1. akt", A);
        (await jonas.Einstudierung.AnsichtAsync(gruppe, werk, A)).Abschnitte.ShouldBe([null, "1. Akt", "Verbeugung"]);
        var abschnitte = (await jonas.Besetzung.AnsichtAsync(gruppe, A)).Abschnitte;
        abschnitte.Single(s => s.Titel == "1. Akt").Posten.ShouldBe([raeuberin]);
        abschnitte.Single(s => s.Titel == "Verbeugung").Posten.ShouldBeEmpty();

        // Programmheft: nur Ausgewählte, Minderjährige nie
        var id = (await jonas.V.AnlegenAsync(new(await EinheitAsync(db, "SC26 Greven"), "Theaterabend", "Halle", Heute.AddDays(40), new(19, 0)), A)).Id;
        await jonas.V.ProgrammpunktAnlegenAsync(id, new(Programmart.Vorstellung, "Premiere", null, null, null), A);
        var punkt = (await jonas.V.AnsichtAsync(id, A)).Programm.Single().Id;
        (await jonas.Folge.KommendeAsync(A)).ShouldContain(k => k.ProgrammpunktId == punkt);
        (await mutter.Folge.KommendeAsync(A)).ShouldBeEmpty();
        var merker = new Merker();
        ProgrammheftDienst Heft(Dienste d) => new(db, Zeit, d.Folge, d.V, merker);
        (await GrundcodeAsync(() => Heft(jonas).HeftAsync(punkt, [], abbruch: A))).ShouldBe("PROGRAMM_LEER");
        await jonas.Folge.AnfuegenAsync(punkt, new(werk), A);
        (await GrundcodeAsync(() => Heft(mutter).MitwirkendeAsync(punkt, A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        var wahl = await Heft(jonas).MitwirkendeAsync(punkt, A);
        wahl.Mitwirkende.Select(m => (m.Bereich, m.Aufgabe, m.Name)).ShouldBe([("Der Schatz im Moor", "Räuberin", "Clara Ahlers")]);
        wahl.Minderjaehrige.ShouldBe(1);
        await Heft(jonas).HeftAsync(punkt, [], abbruch: A);
        merker.Heft!.Gruppen.ShouldBeEmpty();
        // Nur in diesem Stück übernimmt Karl die Räuberin
        var ganzes = await db.Q<Probenabschnitt>().Where(s => s.WerkId == werk && s.Titel == null).Select(s => s.Id).SingleAsync(A);
        await jonas.Besetzung.BesetzenAsync(raeuberin, b.Mitglieder.Single(m => m.Name == "Karl Westhues").PersonId, Besetzungsart.Erstbesetzung, A, ganzes);
        (await jonas.Einstudierung.AnsichtAsync(gruppe, werk, A)).Posten.Single(p => p.Id == raeuberin).Personen.ShouldBe(["Clara Ahlers", "Karl Westhues"]);
        (await Heft(jonas).MitwirkendeAsync(punkt, A)).Mitwirkende.Select(m => m.Name).ShouldBe(["Clara Ahlers", "Karl Westhues"]);
        var emir = b.Mitglieder.Single(m => m.Name == "Emir Yilmaz").PersonId;
        await Heft(jonas).HeftAsync(punkt, [wahl.Mitwirkende[0].Schluessel, $"{x.Teile[2].Id:N}.{emir:N}"], abbruch: A);
        merker.Heft.Gruppen.Single().Mitwirkende.ShouldBe([("Räuberin", "Clara Ahlers")]);
        (merker.Heft.Folge.Single().Wer, merker.Heft.Dauer).ShouldBe(("Mia Muster", "Dauer etwa 60 Minuten"));
        var pdf = new Infrastructure.Dokumente.PdfErzeuger();
        pdf.Programmheft(merker.Heft).Take(4).ShouldBe("%PDF"u8.ToArray());
        var lang = merker.Heft with { Folge = [.. Enumerable.Range(1, 90).Select(i => new Heftzeile($"Stück {i}", "Mia Muster", null))] };
        new Infrastructure.Dokumente.Pdftext().Lesen(pdf.Programmheft(lang))!.ShouldContain("Stück 90");
        pdf.ZumFalten(pdf.Programmheft(lang)).Take(4).ShouldBe("%PDF"u8.ToArray());
        Infrastructure.Dokumente.PdfErzeuger.Faltfolge(5).ShouldBe([(8, 1), (2, 7), (6, 3), (4, 5)]);
    }

    [Fact]
    public async Task Gespieltes_bestaetigen_und_der_GEMA_melden()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (jonas, mutter) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        var ich = await db.Q<Zugang>().Where(z => z.Kennung == "jonas.brinkmann").Select(z => z.PersonId).SingleAsync(A);
        var wer = new FesteAusfuehrung(ich);
        MusikfolgeDienst Folge(Dienste d, Guid person) => new(db, new FesteAusfuehrung(person), Zeit, d.Folge, d.V);
        var musik = Folge(jonas, ich);
        var aufgaben = new AufgabenDienst(db, wer, Zeit, jonas.V, new Postausgang(db, wer, Zeit));
        var a = (await jonas.Werke.SpeichernAsync(null, Marsch("Probenmarsch", Teike), A)).Wert;
        var b = (await jonas.Werke.SpeichernAsync(null, Marsch("Lückenlied") with { DauerSekunden = null }, A)).Wert;
        var c = (await jonas.Werke.SpeichernAsync(null, Marsch("Zugabenpolka", Teike), A)).Wert;

        async Task<(Guid V, Guid P)> KonzertAsync(string name, int tage)
        {
            var v = (await jonas.V.AnlegenAsync(new(await EinheitAsync(db, "SC26 Greven"), name, "Halle", Heute.AddDays(Math.Max(tage, 0)), new(19, 0)), A)).Id;
            await db.Q<Veranstaltung>().Where(x => x.Id == v).ExecuteUpdateAsync(s => s.SetProperty(x => x.ErsterTag, Heute.AddDays(tage)), A);   // Anlegen geht nur ab heute
            db.ChangeTracker.Clear();
            await jonas.V.ProgrammpunktAnlegenAsync(v, new(Programmart.Konzert, name, null, null, null), A);
            return (v, (await jonas.V.AnsichtAsync(v, A)).Programm.Single().Id);
        }

        var (morgen, punktMorgen) = await KonzertAsync("Morgenkonzert", 1);
        await jonas.Folge.AnfuegenAsync(punktMorgen, new(a), A);
        (await GrundcodeAsync(() => jonas.Folge.BestaetigenAsync(punktMorgen, [], [a], null, A))).ShouldBe("NOCH_NICHT_AUFGEFUEHRT");

        var (id, punkt) = await KonzertAsync("Abendkonzert", -3);
        foreach (var angaben in new Folgenangaben[] { new(null, "Begrüßung", 300), new(a), new(b) })
        {
            await jonas.Folge.AnfuegenAsync(punkt, angaben, A);
        }

        var zeilen = (await jonas.Folge.AnsichtAsync(punkt, A)).Zeilen;
        async Task<List<string>> HinweiseAsync() => (await MusikfolgeDienst.ZuTunAsync(db, ich, Heute, A)).Select(z => z.Text).Where(x => x.Contains("Abendkonzert", StringComparison.Ordinal)).ToList();
        (await HinweiseAsync()).ShouldContain(x => x.StartsWith("Was wurde aufgeführt?", StringComparison.Ordinal));
        (await GrundcodeAsync(() => musik.DateiAsync(punkt, Musikfolgenformat.Excel, A))).ShouldBe("NICHT_BESTAETIGT");
        (await GrundcodeAsync(() => mutter.Folge.BestaetigenAsync(punkt, [zeilen[0].Id], [], null, A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");
        (await GrundcodeAsync(() => jonas.Folge.BestaetigenAsync(punkt, [], [], null, A))).ShouldBe("NICHTS_AUFGEFUEHRT");

        // Einmal vertan: zurücknehmen bringt Gestrichenes wieder
        await jonas.Folge.BestaetigenAsync(punkt, [zeilen[0].Id], [], null, A);
        (await GrundcodeAsync(() => jonas.Folge.AnfuegenAsync(punkt, new(c), A))).ShouldBe("SCHON_BESTAETIGT");
        await jonas.Folge.BestaetigungAufhebenAsync(punkt, A);
        (await jonas.Folge.AnsichtAsync(punkt, A)).Zeilen.Select(z => (z.Titel, z.Bestaetigt)).ShouldBe([("Begrüßung", false), ("Probenmarsch", false), ("Lückenlied", false)]);
        (await GrundcodeAsync(() => jonas.Folge.BestaetigungAufhebenAsync(punkt, A))).ShouldBe("NICHT_BESTAETIGT");

        await jonas.Folge.BestaetigenAsync(punkt, [zeilen[0].Id, zeilen[2].Id], [c], 24, A);
        (await jonas.Folge.AnsichtAsync(punkt, A)).Zeilen.Select(z => (z.Titel, z.Zugabe, z.Bestaetigt)).ShouldBe([("Begrüßung", false, true), ("Lückenlied", false, true), ("Zugabenpolka", true, true)]);
        (await jonas.Werke.AnsichtAsync(a, A)).Zeile.ZuletztAufgefuehrt.ShouldBeNull();
        (await jonas.Werke.AnsichtAsync(c, A)).Zeile.ZuletztAufgefuehrt.ShouldBe(Heute.AddDays(-3));

        // Prüfliste, Fristen und Datei
        var x = await musik.AnsichtAsync(punkt, A);
        x.Titel.Select(m => (m.Titel, string.Join(", ", m.Fehlt.Select(l => l.Was)), m.Angaben.Mitwirkende)).ShouldBe([("Lückenlied", "Komposition, Dauer", 24), ("Zugabenpolka", "", 24)]);
        x.Meldungen.Select(m => (m.Art, m.Stand, m.Ueberfaellig)).ShouldBe([(Meldeart.Veranstaltung, Meldestand.Offen, true), (Meldeart.Musikfolge, Meldestand.Offen, false)]);
        (await GrundcodeAsync(() => musik.ErgaenzenAsync(zeilen[2].Id, new(0), false, A))).ShouldBe("ANZAHL_UNGUELTIG");
        var csv = System.Text.Encoding.UTF8.GetString((await musik.DateiAsync(punkt, Musikfolgenformat.Csv, A)).Inhalt).TrimStart('\uFEFF').Split("\r\n");
        csv[0].ShouldStartWith("Nr.;Titel;Komposition;");
        (csv.Length, csv[2].StartsWith("2;Zugabenpolka;Carl Teike;", StringComparison.Ordinal), csv[2].EndsWith(";24;;;live;", StringComparison.Ordinal)).ShouldBe((4, true, true));
        (await musik.DateiAsync(punkt, Musikfolgenformat.Excel, A)).Inhalt.Take(2).ShouldBe("PK"u8.ToArray());
        var kerstin = await db.Q<Zugang>().Where(z => z.Kennung == "kerstin.overbeck").Select(z => z.PersonId).SingleAsync(A);
        (await GrundcodeAsync(() => Folge(mutter, kerstin).DateiAsync(punkt, Musikfolgenformat.Excel, A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");

        // Angaben je Stück: Ein Teil des Werks braucht seine eigene Dauer, ein Tonträger die Angabe zur Veröffentlichung
        var zugabe = x.Titel[1].ZeileId;
        await musik.ErgaenzenAsync(zugabe, new(25, " 2. Satz ", Ausschnitt.Fragment, null, true), false, A);
        var stuecke = (await musik.AnsichtAsync(punkt, A)).Titel;
        stuecke.Select(m => m.Angaben.Mitwirkende).ShouldBe([24, 25]);
        stuecke[1].Fehlt.Select(l => (l.Was, l.AmWerk)).ShouldBe([("gespielte Dauer", false), ("Tonträger veröffentlicht?", false)]);
        await musik.ErgaenzenAsync(zugabe, new(26, "2. Satz", Ausschnitt.Fragment, 61, true, false), true, A);
        stuecke = (await musik.AnsichtAsync(punkt, A)).Titel;
        (stuecke[0].Angaben.Mitwirkende, stuecke[1].DauerSekunden, stuecke[1].Fehlt.Count).ShouldBe((26, 61, 0));
        (await GrundcodeAsync(() => musik.ErgaenzenAsync(zugabe, new(26, DauerSekunden: -1), false, A))).ShouldBe("DAUER");
        (await GrundcodeAsync(() => Folge(mutter, kerstin).ErgaenzenAsync(zugabe, new(1), false, A))).ShouldBe("KEINE_VERANSTALTUNGSLEITUNG");

        // Vorlage der GEMA: erst hinterlegen, dann füllen
        var ablage = new MeldefristDienst(db, wer, Zeit);
        (await GrundcodeAsync(() => musik.DateiAsync(punkt, Musikfolgenformat.Gema, A))).ShouldBe("VORLAGE_FEHLT");
        (await GrundcodeAsync(() => new MeldefristDienst(db, new FesteAusfuehrung(kerstin), Zeit).VorlageHinterlegenAsync(GemavorlageTests.Vorlage(), A))).ShouldNotBeEmpty();
        (await GrundcodeAsync(() => ablage.VorlageHinterlegenAsync("Titel;Dauer"u8.ToArray(), A))).ShouldBe("VORLAGE_UNPASSEND");
        await ablage.VorlageHinterlegenAsync(GemavorlageTests.Vorlage(), A);
        await ablage.VorlageHinterlegenAsync(GemavorlageTests.Vorlage(version: "Version: 1.2"), A);
        (await ablage.VorlageAsync(A)).ShouldBe(new Vorlagenstand("1.2", Heute));
        var gema = await musik.DateiAsync(punkt, Musikfolgenformat.Gema, A);
        gema.Name.ShouldBe($"gema-musikfolge-{Heute.AddDays(-3):yyyy-MM-dd}-unvollstaendig.xlsx");   // beim Lückenlied fehlt die Komposition
        using (var mappe = new ClosedXML.Excel.XLWorkbook(new MemoryStream(gema.Inhalt)))
        {
            var blatt = mappe.Worksheet(Gemavorlage.Blatt);
            new[] { "B21", "D21", "F21", "B22", "C22", "D22", "E22", "F22", "G22", "K22", "L22", "N22", "B23" }.Select(z => blatt.Cell(z).GetString())
                .ShouldBe(["Lückenlied", "26", "", "Zugabenpolka", "2. Satz", "26", "01:01", "Teike", "Carl", "Tonträger", "Nein", "F", ""]);
        }

        // Aufgaben folgen der Meldefrist, der Vermerk hakt sie ab; die Aufgabe ersetzt den Hinweis
        (await HinweiseAsync()).Count.ShouldBe(1);
        await aufgaben.AnlegenAsync(new(id, null, Veranstaltungsebene.Organisation, "Anmelden", null, null, null, null, Meldeart.Veranstaltung), A);
        (await GrundcodeAsync(() => aufgaben.AnlegenAsync(new(id, null, Veranstaltungsebene.Organisation, "Anmelden", 3, null, null, null, Meldeart.Veranstaltung), A))).ShouldBe("FRIST_UNGUELTIG");
        (await HinweiseAsync()).ShouldBeEmpty();
        async Task<Aufgabe> AufgabeAsync() => await db.Q<Aufgabe>().AsNoTracking().SingleAsync(z => z.VeranstaltungId == id, A);
        Aufgabenregeln.Frist(await AufgabeAsync(), Heute.AddDays(-3), await MeldefristDienst.PlanAsync(db, Heute, A)).ShouldBe(Heute.AddDays(-24));
        (await GrundcodeAsync(() => musik.VermerkenAsync(punkt, Meldeart.Musikfolge, Meldestand.Erledigt, Heute.AddDays(-4), null, A))).ShouldBe("TAG_UNGUELTIG");
        (await GrundcodeAsync(() => musik.VermerkenAsync(punkt, Meldeart.Auffuehrungsrecht, Meldestand.Erledigt, Heute, null, A))).ShouldBe("VERMERK_UNGUELTIG");
        await musik.VermerkenAsync(punkt, Meldeart.Veranstaltung, Meldestand.Erledigt, Heute.AddDays(-9), " V-17 ", A);
        (await AufgabeAsync()).Erledigt.ShouldBeTrue();
        var gemeldet = (await musik.AnsichtAsync(punkt, A)).Meldungen[0];
        (gemeldet.Stand, gemeldet.Am, gemeldet.Kennung).ShouldBe((Meldestand.Erledigt, Heute.AddDays(-9), "V-17"));
        await musik.VermerkenAsync(punkt, Meldeart.Veranstaltung, Meldestand.Offen, null, null, A);
        (await musik.AnsichtAsync(punkt, A)).Meldungen[0].Stand.ShouldBe(Meldestand.Offen);

        // Eigene Frist gilt erst ab dem Tag
        var fristen = new MeldefristDienst(db, wer, Zeit);
        (await GrundcodeAsync(() => new MeldefristDienst(db, new FesteAusfuehrung(kerstin), Zeit).AendernAsync(Meldeart.Veranstaltung, -7, false, Heute, A))).ShouldNotBeEmpty();
        await fristen.AendernAsync(Meldeart.Veranstaltung, -7, false, Heute, A);
        (await fristen.ListeAsync(A)).Single(z => z.Art == Meldeart.Veranstaltung).Gilt.ShouldBe(new Fristregel(-7, false, true));
        var plan = await MeldefristDienst.PlanAsync(db, Heute, A);
        (plan.Tag(Meldeart.Veranstaltung, Heute.AddDays(-3)), plan.Tag(Meldeart.Veranstaltung, Heute.AddDays(1))).ShouldBe((Heute.AddDays(-24), Heute.AddDays(-6)));
        morgen.ShouldNotBe(id);
    }

    [Fact]
    public async Task Auffuehrungsrecht_warnt_und_rechnet_mit_dem_Verlag_ab()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        async Task<AuffuehrungsrechtDienst> RechteAsync(string kennung)
        {
            var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
            var turniere = t.Turniere(db, person);
            var wer = new FesteAusfuehrung(person);
            return new(db, wer, Zeit, turniere, new(db, wer, Zeit, turniere, new Postausgang(db, wer, Zeit)), new(db, wer, Zeit));
        }

        var (rechte, lena, mutter) = (await RechteAsync("jonas.brinkmann"), await RechteAsync("lena.kemper"), await RechteAsync("kerstin.overbeck"));
        var stueck = (await jonas.Werke.SpeichernAsync(null, new(Werkart.Theater, "Der Hut im Brunnen", null, 3600, null, "Bühnenverlag Muster", null, null, null, null, null, null, [new(Beitragsart.Text, "Muster", "Mia")]), A)).Wert;
        (await mutter.AnsichtAsync(stueck, A)).ShouldBeNull();
        var ohne = (await rechte.AnsichtAsync(stueck, A))!;
        (ohne.Benoetigt, ohne.Abrechnen, ohne.Warnungen.Single()).ShouldBe((true, true, "Es gibt noch kein Aufführungsrecht."));
        (await lena.AnsichtAsync(stueck, A))!.Abrechnen.ShouldBeFalse();

        // Vertrag aus der Ablage: verknüpfen kann nur, wer ihn lesen darf, und die Ablage entscheidet, wer ihn öffnet
        var jonasAblage = new Application.Ablage.AblageDienst(db, new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == "jonas.brinkmann").Select(z => z.PersonId).SingleAsync(A)), Zeit);
        var verein = await EinheitAsync(db, "SC26 Greven");
        await jonasAblage.OrdnerAnlegenAsync(verein, "Verträge Rechtetest", true, A);
        var vertraege = (await jonasAblage.AblageAsync(verein, A)).Unterordner.Single(o => o.Name == "Verträge Rechtetest").Id;
        await jonasAblage.HochladenAsync(vertraege, [new("Hut.pdf", "%PDF-1.7 x"u8.ToArray())], A);
        var hutvertrag = (await jonasAblage.AblageAsync(vertraege, A)).Dateien.Single().Id;
        (await GrundcodeAsync(() => lena.SpeichernAsync(null, stueck, new("Bühnenverlag Muster", null, null, null, null, null, null, hutvertrag), A))).ShouldBe("DATEI_UNBEKANNT");
        await rechte.SpeichernAsync(null, stueck, new("Bühnenverlag Muster", null, null, null, null, null, null, hutvertrag), A);
        var mitVertrag = (await rechte.AnsichtAsync(stueck, A))!.Rechte.Single();
        mitVertrag.Vertrag!.Name.ShouldBe("Hut.pdf");
        var fuerLena = (await lena.AnsichtAsync(stueck, A))!.Rechte.Single();
        (fuerLena.Vertrag, fuerLena.Recht.DateiId).ShouldBe((null, hutvertrag));
        await lena.SpeichernAsync(mitVertrag.Recht.Id, stueck, new("Bühnenverlag Muster", null, null, 5, null, null, null, hutvertrag), A);   // ändert anderes, der Vertrag bleibt
        await jonasAblage.InPapierkorbAsync(hutvertrag, A);
        (await rechte.AnsichtAsync(stueck, A))!.Rechte.Single().Vertrag.ShouldBeNull();
        await new Application.Ablage.AblageDienst(db, new FesteAusfuehrung(null), new FesteZeit(Zeit.GetUtcNow().AddDays(40))).PapierkorbLeerenAsync(A);
        db.ChangeTracker.Clear();
        (await rechte.AnsichtAsync(stueck, A))!.Rechte.Single().Recht.DateiId.ShouldBeNull();
        await rechte.EntfernenAsync(mitVertrag.Recht.Id, A);

        // Das Stück läuft bei einer Veranstaltung mit verkauften Karten und noch einmal später
        var verkauf = await db.Q<Domain.Karten.Kartenverkauf>().AsNoTracking().FirstAsync(k => k.BeendetDurchId == null && db.Q<Domain.Karten.Karte>().Any(x => x.KartenverkaufId == k.Id && x.AusgestelltDurchId != null && x.BeendetDurchId == null), A);
        await db.Q<Veranstaltung>().Where(v => v.Id == verkauf.VeranstaltungId).ExecuteUpdateAsync(s => s.SetProperty(v => v.ErsterTag, Heute), A);
        await db.Q<Programmpunkt>().Where(p => p.VeranstaltungId == verkauf.VeranstaltungId && p.Art == Programmart.Konzert).ExecuteUpdateAsync(s => s.SetProperty(p => p.Art, Programmart.Geselliges), A);
        db.ChangeTracker.Clear();
        await jonas.V.ProgrammpunktAnlegenAsync(verkauf.VeranstaltungId, new(Programmart.Vorstellung, "Hut, Premiere", null, null, null), A);
        var spaeter = (await jonas.V.AnlegenAsync(new(await EinheitAsync(db, "SC26 Greven"), "Hut, zweiter Abend", "Halle", Heute.AddDays(20), new(19, 0)), A)).Id;
        await jonas.V.ProgrammpunktAnlegenAsync(spaeter, new(Programmart.Vorstellung, "Hut, zweiter Abend", null, null, null), A);
        foreach (var v in new[] { verkauf.VeranstaltungId, spaeter })
        {
            await jonas.Folge.AnfuegenAsync((await jonas.V.AnsichtAsync(v, A)).Programm.Single(p => p.Titel.StartsWith("Hut", StringComparison.Ordinal)).Id, new(stueck), A);
        }

        (await rechte.FuerVeranstaltungAsync(spaeter, A)).Single().Text.ShouldContain("noch kein Aufführungsrecht");
        (await mutter.FuerVeranstaltungAsync(spaeter, A)).ShouldBeEmpty();

        // Anfragen, erteilt: Der Vertrag deckt nur einen Abend
        Rechteangaben vertrag = new("Bühnenverlag Muster", Heute.AddDays(-5), Heute.AddDays(60), 1, 10m, 8000, " V 1 ");
        (await GrundcodeAsync(() => mutter.SpeichernAsync(null, stueck, vertrag, A))).ShouldBe("KEINE_VERTRAEGE");
        (await GrundcodeAsync(() => rechte.SpeichernAsync(null, stueck, vertrag with { Bis = Heute.AddDays(-6) }, A))).ShouldBe("ANGABEN_UNGUELTIG");
        await lena.SpeichernAsync(null, stueck, vertrag, A);
        var r = (await rechte.AnsichtAsync(stueck, A))!.Rechte.Single();
        (r.Recht.OrganisationId is null, r.Verlag, r.Stand, r.Recht.Vertragsnummer).ShouldBe((false, "Bühnenverlag Muster", Rechtestand.Benoetigt, "V 1"));
        (await GrundcodeAsync(() => rechte.SchrittAsync(r.Recht.Id, Rechtestand.Abgerechnet, Heute, null, A))).ShouldBe("SCHRITT_UNGUELTIG");
        (await GrundcodeAsync(() => rechte.SchrittAsync(r.Recht.Id, Rechtestand.Angefragt, Heute.AddDays(1), null, A))).ShouldBe("TAG_UNGUELTIG");
        await rechte.SchrittAsync(r.Recht.Id, Rechtestand.Angefragt, Heute.AddDays(-3), "per Formular", A);
        (await rechte.AnsichtAsync(stueck, A))!.Warnungen.Single().ShouldContain("angefragt");
        await rechte.SchrittAsync(r.Recht.Id, Rechtestand.Erteilt, Heute, null, A);
        var x = (await rechte.AnsichtAsync(stueck, A))!;
        (x.Rechte.Single().Gedeckt, x.Rechte.Single().Seit).ShouldBe((1, Heute));
        x.Warnungen.Single().ShouldContain("Zahl der Vorstellungen");
        (await rechte.FuerVeranstaltungAsync(verkauf.VeranstaltungId, A)).ShouldBeEmpty();
        (await rechte.FuerVeranstaltungAsync(spaeter, A)).Count.ShouldBe(1);

        // Abrechnung aus dem Kartenverkauf
        var karten = db.Q<Domain.Karten.Karte>().Where(k => k.KartenverkaufId == verkauf.Id && k.BeendetDurchId == null && k.AusgestelltDurchId != null);
        var brutto = await karten.Join(db.Q<Domain.Karten.Kartenpreis>(), k => k.KartenpreisId, p => p.Id, (_, p) => (long)p.BetragCent).SumAsync(A);
        var ab = await rechte.AbrechnungAsync(r.Recht.Id, A);
        var zeile = ab.Vorstellungen.Single();
        (zeile.Zugeordnet, zeile.Karten, zeile.BruttoCent, ab.AbgabeCent).ShouldBe((true, await karten.CountAsync(A), brutto, Rechteregeln.Abgabe(10m, 8000, brutto)));
        brutto.ShouldBeGreaterThan(0);
        (await GrundcodeAsync(() => lena.AbrechnungAsync(r.Recht.Id, A))).ShouldBe("KEINE_KASSE");

        // Probenplan: Frist sechs Wochen vor der ersten Probe, „Heute“ erinnert die Leitung der Gruppe
        await rechte.EntfernenAsync(r.Recht.Id, A);
        var gruppe = await EinheitAsync(db, "Fußball E-Jugend");
        var leitung = await db.Q<Zugang>().Where(z => z.Kennung == "jonas.brinkmann").Select(z => z.PersonId).SingleAsync(A);
        var vorgang = Vorgang.Neu("Test", Zeit.GetUtcNow(), Kanal.Automatik);
        var abschnitt = new Probenabschnitt { EinheitId = gruppe, WerkId = stueck };
        var termin = new Gruppentermin { EinheitId = gruppe, Datum = Heute.AddDays(30), Beginn = new(18, 0), Ende = new(19, 0) };
        var geprobt = new Terminabschnitt { GruppenterminId = termin.Id, ProbenabschnittId = abschnitt.Id };
        foreach (var satz in new Arbeitsdatensatz[] { abschnitt, termin, geprobt })
        {
            satz.AngelegtVon(vorgang);
        }

        db.AddRange(abschnitt, termin, geprobt);
        await db.SaveChangesAsync(A);
        (await rechte.FuerGruppeAsync(gruppe, A)).Single(w => w.WerkId == stueck).Text.ShouldContain($"{Heute.AddDays(-12):dd.MM.yyyy}");
        (await mutter.FuerGruppeAsync(gruppe, A)).ShouldBeEmpty();
        (await AuffuehrungsrechtDienst.ZuTunAsync(db, leitung, Heute, A)).Single().Text.ShouldContain("Der Hut im Brunnen, überfällig");
        (await AuffuehrungsrechtDienst.ZuTunAsync(db, await db.Q<Zugang>().Where(z => z.Kennung == "kerstin.overbeck").Select(z => z.PersonId).SingleAsync(A), Heute, A)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Katalog_schlaegt_Angaben_vor_und_speichert_nichts()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var katalog = new KatalogDienst(db, jonas.Werke, [new Adapters.Mocks.MockWerkkatalog()]);
        var vorher = await db.Q<Werk>().CountAsync(A);
        var treffer = await katalog.SuchenAsync(Werkart.Musik, "auentaler heimatmarsch", "Muster", A);
        var v = treffer.Single();
        (v.WerkId, v.Angaben.Titel, v.Angaben.Verlagsnummer, v.Angaben.Erscheinungsjahr, v.Angaben.Katalogkennung).ShouldBe((null, "Auentaler Heimatmarsch", "MV 1204", 2018, "BEISPIEL-1"));
        v.Angaben.Beitraege.ShouldBe([new(Beitragsart.Komposition, "Beispiel", "Nele"), new(Beitragsart.Bearbeitung, "Muster", "Ole")]);
        (await db.Q<Werk>().CountAsync(A)).ShouldBe(vorher);

        var id = (await jonas.Werke.SpeichernAsync(null, v.Angaben, A)).Wert;
        (await katalog.SuchenAsync(Werkart.Musik, "Heimatmarsch", null, A)).Select(x => x.WerkId).ShouldBe([id, null]);
        (await katalog.SuchenAsync(Werkart.Theater, "Kuchen", null, A)).Single().Angaben.Beitraege.Single().Art.ShouldBe(Beitragsart.Text);

        (await GrundcodeAsync(() => katalog.SuchenAsync(Werkart.Musik, " a?", null, A))).ShouldBe("TITEL_FEHLT");
        (await GrundcodeAsync(() => katalog.SuchenAsync(Werkart.Musik, Adapters.Mocks.MockWerkkatalog.Gestoert, null, A))).ShouldBe("KATALOG_GESTOERT");
        (await GrundcodeAsync(() => new KatalogDienst(db, jonas.Werke, []).SuchenAsync(Werkart.Musik, "Marsch", null, A))).ShouldBe("KEIN_KATALOG");
        var anna = await AlsAsync(db, "anna.brinkmann");
        await Should.ThrowAsync<FachlicherFehler>(() => new KatalogDienst(db, anna.Werke, [new Adapters.Mocks.MockWerkkatalog()]).SuchenAsync(Werkart.Musik, "Marsch", null, A));
    }

    private sealed class Merker : IPdfErzeuger
    {
        public byte[] Zusammenfuegen(string titel, IReadOnlyList<byte[]> dateien) => throw new NotSupportedException();

        public byte[] ZumFalten(byte[] seiten) => throw new NotSupportedException();

        public byte[] MitUnterschriften(byte[] pdf, string titel, IReadOnlyList<Unterschriftszeile> unterschriften) => throw new NotSupportedException();

        public Programmheft? Heft { get; private set; }

        public byte[] Erzeugen(IReadOnlyList<Schriftstueck> briefe) => throw new NotSupportedException();

        public byte[] Urkunde(Urkunde urkunde) => throw new NotSupportedException();

        public byte[] Karten(IReadOnlyList<Eintrittskarte> karten) => throw new NotSupportedException();

        public byte[] Programmheft(Programmheft heft)
        {
            Heft = heft;
            return [1];
        }
    }
}
