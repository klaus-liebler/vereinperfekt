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
}

/// <summary>
/// Was ein Gast ohne Konto in einem Zug bestellt oder anmeldet: Startplätze (FA-2301), Eintrittskarten (FA-1505), später auch Artikel (FA-2502). Sie
/// zahlt die Forderung, empfängt die Mails und gehört zum persönlichen Link. Worum es geht, sagen <c>Laufstart</c> und <c>Karte</c>. Name und Kontakt
/// sind beim Verkauf vor Ort und nach der Löschfrist leer, die Zeile bleibt als Bezug der Forderung.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Bestellung : Arbeitsdatensatz
{
    public string? Name { get; set; }

    public string? Mail { get; set; }

    public string? Telefon { get; set; }

    public Zahlweg Zahlweg { get; set; }
}
