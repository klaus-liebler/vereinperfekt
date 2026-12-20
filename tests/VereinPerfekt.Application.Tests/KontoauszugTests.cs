using System.Globalization;
using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Infrastructure.Persistenz;

namespace VereinPerfekt.Application.Tests;

/// <summary>Kontoauszüge lesen, zuordnen und wieder lösen.</summary>
public class KontoauszugTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    private const string Konto = "DE89370400440532013000";

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private sealed record U(string Tag, long Cent, string Zweck = "", string? Name = null, string? Iban = null, string? E2E = null, string? Rueck = null);

    private static string Betrag(long cent) => (Math.Abs(cent) / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Seite(long cent) => cent < 0 ? "DBIT" : "CRDT";

    private static string Saldo(string art, long cent, string tag) =>
        $"<Bal><Tp><CdOrPrtry><Cd>{art}</Cd></CdOrPrtry></Tp><Amt Ccy=\"EUR\">{Betrag(cent)}</Amt><CdtDbtInd>{Seite(cent)}</CdtDbtInd><Dt><Dt>{tag}</Dt></Dt></Bal>";

    private static string Details(U u)
    {
        var p = u.Cent > 0 || u.Rueck is not null ? "Dbtr" : "Cdtr";
        return $"<TxDtls><Refs><EndToEndId>{u.E2E ?? "NOTPROVIDED"}</EndToEndId></Refs><Amt Ccy=\"EUR\">{Betrag(u.Cent)}</Amt><CdtDbtInd>{Seite(u.Cent)}</CdtDbtInd><RltdPties><{p}><Pty><Nm>{u.Name}</Nm></Pty></{p}>" +
               (u.Iban is null ? "" : $"<{p}Acct><Id><IBAN>{u.Iban}</IBAN></Id></{p}Acct>") + $"</RltdPties><RmtInf><Ustrd>{u.Zweck}</Ustrd></RmtInf>" +
               (u.Rueck is null ? "" : $"<RtrInf><Rsn><Cd>{u.Rueck}</Cd></Rsn></RtrInf>") + "</TxDtls>";
    }

    private static string Eintrag(string tag, long cent, string details, string stand = "<Cd>BOOK</Cd>") =>
        $"<Ntry><Amt Ccy=\"EUR\">{Betrag(cent)}</Amt><CdtDbtInd>{Seite(cent)}</CdtDbtInd><Sts>{stand}</Sts><BookgDt><Dt>{tag}</Dt></BookgDt><NtryDtls>{details}</NtryDtls></Ntry>";

    private static byte[] Camt(string id, string iban, long anfang, long ende, string bis, string eintraege) => Encoding.UTF8.GetBytes(
        $"<Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.053.001.08\"><BkToCstmrStmt><Stmt><Id>{id}</Id><Acct><Id><IBAN>{iban}</IBAN></Id></Acct>" +
        $"{Saldo("OPBD", anfang, bis)}{Saldo("CLBD", ende, bis)}{eintraege}</Stmt></BkToCstmrStmt></Document>");

    private static byte[] Auszug(string id, long anfang, params U[] umsaetze) =>
        Camt(id, Konto, anfang, anfang + umsaetze.Sum(u => u.Cent), umsaetze.Max(u => u.Tag)!, string.Concat(umsaetze.Select(u => Eintrag(u.Tag, u.Cent, Details(u)))));

    private static string Grundcode(Action a) => Should.Throw<FachlicherFehler>(a).Grundcode;

    private static async Task<string> GrundcodeAsync(Func<Task> aktion) => (await Should.ThrowAsync<FachlicherFehler>(aktion)).Grundcode;

    [Fact]
    public void Liest_Varianten_der_Banken_und_lehnt_ab_was_nicht_aufgeht()
    {
        // Sammelbuchung: aufgeteilt, wenn die Teile passen; sonst ein Umsatz über den gebuchten Betrag. Vorgemerktes zählt nicht.
        U a = new("2032-03-01", 1000, "A", "Anna", E2E: "x"), b = new("2032-03-01", 2000, "B", "Bernd");
        var datei = Camt("1", Konto, -500, 5500, "2032-03-01", Eintrag("2032-03-01", 3000, Details(a) + Details(b)) + Eintrag("2032-03-01", 3000, Details(a) + Details(a), "BOOK")
                                                               + Eintrag("2032-03-01", 777, Details(a), "<Cd>PDNG</Cd>"));
        var gelesen = CamtDatei.Lesen(datei).Single();
        (gelesen.AnfangssaldoCent, gelesen.EndsaldoCent, gelesen.Iban).ShouldBe((-500, 5500, Konto));
        gelesen.Umsaetze.Select(u => (u.BetragCent, u.Gegenname, u.EndToEndReferenz)).ShouldBe([(1000, "Anna", "x"), (2000, "Bernd", null), (3000, null, null)]);

        // Text in Stücken zu 35 Zeichen, mitten in der Nummer getrennt
        var stuecke = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Auszug("2", 0, new U("2032-03-01", 100, "X"))).Replace("<Ustrd>X</Ustrd>", $"<Ustrd>{"Beitrag RE1".PadLeft(35, '.')}</Ustrd><Ustrd>23</Ustrd>"));
        CamtDatei.Lesen(stuecke).Single().Umsaetze.Single().Verwendungszweck.ShouldEndWith("Beitrag RE123");

        // ZIP mit zwei Auszügen, nach Tag sortiert
        using var zip = new MemoryStream();
        using (var archiv = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var tag in new[] { "2032-03-02", "2032-03-01" })
            {
                using var s = archiv.CreateEntry($"{tag}.xml").Open();
                s.Write(Auszug(tag, 0, new U(tag, 100)));
            }
        }

        CamtDatei.Lesen(zip.ToArray()).Select(x => x.Kennung).ShouldBe(["2032-03-01", "2032-03-02"]);

        Grundcode(() => CamtDatei.Lesen(Camt("1", Konto, 0, 99, "2032-03-01", Eintrag("2032-03-01", 100, "")))).ShouldBe("AUSZUG_UNLESBAR");
        Grundcode(() => CamtDatei.Lesen("<!DOCTYPE x [<!ENTITY e \"y\">]><x>&e;</x>"u8.ToArray())).ShouldBe("AUSZUG_UNLESBAR");
        Grundcode(() => CamtDatei.Lesen("<Document/>"u8.ToArray())).ShouldBe("AUSZUG_UNLESBAR");
        Grundcode(() => CamtDatei.Lesen("PK kaputt"u8.ToArray())).ShouldBe("AUSZUG_UNLESBAR");
        Grundcode(() => CamtDatei.Lesen(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(datei).Replace("EUR", "CHF")))).ShouldBe("AUSZUG_UNLESBAR");
    }

    [Fact]
    public async Task Auszug_einlesen_zuordnen_und_loesen()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        async Task<Guid> Person(string kennung) => await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);
        var zeit = new FesteZeit(new DateTimeOffset(2032, 4, 1, 10, 0, 0, TimeSpan.Zero));
        async Task<(ZahlungsDienst, KontoauszugDienst)> Dienste(string kennung)
        {
            var wer = new FesteAusfuehrung(await Person(kennung));
            var z = new ZahlungsDienst(db, wer, zeit, new Postausgang(db, wer, zeit));
            return (z, new(db, wer, zeit, z));
        }

        var (kasse, auszug) = await Dienste("bernd.albers");
        var nummer = 900000;
        async Task<(Guid Id, string Re)> Forderung(string kennung, long cent)
        {
            var person = await Person(kennung);
            var f = new Forderung { Nummer = ++nummer, ZahlerPersonId = person, Faellig = new(2032, 3, 1) };
            f.Durch(db.NeuerVorgang("Test", new FesteAusfuehrung(null), zeit));
            db.Add(f);
            db.Add(new Forderungsposition { ForderungId = f.Id, PersonId = person, Art = Positionsart.Grundbeitrag, BetragCent = cent, Text = "Grundbeitrag" });
            await db.SaveChangesAsync(A);
            return (f.Id, $"RE{f.Nummer}");
        }

        async Task<OffeneForderung> Lage(Guid id) => (await kasse.ForderungenAsync(true, A)).Single(f => f.Id == id);
        async Task<Umsatzzeile> Zeile(string zweck) => (await auszug.AnsichtAsync(true, A)).Umsaetze.Single(u => u.Umsatz.Verwendungszweck == zweck);

        var genau = await Forderung("lena.kemper", 7101);
        var teil = await Forderung("lena.kemper", 7202);
        var name = await Forderung("derya.yilmaz", 7303);
        var hand = await Forderung("lena.kemper", 7404);
        await kasse.ZahlungEintragenAsync(hand.Id, Zahlungsart.Ueberweisung, 7404, new(2032, 3, 2), null, A);
        var lastschriftForderung = await Forderung("ute.hoffmann", 7505);
        // Einzug vom 01.03. mit einer Lastschrift, noch nicht gebucht
        var ute = await Person("ute.hoffmann");
        var lauf = new Lastschriftlauf { Ausfuehrung = new(2032, 3, 1) };
        lauf.AngelegtVon(db.NeuerVorgang("Test", new FesteAusfuehrung(null), zeit));
        var lastschrift = new Lastschrift { LastschriftlaufId = lauf.Id, ForderungId = lastschriftForderung.Id, SepaMandatId = (await kasse.MandatAsync(ute, A))!.Id, BetragCent = 7505 };
        db.Add(lauf);
        db.Add(lastschrift);
        await db.SaveChangesAsync(A);

        U[] umsaetze =
        [
            new("2032-03-01", 7505, "Gutschrift Lastschrift", "Ute Hoffmann", E2E: lastschrift.Id.ToString("N")),
            new("2032-03-02", 7101, $"Beitrag{genau.Re}", "Lena Kemper", "DE02120300000000202051"),
            new("2032-03-03", 7101, $"nochmal {genau.Re}", "Lena Kemper"),                  // doppelt überwiesen
            new("2032-03-03", 7000, $"Teil {teil.Re}", "Lena Kemper"),
            new("2032-03-03", 7303, "Vereinsbeitrag", "YILMAZ DERYA"),
            new("2032-03-03", 7404, $"von Hand {hand.Re}", "Lena Kemper"),
            new("2032-03-05", -8005, "Rückgabe", "Ute Hoffmann", E2E: lastschrift.Id.ToString("N"), Rueck: "AM04"),   // mit 5 € Gebühr
            new("2032-03-06", -2500, "Hallenmiete", "Stadt"),
        ];
        var datei = Auszug("2032-1", 100000, umsaetze);
        var (_, vorstand) = await Dienste("ute.hoffmann");
        (await GrundcodeAsync(() => vorstand.EinlesenAsync(datei, A))).ShouldBe("NICHT_KASSENWART");
        (await GrundcodeAsync(() => auszug.EinlesenAsync(Camt("f", "DE02120300000000202051", 0, 0, "2032-03-01", ""), A))).ShouldBe("FREMDES_KONTO");

        // Zweimal dieselbe Datei und ein überlappender Auszug: nichts doppelt
        (await auszug.EinlesenAsync(datei, A)).Meldung.ShouldStartWith("8 neue Umsätze");
        (await auszug.EinlesenAsync(datei, A)).Meldung.ShouldStartWith("0 neue Umsätze");
        (await auszug.EinlesenAsync(Auszug("2032-2", 100000, [.. umsaetze, new("2032-03-07", 100, "neu", "Neu")]), A)).Meldung.ShouldStartWith("1 neuer Umsatz");
        var ansicht = await auszug.AnsichtAsync(false, A);
        ansicht.Stand.ShouldBe(new Auszugsstand(new(2032, 3, 7), 100000 + umsaetze.Sum(u => u.Cent) + 100, null));
        (string?, bool?) V(string zweck) => ansicht.Umsaetze.Single(u => u.Umsatz.Verwendungszweck == zweck).Vorschlag is { } v ? (v.Text, v.Sicher) : (null, null);
        V("Gutschrift Lastschrift").ShouldBe(($"Lastschrift zu {lastschriftForderung.Re}", true));
        V($"Beitrag{genau.Re}").ShouldBe(($"{genau.Re}, Kemper, Lena", true));
        V($"nochmal {genau.Re}").ShouldBe((null, null));
        V($"Teil {teil.Re}").ShouldBe(($"Teilzahlung zu {teil.Re}, Kemper, Lena", false));
        V("Vereinsbeitrag").ShouldBe(($"{name.Re}, Yilmaz, Derya (Name und Betrag passen)", false));
        V($"von Hand {hand.Re}").ShouldBe(($"schon eingetragene Zahlung zu {hand.Re}", true));
        V("Rückgabe").ShouldBe(($"Rücklastschrift zu {lastschriftForderung.Re}, dazu 5,00 € Gebühr", true));
        V("Hallenmiete").ShouldBe((null, null));

        // Rückgabe nie vor der Gutschrift; geänderte Vorschläge werden nicht gebucht
        var rueck = ansicht.Umsaetze.Single(u => u.Umsatz.Verwendungszweck == "Rückgabe");
        (await GrundcodeAsync(() => auszug.BestaetigenAsync(new Dictionary<Guid, string> { [rueck.Umsatz.Id] = rueck.Vorschlag!.Text }, A))).ShouldBe("ERST_EINGANG");
        (await GrundcodeAsync(() => auszug.BestaetigenAsync(new Dictionary<Guid, string> { [rueck.Umsatz.Id] = "anders" }, A))).ShouldBe("VORSCHLAG_VERALTET");
        await auszug.BestaetigenAsync(ansicht.Umsaetze.Where(u => u.Vorschlag is not null).ToDictionary(u => u.Umsatz.Id, u => u.Vorschlag!.Text), A);
        (await Lage(genau.Id)).Stand.ShouldBe(Forderungsstand.Bezahlt);
        (await Lage(teil.Id)).OffenCent.ShouldBe(202);
        (await Lage(name.Id)).Stand.ShouldBe(Forderungsstand.Bezahlt);
        (await Lage(hand.Id)).GezahltCent.ShouldBe(7404);                               // nur verknüpft, nicht noch einmal gebucht
        (await Lage(lastschriftForderung.Id)).Stand.ShouldBe(Forderungsstand.Zurueckgegeben);
        (await Zeile("Rückgabe")).RestCent.ShouldBe(-500);

        // Die doppelte Zahlung von Hand auf den Rest einer anderen Forderung, dann wieder gelöst
        var doppelt = (await Zeile($"nochmal {genau.Re}")).Umsatz.Id;
        (await GrundcodeAsync(() => auszug.ZuordnenAsync(doppelt, genau.Id, A))).ShouldBe("BETRAG_UNGUELTIG");
        await auszug.ZuordnenAsync(doppelt, teil.Id, A);
        var zeile = await Zeile($"nochmal {genau.Re}");
        (zeile.RestCent, zeile.Buchungen.Single().BetragCent).ShouldBe((6899, 202));
        await auszug.LoesenAsync(zeile.Buchungen.Single().ZuordnungId, A);
        (await Lage(teil.Id)).OffenCent.ShouldBe(202);
        (await Zeile($"nochmal {genau.Re}")).RestCent.ShouldBe(7101);

        // Lösen einer nur verknüpften Zahlung lässt sie stehen; danach wird sie wieder vorgeschlagen.
        await auszug.LoesenAsync((await Zeile($"von Hand {hand.Re}")).Buchungen.Single().ZuordnungId, A);
        (await Lage(hand.Id)).GezahltCent.ShouldBe(7404);
        (await Zeile($"von Hand {hand.Re}")).Vorschlag!.Text.ShouldBe($"schon eingetragene Zahlung zu {hand.Re}");
        (await GrundcodeAsync(async () => await auszug.LoesenAsync((await Zeile("Gutschrift Lastschrift")).Buchungen.Single().ZuordnungId, A))).ShouldBe("NUR_UEBERWEISUNG");

        // Fehlt ein Auszug, schließen die Salden nicht an.
        await auszug.EinlesenAsync(Auszug("2032-9", 5, new U("2032-03-20", 100, "später")), A);
        (await auszug.AnsichtAsync(false, A)).Stand!.Luecke.ShouldBe(new(2032, 3, 20));
    }

    [Fact]
    public void Sammelgutschrift_findet_Einzug_auch_getrennt_nach_Erst_und_Folge()
    {
        var lauf = Guid.CreateVersion7();
        Abgleichslastschrift L(int nr, long cent, bool erst, Guid? zahlung = null) => new(Guid.CreateVersion7(), Guid.CreateVersion7(), nr, lauf, new(2032, 3, 1), erst, cent, zahlung, zahlung is not null, false);
        var schon = Guid.CreateVersion7();
        Abgleichslastschrift[] ls = [L(1, 1000, true), L(2, 2000, true), L(3, 500, false), L(4, 700, false, schon)];
        var forderungen = ls.Select(l => new OffeneForderung(l.ForderungId, l.Nummer, Guid.NewGuid(), "X", l.Ausfuehrung, l.BetragCent, 0, Forderungsstand.ImEinzug, null)).ToList();
        Kontoumsatz G(long cent, int tag = 2) => new() { BetragCent = cent, Buchungstag = new(2032, 3, tag) };
        IReadOnlyList<Zuordnungsvorschlag?> Bilden(params Kontoumsatz[] u)
        {
            var v = Zuordnungsvorschlaege.Bilden(u, forderungen, ls, [], Array.Empty<string>().ToLookup(s => s, _ => Guid.Empty));
            return u.Select(x => v.GetValueOrDefault(x.Id)).ToList();
        }

        Bilden(G(4200))[0]!.Ziele.Count.ShouldBe(4);
        var getrennt = Bilden(G(3000), G(1200), G(1200));
        getrennt[0]!.Ziele.Select(z => z.BetragCent).ShouldBe([1000, 2000]);
        getrennt[1]!.Ziele.Select(z => z.ZahlungId).ShouldBe([null, schon]);   // von Hand gebuchter Teil wird nur verknüpft
        getrennt[2].ShouldBeNull();
        Bilden(G(4200, 20))[0].ShouldBeNull();                                  // zu spät
    }
}
