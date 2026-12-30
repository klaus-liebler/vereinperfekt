using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Versammlungen;

/// <summary>Protokoll einer Versammlung als Datei zum Unterschreiben (UC-1206). Wird es berichtigt, kommt eine neue Zeile dazu; es gilt die jüngste.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Versammlungsprotokoll : Ereignissatz
{
    public Guid VersammlungId { get; set; }

    public byte[] Inhalt { get; set; } = [];
}

/// <summary>
/// Unterschrift auf dem Bildschirm unter genau dieser Fassung (FA-1205). Wer handelt, steht im Vorgang: die Person selbst oder die Leitung, auf deren Gerät sie unterschrieben hat.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Protokollunterschrift : Ereignissatz
{
    public const int HoechstensBytes = 512 * 1024;

    public Guid VersammlungsprotokollId { get; set; }

    public Guid PersonId { get; set; }

    /// <summary>PNG.</summary>
    public byte[] Bild { get; set; } = [];
}

/// <summary>Abstimmung eines Gremiums ohne Sitzung (UC-1208), offen bis alle abgestimmt haben oder jemand sie beendet. Beendet = zurückgezogen.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Umlaufverfahren : BeendbarerArbeitsdatensatz
{
    public Guid EinheitId { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Begründung und Hintergrund für die Abstimmenden.</summary>
    public string? Bemerkung { get; set; }

    public DateOnly Bis { get; set; }

    public Guid? GeschlossenDurchId { get; set; }

    public Vorgang? GeschlossenDurch { get; set; }

    /// <summary>Wer noch nicht abgestimmt hat, ist kurz vor dem Ende erinnert.</summary>
    public Guid? ErinnertDurchId { get; set; }

    public Vorgang? ErinnertDurch { get; set; }
}

/// <summary>Stimme im Umlauf, namentlich; änderbar, bis das Verfahren endet.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Umlaufstimme : Arbeitsdatensatz
{
    public Guid UmlaufverfahrenId { get; set; }

    public Guid PersonId { get; set; }

    /// <summary>Ja, Nein oder Enthaltung.</summary>
    public Optionsart Art { get; set; }
}

public enum Beschlussstand
{
    Gilt,
    Erledigt,
    Aufgehoben,
    Ersetzt,
}

/// <summary>
/// Gefasster Beschluss (UC-1304, FA-1303). Wortlaut, Datum und Gremium stehen an der Abstimmung oder am Umlaufverfahren; nur ein von Hand nachgetragener
/// Beschluss (aus der Zeit vor dem Programm) trägt sie selbst. Genau eine dieser drei Herkünfte ist gesetzt (Prüfbedingung).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Beschluss : Arbeitsdatensatz
{
    public Guid? AbstimmungId { get; set; }

    public Guid? UmlaufverfahrenId { get; set; }

    public Guid? EinheitId { get; set; }

    public DateOnly? Datum { get; set; }

    public string? Text { get; set; }

    public Beschlussstand Stand { get; set; }

    /// <summary>Jüngerer Beschluss, der diesen ersetzt.</summary>
    public Guid? ErsetzenderBeschlussId { get; set; }
}

public enum Vertraulichkeitsthema
{
    [Description("vertraulich aus anderem Grund")]
    Markiert,
    [Description("betrifft eine Person")]
    Person,
    [Description("betrifft eine Firma oder einen anderen Verein")]
    Organisation,
    [Description("Personalangelegenheit")]
    Personal,
    Vertrag,
    [Description("Ausschluss eines Mitglieds")]
    Ausschluss,
    [Description("Härtefall oder Ermäßigung")]
    Haertefall,
    [Description("Mahnung oder Zahlungsrückstand")]
    Mahnung,
    [Description("Ehrung vor der Bekanntgabe")]
    Ehrung,
}

/// <summary>
/// Warum ein Beschluss vertraulich ist (FA-1305, Klaus, 20.12.2026). Ohne geltende Zeile sehen ihn alle Mitglieder. Am Tagesordnungspunkt und am
/// Umlauf steht sie schon vor dem Beschluss; der gefasste Beschluss bekommt dann seine eigene, denn aus einem Punkt können mehrere entstehen.
/// Beendet = aufgehoben, immer mit Grund im Vorgang. Genau ein Bezug ist gesetzt (Prüfbedingung).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Vertraulichkeit : BeendbarerArbeitsdatensatz
{
    public Guid? TagesordnungspunktId { get; set; }

    public Guid? UmlaufverfahrenId { get; set; }

    public Guid? BeschlussId { get; set; }

    public Vertraulichkeitsthema Thema { get; set; }

    public Guid? PersonId { get; set; }

    public Guid? OrganisationId { get; set; }
}

public static class Umlaufregel
{
    /// <param name="ja">Zustimmungen.</param>
    /// <param name="nein">Ablehnungen.</param>
    /// <param name="stimmberechtigte">Alle, die abstimmen können.</param>
    /// <param name="mitMehrheit">Satzung oder Geschäftsordnung erlauben den Umlauf ohne Zustimmung aller (⚑ § 32 Abs. 3 BGB).</param>
    public static bool Gefasst(int ja, int nein, int stimmberechtigte, bool mitMehrheit) => mitMehrheit ? 2 * ja > stimmberechtigte && ja > nein : stimmberechtigte > 0 && ja == stimmberechtigte;
}
