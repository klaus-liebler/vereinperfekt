using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Shop;

/// <summary>Was für den ganzen Vereinsshop gilt (Modul 25). Ohne geltende Angaben gibt es keinen Shop.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Shopangaben : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public bool Offen { get; set; }

    /// <summary>Wo und wann abgeholt wird.</summary>
    public string Abholung { get; set; } = string.Empty;

    /// <summary>Rückgabe, Widerruf und Vertragsbedingungen in den Worten des Vereins (⚑ Fernabsatzrecht prüfen).</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Wohin alle Verkäufe in der Jahresrechnung zählen; in der Regel wirtschaftlicher Geschäftsbetrieb (⚑ prüfen).</summary>
    public Guid BuchungskategorieId { get; set; }

    /// <summary>Barkasse für den Verkauf am Stand; leer = nur Kartenzahlung.</summary>
    public Guid? BarkasseId { get; set; }

    /// <summary>Versandkosten je Bestellung; leer = nur Abholung (FA-2506).</summary>
    public int? VersandCent { get; set; }
}

/// <summary>
/// Fanartikel oder Vereinskleidung (UC-2501). Mit <see cref="BestellungBis"/> eine Sammelbestellung (UC-2504): Bis dahin wird ohne Bestand bestellt,
/// danach einmal beim Lieferanten. Beendet = aus dem Sortiment.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Artikel : BeendbarerArbeitsdatensatz
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Beschreibung, bei Kleidung mit Maßen statt nur Kürzeln (FA-2511).</summary>
    public string? Text { get; set; }

    public bool Veroeffentlicht { get; set; }

    /// <summary>Letzter Bestelltag der Sammelbestellung; leer = Verkauf aus dem Bestand.</summary>
    public DateOnly? BestellungBis { get; set; }

    /// <summary>So viele müssen es bei der Sammelbestellung werden.</summary>
    public int? Mindestmenge { get; set; }

    /// <summary>Wird mit Name oder Nummer bedruckt.</summary>
    public bool Aufdruck { get; set; }

    /// <summary>Wertgutschein (FA-2512): Preis = Nennwert, ohne Bestand; mit der Zahlung entstehen die Codes.</summary>
    public bool Gutschein { get; set; }

    public Guid? BildId { get; set; }

    /// <summary>Die Sammelbestellung ist geliefert und liegt zum Abholen bereit.</summary>
    public Guid? EingetroffenDurchId { get; set; }

    public Vorgang? EingetroffenDurch { get; set; }
}

/// <summary>Größe, Farbe oder Ausführung; jeder Artikel hat mindestens eine (FA-2501).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Artikelvariante : BeendbarerArbeitsdatensatz
{
    public Guid ArtikelId { get; set; }

    /// <summary>Z. B. „Größe M, blau“; bei nur einer Ausführung „Standard“.</summary>
    public string Name { get; set; } = string.Empty;

    public int Reihenfolge { get; set; }

    /// <summary>Ab diesem Bestand schlägt die Übersicht eine Nachbestellung vor.</summary>
    public int? Warnschwelle { get; set; }
}

public enum Preisgruppe
{
    [Description("Preis")]
    Normal,

    [Description("Mitgliederpreis")]
    Mitglied,

    [Description("Kinderpreis")]
    Kind,
}

/// <summary>
/// Preis einer Variante, je Gruppe und Mindestmenge (FA-2501). Es gilt immer der günstigste, der passt (<see cref="Shopregeln.Preis"/>). Wird nie
/// geändert: Der neue Preis ist eine neue Zeile, bestellt bleibt zum alten.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Artikelpreis : BeendbarerArbeitsdatensatz
{
    public Guid ArtikelvarianteId { get; set; }

    public Preisgruppe Gruppe { get; set; }

    /// <summary>Ab so vielen Stück des Artikels in einer Bestellung, gleich in welcher Größe.</summary>
    public int AbMenge { get; set; } = 1;

    public int BetragCent { get; set; }
}

