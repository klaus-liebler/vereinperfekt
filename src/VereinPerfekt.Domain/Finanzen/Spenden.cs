using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>Worauf sich die Gemeinnützigkeit stützt; davon hängt ab, wie lange Bestätigungen erlaubt sind (§ 63 Abs. 5 AO).</summary>
public enum Bescheidart
{
    [Description("Freistellungsbescheid oder Anlage zum Körperschaftsteuerbescheid")]
    Freistellung,
    [Description("Feststellung der Satzung nach § 60a AO (neuer Verein)")]
    Satzungsfeststellung,
}

/// <summary>Angaben des Finanzamts zur Gemeinnützigkeit (FA-2102), Grundlage jeder Zuwendungsbestätigung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Gemeinnuetzigkeit : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public Bescheidart Bescheid { get; set; }

    public string Finanzamt { get; set; } = string.Empty;

    public string Steuernummer { get; set; } = string.Empty;

    public DateOnly BescheidVom { get; set; }

    /// <summary>Letzter Veranlagungszeitraum laut Freistellungsbescheid, z. B. „2022 bis 2024“.</summary>
    public string? Veranlagungszeitraum { get; set; }

    /// <summary>Begünstigte Zwecke, so wie sie im Satz „Förderung …“ stehen, z. B. „des Sports“.</summary>
    public string Zwecke { get; set; } = string.Empty;

    /// <summary>Mitgliedsbeiträge sind bei Sport, Freizeitkultur, Heimatpflege u. a. nicht abziehbar (§ 10b Abs. 1 Satz 8 EStG ⚑ prüfen).</summary>
    public bool BeitraegeAbziehbar { get; set; }

    /// <summary>
    /// Woraus sich der Anspruch auf Erstattung von Auslagen ergibt, z. B. „§ 12 Abs. 3 der Satzung“. Leer = ein Verzicht als Aufwandsspende wird nicht angeboten,
    /// denn ohne vorher eingeräumten Anspruch ist er keine Spende (BMF-Schreiben vom 25.11.2014 und 24.08.2016 ⚑ prüfen).
    /// </summary>
    public string? ErstattungLaut { get; set; }

    /// <summary>Seit wann der Anspruch gilt; für frühere Auslagen geht kein Verzicht.</summary>
    public DateOnly? ErstattungSeit { get; set; }

    /// <summary>
    /// Seit wann dem Finanzamt angezeigt ist, dass Bestätigungen maschinell mit eingesetzter Unterschrift entstehen (R 10b.1 Abs. 4 EStR ⚑ prüfen). Leer = es wird von Hand unterschrieben.
    /// </summary>
    public DateOnly? MaschinellSeit { get; set; }

    /// <summary>Letzter Tag, an dem mit diesem Bescheid bestätigt werden darf.</summary>
    public DateOnly BestaetigenBis => BescheidVom.AddYears(Bescheid == Bescheidart.Freistellung ? 5 : 3);
}

/// <summary>
/// Wer eine Geldspende gegeben hat: eine Person oder eine <see cref="Verein.Organisation"/>. Tag und Betrag stehen nur an der Buchung. Falsch
/// zugeordnet = beenden und neu zuordnen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Spende : BeendbarerArbeitsdatensatz
{
    public Guid BuchungId { get; set; }

    public Guid? SpenderPersonId { get; set; }

    public Guid? OrganisationId { get; set; }

    /// <summary>Nach der Frist gelöscht (FA-2107): Der Betrag bleibt, wer gespendet hat, steht nicht mehr da.</summary>
    public Guid? SpenderGeloeschtDurchId { get; set; }

    public Vorgang? SpenderGeloeschtDurch { get; set; }

    /// <summary>Wunsch der Spenderin oder des Spenders, z. B. „neue Tischtennisplatten“; leer = frei verwendbar.</summary>
    public string? Zweck { get; set; }

    /// <summary>Auslage, auf deren Erstattung die Person verzichtet hat; leer = Geld ist geflossen. Die Bestätigung muss das nennen.</summary>
    public Guid? AuslageId { get; set; }

    /// <summary>Abrechnung, auf deren Auszahlung die Person verzichtet hat; je Abteilung darin eine Spende.</summary>
    public Guid? VerguetungsabrechnungId { get; set; }

    /// <summary>Die gleich hohe Ausgabe ohne Geldfluss zu <see cref="VerguetungsabrechnungId"/>. Bei einer Auslage steht sie an der Auslage, wie bei jeder Erstattung.</summary>
    public Guid? AusgabeBuchungId { get; set; }

    /// <summary>Kein Geld geflossen, sondern auf eine Zahlung des Vereins verzichtet.</summary>
    public bool AusVerzicht => AuslageId is not null || VerguetungsabrechnungId is not null;

    /// <summary>Spendenaktion, zu der die Spende zählt (UC-2405).</summary>
    public Guid? SpendenkampagneId { get; set; }

    /// <summary>Einwilligung, öffentlich genannt zu werden (FA-2107); widerruflich.</summary>
    public bool NennungErlaubt { get; set; }
}

/// <summary>Woher ein gespendeter Gegenstand kommt; davon hängt ab, wie er bewertet wird. ⚑ prüfen.</summary>
public enum Sachherkunft
{
    [Description("aus dem Privatvermögen")]
    Privatvermoegen,
    [Description("aus dem Betriebsvermögen")]
    Betriebsvermoegen,
    [Description("trotz Nachfrage keine Angabe")]
    KeineAngabe,
}

