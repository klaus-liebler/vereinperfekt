using VereinPerfekt.Domain.Finanzen;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Shop;

/// <summary>Fristen und Grenzen des Vereinsshops.</summary>
public static class Shopregeln
{
    /// <summary>Höchstens so viele Stück in einer Bestellung aus dem Netz.</summary>
    public const int HoechstensJeBestellung = 20;

    public const int HoechstensPreisCent = 100_000;

    /// <summary>So lange bleibt Ware zurückgelegt, bis online bezahlt ist …</summary>
    public const int HaltezeitMinuten = 15;

    /// <summary>… und höchstens so lange, wenn die Zahlung beim Anbieter schon läuft.</summary>
    public const int HaltezeitZahlungMinuten = 60;

    public const int UeberweisungTage = 7;

    /// <summary>So viele Tage liegt Ware bereit, die erst bei der Abholung bezahlt wird.</summary>
    public const int AbholungTage = 14;

    /// <summary>Was ein Mitglied „wie den Beitrag“ zahlt, ist nach so vielen Tagen fällig.</summary>
    public const int BeitragskontoTage = 14;

    /// <summary>Ab wann unbezahlte Ware wieder frei ist; leer = nie (Mitglieder zahlen wie den Beitrag).</summary>
    public static DateTimeOffset? FreiAb(Zahlweg zahlweg, DateTimeOffset bestellt, bool zahlungLaeuft) => zahlweg switch
    {
        Zahlweg.Online => bestellt.AddMinutes(zahlungLaeuft ? HaltezeitZahlungMinuten : HaltezeitMinuten),
        Zahlweg.Ueberweisung => TagesendeNach(bestellt, UeberweisungTage),
        Zahlweg.VorOrt => TagesendeNach(bestellt, AbholungTage),
        _ => null,
    };

    private static DateTimeOffset TagesendeNach(DateTimeOffset bestellt, int tage)
    {
        var lokal = DateOnly.FromDateTime(Vereinszeit.Lokal(bestellt)).AddDays(tage + 1).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(lokal, Vereinszeit.Zone.GetUtcOffset(lokal));
    }
}
