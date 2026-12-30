using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Sponsoring;

/// <summary>Wer bei einer Firma oder Stiftung zuständig ist (FA-2401): eine Person wie jede andere, nur ohne Mitgliedschaft.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Ansprechpartner : BeendbarerArbeitsdatensatz
{
    public Guid OrganisationId { get; set; }

    public Guid PersonId { get; set; }

    /// <summary>Was die Person dort macht, z. B. „Marketing“.</summary>
    public string? Aufgabenbereich { get; set; }
}

public enum Kontaktanlass
{
    [Description("Gespräch")]
    Gespraech,

    Telefonat,

    [Description("Mail oder Brief")]
    Schreiben,

    Angebot,

    Zusage,

    Absage,
}

/// <summary>Was mit einem Sponsor oder Förderer besprochen wurde (UC-2401). Der nächste Schritt ist eine <see cref="Veranstaltungen.Aufgabe"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Sponsorkontakt : Ereignissatz
{
    public Guid OrganisationId { get; set; }

    public DateOnly Tag { get; set; }

    public Kontaktanlass Anlass { get; set; }

    public string Text { get; set; } = string.Empty;
}

/// <summary>Sponsoringpaket (UC-2402); was es kostet und wie oft es zu haben ist, steht in den <see cref="Paketangaben"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Sponsoringpaket
{
    public Guid Id { get; set; } = Ids.Neu();
}

/// <summary>Angaben zum Paket ab einem Tag. Ein Ende heißt: danach nicht mehr im Angebot; laufende Verträge bleiben.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(SponsoringpaketId))]
public class Paketangaben : BitemporaleVersion
{
    public Guid SponsoringpaketId { get; set; }

    public string Bezeichnung { get; set; } = string.Empty;

    public string? Text { get; set; }

    /// <summary>Für ein Jahr, ohne Umsatzsteuer.</summary>
    public long JahrespreisCent { get; set; }

    /// <summary>So viele Sponsoren können es gleichzeitig haben (Banden am Platz); leer = beliebig viele.</summary>
    public int? Kontingent { get; set; }

    /// <summary>Bestimmt die Sphäre der Einnahme (FA-2403); nie eine Kategorie für Spenden.</summary>
    public Guid BuchungskategorieId { get; set; }

    /// <summary>0 = keine Umsatzsteuer (Kleinunternehmer ⚑).</summary>
    public int UmsatzsteuerProzent { get; set; }
}

public enum Leistungsart
{
    Bande,

    Trikot,

    /// <summary>Das Logo läuft auf der Folie „Sponsoren“ der Turnier-Monitore.</summary>
    [Description("Logo auf dem Monitor")]
    Monitor,

    [Description("Anzeige im Programmheft")]
    Programmheft,

    [Description("Nennung auf der Website")]
    Website,

    /// <summary>Das Logo steht auf den Urkunden der Laufevents (FA-2308).</summary>
    [Description("Logo auf Urkunden")]
    Urkunde,

    [Description("Durchsage oder Spot")]
    Durchsage,

    Freikarten,

    [Description("Sonstiges")]
    Sonstiges,
}

/// <summary>Was zu einem Paket gehört: Vorlage für die Gegenleistungen neuer Verträge.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Paketleistung : BeendbarerArbeitsdatensatz
{
    public Guid SponsoringpaketId { get; set; }

    public Leistungsart Art { get; set; }

    public string Text { get; set; } = string.Empty;
}

/// <summary>Vertrag mit einem Sponsor über ein Paket (UC-2403); Laufzeit und Betrag stehen in den <see cref="Vertragsangaben"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Sponsoringvertrag
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid OrganisationId { get; set; }

    public Guid SponsoringpaketId { get; set; }
}

public enum Zahlungsrhythmus
{
    [Description("jährlich")]
    Jaehrlich,

    [Description("halbjährlich")]
    Halbjaehrlich,

    [Description("vierteljährlich")]
    Vierteljaehrlich,
}

/// <summary>Vereinbarter Betrag für eine Laufzeit. Eine Verlängerung ist eine neue Version ab dem bisherigen Ende (FA-2402).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(SponsoringvertragId))]
public class Vertragsangaben : BitemporaleVersion
{
    public Guid SponsoringvertragId { get; set; }

    /// <summary>Ohne Umsatzsteuer.</summary>
    public long JahresbetragCent { get; set; }

    public Zahlungsrhythmus Rhythmus { get; set; }
}

/// <summary>Was der Verein dem Sponsor schuldet (UC-2404). Erbracht ist es mit einem <see cref="Leistungsnachweis"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Gegenleistung : BeendbarerArbeitsdatensatz
{
    public Guid SponsoringvertragId { get; set; }

    public Leistungsart Art { get; set; }

    public string Text { get; set; } = string.Empty;
}

/// <summary>Beleg für den Sponsor, dass es die Leistung gab: Tag, Notiz und möglichst ein Foto.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Leistungsnachweis : Ereignissatz
{
    public Guid GegenleistungId { get; set; }

    public DateOnly Tag { get; set; }

    public string? Text { get; set; }

    public Guid? BildId { get; set; }
}

/// <summary>So oft lief das Logo seit dem letzten Eintrag auf den Monitoren eines Turniers (FA-2404); jeder Bildschirm zählt einzeln.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Sponsoreinblendung : Ereignissatz
{
    public Guid OrganisationId { get; set; }

    public Guid TurnierId { get; set; }

    public int Anzahl { get; set; }
}

/// <summary>Verschickte Rechnung als Datei; sie bleibt, wie sie war, auch wenn die Firma umzieht.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Rechnung : Ereignissatz
{
    public Guid ForderungId { get; set; }

    public byte[] Inhalt { get; set; } = [];
}