/// <summary>
/// Gespendeter Gegenstand (FA-2103). Es fließt kein Geld, deshalb gibt es keine Buchung; Unterlagen zum Wert liegen als <see cref="Buchungsbeleg"/> dabei.
/// Beendet = irrtümlich erfasst.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Sachspende : BeendbarerArbeitsdatensatz
{
    public DateOnly Tag { get; set; }

    public Guid? SpenderPersonId { get; set; }

    public Guid? OrganisationId { get; set; }

    /// <summary>Nach der Frist gelöscht (FA-2107): Der Betrag bleibt, wer gespendet hat, steht nicht mehr da.</summary>
    public Guid? SpenderGeloeschtDurchId { get; set; }

    public Vorgang? SpenderGeloeschtDurch { get; set; }

    /// <summary>Genaue Bezeichnung, z. B. „Tischtennisplatte Modell X“.</summary>
    public string Bezeichnung { get; set; } = string.Empty;

    /// <summary>Alter, Zustand, früherer Kaufpreis; muss in der Bestätigung stehen.</summary>
    public string Zustand { get; set; } = string.Empty;

    public long WertCent { get; set; }

    /// <summary>Wie der Wert ermittelt ist, z. B. „Rechnung vom 02.03.2025 abzüglich Nutzung“.</summary>
    public string Wertermittlung { get; set; } = string.Empty;

    public Sachherkunft Herkunft { get; set; }

    /// <summary>Wunsch der Spenderin oder des Spenders.</summary>
    public string? Zweck { get; set; }

    /// <summary>Einwilligung, öffentlich genannt zu werden (FA-2107); widerruflich.</summary>
    public bool NennungErlaubt { get; set; }
}

/// <summary>Eigene Unterschrift als Bild für Dankesbriefe und Bestätigungen (FA-2104), je Person höchstens eine. Beendet = zurückgezogen; das Bild ist dann geleert.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Unterschriftsbild : BeendbarerArbeitsdatensatz
{
    public const int HoechstensBytes = 512 * 1024;

    public Guid PersonId { get; set; }

    /// <summary>PNG.</summary>
    public byte[] Bild { get; set; } = [];
}

/// <summary>Dank für eine Spende oder Sachspende, höchstens einer. Mit Mail steht der Text im Postausgang, sonst wurde ein Brief gedruckt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Spendendank : Ereignissatz
{
    public Guid? SpendeId { get; set; }

    public Guid? SachspendeId { get; set; }

    public Guid? PostausgangseintragId { get; set; }
}

/// <summary>
/// Ausgestellte Zuwendungsbestätigung mit fortlaufender Nummer (FA-2102). Die Datei ist das vorgeschriebene Doppel und wird nie neu erzeugt;
/// zurückgenommen = beendet, erst danach darf dieselbe Zuwendung wieder bestätigt werden.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Zuwendungsbestaetigung : BeendbarerArbeitsdatensatz
{
    public int Nummer { get; set; }

    public DateOnly Tag { get; set; }

    public byte[] Inhalt { get; set; } = [];
}

/// <summary>Bestätigte Zuwendung: genau eine Spende, Sachspende oder Beitragszahlung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Bestaetigungsposition
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid ZuwendungsbestaetigungId { get; set; }

    public Guid? SpendeId { get; set; }

    public Guid? SachspendeId { get; set; }

    public Guid? ZahlungId { get; set; }
}

/// <summary>Beträge in Worten, wie sie auf der Zuwendungsbestätigung stehen müssen.</summary>
public static class Zahlwort
{
    private static readonly string[] Kleine =
    [
        "", "ein", "zwei", "drei", "vier", "fünf", "sechs", "sieben", "acht", "neun", "zehn", "elf", "zwölf", "dreizehn", "vierzehn", "fünfzehn", "sechzehn",
        "siebzehn", "achtzehn", "neunzehn",
    ];

    private static readonly string[] Zehner = ["", "", "zwanzig", "dreißig", "vierzig", "fünfzig", "sechzig", "siebzig", "achtzig", "neunzig"];

    public static string Euro(long cent)
    {
        if (cent is <= 0 or >= 100_000_000)
        {
            throw new FachlicherFehler("BETRAG_UNGUELTIG", "Dieser Betrag lässt sich nicht bestätigen.");
        }

        var euro = (int)(cent / 100);
        return (euro == 0 ? "null" : Wort(euro)) + " Euro" + (cent % 100 is > 0 and var c ? $" und {Wort((int)c)} Cent" : "");
    }

    private static string Wort(int n) => n switch
    {
        // Am Ende eines Hunderters oder Tausenders heißt es „einhunderteins“, davor und allein „ein“.
        >= 1000 => (Wort(n / 1000) is var t && t.EndsWith("eins", StringComparison.Ordinal) ? t[..^1] : t) + "tausend" + Ende(n % 1000),
        >= 100 => Kleine[n / 100] + "hundert" + Ende(n % 100),
        >= 20 => (n % 10 > 0 ? Kleine[n % 10] + "und" : "") + Zehner[n / 10],
        _ => Kleine[n],
    };

    private static string Ende(int n) => n == 0 ? "" : n == 1 ? "eins" : Wort(n);
}
