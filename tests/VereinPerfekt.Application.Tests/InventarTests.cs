using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Inventar;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Inventar;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Inventar (Modul 16): Ausleihe, Reservierung, Mängel, Prüffristen, Austritt. Alles in einer Transaktion, die zurückgerollt wird.</summary>
public class InventarTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private async Task<(InventarDienst I, AusleiheDienst L)> AlsAsync(PostgresDatenbank db, string kennung, int tage = 0)
    {
        var person = await PersonAsync(db, kennung);
        var (wer, zeit) = (new FesteAusfuehrung(person), new FesteZeit(new DateTimeOffset(Heute.AddDays(tage).ToDateTime(new(9, 0)), TimeSpan.Zero)));
        var i = new InventarDienst(db, wer, zeit);
        return (i, new(db, wer, zeit, i, t.Turniere(db, person), new Postausgang(db, wer, zeit)));
    }

    private static Stueckangaben Angaben(string name, bool ausleihbar = true) => new(name, Inventarkategorie.Instrument, 1, "Auental B 3", "4711", null, null, null, "Schrank 9", ausleihbar, new(2026, 1, 10), 120000, 10);

    [Fact]
    public void Restwert_und_naechste_Pruefung_werden_gerechnet()
    {
        var s = new Inventarstueck { AnschaffungCent = 120000, AngeschafftAm = new(2026, 1, 10), Nutzungsjahre = 10 };
        Inventarregeln.RestwertCent(s, new(2026, 1, 31)).ShouldBe(119000);
        Inventarregeln.RestwertCent(s, new(2026, 12, 31)).ShouldBe(108000);
        Inventarregeln.RestwertCent(s, new(2040, 1, 1)).ShouldBe(0);
        var f = new Prueffrist { Monate = 6, ErstesMal = new(2026, 3, 1) };
        Inventarregeln.Faellig(f, []).ShouldBe(new(2026, 3, 1));
        Inventarregeln.Faellig(f, [new() { PrueffristId = f.Id, GeprueftAm = new(2026, 2, 1), Bestanden = true }, new() { PrueffristId = f.Id, GeprueftAm = new(2026, 5, 1) }]).ShouldBe(new(2026, 8, 1));
    }

    [Fact]
    public async Task Ausleihe_an_ein_Mitglied_mit_Erinnerung_Rueckgabe_und_Datenschutz()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (wart, leihe) = await AlsAsync(db, "jonas.brinkmann");
        var (anna, kerstin) = (await PersonAsync(db, "anna.brinkmann"), await AlsAsync(db, "kerstin.overbeck"));
        (await GrundcodeAsync(() => kerstin.I.SpeichernAsync(null, Angaben("Fremd"), A))).ShouldBe("KEIN_GERAETEWART");
        var id = (await wart.SpeichernAsync(null, Angaben("Testtrompete"), A)).Wert;
        var zweites = (await wart.SpeichernAsync(null, Angaben("Testhorn", false), A)).Wert;
        (await wart.StueckAsync(zweites, A)).Zeile.Stueck.Nummer.ShouldBe((await wart.StueckAsync(id, A)).Zeile.Stueck.Nummer + 1);
        (await GrundcodeAsync(() => leihe.AusgebenAsync(zweites, anna, null, null, null, A))).ShouldBe("NICHT_AUSLEIHBAR");

        (await leihe.AusgebenAsync(id, anna, null, Heute.AddDays(5), 5000, A)).Meldung.ShouldContain("Anna Brinkmann");
        (await GrundcodeAsync(() => leihe.AusgebenAsync(id, anna, null, null, null, A))).ShouldBe("NICHT_DA");
        (await GrundcodeAsync(() => wart.AusmusternAsync(id, "weg", A))).ShouldBe("VERLIEHEN");
        // Andere Mitglieder sehen, dass es verliehen ist, aber nicht an wen und keine Werte
        var fremd = await kerstin.I.StueckAsync(id, A);
        (fremd.Zeile.Stand, fremd.Zeile.Ausleihe!.Wer, fremd.Zeile.Ausleihe.PersonId, fremd.Zeile.Ausleihe.KautionCent, fremd.RestwertCent).ShouldBe(("verliehen", null, null, null, null));
        (await (await AlsAsync(db, "anna.brinkmann")).I.StueckAsync(id, A)).Zeile.Ausleihe!.Wer.ShouldBe("Anna Brinkmann");

        var ausleihe = (await wart.StueckAsync(id, A)).Zeile.Ausleihe!.Id;
        (await leihe.VertragAsync(ausleihe, A)).KautionCent.ShouldBe(5000);
        var spaeter = await AlsAsync(db, "jonas.brinkmann", 3);
        (await spaeter.L.ErinnernAsync(A)).ShouldBeGreaterThan(0);
        (await spaeter.L.ErinnernAsync(A)).ShouldBe(0);
        (await db.Q<Postausgangseintrag>().CountAsync(p => p.EmpfaengerPersonId == anna && p.Betreff == "Bitte zurückgeben: Testtrompete" && p.Weg == Zustellweg.Mail, A)).ShouldBe(1);

        await leihe.ZurueckAsync(ausleihe, "Ventil klemmt", true, A);
        var danach = await wart.StueckAsync(id, A);
        (danach.Zeile.Stand, danach.Frueher.Count, danach.Maengel.Single().Text).ShouldBe(("gesperrt", 1, "Ventil klemmt"));
        (await GrundcodeAsync(() => leihe.AusgebenAsync(id, anna, null, null, null, A))).ShouldBe("NICHT_DA");
        await wart.BehobenAsync(danach.Maengel[0].Id, "geölt", A);
        (await wart.StueckAsync(id, A)).Zeile.Stand.ShouldBe("da");

        (await (await AlsAsync(db, "jonas.brinkmann", 300)).L.AlteLoeschenAsync(A)).ShouldBe(0);
        (await (await AlsAsync(db, "jonas.brinkmann", 367)).L.AlteLoeschenAsync(A)).ShouldBe(1);
        await wart.AusmusternAsync(id, "verkauft", A);
        (await wart.AnsichtAsync(A)).Stuecke.ShouldNotContain(s => s.Stueck.Id == id);
        System.Text.Encoding.UTF8.GetString(await wart.ListeAsync(A)).ShouldContain("Testhorn");
    }

    [Fact]
    public async Task Reservierung_zum_Regeltermin_zieht_mit_und_schliesst_andere_aus()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (wart, leihe) = await AlsAsync(db, "jonas.brinkmann");
        var id = (await wart.SpeichernAsync(null, Angaben("Testmaschine", false), A)).Wert;
        var gruppe = await db.Gueltig<Einheitsangaben>(Heute).Where(e => e.Name == "Tischtennis").Select(e => e.EinheitId).SingleAsync(A);
        var regel = await db.Q<Regeltermin>().Where(r => r.EinheitId == gruppe).Select(r => r.Id).FirstAsync(A);
        var kerstin = await AlsAsync(db, "kerstin.overbeck");
        (await GrundcodeAsync(() => kerstin.L.ReservierenAsync(id, regel, null, null, null, A))).ShouldBe("KEINE_GRUPPENLEITUNG");
        // Gesperrtes lässt sich nicht reservieren
        await kerstin.I.MeldenAsync(id, "Kabel lose", true, A);
        (await GrundcodeAsync(() => leihe.ReservierenAsync(id, regel, null, null, null, A))).ShouldBe("GESPERRT");
        await wart.BehobenAsync((await wart.StueckAsync(id, A)).Maengel.Single().Id, null, A);
        await (await AlsAsync(db, "lena.kemper")).L.ReservierenAsync(id, regel, null, null, null, A);

        var r = (await leihe.MoeglichkeitenAsync(id, A)).Reservierungen.ShouldHaveSingleItem();
        (r.Wer, r.Doppelt, r.Wann.StartsWith("jeden", StringComparison.Ordinal)).ShouldBe(("Tischtennis", false, true));
        var beginn = r.Naechste!.Value;
        (await GrundcodeAsync(() => leihe.ReservierenAsync(id, null, gruppe, beginn.AddMinutes(30), beginn.AddHours(1), A))).ShouldBe("SCHON_RESERVIERT");
        (await GrundcodeAsync(() => leihe.ReservierenAsync(id, regel, null, null, null, A))).ShouldBe("SCHON_RESERVIERT");
        await leihe.ReservierenAsync(id, null, gruppe, beginn.AddHours(-3), beginn.AddHours(-1), A);
        (await leihe.MoeglichkeitenAsync(id, A)).Reservierungen.Count.ShouldBe(2);
        (await leihe.AusgebenAsync(id, null, gruppe, null, null, A)).Meldung.ShouldContain("reserviert");
        await leihe.AufhebenAsync(r.Id, A);
        (await leihe.MoeglichkeitenAsync(id, A)).Reservierungen.Count.ShouldBe(1);
        await leihe.ZurueckAsync((await wart.StueckAsync(id, A)).Zeile.Ausleihe!.Id, null, false, A);
    }

    [Fact]
    public async Task Nicht_bestandene_Pruefung_sperrt_und_Austritt_nennt_Geliehenes()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (wart, leihe) = await AlsAsync(db, "jonas.brinkmann");
        var id = (await wart.SpeichernAsync(null, Angaben("Testtuba"), A)).Wert;
        await wart.PrueffristAsync(id, "Dichtheit", 12, Heute.AddDays(-1), A);
        var frist = (await wart.StueckAsync(id, A)).Pruefungen.Single();
        (await wart.AnsichtAsync(A)).Pruefungen.ShouldContain(p => p.Id == frist.Id);
        await wart.GeprueftAsync(frist.Id, Heute, false, "Werkstatt, undicht", A);
        var gesperrt = await wart.StueckAsync(id, A);
        (gesperrt.Zeile.Gesperrt, gesperrt.Pruefungen.Single().Faellig).ShouldBe((true, Heute.AddDays(-1)));
        await wart.BehobenAsync(gesperrt.Maengel.Single().Id, null, A);
        await wart.GeprueftAsync(frist.Id, Heute, true, "Werkstatt, dicht", A);
        (await wart.StueckAsync(id, A)).Pruefungen.Single().Faellig.ShouldBe(Heute.AddMonths(12));

        var bernd = await PersonAsync(db, "bernd.albers");
        await leihe.AusgebenAsync(id, bernd, null, null, null, A);
        await using (await db.Database.BeginTransactionAsync(A))   // nur ansehen, was der Austritt sagt; wird zurückgerollt
        {
            (await t.Dienst(db, await PersonAsync(db, "jonas.brinkmann"), Heute).AustretenAsync(bernd, Heute.AddDays(30), null, A)).Meldung.ShouldContain("Testtuba");
        }

        db.NeuBeginnen();
        await leihe.ZurueckAsync((await wart.StueckAsync(id, A)).Zeile.Ausleihe!.Id, null, false, A);
    }
}
