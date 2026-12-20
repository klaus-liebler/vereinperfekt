using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using VereinPerfekt.Application.Kommunikation;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Kommunikation;
using VereinPerfekt.Infrastructure.Zustellung;

namespace VereinPerfekt.Application.Tests;

/// <summary>Testmodus mit Umleitung, Antwortadresse und das Sicherheitsnetz gegen versehentlichen Versand.</summary>
public class MailversandTests
{
    private static readonly Postausgangseintrag Eintrag = new()
    {
        EmpfaengerPersonId = Ids.Neu(), Weg = Zustellweg.Mail, Adresse = "mitglied@verein.example.org", Betreff = "Willkommen", Text = "Hallo", Anlass = "Begrüßung",
    };

    private sealed class Merkversand : IMailversand
    {
        public string Name => "Test";

        public List<Mail> Mails { get; } = [];

        public Task SendenAsync(Mail mail, CancellationToken abbruch = default)
        {
            Mails.Add(mail);
            return Task.CompletedTask;
        }
    }

    private static async Task<(Mail Mail, Zustellergebnis Ergebnis)> SendenAsync(Mailoptionen optionen)
    {
        var versand = new Merkversand();
        var ergebnis = await new MailZustellung(versand, optionen).ZustellenAsync(Eintrag, null, TestContext.Current.CancellationToken);
        return (versand.Mails.ShouldHaveSingleItem(), ergebnis);
    }

    [Fact]
    public async Task Umleitung_schickt_alles_an_eine_Adresse_und_nennt_den_eigentlichen_Empfaenger()
    {
        var (mail, ergebnis) = await SendenAsync(new("test@verein.example.org", "antwort@verein.example.org"));
        mail.An.ShouldBe("test@verein.example.org");
        mail.AntwortAn.ShouldBe("antwort@verein.example.org");
        mail.Betreff.ShouldBe($"[Test → Person {Eintrag.EmpfaengerPersonId!.Value.ToString("N")[^6..]}] Willkommen");
        mail.Text.ShouldContain("Eigentlich an: mitglied@verein.example.org");
        mail.Text.ShouldEndWith("\n\nHallo");
        ergebnis.Bemerkung!.ShouldNotContain("@");   // steht im Protokoll
    }

    [Fact]
    public async Task Ohne_Umleitung_unveraendert_an_den_Empfaenger()
    {
        var (mail, ergebnis) = await SendenAsync(new(null, null));
        (mail.An, mail.Betreff, mail.Text, mail.AntwortAn, ergebnis.Bemerkung).ShouldBe(("mitglied@verein.example.org", "Willkommen", "Hallo", null, null));
    }

    [Fact]
    public void Nachricht_hat_Absender_Antwortadresse_und_feste_Kennung()
    {
        using var m = SmtpVersand.Nachricht(new(Eintrag.Id, "test@verein.example.org", "Grüße\r\nBcc: x@example.org", "Hallo", "antwort@verein.example.org"), new("Verein", "post@verein.example.org"));
        m.From.Mailboxes.Single().Address.ShouldBe("post@verein.example.org");
        m.To.Mailboxes.Single().Address.ShouldBe("test@verein.example.org");
        m.ReplyTo.Mailboxes.Single().Address.ShouldBe("antwort@verein.example.org");
        m.MessageId.ShouldBe($"{Eintrag.Id:N}@verein.example.org");
        using var puffer = new MemoryStream();
        m.WriteTo(puffer, TestContext.Current.CancellationToken);
        puffer.Position = 0;
        MimeMessage.Load(puffer, TestContext.Current.CancellationToken).Bcc.ShouldBeEmpty();   // nichts über den Betreff einschleusen
    }

    [Theory]
    [InlineData(false, null, null, null, Mailbetriebsart.Scheinbar)]
    [InlineData(false, "smtp.example.org", null, null, Mailbetriebsart.Scheinbar)]
    [InlineData(false, "smtp.example.org", " ", "true", Mailbetriebsart.Scheinbar)]    // Echtbetrieb gibt es nur in der Produktion
    [InlineData(false, "smtp.example.org", "test@verein.example.org", null, Mailbetriebsart.Umgeleitet)]
    [InlineData(true, "smtp.example.org", null, null, Mailbetriebsart.Scheinbar)]
    [InlineData(true, "smtp.example.org", "test@verein.example.org", "true", Mailbetriebsart.Umgeleitet)]
    [InlineData(true, "smtp.example.org", null, "true", Mailbetriebsart.Echt)]
    public void Echt_versendet_wird_nur_mit_Umleitung_oder_ausdruecklich(bool produktion, string? host, string? umleitung, string? echt, Mailbetriebsart erwartet)
    {
        var (dienste, geht) = Einrichten(produktion, ("Smtp:Host", host), ("Umleitung", umleitung), ("Echtbetrieb", echt), ("Absender", "post@verein.example.org"));
        using var anbieter = dienste.BuildServiceProvider();
        anbieter.GetRequiredService<Mailbetrieb>().Art.ShouldBe(erwartet);
        geht.ShouldBe(erwartet != Mailbetriebsart.Scheinbar);
        anbieter.GetServices<IZustellung>().Any().ShouldBe(geht);
    }

    [Theory]
    [InlineData("Umleitung", "keine-adresse")]
    [InlineData("AntwortAn", "a@example.org, b@example.org")]
    [InlineData("Absender", "")]
    public void Falsche_Angaben_verhindern_den_Start(string name, string wert)
    {
        var werte = new Dictionary<string, string?> { ["Smtp:Host"] = "smtp.example.org", ["Umleitung"] = "test@verein.example.org", ["Absender"] = "post@verein.example.org", [name] = wert };
        Should.Throw<InvalidOperationException>(() => Einrichten(false, werte.Select(w => (w.Key, w.Value)).ToArray())).Message.ShouldContain($"Mail:{name}");
    }

    [Fact]
    public void Kennwort_nie_unverschluesselt() =>
        Should.Throw<InvalidOperationException>(() => Einrichten(false, ("Smtp:Host", "smtp.example.org"), ("Umleitung", "test@verein.example.org"), ("Absender", "post@verein.example.org"),
            ("Smtp:Sicherheit", "Keine"), ("Smtp:Benutzer", "verein")));

    private static (ServiceCollection Dienste, bool Geht) Einrichten(bool produktion, params (string Name, string? Wert)[] werte)
    {
        var dienste = new ServiceCollection();
        var k = new ConfigurationBuilder().AddInMemoryCollection(werte.ToDictionary(w => "Mail:" + w.Name, w => w.Wert)).Build();
        return (dienste, dienste.AddMailversand(k, produktion));
    }
}
