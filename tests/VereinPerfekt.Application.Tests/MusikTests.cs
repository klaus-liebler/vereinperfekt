using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VereinPerfekt.Application.Regie;
using VereinPerfekt.Domain.Regie;
using VereinPerfekt.Infrastructure.Medien;

namespace VereinPerfekt.Application.Tests;

/// <summary>Musikliste und Serverordner (FA-2611, FA-2612); ohne Netz, der Webserver ist nachgestellt.</summary>
public sealed class MusikTests(Testdatenbank t) : IClassFixture<Testdatenbank>, IDisposable
{
    private readonly string ordner = Directory.CreateTempSubdirectory("musik").FullName;

    private static CancellationToken A => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(ordner, true);

    private sealed class Webserver(byte[]? inhalt) : HttpMessageHandler
    {
        public int Abrufe { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Abrufe++;
            return Task.FromResult(inhalt is null ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : new HttpResponseMessage { Content = new ByteArrayContent(inhalt) });
        }
    }

    /// <summary>Stille MP3: Rahmen mit 320 kBit/s und 48 kHz, je 960 Byte und 24 Millisekunden.</summary>
    private static byte[] Stille(int rahmen) => [.. Enumerable.Repeat((byte[])[0xFF, 0xFB, 0xE4, 0, .. new byte[956]], rahmen).SelectMany(r => r)];

    private static Listendatei Eintrag(byte[] datei, string titel = "Probe") => new("probe.mp3", "Band", true, new("https://verein.example.org/probe.mp3"), new("https://verein.example.org/probe"), Musiklizenz.CcBy,
        "CC BY 4.0", new("https://creativecommons.org/licenses/by/4.0/"), Convert.ToHexString(SHA256.HashData(datei)), datei.Length, [new(titel, Klangart.Musik), new($"{titel} Jingle", Klangart.Jingle, 1, 0.48)]);

    private Musiklager Lager(Webserver web, params Listendatei[] liste) => new(ordner, liste, new HttpClient(web), NullLogger<Musiklager>.Instance);

    [Fact]
    public async Task Laedt_einmal_prueft_die_Pruefsumme_und_schneidet_den_Jingle()
    {
        var datei = Stille(100);
        var web = new Webserver(datei);
        using var lager = Lager(web, Eintrag(datei));
        var funde = await lager.LadenAsync(A);
        funde.Count.ShouldBe(2);
        (funde[0].Datei, funde[0].Angaben.Urheber, funde[0].Angaben.Quelle).ShouldBe(("demo/probe.mp3", "Band, KI-generiert", "https://verein.example.org/probe"));
        funde[1].Inhalt!.Length.ShouldBe(20 * 960);
        (await File.ReadAllBytesAsync(lager.Pfad("demo/probe.mp3")!, A)).ShouldBe(datei);

        (await lager.LadenAsync(A)).Count.ShouldBe(2);
        web.Abrufe.ShouldBe(1);
        lager.Hinweis.ShouldBeNull();
        lager.Pfad("../probe.mp3").ShouldBeNull();
    }

    [Fact]
    public async Task Verwirft_falsche_Dateien_und_arbeitet_ohne_Netz_weiter()
    {
        var datei = Stille(10);
        foreach (var falsch in new[] { null, Stille(9), Stille(5000), [.. datei[..^1], 1] })
        {
            using var lager = Lager(new Webserver(falsch), Eintrag(datei));
            (await lager.LadenAsync(A)).ShouldBeEmpty();
            lager.Hinweis.ShouldNotBeNull();
            Directory.GetFiles(Path.Combine(ordner, "demo")).ShouldBeEmpty();
        }

        await File.WriteAllBytesAsync(Path.Combine(ordner, "demo", "probe.mp3"), Stille(3), A);   // beschädigt: neu holen
        using var gut = Lager(new Webserver(datei), Eintrag(datei));
        await gut.LadenAsync(A);
        (gut.Hinweis, new FileInfo(gut.Pfad("demo/probe.mp3")!).Length).ShouldBe((null, datei.Length));
    }

    [Fact]
    public async Task Eigene_Dateien_kommen_einmal_ins_Angebot_und_fragen_nach_der_Lizenz()
    {
        t.SicherstellenOderUeberspringen();
        await using var db = t.Neu();
        var dienst = new MusikDienst(db, TimeProvider.System);
        var kennung = Guid.NewGuid().ToString("N");
        var eigene = Directory.CreateDirectory(Path.Combine(ordner, "eigene")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(eigene, $"{kennung}.mp3"), Stille(2), A);
        await File.WriteAllTextAsync(Path.Combine(eigene, "liesmich.txt"), "kein Klang, nur Text", A);
        using var lager = Lager(new Webserver(null));

        var funde = await lager.EigeneAsync(A);
        (await dienst.UebernehmenAsync(funde, A)).ShouldBe(1);
        (await dienst.UebernehmenAsync(funde, A)).ShouldBe(0);
        var k = await db.Q<Klang>().AsNoTracking().SingleAsync(x => x.Datei == $"eigene/{kennung}.mp3", A);
        (k.Bezeichnung, k.Urheber, k.Lizenz, k.GemaPflichtig).ShouldBe((kennung, "unbekannt", Musiklizenz.Ungeklaert, true));

        await File.WriteAllTextAsync(Path.Combine(eigene, $"{kennung}.json"), """{ "titel": "Einlauf", "kuenstler": "Band", "lizenz": "Pixabay", "quelle": "https://verein.example.org/einlauf", "gema": false }""", A);
        (await dienst.UebernehmenAsync(await lager.EigeneAsync(A), A)).ShouldBe(1);
        k = await db.Q<Klang>().AsNoTracking().SingleAsync(x => x.Id == k.Id, A);
        (k.Bezeichnung, k.Urheber, k.Lizenz, k.GemaPflichtig).ShouldBe(("Einlauf", "Band", Musiklizenz.Pixabay, false));
    }

    /// <summary>Im Repository steht die Liste, nie die Musik; die Nachweise in <c>docs/musik.md</c> nennen jedes Stück.</summary>
    [Fact]
    public async Task Musikliste_ist_vollstaendig_und_in_der_Doku_nachgewiesen()
    {
        var wurzel = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(wurzel!.FullName, "VereinPerfekt.slnx")))
        {
            wurzel = wurzel.Parent;
        }

        var liste = Musiklager.Lesen(await File.ReadAllTextAsync(Path.Combine(wurzel.FullName, "src/VereinPerfekt.Web/medien/musikliste.json"), A));
        var doku = await File.ReadAllTextAsync(Path.Combine(wurzel.FullName, "docs/musik.md"), A);
        liste.ShouldNotBeEmpty();
        foreach (var d in liste)
        {
            (d.Adresse.Host, d.Sha256.Length, d.Bytes > 0).ShouldBe(("upload.wikimedia.org", 64, true));
            Regieregeln.Quellenmangel(d.Lizenz, d.Seite.AbsoluteUri).ShouldBeNull();
            foreach (var nachweis in d.Stuecke.Select(s => s.Titel).Concat([d.Kuenstler, d.Seite.OriginalString, d.Lizenzname, d.Lizenztext.OriginalString]))
            {
                doku.ShouldContain(nachweis);
            }
        }
    }
}
