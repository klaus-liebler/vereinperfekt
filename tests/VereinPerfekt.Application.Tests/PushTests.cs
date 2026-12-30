using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Auswaerts;
using VereinPerfekt.Domain.Termine;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Identitaet;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Infrastructure.Persistenz;
using VereinPerfekt.Infrastructure.Zustellung;

namespace VereinPerfekt.Application.Tests;

/// <summary>Mitteilungen aufs Handy (FA-402): Verschlüsselung, Anmeldung der Geräte, Inhalt ohne Namen und Versand.</summary>
public class PushTests(Testdatenbank t) : IClassFixture<Testdatenbank>
{
    // Beispiel aus RFC 8291, Anhang A
    private const string Geraeteschluessel = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
    private const string Geheimnis = "BTBZMqHH6r4Tts7J_aSIgg";

    private static readonly DateTimeOffset Jetzt = new(Testdatenbank.Turniertag.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);

    private static CancellationToken A => TestContext.Current.CancellationToken;

    private static VapidSchluessel Vapid()
    {
        var (o, p) = WebPush.SchluesselErzeugen();
        return new(o, p, "mailto:push@verein.example.org");
    }

    private static string Endpunkt() => $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}";

    private static async Task<Guid> PersonAsync(PostgresDatenbank db, string kennung) =>
        await db.Q<Zugang>().Where(z => z.Kennung == kennung).Select(z => z.PersonId).SingleAsync(A);

    private static Postausgang Post(PostgresDatenbank db, Guid? person) => new(db, new FesteAusfuehrung(person), new FesteZeit(Jetzt), Testdatenbank.Feldschutz);

    private static PushaboDienst Dienst(PostgresDatenbank db, Guid? person, VapidSchluessel? vapid) =>
        new(db, new FesteAusfuehrung(person), new FesteZeit(Jetzt), Post(db, person), vapid);

    private sealed class Pushdienst(HttpStatusCode status) : HttpMessageHandler
    {
        public List<Uri> Aufrufe { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Aufrufe.Add(request.RequestUri!);
            request.Headers.GetValues("Authorization").Single().ShouldStartWith("vapid t=");
            request.Content!.Headers.ContentEncoding.ShouldBe(["aes128gcm"]);
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    [Fact]
    public void Verschluesselung_entspricht_dem_Beispiel_aus_RFC_8291()
    {
        var oeffentlich = Base64Url.DecodeFromChars("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        using var absender = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256, D = Base64Url.DecodeFromChars("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw"),
            Q = new ECPoint { X = oeffentlich[1..33], Y = oeffentlich[33..65] },
        });
        var rumpf = WebPush.Verschluesseln("When I grow up, I want to be a watermelon"u8.ToArray(), Base64Url.DecodeFromChars(Geraeteschluessel),
            Base64Url.DecodeFromChars(Geheimnis), Base64Url.DecodeFromChars("DGv6ra1nlYgDCS1FRnbzlw"), absender);
        Base64Url.EncodeToString(rumpf).ShouldBe("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_"
                                                + "yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN");
    }

    [Fact]
    public void Absendernachweis_gilt_fuer_den_Pushdienst_und_ist_mit_dem_oeffentlichen_Schluessel_pruefbar()
    {
        var vapid = Vapid();
        var kopf = WebPush.Absendernachweis(new Uri("https://fcm.googleapis.com/fcm/send/abc"), vapid, Jetzt);
        kopf.ShouldEndWith($", k={vapid.Oeffentlich}");
        var jwt = kopf["vapid t=".Length..kopf.IndexOf(',', StringComparison.Ordinal)].Split('.');
        var anspruch = JsonDocument.Parse(Base64Url.DecodeFromChars(jwt[1])).RootElement;
        anspruch.GetProperty("aud").GetString().ShouldBe("https://fcm.googleapis.com");
        anspruch.GetProperty("exp").GetInt64().ShouldBeLessThanOrEqualTo(Jetzt.AddHours(24).ToUnixTimeSeconds());
        var q = Base64Url.DecodeFromChars(vapid.Oeffentlich);
        using var pruefer = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = q[1..33], Y = q[33..65] } });
        pruefer.VerifyData(Encoding.ASCII.GetBytes($"{jwt[0]}.{jwt[1]}"), Base64Url.DecodeFromChars(jwt[2]), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation).ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/a", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/a", true)]
    [InlineData("https://wns2-am3p.notify.windows.com/w/?token=a", true)]
    [InlineData("https://web.push.apple.com/a", true)]
    [InlineData("http://fcm.googleapis.com/a", false)]
    [InlineData("https://fcm.googleapis.com:8443/a", false)]
    [InlineData("https://evilpush.apple.com.example.org/a", false)]
    [InlineData("https://evil-notify.windows.com/a", false)]
    [InlineData("https://127.0.0.1/a", false)]
    [InlineData("", false)]
    public void Nur_bekannte_Pushdienste_sind_als_Ziel_zugelassen(string endpunkt, bool zulaessig) =>
        Pushregeln.ZulaessigerEndpunkt(endpunkt).ShouldBe(zulaessig);

    [Fact]
    public async Task Anmelden_lehnt_fremde_Adressen_und_kaputte_Schluessel_ab()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (kerstin, vapid) = (await PersonAsync(db, "kerstin.overbeck"), Vapid());
        var endpunkt = Endpunkt();
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, kerstin, null).AnmeldenAsync(endpunkt, Geraeteschluessel, Geheimnis, null, A))).Grundcode.ShouldBe("PUSH_AUS");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, kerstin, vapid).AnmeldenAsync("https://intern.example.org/", Geraeteschluessel, Geheimnis, null, A)))
            .Grundcode.ShouldBe("PUSH_UNGUELTIG");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, kerstin, vapid).AnmeldenAsync(endpunkt, "abc", Geheimnis, null, A))).Grundcode.ShouldBe("PUSH_UNGUELTIG");
    }

    [Fact]
    public async Task Einladung_geht_ohne_Kindernamen_aufs_Handy_und_ein_verschwundenes_Geraet_wird_abgemeldet()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (kerstin, anna, vapid) = (await PersonAsync(db, "kerstin.overbeck"), await PersonAsync(db, "anna.brinkmann"), Vapid());
        var endpunkt = Endpunkt();
        const string android = "Mozilla/5.0 (Linux; Android 16) AppleWebKit/537.36 Chrome/140.0 Mobile Safari/537.36";

        // Gemeinsam genutzter Browser: Wer zuletzt einschaltet, bekommt die Mitteilungen.
        await Dienst(db, anna, vapid).AnmeldenAsync(endpunkt, Geraeteschluessel, Geheimnis, android, A);
        await Dienst(db, kerstin, vapid).AnmeldenAsync(endpunkt, Geraeteschluessel, Geheimnis, android, A);
        (await Dienst(db, anna, vapid).MeineAsync(A)).ShouldBeEmpty();
        var geraet = (await Dienst(db, kerstin, vapid).MeineAsync(A)).ShouldHaveSingleItem();
        geraet.Geraet.ShouldBe("Chrome auf Android");
        (await Should.ThrowAsync<FachlicherFehler>(() => Dienst(db, anna, vapid).AbmeldenAsync(geraet.Id, A))).Grundcode.ShouldBe("UNBEKANNT");

        var cup = await Testdatenbank.EinladungAsync(db, "Push-Cup", A);
        var zusagen = t.Zusagen(db, await PersonAsync(db, "jonas.brinkmann"));
        var gruppe = await db.Q<Domain.Termine.Einladung>().Where(e => e.AuswaertsteilnahmeId == cup).Select(e => e.EinheitId!.Value).SingleAsync(A);
        await zusagen.EinladenAsync(gruppe, [$"a{cup:N}"], null, Testdatenbank.Turniertag.AddDays(15), true, A);
        var eintrag = await db.Q<Postausgangseintrag>().SingleAsync(e => e.PushaboId == geraet.Id && db.Q<Domain.Termine.Einladung>().Any(x => x.Id == e.EinladungId && x.AuswaertsteilnahmeId == cup), A);
        eintrag.Link!.ShouldStartWith("antwort/");
        (eintrag.EmpfaengerPersonId, eintrag.Weg, eintrag.Adresse).ShouldBe((null, Zustellweg.Push, null));   // folgt aus dem Gerät
        (await Post(db, await PersonAsync(db, "jonas.brinkmann")).SeiteAsync(new(), A)).Zeilen.Single(z => z.Id == eintrag.Id).Adresse.ShouldBe("Chrome auf Android");
        (eintrag.Betreff + eintrag.Text).ShouldNotContain("Noah");

        // Der Push-Dienst kennt das Gerät nicht mehr: ein Versuch, dann ist es abgemeldet und seine Schlüssel sind gelöscht.
        var dienst = new Pushdienst(HttpStatusCode.Gone);
        using var http = new HttpClient(dienst);
        var adapter = new WebPushZustellung(http, vapid, new FesteZeit(Jetzt));
        await Versand.DurchlaufAsync(Post(db, null), adapter, A);
        await Versand.DurchlaufAsync(Post(db, null), adapter, A);
        dienst.Aufrufe.Count(u => u.AbsoluteUri == endpunkt).ShouldBe(1);
        (await Dienst(db, kerstin, vapid).MeineAsync(A)).ShouldBeEmpty();
        var abo = await db.Q<Pushabo>().AsNoTracking().SingleAsync(a => a.Id == geraet.Id, A);
        (abo.Endpunkt, abo.Auth).ShouldBe(("", ""));
        (await Post(db, await PersonAsync(db, "jonas.brinkmann")).SeiteAsync(new(), A)).Zeilen.Single(z => z.Id == eintrag.Id).Stand.ShouldBe(Zustellstand.Fehlgeschlagen);
    }

    [Fact]
    public async Task Mitfahrt_wird_bestaetigt_und_abgesagt_gemeldet_und_gesperrte_Zugaenge_bekommen_nichts()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var (anna, leitung, vapid) = (await PersonAsync(db, "anna.brinkmann"), await PersonAsync(db, "jonas.brinkmann"), Vapid());
        await Dienst(db, anna, vapid).AnmeldenAsync(Endpunkt(), Geraeteschluessel, Geheimnis, null, A);
        var geraet = (await Dienst(db, anna, vapid).MeineAsync(A)).Single().Id;

        var cup = await Testdatenbank.EinladungAsync(db, "Mitfahr-Cup", A);
        var eltern = t.Auswaerts(db, anna);
        var kind = (await eltern.AnsichtAsync(cup, A)).Teilnehmer.First(x => x.DarfAntworten).PersonId;
        await t.Antworten(db, anna).AngemeldetAsync(cup, kind, Antwort.Zusage, abbruch: A);
        await eltern.SuchenAsync(cup, kind, Fahrtrichtung.Hin, 1, false, false, abbruch: A);
        await t.Auswaerts(db, leitung).AnbietenAsync(cup, Fahrtrichtung.Hin, 2, 0, false, null, A);
        var ansicht = await t.Auswaerts(db, leitung).AnsichtAsync(cup, A);
        await t.Auswaerts(db, leitung).ZuordnenAsync(ansicht.Gesuche.Single().Id, ansicht.Angebote.Single().Id, A);
        await t.Auswaerts(db, leitung).ZurueckziehenAsync(ansicht.Angebote.Single().Id, null, A);
        (await db.Q<Postausgangseintrag>().Where(e => e.PushaboId == geraet && e.Anlass == "Mitfahrt").OrderBy(e => e.Id).Select(e => e.Betreff).ToListAsync(A))
            .ShouldBe(["Mitfahrt bestätigt", "Mitfahrt fällt aus"]);

        await using (await db.Database.BeginTransactionAsync(A))   // Sperre nur für diese Prüfung
        {
            var vorgang = Vorgang.Neu("Test", Jetzt, Kanal.Automatik);
            db.Add(vorgang);
            db.Add(Zeitachse.Erfassen(new Zugangssperre { ZugangId = await db.Q<Zugang>().Where(z => z.PersonId == anna).Select(z => z.Id).SingleAsync(A) },
                Testdatenbank.Turniertag, null, vorgang));
            await db.SaveChangesAsync(A);
            (await Post(db, leitung).PushEinstellenAsync(vorgang, [anna], "x", "x", "", "Test", A)).ShouldBeEmpty();
        }

        await Dienst(db, anna, vapid).AbmeldenAsync(geraet, A);
    }
}
