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

        // Ohne Freigabe sieht die Übungsleitung keine Angaben, im Notfall aber die Kontakte (Grundsatz 4)
        await Dienst(db, kerstin).SpeichernAsync(noah, angaben, [], true, A);
        var ohne = (await Dienst(db, jonas).GruppeAsync(eJugend, A)).Hinweise;
        ohne.Count.ShouldBe(4, "alle aktiven Mitglieder, damit die Liste niemanden markiert");
        ohne.ShouldAllBe(h => h.Angaben.Count == 0 && !h.HatNotfallhinweise);
        var nurKontakte = await Dienst(db, jonas).NotfallAsync(noah, A);
        nurKontakte.Hinweise.Angaben.ShouldBeEmpty();
        nurKontakte.Kontakte.Select(k => k.Name).ShouldBe(["Kerstin Overbeck"]);

        await Dienst(db, kerstin).SpeichernAsync(noah, angaben, [eJugend], true, A);
        var hinweis = (await Dienst(db, jonas).GruppeAsync(eJugend, A)).Hinweise.Single(h => h.PersonId == noah);
        hinweis.Angaben.Select(a => a.Text).ShouldBe(["Wechsel ankündigen"]);
        hinweis.HatNotfallhinweise.ShouldBeTrue();
        (await Dienst(db, jonas).NotfallAsync(noah, A)).Hinweise.Angaben.Select(a => a.Text).ShouldBe(["Wechsel ankündigen", "Notfallset im Rucksack"]);
        (await Dienst(db, petra).AlleAsync(A)).Single(h => h.PersonId == noah).Angaben.Select(a => a.Text).ShouldBe(["Wechsel ankündigen", "Bildkarten"]);

        // Vorstand, andere Eltern und nicht Angemeldete haben keinen Zugriff
        await KeinZugriffAsync(() => Dienst(db, ute).GruppeAsync(eJugend, A));
        await KeinZugriffAsync(() => Dienst(db, ute).AlleAsync(A));
        await KeinZugriffAsync(() => Dienst(db, ute).NotfallAsync(noah, A));
        await KeinZugriffAsync(() => Dienst(db, anna).ProfilAsync(noah, A));
        await KeinZugriffAsync(() => Dienst(db, jonas).SpeichernAsync(noah, [], [], true, A));
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, null).UebersichtAsync(A))).Grundcode.ShouldBe("NICHT_ANGEMELDET");

        var profil = await Dienst(db, kerstin).ProfilAsync(noah, A);
        profil.Zugriffe.Select(z => (z.Wer, z.Art)).ShouldBe([("Jonas Brinkmann", Zugriffsart.Notfall), ("Jonas Brinkmann", Zugriffsart.Hinweise),
            ("Jonas Brinkmann", Zugriffsart.Notfall), ("Petra Lohmann", Zugriffsart.Hinweise)], ignoreOrder: true);

        // Freigabe zurücknehmen
        await Dienst(db, kerstin).SpeichernAsync(noah, [], [], false, A);
        (await Dienst(db, jonas).NotfallAsync(noah, A)).Hinweise.Angaben.ShouldBeEmpty();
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
        (await Dienst(db, jonas).NotfallAsync(noah, A)).Hinweise.Angaben.ShouldHaveSingleItem();

        var v = Vorgang.Neu("Gruppe gewechselt", Jetzt, Kanal.Startdaten);
        db.Add(v);
        db.Anwenden(Zeitachse.Setzen(await db.Q<Mitgliedschaft>().Where(m => m.PersonId == noah && m.EinheitId == eJugend).ToListAsync(A), null,
            Testdatenbank.Turniertag, null, v, Erfassungsart.AenderungAbDatum));
        await db.SaveChangesAsync(A);
        await KeinZugriffAsync(() => Dienst(db, jonas).NotfallAsync(noah, A));
        await tx.RollbackAsync(A);
    }

    [Fact]
    public async Task Im_Notfall_erscheinen_alle_Kontakte_gesperrte_zuletzt_und_ohne_Nummer()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var tx = await db.Database.BeginTransactionAsync(A);
        var (nina, derya) = (await PersonAsync(db, "nina.rolfes"), await PersonAsync(db, "derya.yilmaz"));
        var emir = (await Dienst(db, derya).UebersichtAsync(A)).Personen.Single(p => p.Name == "Emir Yilmaz").Id;
        (await Dienst(db, nina).NotfallAsync(emir, A)).Kontakte.Select(k => (k.Name, k.Bezug, k.Nummern.Count))
            .ShouldBe([("Derya Yilmaz", "alleiniges Sorgerecht", 1), ("Anna Brinkmann", "Notfallkontakt", 1), ("Tim Rensing", "Begleitperson", 1)]);

        // Abholverbot: Nummer bleibt. Kontakt- oder Auskunftssperre: Name und Warnung, die Nummer verlässt den Dienst nicht.
        foreach (var (art, nummern) in new[] { (Domain.Personen.Sperrart.Abholverbot, 1), (Domain.Personen.Sperrart.Kontaktsperre, 0), (Domain.Personen.Sperrart.Auskunftssperre, 0) })
        {
            await tx.CreateSavepointAsync("sperre", A);
            var v = Vorgang.Neu("Sperre eingetragen", Jetzt, Kanal.Startdaten);
            db.Add(v);
            db.Add(Zeitachse.Erfassen(new Domain.Personen.Sperre { KindId = emir, GesperrtePersonId = derya, Art = art }, Testdatenbank.Turniertag, null, v));
            await db.SaveChangesAsync(A);
            var letzter = (await Dienst(db, nina).NotfallAsync(emir, A)).Kontakte[^1];
            (letzter.Name, letzter.Sperren.Single(), letzter.Nummern.Count, letzter.OhneNummer).ShouldBe(("Derya Yilmaz", art, nummern, nummern == 0));
            await tx.RollbackToSavepointAsync("sperre", A);
            db.ChangeTracker.Clear();
        }

        await tx.RollbackAsync(A);
    }

    [Fact]
    public async Task Notfallplan_und_Offlinepaket_nur_mit_Freigabe_und_immer_protokolliert()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var tx = await db.Database.BeginTransactionAsync(A);
        var (nina, derya, ute, jonas) = (await PersonAsync(db, "nina.rolfes"), await PersonAsync(db, "derya.yilmaz"), await PersonAsync(db, "ute.hoffmann"),
            await PersonAsync(db, "jonas.brinkmann"));
        var emir = (await Dienst(db, derya).UebersichtAsync(A)).Personen.Single(p => p.Name == "Emir Yilmaz").Id;
        byte[] pdf = [.. "%PDF-1.7 Geheimplan"u8];
        async Task AbgelehntAsync(string code, Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode.ShouldBe(code);
        await AbgelehntAsync("EINWILLIGUNG_FEHLT", () => Dienst(db, derya).PlanHinzufuegenAsync(emir, null, pdf, false, A));
        await AbgelehntAsync("PLAN_UNGUELTIG", () => Dienst(db, derya).PlanHinzufuegenAsync(emir, null, [.. "<html>"u8], true, A));
        await AbgelehntAsync("PLAN_UNGUELTIG", () => Dienst(db, derya).PlanHinzufuegenAsync(emir, null, [.. pdf, .. new byte[Teilhaberegeln.PlanBytesHoechstens]], true, A));
        await AbgelehntAsync("KEIN_ZUGRIFF", () => Dienst(db, nina).PlanHinzufuegenAsync(emir, null, pdf, true, A));
        await Dienst(db, derya).PlanHinzufuegenAsync(emir, "Plan vom Arzt", pdf, true, A);

        var plan = await db.Q<Notfallplan>().SingleAsync(p => p.PersonId == emir, A);
        System.Text.Encoding.Latin1.GetString(plan.Geheiminhalt).ShouldNotContain("Geheimplan");
        plan.Geheimtext.ShouldNotContain("Arzt");
        (await Dienst(db, nina).NotfallAsync(emir, A)).Plaene.Single().Bezeichnung.ShouldBe("Plan vom Arzt");
        (await Dienst(db, nina).PlanOeffnenAsync(plan.Id, A)).Inhalt.ShouldBe(pdf);
        await KeinZugriffAsync(() => Dienst(db, ute).PlanOeffnenAsync(plan.Id, A));
        await KeinZugriffAsync(() => Dienst(db, jonas).PlanOeffnenAsync(plan.Id, A));

        var gruppe = (await Dienst(db, nina).UebersichtAsync(A)).Gruppen.Single().Id;
        await KeinZugriffAsync(() => Dienst(db, ute).OfflineAsync(gruppe, 3, A));
        await AbgelehntAsync("DAUER_UNGUELTIG", () => Dienst(db, nina).OfflineAsync(gruppe, 13, A));
        var paket = await Dienst(db, nina).OfflineAsync(gruppe, 3, A);
        (paket.Bis, paket.FuerPersonId).ShouldBe((Jetzt.AddHours(3), nina));
        paket.Personen.Count.ShouldBe(3);
        var mitnahme = paket.Personen.Single(p => p.Auskunft.Hinweise.PersonId == emir);
        mitnahme.Auskunft.Hinweise.Angaben.ShouldContain(a => a.Art == Teilhabeart.Notfall);
        mitnahme.Plaene.Single().Inhalt.ShouldBe(pdf);
        paket.Personen.Where(p => p != mitnahme).ShouldAllBe(p => p.Plaene.Count == 0 && p.Auskunft.Hinweise.Angaben.Count == 0);

        // Ohne Freigabe bleiben nur die Kontakte, auch offline
        await Dienst(db, derya).SpeichernAsync(emir, [], [], false, A);
        await KeinZugriffAsync(() => Dienst(db, nina).PlanOeffnenAsync(plan.Id, A));
        (await Dienst(db, nina).OfflineAsync(gruppe, 3, A)).Personen.ShouldAllBe(p => p.Plaene.Count == 0 && p.Auskunft.Hinweise.Angaben.Count == 0);

        (await Dienst(db, derya).PlanOeffnenAsync(plan.Id, A)).Bezeichnung.ShouldBe("Plan vom Arzt");
        var profil = await Dienst(db, derya).ProfilAsync(emir, A);
        profil.Zugriffe.Select(z => z.Art).ShouldBe([Zugriffsart.Notfall, Zugriffsart.Notfall, Zugriffsart.Offline, Zugriffsart.Offline], ignoreOrder: true);
        await Dienst(db, derya).PlanLoeschenAsync(emir, plan.Id, A);
        (await db.Q<Notfallplan>().AnyAsync(p => p.PersonId == emir, A)).ShouldBeFalse();
        await tx.RollbackAsync(A);
    }

    [Fact]
    public async Task Zugriffsprotokoll_wird_nach_der_Frist_geloescht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var tx = await db.Database.BeginTransactionAsync(A);
        var (nina, derya) = (await PersonAsync(db, "nina.rolfes"), await PersonAsync(db, "derya.yilmaz"));
        var emir = (await Dienst(db, derya).UebersichtAsync(A)).Personen.Single(p => p.Name == "Emir Yilmaz").Id;
        TeilhabeDienst Vor(int tage) => new(db, new FesteAusfuehrung(nina), new FesteZeit(Jetzt.AddDays(-tage)), Testdatenbank.Feldschutz);
        await Vor(366).NotfallAsync(emir, A);
        await Vor(364).NotfallAsync(emir, A);
        var alterVorgang = await db.Q<Teilhabezugriff>().Where(z => z.PersonId == emir).OrderBy(z => z.Vorgang.Zeitpunkt).Select(z => z.VorgangId).FirstAsync(A);
        db.ChangeTracker.Clear();

        (await Dienst(db, null).AlteZugriffeLoeschenAsync(A)).ShouldBe(1);
        (await Dienst(db, derya).ProfilAsync(emir, A)).Zugriffe.ShouldHaveSingleItem();
        (await db.Q<Vorgang>().AnyAsync(v => v.Id == alterVorgang, A)).ShouldBeFalse();
        (await Dienst(db, null).AlteZugriffeLoeschenAsync(A)).ShouldBe(0);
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
