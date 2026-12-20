using System.ComponentModel;
using System.Globalization;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Wofür gezahlt wird; je Zweck schaltet der Verein eigene Zahlarten frei (FA-314).</summary>
public enum Zahlungszweck
{
    [Description("Beitrag")]
    Beitrag,
    [Description("Eintrittskarte")]
    Ticket,
    [Description("Startgeld")]
    Startgeld,
    [Description("Vereinsshop")]
    Shop,
    [Description("Spende")]
    Spende,
}

public enum Onlinezahlart
{
    [Description("PayPal")]
    PayPal,
    [Description("Kredit- oder Debitkarte")]
    Karte,
    [Description("Apple Pay")]
    ApplePay,
    [Description("Google Pay")]
    GooglePay,
    [Description("Wero")]
    Wero,
}

/// <summary>Vom Verein eingeschaltete Zahlart (FA-314). Ausgeschaltet = beendet. Ohne Eintrag wird nichts online gezahlt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Zahlartfreigabe : BeendbarerArbeitsdatensatz
{
    public Zahlungszweck Zweck { get; set; }

    public Onlinezahlart Zahlart { get; set; }

    /// <summary>Name des Adapters, über den gezahlt wird.</summary>
    public string Anbieter { get; set; } = string.Empty;
}

/// <summary>
/// Begonnene Online-Zahlung. Die Id ist zugleich der Idempotenzschlüssel beim Anbieter. Bezahlt ist sie, sobald eine <see cref="Zahlung"/> darauf
/// verweist; abgebrochen oder abgelaufen = beendet.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Onlinezahlung : BeendbarerArbeitsdatensatz
{
    public Guid ForderungId { get; set; }

    public Onlinezahlart Zahlart { get; set; }

    public string Anbieter { get; set; } = string.Empty;

    /// <summary>Nummer beim Anbieter; leer, solange dessen Antwort aussteht.</summary>
    public string? Referenz { get; set; }

    public long BetragCent { get; set; }
}

/// <summary>GiroCode (EPC069-12, Version 002): Die Banking-App füllt die Überweisung damit aus.</summary>
public static class GiroCode
{
    public static string Text(string empfaenger, string iban, string? bic, long betragCent, string verwendungszweck)
    {
        ArgumentNullException.ThrowIfNull(empfaenger);
        ArgumentNullException.ThrowIfNull(verwendungszweck);
        ArgumentOutOfRangeException.ThrowIfLessThan(betragCent, 1);
        return string.Join('\n', "BCD", "002", "1", "SCT", bic ?? string.Empty, Kurz(empfaenger, 70), iban,
            "EUR" + (betragCent / 100m).ToString("0.00", CultureInfo.InvariantCulture), string.Empty, string.Empty, Kurz(verwendungszweck, 140));
    }

    private static string Kurz(string s, int laenge) => s.Length > laenge ? s[..laenge] : s;
}
