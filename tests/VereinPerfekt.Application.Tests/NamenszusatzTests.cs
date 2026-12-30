using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Personen;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Gleiche Namen in Auswahlfeldern unterscheiden (FA-205).</summary>
public class NamenszusatzTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static NamenszusatzDienst Dienst(PostgresDatenbank db) => new(db, new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)));

    [Fact]
    public async Task Nur_gleiche_Namen_bekommen_Jahrgang_und_bei_gleichem_Jahrgang_den_Ort()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var kerne = await db.Gueltig<Personenkern>(Heute).Select(k => new { k.PersonId, k.Geburtsdatum.Year }).ToListAsync(A);
        var orte = await db.Gueltig<Haushaltsmitgliedschaft>(Heute).Join(db.Gueltig<Anschrift>(Heute), h => h.HaushaltId, a => a.HaushaltId, (h, a) => new { h.PersonId, a.Ort }).ToListAsync(A);
        var gleich = kerne.OrderByDescending(k => orte.Count(o => o.PersonId == k.PersonId) == 1).GroupBy(k => k.Year).First(g => g.Count() > 1).Take(2).ToList();
        var anders = kerne.First(k => k.Year != gleich[0].Year);

        var zwei = await Dienst(db).ZusaetzeAsync([(gleich[0].PersonId, "Kim Beispiel"), (anders.PersonId, "kim beispiel"), (gleich[1].PersonId, "Alex Muster")], A);
        zwei.Count.ShouldBe(2);   // Alex Muster gibt es nur einmal: kein Zusatz
        zwei[gleich[0].PersonId].ShouldBe($"Jahrgang {gleich[0].Year}");
        zwei[anders.PersonId].ShouldBe($"Jahrgang {anders.Year}");

        var zwillinge = await Dienst(db).ZusaetzeAsync([.. gleich.Select(k => (k.PersonId, "Kim Beispiel"))], A);
        zwillinge[gleich[0].PersonId].ShouldBe($"Jahrgang {gleich[0].Year}, {orte.First(o => o.PersonId == gleich[0].PersonId).Ort}");
    }

    [Fact]
    public async Task Dieselbe_Person_zweimal_und_unbekannte_Eintraege_stoeren_nicht()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ich = Guid.NewGuid();
        (await Dienst(db).ZusaetzeAsync([(ich, "Jugend"), (ich, "Jugend")], A)).ShouldBeEmpty();
        (await Dienst(db).ZusaetzeAsync([(ich, "Jugend"), (Guid.NewGuid(), "Jugend")], A)).ShouldBeEmpty();
    }
}