public enum Bewegungsart
{
    [Description("Wareneingang")]
    Eingang,

    [Description("Inventur")]
    Inventur,

    [Description("an Team oder Helfende gegeben")]
    Abgabe,

    [Description("kaputt oder verloren")]
    Schwund,
}

/// <summary>
/// Veränderung des Bestands außerhalb von Verkäufen (FA-2504). Der Bestand selbst ist nicht gespeichert: Er ist die Summe der Bewegungen ohne die
/// verkauften <see cref="Artikelposten"/>; was storniert wird, ist deshalb von selbst wieder da.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Bestandsbewegung : Ereignissatz
{
    public Guid ArtikelvarianteId { get; set; }

    public Bewegungsart Art { get; set; }

    /// <summary>Positiv = dazu.</summary>
    public int Menge { get; set; }

    /// <summary>Einkaufspreis je Stück, nur beim Wareneingang; daraus wird die Marge gerechnet (FA-2514).</summary>
    public int? EinkaufCent { get; set; }
}

/// <summary>
/// Bestellte Artikel einer Variante. Mit der Anlage ist die Ware reserviert; ob sie bezahlt ist, sagt die Forderung. Beendet = verfallen, abbestellt
/// oder zurückgegeben.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Artikelposten : BeendbarerArbeitsdatensatz
{
    public Guid BestellungId { get; set; }

    public Guid ArtikelvarianteId { get; set; }

    public Guid ArtikelpreisId { get; set; }

    public int Menge { get; set; }

    /// <summary>Für wen ein Mitglied bestellt: sich selbst oder ein Kind; leer bei Gästen und am Stand.</summary>
    public Guid? FuerPersonId { get; set; }

    /// <summary>Name auf dem Rücken.</summary>
    [Schutzstufe(Schutzstufe.Sensibel)]
    public string? Aufdruck { get; set; }

    public int? Rueckennummer { get; set; }

    /// <summary>Was der Verein auf den ganzen Posten zuzahlt (FA-2511); wie viel, sehen nur die Person selbst und wer den Shop führt (Q-26).</summary>
    public int ZuschussCent { get; set; }

    /// <summary>Aus welcher Teambestellung der Posten stammt; je Kind gilt höchstens einer.</summary>
    public Guid? TeambestellungId { get; set; }

    public Guid? AusgegebenDurchId { get; set; }

    public Vorgang? AusgegebenDurch { get; set; }
}

/// <summary>
/// Vorschlag an ein ganzes Team, einen Artikel zu bestellen (UC-2505). Wer dazugehört, folgt aus den Mitgliedschaften; bestellt wird je Kind durch Eltern
/// oder Volljährige selbst, als gewöhnlicher <see cref="Artikelposten"/>. Beendet = zurückgezogen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Teambestellung : BeendbarerArbeitsdatensatz
{
    public Guid ArtikelId { get; set; }

    public Guid EinheitId { get; set; }

    /// <summary>Letzter Tag zum Bestätigen.</summary>
    public DateOnly Frist { get; set; }

    /// <summary>Was der Verein je Stück für alle zuzahlt (FA-2511).</summary>
    public int ZuschussCent { get; set; }

    public string? Text { get; set; }
}

/// <summary>Abweichende Angabe zu einem Kind in einer Teambestellung; ohne sie gilt, was für das Team gilt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Teamangabe : Arbeitsdatensatz
{
    public Guid TeambestellungId { get; set; }

    public Guid PersonId { get; set; }

    /// <summary>Eigener Zuschuss statt dem des Teams; ihn sehen nur die Familie und wer den Shop führt (Q-26).</summary>
    public int? ZuschussCent { get; set; }

    /// <summary>Die Familie braucht nichts, z. B. weil das Kind das Trikot schon hat.</summary>
    public bool KeinBedarf { get; set; }
}
