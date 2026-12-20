using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Teilhabe;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Teilhabe;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Schutz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Teilhabeprofil (Modul 6): wer pflegt, wer was sieht, Protokoll, Verschlüsselung, endgültiges Löschen.</summary>
public class TeilhabeDienstTests(Testdatenbank t)
{
    private static readonly DateTimeOffset Jetzt = new(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static TeilhabeDienst Dienst(PostgresDatenbank db, Guid? person) => new(db, new FesteAusfuehrung(person), new FesteZeit(Jetzt), Testdatenbank.Feldschutz);

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task KeinZugriffAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode.ShouldBe("KEIN_ZUGRIFF");

    [Fact]
    public async Task Familie_steuert_wer_was_sieht_und_sieht_jeden_Zugriff()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var tx = await db.Database.BeginTransactionAsync(A);
        var (kerstin, jonas, petra, ute, anna) = (await PersonAsync(db, "kerstin.overbeck"), await PersonAsync(db, "jonas.brinkmann"), await PersonAsync(db, "petra.lohmann"),
            await PersonAsync(db, "ute.hoffmann"), await PersonAsync(db, "anna.brinkmann"));
        var noah = (await Dienst(db, kerstin).UebersichtAsync(A)).Personen.Single(p => p.Name == "Noah Overbeck").Id;
        var eJugend = (await Dienst(db, kerstin).ProfilAsync(noah, A)).Freigaben.Single(f => f.Gruppe == "Fußball E-Jugend").EinheitId;
        Profilangabe[] angaben =
        [
            new(Teilhabeart.Hilft, "Wechsel ankündigen", Teilhabesicht.Uebungsleitung), new(Teilhabeart.Kommunikation, "Bildkarten", Teilhabesicht.Inklusionsbeauftragte),
            new(Teilhabeart.Notfall, "Notfallset im Rucksack", Teilhabesicht.NurNotfall),
        ];
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, kerstin).SpeichernAsync(noah, angaben, [eJugend], false, A))).Grundcode.ShouldBe("EINWILLIGUNG_FEHLT");

        // Ohne Freigabe sieht die Übungsleitung nichts, auch nicht im Notfall
        await Dienst(db, kerstin).SpeichernAsync(noah, angaben, [], true, A);
        (await Dienst(db, jonas).GruppeAsync(eJugend, A)).Hinweise.ShouldNotContain(h => h.PersonId == noah);
        await KeinZugriffAsync(() => Dienst(db, jonas).NotfallAsync(noah, A));

        await Dienst(db, kerstin).SpeichernAsync(noah, angaben, [eJugend], true, A);
        var hinweis = (await Dienst(db, jonas).GruppeAsync(eJugend, A)).Hinweise.Single(h => h.PersonId == noah);
        hinweis.Angaben.Select(a => a.Text).ShouldBe(["Wechsel ankündigen"]);
        hinweis.HatNotfallhinweise.ShouldBeTrue();
        (await Dienst(db, jonas).NotfallAsync(noah, A)).Angaben.Select(a => a.Text).ShouldBe(["Wechsel ankündigen", "Notfallset im Rucksack"]);
        (await Dienst(db, petra).AlleAsync(A)).Single(h => h.PersonId == noah).Angaben.Select(a => a.Text).ShouldBe(["Wechsel ankündigen", "Bildkarten"]);

        // Vorstand, andere Eltern und nicht Angemeldete haben keinen Zugriff
        await KeinZugriffAsync(() => Dienst(db, ute).GruppeAsync(eJugend, A));
        await KeinZugriffAsync(() => Dienst(db, ute).AlleAsync(A));
        await KeinZugriffAsync(() => Dienst(db, ute).NotfallAsync(noah, A));
        await KeinZugriffAsync(() => Dienst(db, anna).ProfilAsync(noah, A));
        await KeinZugriffAsync(() => Dienst(db, jonas).SpeichernAsync(noah, [], [], true, A));
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, null).UebersichtAsync(A))).Grundcode.ShouldBe("NICHT_ANGEMELDET");

        var profil = await Dienst(db, kerstin).ProfilAsync(noah, A);
        profil.Zugriffe.Select(z => (z.Wer, z.Notfall)).ShouldBe([("Jonas Brinkmann", false), ("Jonas Brinkmann", true), ("Petra Lohmann", false)], ignoreOrder: true);

        // Freigabe zurücknehmen
        await Dienst(db, kerstin).SpeichernAsync(noah, [], [], false, A);
        await KeinZugriffAsync(() => Dienst(db, jonas).NotfallAsync(noah, A));
        await tx.RollbackAsync(A);
    }

    [Fact]
    public async Task Angaben_liegen_nur_verschluesselt_vor_und_Loeschen_entfernt_alle_Fassungen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var tx = await db.Database.BeginTransactionAsync(A);
        var derya = await PersonAsync(db, "derya.yilmaz");
        Profilangabe Hilft(string text) => new(Teilhabeart.Hilft, text, Teilhabesicht.Uebungsleitung);
        await Dienst(db, derya).SpeichernAsync(derya, [Hilft("Geheimwort eins")], [], true, A);
        await Dienst(db, derya).SpeichernAsync(derya, [Hilft("Geheimwort eins")], [], true, A);   // unverändert: keine neue Fassung
        await Dienst(db, derya).SpeichernAsync(derya, [Hilft("Geheimwort zwei")], [], true, A);

        var fassungen = await db.Q<Teilhabeangabe>().Where(a => a.PersonId == derya).ToListAsync(A);
        fassungen.Count.ShouldBe(2);
        fassungen.ShouldAllBe(a => !a.Geheimtext.Contains("Geheimwort"));
        (await Dienst(db, derya).ProfilAsync(derya, A)).Angaben.Single(a => a.Art == Teilhabeart.Hilft).Text.ShouldBe("Geheimwort zwei");

        // Löschen entfernt beide Fassungen
        await Dienst(db, derya).LoeschenAsync(derya, A);
        (await db.Q<Teilhabeangabe>().AnyAsync(a => a.PersonId == derya, A)).ShouldBeFalse();
        (await Dienst(db, derya).ProfilAsync(derya, A)).Angaben.ShouldAllBe(a => a.Text == "");
        await tx.RollbackAsync(A);
    }

    [Fact]
    public async Task Freigabe_wirkt_nur_solange_die_Person_in_der_Gruppe_aktiv_ist()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var tx = await db.Database.BeginTransactionAsync(A);
        var (kerstin, jonas) = (await PersonAsync(db, "kerstin.overbeck"), await PersonAsync(db, "jonas.brinkmann"));
        var noah = (await Dienst(db, kerstin).UebersichtAsync(A)).Personen.Single(p => p.Name == "Noah Overbeck").Id;
        var eJugend = (await Dienst(db, kerstin).ProfilAsync(noah, A)).Freigaben.Single(f => f.Gruppe == "Fußball E-Jugend").EinheitId;
        await Dienst(db, kerstin).SpeichernAsync(noah, [new(Teilhabeart.Hilft, "Pausen", Teilhabesicht.Uebungsleitung)], [eJugend], true, A);
        (await Dienst(db, jonas).NotfallAsync(noah, A)).Angaben.ShouldHaveSingleItem();

        var v = Vorgang.Neu("Gruppe gewechselt", Jetzt, Kanal.Startdaten);
        db.Add(v);
        db.Anwenden(Zeitachse.Setzen(await db.Q<Mitgliedschaft>().Where(m => m.PersonId == noah && m.EinheitId == eJugend).ToListAsync(A), null,
            Testdatenbank.Turniertag, null, v, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(A);
        await KeinZugriffAsync(() => Dienst(db, jonas).NotfallAsync(noah, A));
        await tx.RollbackAsync(A);
    }

    [Fact]
    public void Feldschutz_bindet_den_Wert_an_seine_Zeile_und_uebersteht_den_Schluesselwechsel()
    {
        byte[] alt = RandomNumberGenerator.GetBytes(32), neu = RandomNumberGenerator.GetBytes(32);
        var wert = new Feldschutz([alt]).Verschluesseln("Grüße", "a");
        new Feldschutz([alt]).Verschluesseln("Grüße", "a").ShouldNotBe(wert, "jedes Mal eine neue Nonce");
        new Feldschutz([alt, neu]).Entschluesseln(wert, "a").ShouldBe("Grüße");
        var bytes = Convert.FromBase64String(wert);
        bytes[^1] ^= 1;
        foreach (var (schutz, geheim, bindung) in new[] { (new Feldschutz([alt]), wert, "b"), (new Feldschutz([neu]), wert, "a"), (new Feldschutz([alt]), Convert.ToBase64String(bytes), "a"), (new Feldschutz([alt]), "kaputt", "a") })
        {
            Should.Throw<FachlicherFehler>(() => schutz.Entschluesseln(geheim, bindung)).Grundcode.ShouldBe("SCHUTZ_UNLESBAR");
        }
    }
}
