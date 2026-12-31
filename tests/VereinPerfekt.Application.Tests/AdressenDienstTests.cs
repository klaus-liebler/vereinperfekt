using Microsoft.EntityFrameworkCore;
using Shouldly;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Turniere;
using VereinPerfekt.Domain.Veranstaltungen;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;
using Xunit;

namespace VereinPerfekt.Application.Tests;

/// <summary>Feste Adressen für Monitore und Felder (FA-901, FA-804).</summary>
public sealed class AdressenDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly Guid Leitung = Demodaten.Vorfuehrperson;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task CodeAsync(string code, Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode.ShouldBe(code);

    private async Task<Guid> TurnierAsync(PostgresDatenbank db, string name)
    {
        var leitung = t.Turniere(db, Leitung);
        var einheit = (await leitung.EinheitenZumLeitenAsync(A)).First(e => e.Name == "Fußball E-Jugend");
        return (await leitung.AnlegenAsync(new TurnierEntwurf(name, einheit.EinheitId, Testdatenbank.Turniertag, new TimeOnly(10, 0), "Halle", Regelwerk.Fussball, Felder: 3), A)).Wert;
    }

    [Fact]
    public async Task Adressen_stehen_mit_dem_Turnier_fest_und_bleiben_fuer_die_Turnierleitung_sichtbar()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var cup = await TurnierAsync(db, "Feste Adressen");
        var a = await t.Adressen(db, Leitung).AdressenAsync(cup, A);
        a.Monitorcode.ShouldNotBeNull().Length.ShouldBe(Turniercodes.Monitorlaenge);
        a.Feldsteuerung.Select(f => f.Feld).ShouldBe([1, 2, 3]);
        a.Feldsteuerung.Select(f => f.Pfad).Distinct().Count().ShouldBe(3);
        (await t.Adressen(db, Leitung).AdressenAsync(cup, A)).Feldsteuerung.ShouldBe(a.Feldsteuerung);

        var gast = t.Adressen(db, null);
        (await gast.MonitorAsync($" {a.Monitorcode.ToLowerInvariant()} ", A)).ShouldNotBeNull().ShouldSatisfyAllConditions(m => m.TurnierId.ShouldBe(cup), m => m.Felder.ShouldBe(3));
        (await gast.MonitorAsync("XXXXX", A)).ShouldBeNull();
        (await gast.AktuelleAsync(A)).ShouldContain(m => m.TurnierId == cup);
        // Der öffentliche Monitor-Code öffnet keine Spielsteuerung, und Gäste sehen die Feld-Links nicht
        (await t.Turniere(db, null).GeraetAsync(a.Monitorcode, Zugangslinkart.Feld, A)).ShouldBeNull();
        await CodeAsync("NICHT_ANGEMELDET", () => gast.AdressenAsync(cup, A));
        await CodeAsync("NICHT_ANGEMELDET", () => gast.FeldErneuernAsync(cup, 1, A));

        // In der Datenbank steht der Code nicht im Klartext
        var code = a.Feldsteuerung[0].Pfad["feld/".Length..];
        var link = await db.Q<Zugangslink>().AsNoTracking().SingleAsync(z => z.TurnierId == cup && z.Feld == 1, A);
        link.CodeHash.ShouldNotContain(code);
        link.CodeGeschuetzt.ShouldNotBeNull().ShouldNotContain(code);
    }

    [Fact]
    public async Task Neuer_Feld_Link_ersetzt_nur_den_alten_dieses_Felds()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var cup = await TurnierAsync(db, "Neuer Link");
        var dienst = t.Adressen(db, Leitung);
        var vorher = (await dienst.AdressenAsync(cup, A)).Feldsteuerung;
        await dienst.FeldErneuernAsync(cup, 2, A);
        var nachher = (await dienst.AdressenAsync(cup, A)).Feldsteuerung;
        nachher.Select(f => f.Pfad == vorher[f.Feld - 1].Pfad).ShouldBe([true, false, true]);

        var geraet = t.Turniere(db, null);
        (await geraet.GeraetAsync(vorher[1].Pfad["feld/".Length..], Zugangslinkart.Feld, A)).ShouldBeNull();
        (await geraet.GeraetAsync(nachher[1].Pfad["feld/".Length..], Zugangslinkart.Feld, A)).ShouldNotBeNull().Feld.ShouldBe(2);
        (await db.Q<Zugangslink>().AsNoTracking().SingleAsync(z => z.TurnierId == cup && z.BeendetDurchId != null, A)).CodeGeschuetzt.ShouldBeNull();
        await CodeAsync("UNBEKANNT", () => dienst.FeldErneuernAsync(cup, 4, A));
    }

    [Fact]
    public async Task Nach_dem_Turnier_raeumt_die_Automatik_die_Adressen_auf()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var cup = await TurnierAsync(db, "Aufräumen");
        var a = await t.Adressen(db, Leitung).AdressenAsync(cup, A);
        await t.Adressen(db, null, AdressenDienst.Nachlauftage).AufraeumenAsync(A);
        (await t.Adressen(db, null).MonitorAsync(a.Monitorcode!, A)).ShouldNotBeNull();

        var danach = t.Adressen(db, null, AdressenDienst.Nachlauftage + 1);
        (await danach.AufraeumenAsync(A)).ShouldBeGreaterThan(0);
        (await danach.AufraeumenAsync(A)).ShouldBe(0);
        (await danach.MonitorAsync(a.Monitorcode!, A)).ShouldBeNull();
        (await t.Turniere(db, null).GeraetAsync(a.Feldsteuerung[0].Pfad["feld/".Length..], Zugangslinkart.Feld, A)).ShouldBeNull();
        (await db.Q<Vorgang>().Where(v => v.Art == "Turnieradressen aufgeräumt").SingleAsync(A)).Kanal.ShouldBe(Kanal.Automatik);
        var leitung = t.Adressen(db, Leitung, AdressenDienst.Nachlauftage + 1);
        (await leitung.AdressenAsync(cup, A)).ShouldSatisfyAllConditions(x => x.Monitorcode.ShouldBeNull(), x => x.Feldsteuerung.ShouldBeEmpty());
        await CodeAsync("TURNIER_VORBEI", () => leitung.AnlegenAsync(cup, A));

        // Auf einen neuen Tag verschoben: Adressen lassen sich wieder anlegen
        await db.Q<Veranstaltung>().Where(v => v.Name == "Aufräumen").ExecuteUpdateAsync(x => x.SetProperty(v => v.ErsterTag, Testdatenbank.Turniertag.AddDays(30)), A);
        db.ChangeTracker.Clear();
        await leitung.AnlegenAsync(cup, A);
        (await leitung.AdressenAsync(cup, A)).ShouldSatisfyAllConditions(x => x.Monitorcode.ShouldNotBeNull(), x => x.Feldsteuerung.Count.ShouldBe(3));
    }
}
