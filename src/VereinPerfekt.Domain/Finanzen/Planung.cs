using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Einnahmen, die nicht gebucht werden, sondern als <see cref="Zahlung"/> auf eine Forderung ankommen und keine eigene <see cref="Buchungskategorie"/> haben.</summary>
public enum Zahlungsquelle
{
    [Description("Mitgliedsbeiträge")]
    Mitgliedsbeitraege,
    [Description("Ersatzbeträge für Pflichtstunden")]
    Pflichtstunden,
    [Description("Startgelder aus Anmeldungen")]
    Startgelder,

    /// <summary>Freiwilliger Aufschlag bei der Laufanmeldung. ⚑ prüfen, ob er als Spende gilt.</summary>
    [Description("Spenden bei der Laufanmeldung")]
    Spendenaufschlaege,
}

public static class Zahlungsquellen
{
    /// <summary>Steuerlicher Bereich ⚑ prüfen.</summary>
    public static Sphaere Bereich(this Zahlungsquelle quelle) => quelle == Zahlungsquelle.Startgelder ? Sphaere.Zweckbetrieb : Sphaere.Ideell;
}

/// <summary>
/// Fassung des Jahresplans (FA-319). Entwurf, bis sie mit einem Beschluss festgelegt ist; danach ändert sie sich nicht mehr, ein Nachtrag ist die nächste
/// Fassung. Es gilt die jüngste festgelegte. Beendet = verworfener Entwurf.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Planfassung : BeendbarerArbeitsdatensatz
{
    public int Jahr { get; set; }

    /// <summary>Fortlaufend je Jahr.</summary>
    public int Nummer { get; set; }

    public Guid? FestgelegtDurchId { get; set; }

    public Vorgang? FestgelegtDurch { get; set; }

    /// <summary>Beschluss, der die Fassung festlegt; gesetzt genau dann, wenn sie festgelegt ist (Prüfbedingung).</summary>
    public Guid? BeschlussId { get; set; }
}

/// <summary>
/// Geplanter Betrag eines Jahres je Kategorie, Kostenstelle und Veranstaltung: positiv = Einnahme, negativ = Ausgabe. Genau eins von Kategorie und Quelle ist gesetzt
/// (Prüfbedingung). Beendet = aus dem Entwurf gestrichen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Planposten : BeendbarerArbeitsdatensatz
{
    public Guid PlanfassungId { get; set; }

    public Guid? BuchungskategorieId { get; set; }

    public Zahlungsquelle? Quelle { get; set; }

    /// <summary>Abteilung direkt unter dem Verein; leer = ganzer Verein. Was in ihren Gruppen gebucht wird, zählt dazu.</summary>
    public Guid? EinheitId { get; set; }

    /// <summary>Veranstaltung, zu der das Geld gehört (FA-321); leer = keine bestimmte.</summary>
    public Guid? VeranstaltungId { get; set; }

    public long BetragCent { get; set; }

    /// <summary>Wie der Betrag zustande kommt, z. B. „2 Sätze Trikots“.</summary>
    public string? Text { get; set; }
}

/// <summary>
/// Zugesagtes oder erwartetes Geld, das noch nicht geflossen ist (FA-320): positiv = Einnahme, negativ = Ausgabe. Erledigt, sobald eine nicht stornierte
/// Buchung dazu gehört. Beendet = entfallen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Vormerkung : BeendbarerArbeitsdatensatz
{
    public string Bezeichnung { get; set; } = string.Empty;

    public long BetragCent { get; set; }

    /// <summary>Wann das Geld voraussichtlich fließt; danach richtet sich das Jahr.</summary>
    public DateOnly Faellig { get; set; }

    public Guid BuchungskategorieId { get; set; }

    public Guid? EinheitId { get; set; }

    /// <summary>Veranstaltung, zu der das Geld gehört (FA-321); leer = keine bestimmte.</summary>
    public Guid? VeranstaltungId { get; set; }

    public Guid? BuchungId { get; set; }
}
