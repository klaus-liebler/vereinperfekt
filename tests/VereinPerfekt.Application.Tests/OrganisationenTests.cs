using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

/// <summary>Fremde Vereine und Firmen: Verwendung aus dem Modell, umbenennen (FA-232).</summary>
public class OrganisationenTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private OrganisationenDienst Dienst(PostgresDatenbank db, Guid wer) =>
        new(db, new FesteAusfuehrung(wer), new FesteZeit(new DateTimeOffset(Heute.ToDateTime(new(10, 0)), TimeSpan.Zero)), t.Dienst(db, wer, Heute));

    [Fact]
    public async Task Verwendung_zaehlt_und_Umbenennen_bleibt_eindeutig()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        await using var zurueck = await db.Database.BeginTransactionAsync(A);
        var d = Dienst(db, Demodaten.Vorfuehrperson);
        var liste = await d.ListeAsync(A);
        liste.ShouldNotBeEmpty();
        liste.ShouldContain(o => o.Verwendung.Count > 0);
        var (a, b) = (liste[0], liste[1]);
        (await Should.ThrowAsync<FachlicherFehler>(() => d.UmbenennenAsync(a.Id, b.Name.ToUpperInvariant(), null, A))).Grundcode.ShouldBe("SCHON_VORHANDEN");
        await d.UmbenennenAsync(a.Id, a.Name + " 1920 e. V.", "Auental", A);
        (await db.Q<Organisation>().SingleAsync(o => o.Id == a.Id, A)).Name.ShouldBe(a.Name + " 1920 e. V.");

        var lena = await db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == "Kemper" && n.Vorname == "Lena").Select(n => n.PersonId).SingleAsync(A);
        await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, lena).ListeAsync(A));
    }
}
