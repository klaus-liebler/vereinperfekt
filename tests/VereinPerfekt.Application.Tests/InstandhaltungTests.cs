using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Instandhaltung;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Instandhaltung;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using CorePerfect.Ressourcen;

namespace VereinPerfekt.Application.Tests;

/// <summary>Mängel, Zuständige, Ausstattung und Raumreservierung (Modul 7 und 16). Alles in einer Transaktion, die zurückgerollt wird.</summary>
public class InstandhaltungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;
    private static readonly byte[] Jpeg = Convert.FromBase64String("/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/wAALCAABAAEBAREA/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/9oACAEBAAA/APn+iiiigD//2Q==");

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private sealed record Dienste(InstandhaltungsDienst M, RaumDienst R, AusstattungsDienst Ausstattung, ReservierungsDienst Reservierung, BelegungsmonitorDienst Bildschirme);

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static Task<Guid> RaumAsync(PostgresDatenbank db, string name) => db.Gueltig<Raumangaben>(Heute).Where(r => r.Name == name).Select(r => r.RaumId).SingleAsync(A);

    /// <summary>Angemeldet als die Kennung, ohne Kennung nicht angemeldet.</summary>
    private async Task<Dienste> AlsAsync(PostgresDatenbank db, string? kennung = null)
    {
        var wer = new FesteAusfuehrung(kennung is null ? null : await PersonAsync(db, kennung));
        var zeit = new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(9, 0)), TimeSpan.Zero));
        var (post, raeume) = (new Postausgang(db, wer, zeit), new RaumDienst(db, wer, zeit));
        var ausstattung = new AusstattungsDienst(db, wer, zeit, raeume);
        return new(new(db, wer, zeit, post), raeume, ausstattung, new(db, wer, zeit, raeume, ausstattung, post, new(db, wer, zeit, t.Turniere(db, wer.PersonId), post)), new(db, wer, zeit, raeume, Testdatenbank.Feldschutz));
    }

    private static Task<List<Guid>> EmpfaengerAsync(PostgresDatenbank db, string anfang) =>
        db.Q<Postausgangseintrag>().Where(p => p.Betreff!.StartsWith(anfang) && p.EmpfaengerPersonId != null).Select(p => p.EmpfaengerPersonId!.Value).Distinct().ToListAsync(A);

    [Fact]
    public async Task Raum_beenden_erst_ohne_Teile_und_spaetere_Termine()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        var lager = (await jonas.R.SpeichernAsync(null, new("Altes Lager", Raumart.Raum, null, null, null, null, null), A)).Wert;
        var ecke = (await jonas.R.SpeichernAsync(null, new("Altes Lager, Ecke", Raumart.Raum, lager, null, null, null, null), A)).Wert;
        (await GrundcodeAsync(() => jonas.R.BeendenAsync(lager, Heute, null, A))).ShouldBe("HAT_TEILE");
        await jonas.R.BeendenAsync(ecke, Heute, null, A);
        (await GrundcodeAsync(() => jonas.R.BeendenAsync(lager, Heute.AddDays(-5), null, A))).ShouldBe("RUECKWIRKEND");
        await jonas.R.BeendenAsync(lager, Heute, "abgerissen", A);
        (await db.Gueltig<Raumangaben>(Heute.AddDays(1)).AnyAsync(r => r.RaumId == lager || r.RaumId == ecke, A)).ShouldBeFalse();
        (await db.Gueltig<Raumangaben>(Heute).AnyAsync(r => r.RaumId == lager, A)).ShouldBeTrue();

        // Ein Raum mit regelmäßigem Training endet nicht einfach
        var belegt = await db.Q<Regelterminangaben>().Where(a => a.RaumId != null && a.ErsetztDurchId == null && a.GueltigBis == null).Select(a => a.RaumId!.Value).FirstAsync(A);
        (await GrundcodeAsync(() => jonas.R.BeendenAsync(belegt, Heute, null, A))).ShouldBe("HAT_TERMINE");
        var lena = await AlsAsync(db, "lena.kemper");
        (await GrundcodeAsync(() => lena.R.BeendenAsync(belegt, Heute, null, A))).ShouldNotBeNull();
    }

    [Fact]
    public async Task Ohne_Anmeldung_melden_und_nur_Zustaendige_sehen_Foto_und_Kontakt()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var platz = await RaumAsync(db, "Kunstrasenplatz");
        var code = await db.Q<Raum>().Where(r => r.Id == platz).Select(r => r.Code).SingleAsync(A);
        var (gast, jonas, anna) = (await AlsAsync(db), await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"));
        (await gast.M.ObjektAsync(code.ToLowerInvariant(), A))!.Name.ShouldBe("Kunstrasenplatz");
        (await gast.M.ObjektAsync("ZZZZZZZZ", A)).ShouldBeNull();
        (await GrundcodeAsync(() => gast.M.MeldenAsync(Ziel.Raum(platz), "Loch im Netz", abbruch: A))).ShouldBe("NICHT_ANGEMELDET");

        await gast.M.MeldenAsync(code, "Loch im Netz", Dringlichkeit.Hoch, true, [Jpeg], "0151 0000000", A);
        var fuerJonas = (await jonas.M.StandAsync(Ziel.Raum(platz), A)).Maengel.ShouldHaveSingleItem();
        (fuerJonas.Bilder.Count, fuerJonas.Kontakt, fuerJonas.Bearbeiten).ShouldBe((1, "0151 0000000", true));
        var fuerAnna = (await anna.M.StandAsync(Ziel.Raum(platz), A)).Maengel.ShouldHaveSingleItem();
        (fuerAnna.Bilder.Count, fuerAnna.Kontakt, fuerAnna.Bearbeiten).ShouldBe((0, null, false));
        (await jonas.M.BildAsync(fuerJonas.Bilder[0], A)).ShouldNotBeNull();
        (await anna.M.BildAsync(fuerJonas.Bilder[0], A)).ShouldBeNull();
        (await GrundcodeAsync(() => anna.M.SchrittAsync(fuerAnna.Id, Mangelstatus.Behoben, null, A))).ShouldBe("KEINE_RAUMPFLEGE");

        for (var i = 1; i < InstandhaltungsDienst.HoechstensOhneAnmeldung; i++)
        {
            await gast.M.MeldenAsync(code, $"noch etwas {i}", Dringlichkeit.Normal, false, [], null, A);
        }

        (await GrundcodeAsync(() => gast.M.MeldenAsync(code, "zu viel", Dringlichkeit.Normal, false, [], null, A))).ShouldBe("SCHON_BEKANNT");
    }

    [Fact]
    public async Task Zustaendige_am_Raum_dann_an_der_Art_dann_die_Rolle_und_bei_Gefahr_alle()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var platz = await RaumAsync(db, "Kunstrasenplatz");
        var art = await db.Gueltig<Raumangaben>(Heute).Where(r => r.RaumId == platz).Select(r => r.Art).SingleAsync(A);
        var (jonas, anna, lena) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"), await AlsAsync(db, "lena.kemper"));
        var (annaId, lenaId, jonasId) = (await PersonAsync(db, "anna.brinkmann"), await PersonAsync(db, "lena.kemper"), await PersonAsync(db, "jonas.brinkmann"));
        var rolle = await db.Gueltig<Funktion>(Heute).Where(f => f.Rolle == Rolle.Objektbetreuung).Select(f => f.PersonId).ToListAsync(A);
        var melder = await AlsAsync(db);
        var code = await db.Q<Raum>().Where(r => r.Id == platz).Select(r => r.Code).SingleAsync(A);

        await melder.M.MeldenAsync(code, "a", Dringlichkeit.Normal, false, [], null, A);
        (await EmpfaengerAsync(db, "Mangel gemeldet: Kunstrasenplatz")).ShouldBe(rolle, ignoreOrder: true);

        (await GrundcodeAsync(() => anna.M.ZustaendigAsync(annaId, null, art, abbruch: A))).ShouldBe("KEINE_PFLEGE");
        await jonas.M.ZustaendigAsync(lenaId, null, art, abbruch: A);
        (await lena.M.DarfBearbeitenAsync(Ziel.Raum(platz), A)).ShouldBeTrue();
        await jonas.M.ZustaendigAsync(annaId, Ziel.Raum(platz), abbruch: A);
        (await GrundcodeAsync(() => jonas.M.ZustaendigAsync(annaId, Ziel.Raum(platz), abbruch: A))).ShouldBe("SCHON_DA");
        (await lena.M.DarfBearbeitenAsync(Ziel.Raum(platz), A)).ShouldBeFalse();
        (await anna.M.DarfBearbeitenAsync(Ziel.Raum(platz), A)).ShouldBeTrue();
        (await anna.M.BetreuungAsync(Ziel.Raum(platz), A)).Direkt.ShouldHaveSingleItem();

        await melder.M.MeldenAsync(code, "b", Dringlichkeit.Gefahr, true, [], null, A);
        var gefahr = await EmpfaengerAsync(db, "Gefahr gemeldet: Kunstrasenplatz");
        gefahr.ShouldContain(annaId);
        gefahr.ShouldContain(jonasId);
        gefahr.ShouldContain(rolle[0]);

        await jonas.M.BetreuungBeendenAsync((await jonas.M.BetreuungAsync(Ziel.Raum(platz), A)).Direkt[0].Id, A);
        (await lena.M.DarfBearbeitenAsync(Ziel.Raum(platz), A)).ShouldBeTrue();
    }

    [Fact]
    public async Task Behobener_Mangel_beendet_die_Raumsperre_und_nicht_bestandene_Pruefung_verhindert_Reservierungen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var platz = await RaumAsync(db, "Kunstrasenplatz");
        var jonas = await AlsAsync(db, "jonas.brinkmann");
        await jonas.M.MeldenAsync(Ziel.Raum(platz), "Rasen löst sich", Dringlichkeit.Hoch, true, A);
        var mangel = (await jonas.M.StandAsync(Ziel.Raum(platz), A)).Maengel.Single();
        (await jonas.R.RaumAsync(platz, A)).Sperren.ShouldBeEmpty();   // melden allein sperrt keinen Raum
        await jonas.R.SperrenAsync(platz, mangel.Text, Heute, Heute.AddDays(20), mangel.Id, A);
        await jonas.M.SchrittAsync(mangel.Id, Mangelstatus.Behoben, "geklebt", A);
        (await jonas.R.RaumAsync(platz, A)).Sperren.ShouldNotContain(s => s.Bis > Heute);

        await jonas.M.PrueffristAsync(Ziel.Raum(platz), "Tore", new(12, Heute.AddDays(-30), true), A);
        var frist = (await jonas.M.StandAsync(Ziel.Raum(platz), A)).Pruefungen.Single();
        frist.Zustand.ShouldBe(Pruefzustand.Ueberfaellig);
        await jonas.M.GeprueftAsync(frist.Id, Heute, false, "Tor wackelt", A);
        var (von, bis) = (Heute.AddDays(40).ToDateTime(new(5, 0)), Heute.AddDays(40).ToDateTime(new(6, 0)));
        (await GrundcodeAsync(() => jonas.Reservierung.ReservierenAsync(platz, von, bis, "Test", abbruch: A))).ShouldBe("GESPERRT");
        await jonas.M.GeprueftAsync(frist.Id, Heute, true, "Tor fest", A);
        (await jonas.M.StandAsync(Ziel.Raum(platz), A)).Pruefungen.Single().Faellig.ShouldBe(Heute.AddDays(-30).AddMonths(12));   // fester Stichtag
        await jonas.Reservierung.ReservierenAsync(platz, von, bis, "Test", abbruch: A);
    }

    [Fact]
    public async Task Leitung_reserviert_direkt_Mitglied_fragt_an_und_Teile_schliessen_das_Ganze_aus()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (halle, teil, andererTeil) = (await RaumAsync(db, "Sporthalle Lindenweg"), await RaumAsync(db, "Drittel A"), await RaumAsync(db, "Drittel B"));
        var (jonas, anna, lena) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "anna.brinkmann"), await AlsAsync(db, "lena.kemper"));
        DateTime Um(int stunde) => Heute.AddDays(40).ToDateTime(new(stunde, 0));
        await lena.Reservierung.ReservierenAsync(teil, Um(5), Um(7), "Aufbau", abbruch: A);
        (await GrundcodeAsync(() => anna.Reservierung.ReservierenAsync(halle, Um(6), Um(8), "Fest", abbruch: A))).ShouldBe("RAUM_BELEGT");
        await anna.Reservierung.ReservierenAsync(andererTeil, Um(6), Um(8), "Geburtstag", abbruch: A);
        (await GrundcodeAsync(() => lena.Reservierung.ReservierenAsync(andererTeil, Um(7), Um(9), "x", abbruch: A))).ShouldBe("RAUM_BELEGT");   // die Anfrage hält frei
        (await GrundcodeAsync(async () => await lena.Reservierung.ReservierenAsync(teil, Um(8), Um(9), "x", await PersonAsync(db, "anna.brinkmann"), null, A))).ShouldBe("FUER_ANDERE");
        (await GrundcodeAsync(() => anna.Reservierung.ReservierenAsync(teil, Um(9), Um(9), "x", abbruch: A))).ShouldBe("ZEITRAUM");

        var anfrage = (await jonas.Reservierung.ListeAsync(A)).Single(r => r.Zweck == "Geburtstag");
        (anfrage.Freigegeben, anfrage.Wer, anfrage.Eigene).ShouldBe((false, "Anna Brinkmann", false));
        (await lena.Reservierung.ListeAsync(A)).ShouldAllBe(r => r.Eigene);
        (await GrundcodeAsync(() => anna.Reservierung.FreigebenAsync(anfrage.Id, A))).ShouldBe("KEINE_RAUMPFLEGE");
        await jonas.Reservierung.FreigebenAsync(anfrage.Id, A);
        (await EmpfaengerAsync(db, "Raum freigegeben")).ShouldContain(await PersonAsync(db, "anna.brinkmann"));

        // Der Zweck steht im Plan nur für Berechtigte
        (await jonas.R.BelegungAsync(Heute.AddDays(40), 1, abbruch: A)).Eintraege.ShouldContain(e => e.Titel.Contains("Geburtstag") || (e.Hinweis ?? "").Contains("Geburtstag"));
        (await lena.R.BelegungAsync(Heute.AddDays(40), 1, abbruch: A)).Eintraege.ShouldNotContain(e => e.Titel.Contains("Geburtstag") || (e.Hinweis ?? "").Contains("Geburtstag"));
        await anna.Reservierung.AufhebenAsync(anfrage.Id, null, A);
        await lena.Reservierung.ReservierenAsync(andererTeil, Um(7), Um(9), "x", abbruch: A);
    }

    [Fact]
    public async Task Ausstattung_und_Kapazitaet_steuern_die_Vorschlaege()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var (jonas, lena) = (await AlsAsync(db, "jonas.brinkmann"), await AlsAsync(db, "lena.kemper"));
        var heim = await RaumAsync(db, "Vereinsheim, Obergeschoss");
        (await GrundcodeAsync(() => lena.Ausstattung.MerkmalAnlegenAsync("Klavier", Merkmalstyp.JaNein, null, false, [], A))).ShouldBe("KEINE_RAUMPFLEGE");
        await jonas.Ausstattung.MerkmalAnlegenAsync("Klavier", Merkmalstyp.JaNein, null, false, [], A);
        (await GrundcodeAsync(() => jonas.Ausstattung.MerkmalAnlegenAsync("klavier", Merkmalstyp.JaNein, null, false, [], A))).ShouldBe("SCHON_DA");
        (await GrundcodeAsync(() => jonas.Ausstattung.MerkmalAnlegenAsync("Farbe", Merkmalstyp.Auswahl, null, false, ["rot"], A))).ShouldBe("AUSWAHL");
        var klavier = (await jonas.Ausstattung.KatalogAsync(A)).Single(k => k.Merkmal.Name == "Klavier").Merkmal.Id;
        await jonas.Ausstattung.SetzenAsync(heim, klavier, new(JaNein: false), A);
        await jonas.Ausstattung.KapazitaetAsync(heim, default, 10, A);
        var wunsch = new Raumwunsch(Heute.AddDays(40).ToDateTime(new(5, 0)), Heute.AddDays(40).ToDateTime(new(6, 0)), Merkmale: [klavier]);
        var vorschlag = await lena.Reservierung.VorschlaegeAsync(wunsch, A);
        vorschlag.Single(v => v.Raum.Id == heim).Hindernis.ShouldBe("Klavier: nein");
        vorschlag.First().Hinweise.ShouldContain("Klavier: nicht bekannt");
        (await lena.Reservierung.VorschlaegeAsync(wunsch with { Merkmale = null, Nutzung = default(Raumnutzung), Personen = 11 }, A)).Single(v => v.Raum.Id == heim).Hindernis.ShouldBe("nur für 10 Personen");
        await jonas.Ausstattung.MerkmalBeendenAsync(klavier, A);
        (await jonas.Ausstattung.AlleAsync(A))[heim].Merkmale.ShouldNotContain(m => m.Merkmal.Merkmal.Id == klavier);
    }
}
