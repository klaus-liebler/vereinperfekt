using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Wie ein Gast zahlen will; davon hängt ab, wie lange Plätze ohne Zahlung gehalten werden.</summary>
public enum Zahlweg
{
    [Description("Überweisung")]
    Ueberweisung,
    [Description("online")]
    Online,

    /// <summary>Vor Ort, bar oder mit Karte: Abholung einer Reservierung, Abendkasse, Nachmeldung.</summary>
    [Description("vor Ort")]
    VorOrt,

    /// <summary>Nur für Mitglieder: Die Forderung geht an die Person und läuft wie ein Beitrag, auch per Lastschrift (UC-2503).</summary>
    [Description("wie der Beitrag")]
    Beitragskonto,
}

/// <summary>
/// Was jemand in einem Zug bestellt oder anmeldet: Startplätze (FA-2301), Eintrittskarten (FA-1505), Artikel (FA-2501). Bei Gästen ohne Konto zahlt sie
/// die Forderung, empfängt die Mails und gehört zum persönlichen Link; bei Mitgliedern steht nur die Person hier. Worum es geht, sagen
/// <c>Laufstart</c>, <c>Karte</c> und <c>Artikelposten</c>. Name und Kontakt sind beim Verkauf vor Ort und nach der Löschfrist leer, die Zeile bleibt
/// als Bezug der Forderung.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Bestellung : Arbeitsdatensatz
{
    /// <summary>Angemeldetes Mitglied; dann bleiben Name und Kontakt leer, und die Forderung geht an diese Person.</summary>
    public Guid? PersonId { get; set; }

    public string? Name { get; set; }

    public string? Mail { get; set; }

    public string? Telefon { get; set; }

    public Zahlweg Zahlweg { get; set; }
}
