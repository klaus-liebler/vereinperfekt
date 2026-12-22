using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace VereinPerfekt.Infrastructure.Zustellung;

public enum Mailsicherheit
{
    StartTls,
    Tls,

    /// <summary>Unverschlüsselt; nur für einen Mailserver auf demselben Rechner und ohne Anmeldung.</summary>
    Keine,
}

/// <summary>Mailversand über SMTP mit MailKit (FA-412).</summary>
public sealed class SmtpVersand(string host, int port, Mailsicherheit sicherheit, string? benutzer, string? kennwort, MailboxAddress absender) : IMailversand
{
    public string Name => "SMTP";

    public async Task SendenAsync(Mail mail, CancellationToken abbruch = default)
    {
        using var nachricht = Nachricht(mail, absender);
        using var smtp = new SmtpClient { Timeout = 30_000 };
        await smtp.ConnectAsync(host, port, sicherheit switch
        {
            Mailsicherheit.Tls => SecureSocketOptions.SslOnConnect,
            Mailsicherheit.Keine => SecureSocketOptions.None,
            _ => SecureSocketOptions.StartTls,
        }, abbruch);
        if (benutzer is not null)
        {
            await smtp.AuthenticateAsync(benutzer, kennwort ?? "", abbruch);
        }

        await smtp.SendAsync(new MailKit.SendRequest(nachricht), abbruch);
        await smtp.DisconnectAsync(true, abbruch);
    }

    internal static MimeMessage Nachricht(Mail mail, MailboxAddress absender)
    {
        var m = new MimeMessage { Subject = mail.Betreff, Body = Inhalt(mail) };
        m.From.Add(absender);
        m.To.Add(MailboxAddress.Parse(mail.An));
        if (mail.AntwortAn is { } antwort)
        {
            m.ReplyTo.Add(MailboxAddress.Parse(antwort));
        }

        // Gleiche Kennung bei jeder Wiederholung, damit Doppeltes erkennbar ist.
        m.MessageId = $"{mail.Id:N}@{absender.Domain}";
        m.Headers.Add("Auto-Submitted", "auto-generated");
        return m;
    }

    /// <summary>Gestaltete Mails enthalten immer auch den Klartext; Bilder hängen an der Mail, statt beim Lesen nachgeladen zu werden.</summary>
    private static MimeEntity Inhalt(Mail mail)
    {
        if (mail.Html is null)
        {
            return new TextPart("plain") { Text = mail.Text };
        }

        var bau = new BodyBuilder { TextBody = mail.Text, HtmlBody = $"<!DOCTYPE html><html lang=\"de\"><body>{mail.Html}</body></html>" };
        foreach (var b in mail.Bilder)
        {
            var bild = bau.LinkedResources.Add($"bild.{(b.Typ == "image/png" ? "png" : "jpg")}", b.Inhalt, ContentType.Parse(b.Typ));
            bild.ContentId = b.Kennung;
        }

        return bau.ToMessageBody();
    }
}

public static class Mailregistrierung
{
    /// <summary>
    /// Richtet den echten Mailversand ein, wenn „Mail:Smtp:Host“ gesetzt ist und feststeht, wohin: mit „Mail:Umleitung“ alles an eine Adresse, ohne nur in
    /// der Produktion und mit „Mail:Echtbetrieb=true“. Sonst bleibt der Mock, damit nie versehentlich echte Mitglieder Post bekommen.
    /// </summary>
    /// <returns>Ob Mails wirklich hinausgehen.</returns>
    public static bool AddMailversand(this IServiceCollection dienste, IConfiguration konfiguration, bool produktion)
    {
        ArgumentNullException.ThrowIfNull(dienste);
        ArgumentNullException.ThrowIfNull(konfiguration);
        var k = konfiguration.GetSection("Mail");
        var host = Wert(k, "Smtp:Host");
        var optionen = new Mailoptionen(Adresse(k, "Umleitung"), Adresse(k, "AntwortAn"));
        if (host is null || (optionen.Umleitung is null && !(produktion && k.GetValue("Echtbetrieb", false))))
        {
            dienste.AddSingleton(new Mailbetrieb(Mailbetriebsart.Scheinbar, host is null ? null
                : produktion ? "Ein Mailserver ist eingetragen, aber weder Mail:Umleitung noch Mail:Echtbetrieb." : "Ein Mailserver ist eingetragen, aber keine Mail:Umleitung."));
            return false;
        }

        var absender = new MailboxAddress(Wert(k, "Absendername") ?? "VereinPerfekt", Adresse(k, "Absender") ?? throw new InvalidOperationException("Mail:Absender fehlt."));
        var sicherheit = k.GetValue("Smtp:Sicherheit", Mailsicherheit.StartTls);
        var benutzer = Wert(k, "Smtp:Benutzer");
        if (sicherheit == Mailsicherheit.Keine && benutzer is not null)
        {
            throw new InvalidOperationException("Mail:Smtp:Sicherheit=Keine geht nur ohne Anmeldung, sonst ginge das Kennwort unverschlüsselt hinaus.");
        }

        dienste.AddSingleton(new Mailbetrieb(optionen.Umleitung is null ? Mailbetriebsart.Echt : Mailbetriebsart.Umgeleitet));
        dienste.AddSingleton(optionen);
        dienste.AddSingleton<IMailversand>(new SmtpVersand(host, k.GetValue("Smtp:Port", 587), sicherheit, benutzer, Wert(k, "Smtp:Kennwort"), absender));
        dienste.AddSingleton<IZustellung, MailZustellung>();
        return true;
    }

    private static string? Wert(IConfigurationSection k, string name) => string.IsNullOrWhiteSpace(k[name]) ? null : k[name]!.Trim();

    /// <summary>Ein Tippfehler soll den Start verhindern und nicht erst beim Versand auffallen. Die Meldung nennt den Wert nicht.</summary>
    private static string? Adresse(IConfigurationSection k, string name) => Wert(k, name) is not { } w ? null
        : MailboxAddress.TryParse(w, out var a) && a.Address == w && w.Contains('@', StringComparison.Ordinal) ? w : throw new InvalidOperationException($"Mail:{name} ist keine gültige Mailadresse.");
}
