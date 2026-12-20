using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Termine;
using VereinPerfekt.Domain.Antraege;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Gäste und Probetraining (UC-206): Anträge erscheinen von selbst, Rechte, Zählung, Löschen.</summary>
public class GastDienstTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Start = Testdatenbank.Turniertag;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private async Task<GastDienst> DienstAsync(PostgresDatenbank db, string kennung, DateOnly tag)
    {
        var person = await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        return new(db, new FesteAusfuehrung(person), new FesteZeit(new(tag.ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero)), t.Turniere(db, person));
    }

    private static async Task<string?> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public async Task Antrag_mit_Probetraining_steht_am_Termin_Besuche_zaehlen_und_verschwinden_mit_der_Frist()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var tx = await db.Database.BeginTransactionAsync(A);
        var team = await db.Gueltig<Einheitsangaben>(Start).Where(e => e.Name == "Inklusionsteam Fußball").Select(e => e.EinheitId).SingleAsync(A);
        var regel = await db.Q<Regeltermin>().Where(r => r.EinheitId == team).Select(r => r.Id).SingleAsync(A);
        DateOnly[] tage = [Start.AddDays(10), Start.AddDays(17), Start.AddDays(24)];
        Terminschluessel Am(int i) => new(regel, tage[i]);

        // Vorher nur ansehen; andere sehen nichts
        var vorab = await DienstAsync(db, "nina.rolfes", Start);
        var ansicht = (await vorab.AnsichtAsync(Am(0), A))!;
        (ansicht.Erfassen.Grundcode, ansicht.Gaeste.Single().Name, ansicht.Gaeste.Single().Besuche).ShouldBe(("NOCH_NICHT", "Finn Gerdes", 0));
        (await GrundcodeAsync(() => vorab.SpeichernAsync(Am(0), [], "Max", null, A))).ShouldBe("NOCH_NICHT");
        var fremd = await DienstAsync(db, "derya.yilmaz", tage[0]);
        (await fremd.AnsichtAsync(Am(0), A)).ShouldBeNull();
        await Should.ThrowAsync<FachlicherFehler>(() => fremd.SpeichernAsync(Am(0), [], "Max", null, A));

        for (var i = 0; i < tage.Length; i++)
        {
            var nina = await DienstAsync(db, "nina.rolfes", tage[i]);
            var finn = (await nina.AnsichtAsync(Am(i), A))!.Gaeste.Single(g => g.AusAntrag);
            finn.Nachfragen.ShouldBeFalse();
            await nina.SpeichernAsync(Am(i), [finn.Id], i == 0 ? " Max Probe " : null, i == 0 ? "0171 0000000" : null, A);
            db.ChangeTracker.Clear();
        }

        var leitung = await DienstAsync(db, "nina.rolfes", tage[2]);
        var liste = (await leitung.AnsichtAsync(Am(2), A))!.Gaeste;
        liste.Select(g => (g.Name, g.Besuche, g.Da, g.Nachfragen)).ShouldBe([("Finn Gerdes", 3, true, true), ("Max Probe", 1, false, false)]);
        (await db.Q<Gast>().CountAsync(g => g.MitgliedsantragId != null, A)).ShouldBe(1, "derselbe Gast, nicht je Termin ein neuer");
        (await GrundcodeAsync(() => leitung.SpeichernAsync(Am(2), [Guid.NewGuid()], null, null, A))).ShouldBe("GAST_UNBEKANNT");

        // Doch nicht da gewesen: Max hat keinen Besuch mehr und verschwindet samt Namen
        await leitung.SpeichernAsync(Am(0), [liste[0].Id], null, null, A);
        (await db.Q<Gast>().CountAsync(g => g.Name != null, A)).ShouldBe(0);

        // Antrag entschieden: kein Gast mehr, an alten Terminen bleibt der Eintrag
        var v = Vorgang.Neu("Antrag abgelehnt", new(Start.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero), Kanal.Startdaten);
        var entscheidung = new Antragsentscheidung { MitgliedsantragId = await db.Q<Gast>().Select(g => g.MitgliedsantragId!.Value).SingleAsync(A) };
        entscheidung.Durch(v);
        db.AddRange(v, entscheidung);
        await db.SaveChangesAsync(A);
        (await leitung.AnsichtAsync(Am(2), A))!.Gaeste.ShouldHaveSingleItem();
        (await leitung.AnsichtAsync(new(regel, Start.AddDays(31)), A))!.Gaeste.ShouldBeEmpty();

        (await (await DienstAsync(db, "nina.rolfes", tage[2].AddDays(90))).AlteLoeschenAsync(A)).ShouldBe(2);
        (await db.Q<Gast>().CountAsync(A)).ShouldBe(1);
        (await (await DienstAsync(db, "nina.rolfes", tage[2].AddDays(91))).AlteLoeschenAsync(A)).ShouldBe(1);
        (await db.Q<Gast>().CountAsync(A)).ShouldBe(0);
    }
}
