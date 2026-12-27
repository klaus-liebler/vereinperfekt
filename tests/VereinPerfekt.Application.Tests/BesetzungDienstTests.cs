using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Besetzung und Probenplan am Beispiel der E-Jugend. Jeder Test läuft in einer Transaktion, die er nicht abschließt.</summary>
public class BesetzungDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Tag = Testdatenbank.Turniertag.AddDays(10);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private async Task<BesetzungDienst> DienstAsync(PostgresDatenbank db, string kennung)
    {
        var person = await PersonAsync(db, kennung);
        return new(db, new FesteAusfuehrung(person), new LaufendeZeit(), t.Turniere(db, person));
    }

    private async Task<AnwesenheitDienst> AnwesenheitAsync(PostgresDatenbank db, string kennung)
    {
        var person = await PersonAsync(db, kennung);
        var (ausfuehrung, zeit) = (new FesteAusfuehrung(person), new LaufendeZeit());
        return new(db, ausfuehrung, zeit, t.Turniere(db, person), t.Auswaerts(db, person), new Postausgang(db, ausfuehrung, zeit));
    }

    [Fact]
    public async Task Probe_laedt_nur_die_Gebrauchten_ein_und_die_Zweitbesetzung_erfaehrt_von_der_Absage()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var gruppe = await db.Gueltig<Einheitsangaben>(Tag).Where(e => e.Name == "Fußball E-Jugend").Select(e => e.EinheitId).SingleAsync(A);
        var termin = new Terminschluessel(await db.Q<Regeltermin>().Where(r => r.EinheitId == gruppe).Select(r => r.Id).SingleAsync(A), Tag);
        var noah = await db.Gueltig<Personenname>(Tag).Where(n => n.Vorname == "Noah").Select(n => n.PersonId).SingleAsync(A);
        var dienst = await DienstAsync(db, "jonas.brinkmann");
        var mutter = await AnwesenheitAsync(db, "kerstin.overbeck");
        var leitung = await AnwesenheitAsync(db, "jonas.brinkmann");
        (await GrundcodeAsync(async () => await (await DienstAsync(db, "kerstin.overbeck")).AnsichtAsync(gruppe, A))).ShouldBe("KEINE_GRUPPENLEITUNG");

        await dienst.PostenAnlegenAsync(gruppe, "Räuber\r\nKasper\n räuber \n", A);
        await dienst.AbschnitteAnlegenAsync(gruppe, "1. Szene\n2. Szene\nFinale", A);
        var a = await dienst.AnsichtAsync(gruppe, A);
        a.Posten.Select(p => p.Name).ShouldBe(["Kasper", "Räuber", "Tor"]);
        a.Abschnitte.Select(x => x.Titel).ShouldBe(["1. Szene", "2. Szene", "Finale"]);
        var (kasper, raeuber) = (a.Posten[0].Id, a.Posten[1].Id);
        var mats = await db.Gueltig<Personenname>(Tag).Where(n => n.Vorname == "Mats").Select(n => n.PersonId).SingleAsync(A);
        var andere = a.Mitglieder.Where(m => m.PersonId != noah).Select(m => m.PersonId).OrderByDescending(m => m == mats).ToList();   // zuerst Mats, dessen Eltern erfasst sind
        (await GrundcodeAsync(async () => await dienst.BesetzenAsync(raeuber, await PersonAsync(db, "kerstin.overbeck"), Besetzungsart.Erstbesetzung, A))).ShouldBe("KEIN_MITGLIED");
        await dienst.BesetzenAsync(raeuber, noah, Besetzungsart.Erstbesetzung, A);
        await dienst.BesetzenAsync(raeuber, andere[0], Besetzungsart.Zweitbesetzung, A);
        await dienst.BesetzenAsync(kasper, andere[1], Besetzungsart.Erstbesetzung, A);
        await dienst.AbschnittBesetzenAsync(a.Abschnitte[0].Id, [raeuber], A);
        await dienst.AbschnittBesetzenAsync(a.Abschnitte[1].Id, [kasper], A);

        async Task<List<Guid>> EingeladenAsync() => (await leitung.TeilnahmeAsync(termin, A)).Liste.Where(z => z.Rolle == Anwesenheitsrolle.Teilnehmend).Select(z => z.PersonId).ToList();
        var alle = await EingeladenAsync();
        await dienst.PlanenAsync(termin, [a.Abschnitte[0].Id], A);
        (await EingeladenAsync()).ShouldBe([noah, andere[0]], ignoreOrder: true);
        (await mutter.TeilnahmeAsync(termin, A)).Meine.ShouldHaveSingleItem();

        // Nur für die 2. Szene wird Noah nicht gebraucht; das Finale braucht alle
        await dienst.PlanenAsync(termin, [a.Abschnitte[1].Id], A);
        (await mutter.TeilnahmeAsync(termin, A)).Meine.ShouldBeEmpty();
        (await GrundcodeAsync(() => mutter.AntwortenAsync(termin, noah, Antwort.Absage, null, A))).ShouldBe("KEINE_BEFUGNIS");
        await dienst.PlanenAsync(termin, [a.Abschnitte[1].Id, a.Abschnitte[2].Id], A);
        (await EingeladenAsync()).ShouldBe(alle, ignoreOrder: true);

        // Absage der Erstbesetzung: Hinweis an die Familie der Zweitbesetzung, ohne Namen
        await dienst.PlanenAsync(termin, [a.Abschnitte[0].Id], A);
        Task<List<string>> HinweiseAsync() => db.Q<Postausgangseintrag>().Where(e => e.Anlass == "Besetzung" && e.Weg == Zustellweg.Mail).Select(e => e.Text).ToListAsync(A);
        await mutter.AntwortenAsync(termin, noah, Antwort.Absage, null, A);
        var hinweise = await HinweiseAsync();
        hinweise.ShouldNotBeEmpty();
        hinweise.ShouldAllBe(h => !h.Contains("Noah"));
        var probe = await dienst.ProbeAsync(termin, A);
        (probe.Alle, probe.Posten.Single().Offen, probe.Posten.Single().Personen.Single(p => p.PersonId == noah).Abgesagt).ShouldBe((false, false, true));

        // Gestrichene Posten laden niemanden mehr ein; der Abschnitt braucht dann wieder alle
        await dienst.PostenStreichenAsync(raeuber, A);
        (await dienst.ProbeAsync(termin, A)).Alle.ShouldBeTrue();
    }
}
