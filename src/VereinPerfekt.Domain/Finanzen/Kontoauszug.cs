using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>
/// Eingelesener Kontoauszug (UC-302) mit den Angaben der Bank. Überschneiden sich zwei Auszüge, stehen die gemeinsamen Umsätze nur beim ersten;
/// deshalb werden Anfangs- und Endsaldo so gehalten, wie die Bank sie nennt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Kontoauszug : Ereignissatz
{
    public string Iban { get; set; } = string.Empty;

    /// <summary>Kennung der Bank.</summary>
    public string Kennung { get; set; } = string.Empty;

    /// <summary>Tag des Endsaldos.</summary>
    public DateOnly Bis { get; set; }

    public long AnfangssaldoCent { get; set; }

    public long EndsaldoCent { get; set; }
}

/// <summary>Ein Umsatz wie von der Bank geliefert: positiv = Eingang. Nie geändert.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Kontoumsatz
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid KontoauszugId { get; set; }

    public DateOnly Buchungstag { get; set; }

    public long BetragCent { get; set; }

    public string? Gegenname { get; set; }

    public string? GegenIban { get; set; }

    public string Verwendungszweck { get; set; } = string.Empty;

    /// <summary>Unsere Referenz aus der SEPA-Datei, bei Lastschriften die Id der <see cref="Lastschrift"/>.</summary>
    public string? EndToEndReferenz { get; set; }

    public string? Bankreferenz { get; set; }

    /// <summary>ISO-Code einer Rückgabe, z. B. AM04 = Konto nicht gedeckt.</summary>
    public string? Rueckgabecode { get; set; }
}

/// <summary>
/// Der Umsatz enthält diese Zahlung. Eine Sammelgutschrift hat viele Zahlungen, eine Zahlung gehört zu höchstens einem Umsatz. Gelöst = beendet.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Umsatzzuordnung : BeendbarerArbeitsdatensatz
{
    public Guid KontoumsatzId { get; set; }

    public Guid ZahlungId { get; set; }
}
