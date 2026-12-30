using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Application.Versammlungen;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;
using VereinPerfekt.Infrastructure.Dokumente;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>
/// Jahresabschluss und Kassenprüfung (Modul 22). Ein Abschluss gilt auch für alle früheren Jahre der gemeinsamen Testdatenbank, deshalb spielt alles im
/// Jahr 2021, vor den Jahren der anderen Tests.
/// </summary>
public class KassenpruefungTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private static readonly FesteZeit Zeit = new(new DateTimeOffset(2022, 3, 1, 10, 0, 0, TimeSpan.Zero));

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    private static async Task<(BuchhaltungsDienst Buch, PruefungsDienst Pruefung)> DiensteAsync(PostgresDatenbank db, string kennung)
    {
        var wer = new FesteAusfuehrung(await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A));
        var buch = new BuchhaltungsDienst(db, wer, Zeit);
        return (buch, new(db, wer, Zeit, buch, new Postausgang(db, wer, Zeit), new PdfErzeuger()));
    }

    private static Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) => db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static async Task<Guid> UmsatzAsync(PostgresDatenbank db, DateOnly tag, long cent, string zweck)
    {
        var auszug = new Kontoauszug { Iban = "DE00TEST", Kennung = zweck, Bis = tag };
        auszug.Durch(db.NeuerVorgang("Test", new FesteAusfuehrung(null), Zeit));
        var u = new Kontoumsatz { KontoauszugId = auszug.Id, Buchungstag = tag, BetragCent = cent, Verwendungszweck = zweck };
        db.AddRange(auszug, u);
        await db.SaveChangesAsync(A);
        return u.Id;
    }

    [Fact]
    public async Task Pruefen_abschliessen_und_berichten()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (buch, kasse) = await DiensteAsync(db, "bernd.albers");
        var (_, vorstand) = await DiensteAsync(db, "ute.hoffmann");
        var (prueferBuch, pruefer) = await DiensteAsync(db, "guenter.bussmann");
        var (_, trainerin) = await DiensteAsync(db, "lena.kemper");
        var kategorie = (await buch.KategorienAsync(false, A)).Single(k => k.Name == "Wareneinkauf").Id;

        // 2021: große glatte Ausgabe ohne Beleg vom Konto, hohe Bareinnahme, kleine Ausgabe mit Beleg
        var gross = await UmsatzAsync(db, new(2021, 5, 3), -200_000, "Großeinkauf 2021");
        await buch.UmsatzBuchenAsync(gross, new(kategorie), null, null, A);
        var offen = await UmsatzAsync(db, new(2021, 12, 30), -1_234, "Nachzügler 2021");
        await buch.KasseAnlegenAsync("Prüfkasse", A);
        var bar = (await buch.KassenAsync(A)).Single(k => k.Name == "Prüfkasse").Id;
        await buch.BarBuchenAsync(bar, new(2021, 6, 1), 60_000, new(kategorie), "Grillstand", A);
        var (klein, _) = await buch.BarBuchenAsync(bar, new(2021, 6, 2), -500, new(kategorie), "Brot", A);
        await buch.BelegHinzufuegenAsync(klein, "brot.pdf", "%PDF-1.7 Test"u8.ToArray(), A);
        var beleg = await db.Q<Buchungsbeleg>().Where(b => b.BuchungId == klein).Select(b => b.Id).SingleAsync(A);

        // Zwei Auslagen, eine davon selbst freigegeben (UC-2204); die Prüfung zeigt beide
        var (albers, hoffmann) = (await PersonAsync(db, "bernd.albers"), await PersonAsync(db, "ute.hoffmann"));
        var damals = new FesteZeit(new DateTimeOffset(2021, 7, 1, 10, 0, 0, TimeSpan.Zero));
        foreach (var (zweck, frei) in new[] { ("Selbst", albers), ("Zu zweit", hoffmann) })
        {
            var auslage = new Auslage { PersonId = albers, EinheitId = await db.Gueltig<Einheitsangaben>(new(2026, 12, 1)).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A), Tag = new(2021, 7, 1), Zweck = zweck, BetragCent = 1_000 };
            auslage.AngelegtVon(db.NeuerVorgang("Test", new FesteAusfuehrung(albers), damals));
            auslage.FreigegebenDurch = db.NeuerVorgang("Test", new FesteAusfuehrung(frei), damals);
            db.Add(auslage);
        }

        await db.SaveChangesAsync(A);

        // Vor der Eröffnung sieht die Kassenprüfung keine Zahlen
        (await GrundcodeAsync(() => prueferBuch.JahrAsync(2021, A))).ShouldBe("PRUEFUNG_NICHT_OFFEN");
        (await GrundcodeAsync(() => prueferBuch.BelegAsync(beleg, A))).ShouldBe("PRUEFUNG_NICHT_OFFEN");
        (await GrundcodeAsync(() => prueferBuch.KassenAsync(A))).ShouldBe("KEINE_KASSE");
        (await GrundcodeAsync(() => trainerin.UebersichtAsync(A))).ShouldBe("KEINE_KASSE");
        (await GrundcodeAsync(() => kasse.EroeffnenAsync(2021, A))).ShouldBe("NICHT_VORSTAND");
        (await GrundcodeAsync(() => pruefer.AbschliessenAsync(2021, A))).ShouldBe("NICHT_KASSENWART");

        var (id, _) = await vorstand.EroeffnenAsync(2021, A);
        (await GrundcodeAsync(() => vorstand.EroeffnenAsync(2021, A))).ShouldBe("SCHON_EROEFFNET");

        // Jetzt nur dieses Jahr, nur lesend, und jeder Zugriff steht im Protokoll
        var a = await pruefer.AnsichtAsync(id, A);
        (await prueferBuch.BelegAsync(beleg, A)).Dateiname.ShouldBe("brot.pdf");
        (await GrundcodeAsync(() => prueferBuch.JahrAsync(2020, A))).ShouldBe("PRUEFUNG_NICHT_OFFEN");
        (await GrundcodeAsync(() => prueferBuch.StornierenAsync(klein, "x", A))).ShouldBe("NICHT_KASSENWART");
        (await db.Q<Pruefzugriff>().Where(z => z.KassenpruefungId == id).Select(z => z.BuchungsbelegId).ToListAsync(A)).ShouldBe([null, beleg], ignoreOrder: true);
        a.DarfPruefen.Erlaubt.ShouldBeTrue();
        a.Zahlen.Ergebnis().ShouldBe(-200_000 + 60_000 - 500);
        a.Kassen.Single(k => k.Name == "Prüfkasse").BestandCent.ShouldBe(59_500);
        a.Auffaelligkeiten.Where(x => x.Was.BuchungId is not null).Select(x => x.Was.Art).ShouldBe([Auffaelligkeitsart.OhneBeleg, Auffaelligkeitsart.HoherBarbetrag, Auffaelligkeitsart.GlatterBetrag]);
        a.Punkte.Count.ShouldBe(10);
        var stand = a.Kassen.Single(k => k.Name == "Prüfkasse");
        (stand.AnfangCent, string.Join(";", stand.Buch.Select(z => (z.BetragCent, z.BestandCent)))).ShouldBe((0, "(60000, 60000);(-500, 59500)"));
        a.Freigaben.Count.ShouldBe(2);
        a.Freigaben.Single(f => f.Was == "Selbst").ShouldSatisfyAllConditions(f => f.Selbst.ShouldBeTrue(), f => f.BetragCent.ShouldBe(1_000));
        a.Freigaben.Single(f => f.Was == "Zu zweit").Selbst.ShouldBeFalse();

        // Prüfliste, Stichprobe, Rückfrage
        (await GrundcodeAsync(() => kasse.PunktBeurteilenAsync(id, a.Punkte[0].Id, Pruefurteil.InOrdnung, A))).ShouldBe("NICHT_KASSENPRUEFUNG");
        foreach (var p in a.Punkte)
        {
            await pruefer.PunktBeurteilenAsync(id, p.Id, Pruefurteil.Beanstandet, A);
            await pruefer.PunktBeurteilenAsync(id, p.Id, Pruefurteil.InOrdnung, A);
        }

        await pruefer.ZiehenAsync(id, 2, A);
        await pruefer.ZiehenAsync(id, 50, A);
        (await GrundcodeAsync(() => pruefer.ZiehenAsync(id, 1, A))).ShouldBe("NICHTS_ZU_ZIEHEN");
        var nummer = (await prueferBuch.BuchungenAsync(2021, A)).Single(b => b.BetragCent == -200_000).Nummer;
        (await GrundcodeAsync(() => pruefer.FeststellenAsync(id, 999_999, "?", A))).ShouldBe("BUCHUNG_UNBEKANNT");
        await pruefer.FeststellenAsync(id, nummer, "Wo ist der Beleg?", A);
        var frage = (await kasse.AnsichtAsync(id, A)).Feststellungen.ShouldHaveSingleItem();
        frage.Buchung.ShouldBe(nummer);
        await kasse.AntwortenAsync(frage.Id, "Kommt nach.", A);
        (await GrundcodeAsync(() => trainerin.AntwortenAsync(frage.Id, "Ich auch", A))).ShouldBe("NICHT_KASSENPRUEFUNG");
        await pruefer.ErledigenAsync(frage.Id, A);

        // Abschluss erst, wenn alles zugeordnet ist; danach zählen Nachträge und Stornos zum laufenden Jahr
        (await GrundcodeAsync(() => pruefer.BerichtenAsync(id, true, null, A))).ShouldBe("JAHR_OFFEN");
        (await GrundcodeAsync(() => kasse.AbschliessenAsync(2022, A))).ShouldBe("JAHR_LAEUFT");
        (await GrundcodeAsync(() => kasse.AbschliessenAsync(2021, A))).ShouldBe("UMSAETZE_OFFEN");
        await buch.UmsatzBuchenAsync(offen, new(kategorie), null, null, A);
        await kasse.AbschliessenAsync(2021, A);
        (await GrundcodeAsync(() => kasse.AbschliessenAsync(2021, A))).ShouldBe("SCHON_ABGESCHLOSSEN");
        (await GrundcodeAsync(() => buch.BarBuchenAsync(bar, new(2021, 12, 31), 100, new(kategorie), "zu spät", A))).ShouldBe("JAHR_ABGESCHLOSSEN");
        var ergebnis = (await buch.JahrAsync(2021, A)).Ergebnis();
        await buch.StornierenAsync(klein, "falsch", A);
        await buch.UmsatzBuchenAsync(await UmsatzAsync(db, new(2021, 12, 31), -777, "später Auszug"), new(kategorie), null, null, A);
        (await buch.JahrAsync(2021, A)).Ergebnis().ShouldBe(ergebnis);
        (await buch.JahrAsync(2022, A)).Ergebnis().ShouldBe(500 - 777);

        // Bericht: erst wenn alles beurteilt ist; danach endet das Leserecht
        (await GrundcodeAsync(() => pruefer.BerichtenAsync(id, true, null, A))).ShouldBe("PRUEFUNG_UNVOLLSTAENDIG");
        var probe = (await pruefer.AnsichtAsync(id, A)).Stichprobe;
        probe.Select(s => s.Buchung.Id).Distinct().Count().ShouldBe(probe.Count);
        foreach (var s in probe)
        {
            await pruefer.StichprobeBeurteilenAsync(s.Id, Pruefurteil.InOrdnung, A);
        }

        await pruefer.BerichtenAsync(id, true, "Saubere Kasse.", A);
        (await pruefer.BerichtAsync(id, A)).Inhalt.AsSpan(0, 5).ToArray().ShouldBe("%PDF-"u8.ToArray());
        (await GrundcodeAsync(() => pruefer.AnsichtAsync(id, A))).ShouldBe("PRUEFUNG_NICHT_OFFEN");
        (await GrundcodeAsync(() => pruefer.FeststellenAsync(id, null, "noch etwas", A))).ShouldBe("PRUEFUNG_BEENDET");
        (await vorstand.AnsichtAsync(id, A)).Beendet.ShouldBeTrue();

        // Der Bericht liegt bei der nächsten Versammlung beim Punkt „Entlastung“, als Verweis und nicht als Kopie
        var ute = new FesteAusfuehrung(hoffmann);
        var versammlungen = new VersammlungsDienst(db, ute, Zeit, new Postausgang(db, ute, Zeit), new PdfErzeuger());
        var einheit = await db.Gueltig<Einheitsangaben>(new(2022, 3, 1)).Where(e => e.Art == Einheitsart.Verein).Select(e => e.EinheitId).SingleAsync(A);
        await versammlungen.AnlegenAsync(new(einheit, "Versammlung 2022", new(2022, 5, 20), new(19, 0), "Vereinsheim", Versammlungsform.Praesenz, null), A);
        var entlastung = (await vorstand.EntlastungspunkteAsync(id, A)).Single(p => p.Text.StartsWith("Versammlung 2022", StringComparison.Ordinal));
        entlastung.Liegt.ShouldBeFalse();
        (await GrundcodeAsync(() => kasse.ZurEntlastungLegenAsync(id, entlastung.PunktId, A))).ShouldBe("PUNKT_FEHLT");
        await vorstand.ZurEntlastungLegenAsync(id, entlastung.PunktId, A);
        (await GrundcodeAsync(() => vorstand.ZurEntlastungLegenAsync(id, entlastung.PunktId, A))).ShouldBe("SCHON_DORT");
        var unterlage = await db.Q<Versammlungsunterlage>().AsNoTracking().SingleAsync(u => u.TagesordnungspunktId == entlastung.PunktId, A);
        unterlage.Inhalt.ShouldBeNull();
        (await versammlungen.UnterlageAsync(unterlage.Id, A)).Inhalt.ShouldBe((await vorstand.BerichtAsync(id, A)).Inhalt);

        // Wer die Prüfliste ändert, ändert keine beendete Prüfung
        await vorstand.PunktBeendenAsync(a.Punkte[0].Id, A);
        await vorstand.PunktAnlegenAsync("Neuer Punkt", A);
        (await vorstand.AnsichtAsync(id, A)).Punkte.Select(p => p.Id).ShouldBe(a.Punkte.Select(p => p.Id));
    }
}