/// <summary>Spendenaktion mit Ziel (UC-2405). Gezählt wird, was gebucht ist und ihr Kennwort trägt oder ihr zugeordnet wurde.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Spendenkampagne : BeendbarerArbeitsdatensatz
{
    public string Bezeichnung { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public long ZielCent { get; set; }

    public DateOnly Ab { get; set; }

    /// <summary>Letzter Tag; leer = bis das Ziel erreicht ist.</summary>
    public DateOnly? Bis { get; set; }

    /// <summary>Steht im Verwendungszweck und in der öffentlichen Adresse, z. B. „flutlicht“; nie neu vergeben.</summary>
    public string Kennwort { get; set; } = string.Empty;
}

/// <summary>Antrag auf Fördermittel (UC-2406). Stand und Beträge folgen aus den <see cref="Foerderschritt"/>en, Fristen sind Aufgaben.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Foerderantrag : BeendbarerArbeitsdatensatz
{
    /// <summary>Wer fördert: Stadt, Landessportbund, Stiftung.</summary>
    public Guid OrganisationId { get; set; }

    public string Bezeichnung { get; set; } = string.Empty;

    /// <summary>Programm, Auflagen und Notizen.</summary>
    public string? Text { get; set; }

    /// <summary>Gruppe, der die Förderung dient; leer = ganzer Verein.</summary>
    public Guid? EinheitId { get; set; }
}

public enum Foerderschrittart
{
    [Description("beantragt")]
    Beantragt,

    [Description("bewilligt")]
    Bewilligt,

    [Description("abgelehnt")]
    Abgelehnt,

    [Description("Mittel abgerufen")]
    Abgerufen,

    [Description("Verwendung nachgewiesen")]
    Nachgewiesen,
}

/// <summary>Ein Schritt eines Förderantrags, mit dem Betrag, um den es dabei ging.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Foerderschritt : Ereignissatz
{
    public Guid FoerderantragId { get; set; }

    public Foerderschrittart Art { get; set; }

    public DateOnly Tag { get; set; }

    public long? BetragCent { get; set; }
}

/// <summary>Zweckbindung: Diese Buchung ist Einnahme oder Ausgabe der Förderung und steht im Verwendungsnachweis. Jede Buchung höchstens einmal.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Foerderbuchung : BeendbarerArbeitsdatensatz
{
    public Guid FoerderantragId { get; set; }

    public Guid BuchungId { get; set; }
}

/// <param name="Ab">Erster Tag des Zeitraums, für den gezahlt wird.</param>
/// <param name="Bis">Erster Tag danach.</param>
public sealed record Rate(DateOnly Ab, DateOnly Bis, long NettoCent);

public static class Sponsoringregeln
{
    /// <summary>Kleinere Gruppen stehen in Förderanträgen ohne Zahl, damit niemand erkennbar ist.</summary>
    public const int KleinsteGruppe = Gemeinsam.Kleingruppen.Personen;

    /// <summary>So früh vor dem Ende wird die Verlängerung vorgeschlagen.</summary>
    public const int VerlaengerungVorlaufTage = 90;

    /// <summary>So früh vor dem Zeitraum lässt sich die Rechnung schreiben.</summary>
    public const int RechnungVorlaufTage = 30;

    public const int ZahlungszielTage = 14;

    public static int Monate(Zahlungsrhythmus r) => r switch { Zahlungsrhythmus.Vierteljaehrlich => 3, Zahlungsrhythmus.Halbjaehrlich => 6, _ => 12 };

    /// <summary>
    /// Zahlungsplan einer Laufzeit. Ein angebrochener Zeitraum am Ende kostet anteilig nach Monaten, ein angebrochener Monat zählt ganz.
    /// Rundungsreste gleicht die nächste Rate aus, damit ein volles Jahr genau den Jahresbetrag ergibt.
    /// </summary>
    public static IReadOnlyList<Rate> Raten(DateOnly ab, DateOnly bis, long jahresbetragCent, Zahlungsrhythmus rhythmus)
    {
        var (raten, schritt, monate) = (new List<Rate>(), Monate(rhythmus), 0);
        while (ab.AddMonths(monate) < bis)
        {
            var dauer = 1;
            while (dauer < schritt && ab.AddMonths(monate + dauer) < bis)
            {
                dauer++;
            }

            var ende = ab.AddMonths(monate + dauer);
            raten.Add(new(ab.AddMonths(monate), ende < bis ? ende : bis, jahresbetragCent * (monate + dauer) / 12 - jahresbetragCent * monate / 12));
            monate += dauer;
        }

        return raten;
    }

    public static long Umsatzsteuer(long nettoCent, int prozent) => (long)Math.Round(nettoCent * prozent / 100m, MidpointRounding.AwayFromZero);

    /// <summary>Höchste Zahl gleichzeitig laufender Zeiträume innerhalb von [ab, bis).</summary>
    public static int HoechstensGleichzeitig(IReadOnlyCollection<(DateOnly Ab, DateOnly? Bis)> zeitraeume, DateOnly ab, DateOnly bis) =>
        zeitraeume.Select(z => z.Ab).Where(t => t > ab && t < bis).Append(ab).Max(t => zeitraeume.Count(z => z.Ab <= t && (z.Bis is null || t < z.Bis)));

    /// <summary>Kleinbuchstaben, Ziffern und Bindestrich: geht in jede Adresse und jeden Verwendungszweck.</summary>
    public static bool KennwortGueltig(string kennwort)
    {
        ArgumentNullException.ThrowIfNull(kennwort);
        return kennwort.Length is >= 4 and <= 30 && kennwort.All(z => char.IsAsciiLetterLower(z) || char.IsAsciiDigit(z) || z == '-');
    }
}
