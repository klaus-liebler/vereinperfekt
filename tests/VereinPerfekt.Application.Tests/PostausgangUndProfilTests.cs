using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Application.Verein;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Domain.Personen;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Infrastructure.Startdaten;

namespace VereinPerfekt.Application.Tests;

public class PostausgangUndProfilTests(Testdatenbank t)
{
    private static readonly DateOnly Heute = new(2026, 12, 19);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static FesteZeit Zeit => new(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));

    private sealed class Zustellung(bool gelingt) : IZustellung
    {
        public string Name => "Test";

        public Task<(bool Erfolgreich, string? Bemerkung)> ZustellenAsync(Postausgangseintrag eintrag, CancellationToken abbruch = default) =>
            Task.FromResult<(bool, string?)>((gelingt, gelingt ? null : "abgelehnt"));
    }

    [Fact]
    public async Task Aufnahme_mit_Mail_stellt_Begruessung_ein_und_Versand_stellt_zu()
    {
        t.SicherstellenOderUeberspringen();
        Guid person;
        await using (var db = t.Neu())
        {
            var dienst = t.Dienst(db, Demodaten.Vorfuehrperson, Heute);
            (person, var schritte) = await dienst.AufnehmenAsync(new Aufnahme("Greta", "Postler", new(1990, 1, 1), Geschlecht.Weiblich, Heute,
                Mitgliedsstatus.Aktiv, [], "greta.postler@verein.example.org"), A);
            schritte.Meldung.ShouldContain("Postausgang");
        }

        await using (var db = t.Neu())
        {
            var eintrag = await db.Q<Postausgangseintrag>().SingleAsync(e => e.EmpfaengerPersonId == person, A);
            eintrag.Betreff.ShouldBe("Willkommen beim SC26 Greven");
            eintrag.Anlass.ShouldBe("Begrüßung");
            var p = new Postausgang(db, new FesteAusfuehrung(null, Kanal.Automatik), Zeit);
            (await p.VersendenAsync(new Zustellung(true), A)).ShouldBeGreaterThanOrEqualTo(1);
            (await p.VersendenAsync(new Zustellung(true), A)).ShouldBe(0);   // nichts doppelt
        }

        await using (var db = t.Neu())
        {
            var zeilen = await new Postausgang(db, new FesteAusfuehrung(Demodaten.Vorfuehrperson), Zeit).UebersichtAsync(A);
            zeilen.Single(z => z.Adresse == "greta.postler@verein.example.org").Stand.ShouldBe(Zustellstand.Zugestellt);
        }
    }

    [Fact]
    public async Task Postausgang_sieht_nur_die_Verwaltung()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var lena = await db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == "Kemper").Select(n => n.PersonId).SingleAsync(A);
        (await new Postausgang(db, new FesteAusfuehrung(lena), Zeit).DarfEinsehenAsync(A)).Erlaubt.ShouldBeFalse();
    }

    [Fact]
    public async Task Vereinsprofil_aendert_der_Vorstand_ab_Datum()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var ute = await db.Gueltig<Personenname>(Heute).Where(n => n.Nachname == "Hoffmann").Select(n => n.PersonId).SingleAsync(A);
        (await new VereinsprofilDienst(db, new FesteAusfuehrung(Demodaten.Vorfuehrperson), Zeit).DarfAendernAsync(A)).Grundcode.ShouldBe("NICHT_VORSTAND");
        var dienst = new VereinsprofilDienst(db, new FesteAusfuehrung(ute), Zeit);
        await dienst.AendernAsync(Vereinsart.Sport, 14, null, null, null, new(2027, 7, 1), A);
        (await dienst.ProfilAsync(Heute, A)).StimmrechtAb.ShouldBe(16);
        (await dienst.ProfilAsync(new(2027, 7, 1), A)).StimmrechtAb.ShouldBe(14);
    }
}
