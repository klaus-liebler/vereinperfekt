using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Karten;

/// <summary>Saalplan einer Spielstätte (FA-1501), unabhängig von einer Veranstaltung und wiederverwendbar. Beendet = nicht mehr zur Auswahl.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Saalplan : BeendbarerArbeitsdatensatz
{
    public string Name { get; set; } = string.Empty;
}

/// <summary>Bereich eines Saalplans mit eigenem Preis, z. B. „Parkett“ oder „Empore“.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Platzgruppe : Arbeitsdatensatz
{
    public Guid SaalplanId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Reihenfolge { get; set; }
}

public enum Platzart
{
    [Description("Sitzplatz")]
    Sitzplatz,
    [Description("Rollstuhlplatz")]
    Rollstuhl,

    /// <summary>Neben einem Rollstuhlplatz; online nur zusammen mit einem (FA-609).</summary>
    [Description("Begleitplatz")]
    Begleitung,
}

/// <summary>
/// Ein Platz. <see cref="X"/> und <see cref="Y"/> sind Spalte und Zeile im gezeichneten Raster, Zeile 0 liegt vor der Bühne. Der Saalplan steht
/// zusätzlich zur Platzgruppe hier, damit die Datenbank doppelte Plätze im ganzen Saal verhindert; ein zusammengesetzter Fremdschlüssel hält beides gleich.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Platz : BeendbarerArbeitsdatensatz
{
    public Guid SaalplanId { get; set; }

    public Guid PlatzgruppeId { get; set; }

    public string Reihe { get; set; } = string.Empty;

    public int Nummer { get; set; }

    public int X { get; set; }

    public int Y { get; set; }

    public Platzart Art { get; set; }

    /// <summary>Kurzer, stufenloser Weg zum Ausgang (FA-609).</summary>
    public bool AmAusgang { get; set; }
}

/// <summary>
/// Kartenverkauf zu einer Vorstellung, einem Konzert oder einem Fest (Modul 15): Programmpunkt einer Veranstaltung, mit Saalplan oder mit freier
/// Platzwahl bis zu einer Höchstzahl. Beendet = gestrichen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Kartenverkauf : BeendbarerArbeitsdatensatz, Veranstaltungen.ITagespunkt
{
    public Guid VeranstaltungId { get; set; }

    /// <summary>Tag der Veranstaltung: 0 = erster Tag (<see cref="Veranstaltungen.ITagespunkt"/>).</summary>
    public int Tagversatz { get; set; }

    /// <summary>Leer = Ort der Veranstaltung.</summary>
    public string? Ort { get; set; }

    public string Bezeichnung { get; set; } = string.Empty;

    public TimeOnly Beginn { get; set; }

    /// <summary>Leer = wie Beginn.</summary>
    public TimeOnly? Einlass { get; set; }

    /// <summary>Leer = freie Platzwahl.</summary>
    public Guid? SaalplanId { get; set; }

    /// <summary>So viele Karten gibt es bei freier Platzwahl; mit Saalplan zählen die Plätze.</summary>
    public int? Kontingent { get; set; }

    /// <summary>Beginn des Online-Verkaufs; leer = noch zu.</summary>
    public DateTimeOffset? VerkaufAb { get; set; }

    public DateTimeOffset VerkaufBis { get; set; }

    /// <summary>Reservieren und an der Abendkasse zahlen erlaubt.</summary>
    public bool Reservierung { get; set; }

    /// <summary>So viele Minuten vor Beginn werden nicht abgeholte Reservierungen frei (UC-1507).</summary>
    public int AbholungMinuten { get; set; }

    /// <summary>Wohin der Eintritt in der Jahresrechnung zählt; sie bestimmt den steuerlichen Bereich (⚑ prüfen).</summary>
    public Guid BuchungskategorieId { get; set; }

    /// <summary>Barkasse der Abendkasse; leer = keine Barzahlung vor Ort.</summary>
    public Guid? BarkasseId { get; set; }

    public string? Text { get; set; }
}

/// <summary>
/// Laden, der Karten eines Verkaufs für den Verein verkauft (FA-2513), über einen eigenen Link ohne Konto. Was dort verkauft und noch nicht abgerechnet
/// ist, steht in einer <c>Bestellung</c> ohne Forderung; die Abrechnung fordert sie als Ganzes von der Stelle. Beendet = verkauft nicht mehr.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Vorverkaufsstelle : BeendbarerArbeitsdatensatz
{
    public Guid KartenverkaufId { get; set; }

    public Guid OrganisationId { get; set; }

    /// <summary>So viele Karten darf die Stelle höchstens verkaufen. Es wird nichts zurückgehalten.</summary>
    public int Kontingent { get; set; }
}

public enum Kartenart
{
    [Description("Normalpreis")]
    Normal,

    /// <summary>Wofür, steht im Namen des Preises; die Karte zeigt nur „ermäßigt“ (Q-26).</summary>
    [Description("ermäßigt")]
    Ermaessigt,

    /// <summary>Begleitperson, kostenlos; höchstens eine je anderer Karte (FA-609).</summary>
    [Description("Begleitperson")]
    Begleitung,

    /// <summary>Ehrengäste, Mitwirkende; gibt nur die Leitung oder die Kasse aus.</summary>
    [Description("Freikarte")]
    Freikarte,
}

/// <summary>Preis einer Kartenart, je Platzgruppe oder für alle. Wird nie geändert, sobald Karten daran hängen: Der neue Preis ist eine neue Zeile.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Kartenpreis : BeendbarerArbeitsdatensatz
{
    public Guid KartenverkaufId { get; set; }

    public Guid? PlatzgruppeId { get; set; }

    public Kartenart Art { get; set; }

    public string Name { get; set; } = string.Empty;

    public int BetragCent { get; set; }
}

/// <summary>
/// Eintrittskarte. Mit der Anlage ist der Platz gehalten, mit der Ausstellung gilt sie und hat einen Code, beim Einlass wird sie entwertet. Beendet
/// = verfallen, abbestellt oder storniert; der Platz ist wieder frei. Der Verkauf steht zusätzlich zum Preis hier, damit die Datenbank jeden Platz je
/// Vorstellung nur einmal hergibt (FA-1502); ein zusammengesetzter Fremdschlüssel hält beides gleich.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Karte : BeendbarerArbeitsdatensatz
{
    public Guid BestellungId { get; set; }

    public Guid KartenverkaufId { get; set; }

    public Guid KartenpreisId { get; set; }

    /// <summary>Leer bei freier Platzwahl.</summary>
    public Guid? PlatzId { get; set; }

    /// <summary>Zufällig, Inhalt des QR-Codes; erst mit der Ausstellung.</summary>
    [Schutzstufe(Schutzstufe.Sensibel)]
    public string? Code { get; set; }

    public Guid? AusgestelltDurchId { get; set; }

    public Vorgang? AusgestelltDurch { get; set; }

    public Guid? EntwertetDurchId { get; set; }

    public Vorgang? EntwertetDurch { get; set; }
}
