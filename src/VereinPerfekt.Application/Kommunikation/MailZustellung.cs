using VereinPerfekt.Domain.Kommunikation;

namespace VereinPerfekt.Application.Kommunikation;

/// <param name="Umleitung">Testmodus: Jede Mail geht an diese eine Adresse; leer = an die Empfänger.</param>
/// <param name="AntwortAn">Antwortadresse (Reply-To) aller Mails; leer = keine.</param>
public sealed record Mailoptionen(string? Umleitung, string? AntwortAn);

/// <summary>Fertige Mail für einen Versandweg.</summary>
public sealed record Mail(Guid Id, string An, string Betreff, string Text, string? AntwortAn);

/// <summary>Port für den technischen Versand: SMTP, später Brevo. Bekommt nur, was <see cref="MailZustellung"/> freigibt.</summary>
public interface IMailversand
{
    string Name { get; }

    /// <summary>Wirft, wenn die Mail nicht angenommen wurde; der Postausgang versucht es dann später noch einmal.</summary>
    Task SendenAsync(Mail mail, CancellationToken abbruch = default);
}

public enum Mailbetriebsart
{
    /// <summary>Es geht nichts hinaus.</summary>
    Scheinbar,

    /// <summary>Testmodus: Alles geht an die Umleitungsadresse.</summary>
    Umgeleitet,

    Echt,
}

/// <summary>Wie Mails gerade hinausgehen, für die Anzeige im Postausgang; ohne Adressen.</summary>
public sealed record Mailbetrieb(Mailbetriebsart Art, string? Hinweis = null);

/// <summary>
/// Einziger Weg vom Postausgang zu einem echten Versand. Umleitung und Antwortadresse gelten deshalb für jeden Anbieter gleich (FA-412). Der
/// Postausgang behält die eigentliche Adresse.
/// </summary>
public sealed class MailZustellung(IMailversand versand, Mailoptionen optionen) : IZustellung
{
    public string Name => versand.Name;

    public IReadOnlyList<Zustellweg> Wege => [Zustellweg.Mail];

    public async Task<Zustellergebnis> ZustellenAsync(Postausgangseintrag eintrag, Pushabo? geraet, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(eintrag);
        await versand.SendenAsync(Aufbereiten(eintrag), abbruch);
        return new(true, optionen.Umleitung is null ? null : "Testmodus: an die Umleitungsadresse");
    }

    private Mail Aufbereiten(Postausgangseintrag e)
    {
        if (optionen.Umleitung is not { } umleitung)
        {
            return new(e.Id, e.Adresse!, e.Betreff, e.Text, optionen.AntwortAn);
        }

        // Die letzten Stellen der Id sind zufällig, die ersten nur die Uhrzeit.
        var wer = e.EmpfaengerPersonId is { } p ? $"Person {p.ToString("N")[^6..]}" : e.MitgliedsantragId is { } a ? $"Antrag {a.ToString("N")[^6..]}" : "unbekannt";
        return new(e.Id, umleitung, $"[Test → {wer}] {e.Betreff}",
            $"TESTMODUS: Diese Mail wurde umgeleitet.\nEigentlich an: {e.Adresse} ({wer})\nAnlass: {e.Anlass}\n----------------------------------------\n\n{e.Text}", optionen.AntwortAn);
    }
}
