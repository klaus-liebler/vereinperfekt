using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Tatsächlicher Ablauf der Spiele (FA-816) und Vereinszeichen (FA-815).</summary>
public class SpielablaufDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAAAAAA6fptVAAAACklEQVR4nGNgAAAAAgABSK+kcQAAAABJRU5ErkJggg==");

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private sealed class Stelluhr : TimeProvider
    {
        public DateTimeOffset Jetzt { get; set; } = new(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(8, 5)), TimeSpan.Zero);   // 10:05 Uhr Ortszeit

        public override DateTimeOffset GetUtcNow() => Jetzt;
    }

    private sealed record Aufbau(Stelluhr Uhr, Guid Cup, string Code, TurnierDienst Leitung, TurnierDienst Feld)
    {
        public async Task<IReadOnlyList<SpielAnsicht>> AufFeld1Async() => (await Feld.AnsichtAsync(Cup, A)).Spiele.Where(s => s.Feld == 1).OrderBy(s => s.Beginn).ToList();
    }

    private async Task<Aufbau> AufbauenAsync(PostgresDatenbank db, string name)
    {
        var uhr = new Stelluhr();
        TurnierDienst Dienst(Guid? person) => new(db, new FesteAusfuehrung(person), uhr, new(), Testdatenbank.Feldschutz);
        var leitung = Dienst(Demodaten.Vorfuehrperson);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        var (cup, _) = await leitung.AnlegenAsync(new TurnierEntwurf(name, einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0), "Halle", Regelwerk.Fussball, Gruppen: 1), A);
        foreach (var n in new[] { "A", "B", "C", "D" })
        {
            await leitung.MannschaftMeldenAsync(cup, n, n, abbruch: A);
        }

        await leitung.AuslosenAsync(cup, 1, A);
        return new(uhr, cup, await t.FeldcodeAsync(db, cup, 1, Demodaten.Vorfuehrperson, A), leitung, Dienst(null));
    }

    private static async Task CodeAsync(string code, Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode.ShouldBe(code);

    [Fact]
    public async Task Spiel_wird_angepfiffen_unterbrochen_und_mit_dem_Endstand_beendet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Ablauf");
        var s = (await x.AufFeld1Async())[0];
        s.Laeuft.ShouldBeFalse();
        await CodeAsync("NICHT_ANGEPFIFFEN", () => x.Feld.ZwischenstandPerFeldAsync(x.Code, s.Id, 1, 0, abbruch: A));
        await CodeAsync("NICHT_ANGEPFIFFEN", () => x.Feld.AblaufPerFeldAsync(x.Code, s.Id, Ablaufart.Unterbrechung, abbruch: A));
        await CodeAsync("ENDSTAND_FEHLT", () => x.Feld.AblaufPerFeldAsync(x.Code, s.Id, Ablaufart.Abpfiff, abbruch: A));

        var beginn = x.Uhr.Jetzt;
        await x.Feld.AblaufPerFeldAsync(x.Code, s.Id, Ablaufart.Anpfiff, abbruch: A);
        s = (await x.AufFeld1Async())[0];
        (s.Laeuft, s.LaufendHeim, s.LaufendGast, s.Verlauf.Angepfiffen).ShouldBe((true, 0, 0, beginn));
        s.Beginn.ShouldNotBe(beginn, "der Plan bleibt");

        x.Uhr.Jetzt += TimeSpan.FromMinutes(4);
        await x.Leitung.AblaufAsync(s.Id, Ablaufart.Unterbrechung, A);
        x.Uhr.Jetzt += TimeSpan.FromMinutes(6);
        (await x.AufFeld1Async())[0].Unterbrochen.ShouldBeTrue();
        await x.Leitung.ZwischenstandAsync(s.Id, 1, 0, A);
        await x.Feld.AblaufPerFeldAsync(x.Code, s.Id, Ablaufart.Fortsetzung, abbruch: A);
        x.Uhr.Jetzt += TimeSpan.FromMinutes(8);
        await x.Feld.EintragenPerFeldAsync(x.Code, s.Id, 2, 0, abbruch: A);

        s = (await x.AufFeld1Async())[0];
        (s.Gespielt, s.Verlauf.Beendet, s.Verlauf.Spielzeit(x.Uhr.Jetzt)).ShouldBe((true, x.Uhr.Jetzt, TimeSpan.FromMinutes(12)));
        await CodeAsync("SCHON_BEENDET", () => x.Feld.AblaufPerFeldAsync(x.Code, s.Id, Ablaufart.Fortsetzung, abbruch: A));

        // Eine Korrektur ändert das tatsächliche Ende nicht
        var ende = x.Uhr.Jetzt;
        x.Uhr.Jetzt += TimeSpan.FromMinutes(30);
        await x.Leitung.EintragenAsync(s.Id, 2, 1, "Schiedsrichterbericht", A);
        (await x.AufFeld1Async())[0].Verlauf.Beendet.ShouldBe(ende);
        (await db.Q<Spielablauf>().CountAsync(e => e.SpielId == s.Id, A)).ShouldBe(4);
    }

    [Fact]
    public async Task Je_Feld_laeuft_ein_Spiel_und_nur_die_Leitung_nimmt_einen_Anpfiff_zurueck()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Fehlstart");
        var spiele = await x.AufFeld1Async();
        await x.Feld.AblaufPerFeldAsync(x.Code, spiele[1].Id, Ablaufart.Anpfiff, abbruch: A);
        await CodeAsync("FELD_BELEGT", () => x.Feld.AblaufPerFeldAsync(x.Code, spiele[0].Id, Ablaufart.Anpfiff, abbruch: A));
        await CodeAsync("NUR_LEITUNG", () => x.Feld.AblaufPerFeldAsync(x.Code, spiele[1].Id, Ablaufart.Ruecknahme, abbruch: A));
        await CodeAsync("NICHT_ANGEMELDET", () => x.Feld.AblaufAsync(spiele[1].Id, Ablaufart.Unterbrechung, A));

        await x.Leitung.ZwischenstandAsync(spiele[1].Id, 1, 0, A);
        await CodeAsync("TORE_GEFALLEN", () => x.Leitung.AblaufAsync(spiele[1].Id, Ablaufart.Ruecknahme, A));
        await x.Leitung.ZwischenstandAsync(spiele[1].Id, 0, 0, A);
        await x.Leitung.AblaufAsync(spiele[1].Id, Ablaufart.Ruecknahme, A);
        (await x.AufFeld1Async())[1].Laeuft.ShouldBeFalse();
        await x.Feld.AblaufPerFeldAsync(x.Code, spiele[0].Id, Ablaufart.Anpfiff, abbruch: A);
    }

    [Fact]
    public async Task Ohne_Netz_zaehlt_der_Zeitpunkt_am_Geraet_und_Nachsenden_nur_einmal()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Ablauf ohne Netz");
        var spiel = (await x.AufFeld1Async())[0].Id;
        x.Uhr.Jetzt += TimeSpan.FromMinutes(20);
        var anpfiff = new Geraetesendung(Ids.Neu(), TimeSpan.FromMinutes(20));
        await x.Feld.AblaufPerFeldAsync(x.Code, spiel, Ablaufart.Anpfiff, anpfiff, A);
        await x.Feld.AblaufPerFeldAsync(x.Code, spiel, Ablaufart.Anpfiff, anpfiff, A);
        await x.Feld.EintragenPerFeldAsync(x.Code, spiel, 1, 0, new(Ids.Neu(), TimeSpan.FromMinutes(7)), A);
        await x.Feld.AblaufPerFeldAsync(x.Code, spiel, Ablaufart.Anpfiff, anpfiff, A);   // verspätete Wiederholung
        var v = (await x.AufFeld1Async())[0].Verlauf;
        (v.Angepfiffen, v.Beendet).ShouldBe((x.Uhr.Jetzt.AddMinutes(-20), x.Uhr.Jetzt.AddMinutes(-7)));
        (await db.Q<Spielablauf>().CountAsync(e => e.SpielId == spiel, A)).ShouldBe(2);
        (await db.Q<Spielablauf>().Where(e => e.Id == anpfiff.Kennung).Select(e => e.Vorgang.Zeitpunkt).SingleAsync(A)).ShouldBe(x.Uhr.Jetzt, "angekommen ist es erst jetzt");
    }

    [Fact]
    public async Task Verzug_und_Feldmonitor_folgen_dem_tatsaechlichen_Ablauf()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Verzug");
        var spiele = await x.AufFeld1Async();
        x.Uhr.Jetzt = spiele[0].Beginn.AddMinutes(10);
        async Task<(Guid? Spiel, Guid? Danach)> MonitorAsync()
        {
            var (s, d) = (await x.Feld.AnsichtAsync(x.Cup, A)).AmFeld(1, x.Uhr.Jetzt);
            return (s?.Id, d?.Id);
        }

        (await MonitorAsync()).ShouldBe((spiele[0].Id, spiele[1].Id));
        await x.Leitung.AblaufAsync(spiele[0].Id, Ablaufart.Anpfiff, A);
        (await x.AufFeld1Async())[1].Voraussichtlich.ShouldBe(spiele[1].Beginn.AddMinutes(10));

        x.Uhr.Jetzt += TimeSpan.FromMinutes(12);
        await x.Leitung.EintragenAsync(spiele[0].Id, 1, 0, abbruch: A);
        x.Uhr.Jetzt += TimeSpan.FromMinutes(2.5);
        (await MonitorAsync()).ShouldBe((spiele[0].Id, spiele[1].Id), "der Endstand bleibt erst einmal stehen, auch wenn das nächste Spiel schon dran wäre");
        x.Uhr.Jetzt += TimeSpan.FromMinutes(1);
        (await MonitorAsync()).Spiel.ShouldBe(spiele[1].Id);
        await x.Leitung.AblaufAsync(spiele[1].Id, Ablaufart.Anpfiff, A);
        (await MonitorAsync()).ShouldBe((spiele[1].Id, spiele[2].Id));
    }

    // ---- Vereinszeichen ----

    private ZeichenDienst Zeichen(PostgresDatenbank db, Guid? person)
    {
        var (wer, uhr) = (new FesteAusfuehrung(person), new Stelluhr());
        return new(db, t.Turniere(db, person), new VereinsprofilDienst(db, wer, uhr), wer, uhr, new());
    }

    [Fact]
    public async Task Gastverein_pflegt_ueber_den_Meldelink_nur_sein_eigenes_Zeichen_und_bestaetigt_die_Rechte()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Wappen");
        var gast = Zeichen(db, null);
        var code = (await t.Meldungen(db, Demodaten.Vorfuehrperson).EinladenAsync(x.Cup, "TuS Neuland", A)).Wert.Split('/')[^1];
        var vorher = (await gast.PortalAsync(code, A)).ShouldNotBeNull();
        (vorher.Verein, vorher.Ansicht.Kuerzel, vorher.Ansicht.BildId, vorher.Farbe).ShouldBe(("TuS Neuland", "TN", null, null));

        await CodeAsync("RECHTE", () => gast.PortalWappenAsync(code, Png, false, A));
        await CodeAsync("LINK_UNGUELTIG", () => gast.PortalWappenAsync("FALSCH", Png, true, A));
        await CodeAsync("FARBE", () => gast.PortalSpeichernAsync(code, "rot", null, A));
        await CodeAsync("SCHLACHTRUF", () => gast.PortalSpeichernAsync(code, null, new string('x', 61), A));
        await gast.PortalWappenAsync(code, Png, true, A);
        await gast.PortalSpeichernAsync(code, "#A3262A", " Neuland, voran! ", A);
        var z = (await gast.PortalAsync(code, A))!;
        (z.Farbe, z.Ansicht.Schlachtruf).ShouldBe(("#a3262a", "Neuland, voran!"));
        var zeile = await db.Q<Vereinszeichen>().Include(v => v.AngelegtDurch).SingleAsync(v => v.OrganisationId == z.OrganisationId, A);
        (zeile.AngelegtDurch.Kanal, zeile.AngelegtDurch.Grund).ShouldBe((Domain.Gemeinsam.Kanal.Zugangslink, "Nutzungsrecht am Wappen bestätigt"));

        // Öffentlich erst mit einer Mannschaft im Turnier, dann auch in der Ansicht
        var bild = z.Ansicht.BildId!.Value;
        (await gast.BildAsync(bild, A)).ShouldBeNull();
        await CodeAsync("UNBEKANNT", () => Zeichen(db, Demodaten.Vorfuehrperson).GastSpeichernAsync(x.Cup, z.OrganisationId!.Value, null, null, A));
    }

    [Fact]
    public async Task Turnierleitung_und_Vorstand_pflegen_Zeichen_und_sie_erscheinen_im_Turnier()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var x = await AufbauenAsync(db, "Wappen der Gäste");
        var leitung = Zeichen(db, Demodaten.Vorfuehrperson);
        await CodeAsync("NICHT_ANGEMELDET", () => Zeichen(db, null).GastvereineAsync(x.Cup, A));
        var a = (await leitung.GastvereineAsync(x.Cup, A)).First(g => g.Verein == "A");
        await leitung.GastWappenAsync(x.Cup, a.OrganisationId!.Value, Png, true, A);
        var mannschaft = (await x.Feld.AnsichtAsync(x.Cup, A)).Mannschaften.Single(m => m.Name == "A");
        var bild = mannschaft.Zeichen!.BildId!.Value;
        (await Zeichen(db, null).BildAsync(bild, A)).ShouldNotBeNull();

        // Ein neues Wappen ersetzt das alte ganz
        await leitung.GastWappenAsync(x.Cup, a.OrganisationId.Value, Png, true, A);
        (await db.Q<Bild>().AnyAsync(b => b.Id == bild, A)).ShouldBeFalse();
        await leitung.GastWappenAsync(x.Cup, a.OrganisationId.Value, null, false, A);
        (await leitung.GastvereineAsync(x.Cup, A)).First(g => g.Verein == "A").Ansicht.BildId.ShouldBeNull();

        var ute = await db.Q<Domain.Identitaet.Zugang>().Where(z => z.Kennung == "ute.hoffmann").Select(z => z.PersonId).SingleAsync(A);
        await Zeichen(db, ute).EigenesSpeichernAsync("#1d5c3a", "Hier spielt der SC!", A);
        (await Zeichen(db, null).EigenesAsync(A)).Ansicht.Schlachtruf.ShouldBe("Hier spielt der SC!");
        var kerstin = await db.Q<Domain.Identitaet.Zugang>().Where(z => z.Kennung == "kerstin.overbeck").Select(z => z.PersonId).SingleAsync(A);
        await Should.ThrowAsync<FachlicherFehler>(() => Zeichen(db, kerstin).EigenesSpeichernAsync(null, "Nein", A));
    }
}
