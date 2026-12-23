using System.Text;
using Microsoft.Extensions.Configuration;
using VereinPerfekt.Web.Oeffentlich;
using CorePerfect.Sicherheit;

namespace VereinPerfekt.Web.Tests;

public class AntragslinkTests
{
    [Fact]
    public void Adresse_kommt_aus_der_Einstellung_und_traegt_die_Abteilung()
    {
        var k = new ConfigurationBuilder().AddInMemoryCollection([new("Verein:OeffentlicheAdresse", "https://verein.example.org/")]).Build();
        var server = Antragslink.Server(k);
        Antragslink.Adresse(server, "").ShouldBe("https://verein.example.org/antrag");
        Antragslink.Adresse(server, "fussball-e-jugend").ShouldBe("https://verein.example.org/antrag/fussball-e-jugend");
        Antragslink.Aushang(null).ShouldBe("verwaltung/einbettung/aushang");
        Antragslink.Aushang("a&b").ShouldBe("verwaltung/einbettung/aushang?abteilung=a%26b");
    }

    [Theory]
    [InlineData("http://localhost:5310", true)]
    [InlineData("http://127.0.0.1", true)]
    [InlineData("https://verein.example.org", false)]
    public void Warnt_bei_Adressen_die_nur_auf_diesem_Rechner_gelten(string server, bool lokal) => Antragslink.NurLokal(server).ShouldBe(lokal);

    [Fact]
    public void QR_Code_ist_ein_SVG_und_haengt_vom_Link_ab()
    {
        const string Kopf = "data:image/svg+xml;base64,";
        var uri = QrCode.SvgDatenUri("https://verein.example.org/antrag");
        uri.ShouldStartWith(Kopf);
        Encoding.UTF8.GetString(Convert.FromBase64String(uri[Kopf.Length..])).ShouldContain("<svg");
        uri.ShouldNotBe(QrCode.SvgDatenUri("https://verein.example.org/antrag/schach"));
    }
}
