using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Auszahlungen von Zahlungsanbieter und Kartengerät (FA-322): Einnahmen zählen nur einmal, die Gebühr ist eine Ausgabe.</summary>
public class GeldtransitTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public void Vorschlag_nimmt_ganze_Tage_und_uebliche_Gebuehren()
    {
        static Transitposten P(int tag, long cent, string quelle = "Kartengerät") => new(Ids.Neu(), new(2036, 5, tag), cent, quelle, 1);
        Transitposten a = P(1, 1000), b = P(1, 2000), c = P(2, 5000), d = P(3, 700), m = P(1, 5000, "Mollie");
        // Am selben Tag entscheidet die Id; hier zählt nur, welche Zahlungen gewählt sind
        (a, b) = a.ZahlungId < b.ZahlungId ? (a, b) : (a with { ZahlungId = b.ZahlungId }, b with { ZahlungId = a.ZahlungId });
        IReadOnlyList<Guid>? Suche(long cent, int tag, params Transitposten[] p) => Transitregeln.Vorschlagen(cent, new(2036, 5, tag), p)?.Zahlungen;

        Suche(8000, 3, a, b, c, d).ShouldBe([a.ZahlungId, b.ZahlungId, c.ZahlungId]);   // genau aufgegangen
        Suche(7850, 3, a, b, c, d).ShouldBe([a.ZahlungId, b.ZahlungId, c.ZahlungId]);   // 1,50 Euro Gebühr
        Suche(5000, 3, a, b, c, d).ShouldBe([c.ZahlungId]);                             // nur der zweite Tag
        Suche(1000, 3, a, b).ShouldBe([a.ZahlungId]);                                   // mitten am Tag abgeschnitten
        Suche(4950, 3, m, a).ShouldBe([m.ZahlungId]);                                   // Quellen werden nicht gemischt
        Suche(8000, 1, a, b, c).ShouldBeNull();                                         // Zahlungen nach dem Buchungstag
        Suche(4000, 3, m).ShouldBeNull();                                               // 20 Prozent behält niemand ein
        Suche(-1000, 3, a, P(2, -1000)).ShouldNotBeNull().Count.ShouldBe(1);            // Rückbuchung
        Transitregeln.Vorschlagen(4950, new(2036, 5, 1), [m])!.Text.ShouldBe("Auszahlung Mollie, 1 Zahlung, 0,50 € Gebühr");
    }

    [Fact]
    public async Task Auszahlung_zaehlt_nicht_doppelt_und_bucht_die_Gebuehr()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var zeit = new FesteZeit(new DateTimeOffset(2036, 6, 1, 10, 0, 0, TimeSpan.Zero));
        async Task<(BuchhaltungsDienst Buch, GeldtransitDienst Transit, KontoauszugDienst Auszug)> Dienste(string kennung)
        {
            var wer = new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A));
            var buch = new BuchhaltungsDienst(db, wer, zeit);
            return (buch, new(db, wer, zeit, buch), new(db, wer, zeit, new ZahlungsDienst(db, wer, zeit, new Postausgang(db, wer, zeit))));
        }

        var (buch, transit, auszug) = await Dienste("bernd.albers");
        var (_, lesend, _) = await Dienste("ute.hoffmann");
        var (_, fremd, _) = await Dienste("lena.kemper");
        var vorgang = db.NeuerVorgang("Test", new FesteAusfuehrung(null), zeit);
        var person = await db.Q<Zugang>().Where(z => z.Kennung == "lena.kemper").Select(z => z.PersonId).SingleAsync(A);
        var nummer = 990000;
        Guid Zahlung(int tag, long cent, Onlinezahlart? online = null)
        {
            var f = new Forderung { Nummer = ++nummer, ZahlerPersonId = person, Faellig = new(2036, 5, tag) };
            f.Durch(vorgang);
            db.AddRange(f, new Forderungsposition { ForderungId = f.Id, PersonId = person, Art = Positionsart.Grundbeitrag, BetragCent = Math.Abs(cent), Text = "Grundbeitrag" });
            var o = online is { } art ? new Onlinezahlung { ForderungId = f.Id, Zahlart = art, Anbieter = "Mollie", Referenz = $"tr_{nummer}", BetragCent = Math.Abs(cent) } : null;
            if (o is not null)
            {
                o.AngelegtVon(vorgang);
                db.Add(o);
            }

            var z = new Zahlung { ForderungId = f.Id, Art = o is null ? Zahlungsart.Karte : Zahlungsart.Online, BetragCent = cent, Buchungstag = new(2036, 5, tag), OnlinezahlungId = o?.Id };
            z.Durch(vorgang);
            db.Add(z);
            return z.Id;
        }

        var ausz = new Kontoauszug { Iban = "DE89370400440532013000", Kennung = "transit", Bis = new(2036, 5, 31) };
        ausz.Durch(vorgang);
        db.Add(ausz);
        Guid Umsatz(int tag, long cent, string name)
        {
            var u = new Kontoumsatz { KontoauszugId = ausz.Id, Buchungstag = new(2036, 5, tag), BetragCent = cent, Gegenname = name, GegenIban = name == "Mollie B.V." ? "NL91ABNA0417164300" : null, Verwendungszweck = "Auszahlung" };
            db.Add(u);
            return u.Id;
        }

        Guid k1 = Zahlung(1, 1200), k2 = Zahlung(1, 800), o1 = Zahlung(2, 2500, Onlinezahlart.Wero), o2 = Zahlung(2, 2500, Onlinezahlart.Karte), pp = Zahlung(2, 900, Onlinezahlart.PayPal);
        Guid mollie = Umsatz(5, 4920, "Mollie B.V."), geraet = Umsatz(6, 2600, "Terminaldienst"), miete = Umsatz(6, 2000, "Hausmeister");
        await db.SaveChangesAsync(A);

        var a = await lesend.AnsichtAsync(A);
        a.Unterwegs.Where(p => p.Tag.Year == 2036).GroupBy(p => p.Quelle).ToDictionary(g => g.Key, g => g.Sum(p => p.BetragCent)).ShouldBe(new Dictionary<string, long> { ["Kartengerät"] = 2000, ["Mollie"] = 5000, ["PayPal"] = 900 }, ignoreOrder: true);
        a.Vorschlaege[mollie].Zahlungen.ShouldBe([o1, o2], ignoreOrder: true);
        a.Vorschlaege.ShouldNotContainKey(miete);   // gleicher Betrag, aber nichts deutet auf eine Auszahlung
        (await GrundcodeAsync(() => fremd.AnsichtAsync(A))).ShouldBe("KEINE_KASSE");
        (await GrundcodeAsync(() => lesend.ZuordnenAsync(mollie, [o1, o2], a.Gebuehr, A))).ShouldBe("NICHT_KASSENWART");

        var vorher = await buch.JahrAsync(2036, A);
        (await GrundcodeAsync(() => transit.ZuordnenAsync(mollie, [o1, o2], null, A))).ShouldBe("KATEGORIE_FEHLT");
        (await GrundcodeAsync(() => transit.ZuordnenAsync(mollie, [], a.Gebuehr, A))).ShouldBe("ZAHLUNG_ZUGEORDNET");
        await transit.ZuordnenAsync(mollie, [o1, o2], a.Gebuehr, A);
        var nachher = await buch.JahrAsync(2036, A);
        nachher.Zeilen.Sum(z => z.EinnahmenCent).ShouldBe(vorher.Zeilen.Sum(z => z.EinnahmenCent));
        nachher.Zeilen.Single(z => z.Kategorie == "Bankgebühren").AusgabenCent.ShouldBe(-80);
        (vorher.UnterwegsCent - nachher.UnterwegsCent).ShouldBe(5000);
        (await auszug.AnsichtAsync(true, A)).Umsaetze.Single(u => u.Umsatz.Id == mollie).RestCent.ShouldBe(0);
        (await GrundcodeAsync(() => transit.ZuordnenAsync(geraet, [o1, k1], a.Gebuehr, A))).ShouldBe("ZAHLUNG_ZUGEORDNET");

        // Das Gerät hat auch Verkäufe außerhalb des Programms abgerechnet: Der Rest bleibt offen und wird gewöhnlich gebucht
        await transit.ZuordnenAsync(geraet, [k1, k2], null, A);
        (await auszug.AnsichtAsync(false, A)).Umsaetze.Single(u => u.Umsatz.Id == geraet).RestCent.ShouldBe(600);

        // Dasselbe Gegenkonto wird wiedererkannt; die Gebühr ist kein Vorbild für den nächsten Eingang
        var naechste = Umsatz(9, 900, "Mollie B.V.");
        await db.SaveChangesAsync(A);
        (await transit.AnsichtAsync(A)).Vorschlaege[naechste].Zahlungen.ShouldBe([pp]);
        (await auszug.AnsichtAsync(false, A)).Umsaetze.Single(u => u.Umsatz.Id == naechste).Zuletzt.ShouldBeNull();

        // Lösen hebt auch die Gebühr auf, die Zahlungen bleiben
        await transit.LoesenAsync(mollie, A);
        (await buch.JahrAsync(2036, A)).ShouldSatisfyAllConditions(j => j.Zeilen.Single(z => z.Kategorie == "Bankgebühren").AusgabenCent.ShouldBe(0), j => j.UnterwegsCent.ShouldBe(vorher.UnterwegsCent - 2000));
        (await auszug.AnsichtAsync(false, A)).Umsaetze.Single(u => u.Umsatz.Id == mollie).RestCent.ShouldBe(4920);
        (await GrundcodeAsync(() => transit.LoesenAsync(mollie, A))).ShouldBe("ZUORDNUNG_UNBEKANNT");
        await transit.ZuordnenAsync(mollie, [o1, o2], a.Gebuehr, A);
    }
}
