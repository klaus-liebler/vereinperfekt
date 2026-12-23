using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Identitaet;

/// <summary>
/// Zugang einer Person zu VereinPerfekt (Modul 1): Kennung für die Anmeldung. Wie sich jemand ausweist (Passwort, Passkey, zweiter
/// Faktor, Identitätsdienst), verwaltet der Baustein „Anmeldung“ aus coreperfect im Anmeldekonto mit derselben Id. Eine Person hat höchstens
/// einen Zugang; was sie darf, folgt aus ihren Rollen (Funktionen, Mitgliedschaft, Sorgebeziehungen) – FA-209.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Zugang
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid PersonId { get; set; }

    /// <summary>Anmeldename, klein geschrieben (z. B. „jonas.brinkmann“).</summary>
    public string Kennung { get; set; } = string.Empty;
}

/// <summary>Sperre eines Zugangs mit Zeitraum und Grund (bitemporal wie alle veränderlichen Angaben).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(ZugangId))]
public class Zugangssperre : BitemporaleVersion
{
    public Guid ZugangId { get; set; }
}

/// <summary>Sicherheitsprotokoll (Anmeldungen, Zugangslinks, Sperren) – ohne Personendaten im Text, nur anhängend.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Sicherheitsereignis
{
    public Guid Id { get; set; } = Ids.Neu();

    public DateTimeOffset Zeitpunkt { get; set; }

    public string Art { get; set; } = string.Empty;

    public Guid? ZugangId { get; set; }

    public string Text { get; set; } = string.Empty;
}
