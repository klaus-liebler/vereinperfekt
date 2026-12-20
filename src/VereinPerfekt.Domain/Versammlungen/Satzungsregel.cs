using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Versammlungen;

public enum Satzungsregelart
{
    [Description("Ladungsfrist")]
    Ladungsfrist,
    [Description("Anträge zur Tagesordnung spätestens")]
    Antragsfrist,
    [Description("Einladung per Mail erlaubt")]
    EinladungPerMail,
    [Description("Beschlussfähig ab")]
    Beschlussfaehigkeit,
    [Description("Vollmachten, die eine Person höchstens annehmen darf")]
    Vollmachten,
    [Description("Rein virtuelle Versammlung erlaubt")]
    VirtuelleVersammlung,
    [Description("Umlaufbeschluss ohne Zustimmung aller erlaubt")]
    UmlaufMitMehrheit,
    [Description("Stimmrecht für passive Mitglieder")]
    StimmrechtPassiv,
    [Description("Stimmrecht für fördernde Mitglieder")]
    StimmrechtFoerdernd,
    [Description("Stimmrecht für Ehrenmitglieder")]
    StimmrechtEhrenmitglied,
    [Description("Stimmrecht bei ruhender Mitgliedschaft")]
    StimmrechtRuhend,
    [Description("Bei Wahlen genügt die höchste Stimmenzahl")]
    RelativeMehrheitBeiWahlen,
}

public enum Regeleinheit
{
    JaNein,
    [Description("Tage vorher")]
    Tage,
    [Description("Prozent der Stimmberechtigten")]
    Prozent,
    Anzahl,
}

/// <summary>
/// Vom Verein eingetragener Wert einer Regel aus der Satzung, mit Fundstelle (FA-1302), versioniert. Fehlt eine Zeile, gilt die Vorgabe
/// (<see cref="Satzungsregeln.Vorgabe"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(Art))]
public class Satzungsregel : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public Satzungsregelart Art { get; set; }

    /// <summary>Tage, Prozent oder Anzahl; bei Ja/Nein 1 oder 0.</summary>
    public int Wert { get; set; }

    /// <summary>Stelle in der Satzung, z. B. „§ 9 Abs. 2“.</summary>
    public string? Fundstelle { get; set; }
}

/// <param name="Wert">Geltender Wert.</param>
/// <param name="Fundstelle">Leer, solange nur die Vorgabe gilt.</param>
/// <param name="Eingetragen">Vom Verein bestätigt, nicht nur Vorgabe.</param>
public sealed record Regelwert(int Wert, string? Fundstelle, bool Eingetragen);

/// <summary>
/// Geltende Regeln für Versammlungen (FA-1201). Die Vorgaben sind übliche Werte und ersetzen nicht den Blick in die Satzung (⚑ prüfen: §§ 32, 33 BGB,
/// Satzung des Vereins).
/// </summary>
public sealed class Satzungsregeln(IReadOnlyDictionary<Satzungsregelart, Regelwert> eingetragen)
{
    public static int Vorgabe(Satzungsregelart art) => art switch
    {
        Satzungsregelart.Ladungsfrist => 14,
        Satzungsregelart.Antragsfrist => 7,
        Satzungsregelart.EinladungPerMail or Satzungsregelart.StimmrechtPassiv or Satzungsregelart.StimmrechtEhrenmitglied => 1,
        _ => 0,
    };

    public static (Regeleinheit Einheit, int Hoechstens) Form(Satzungsregelart art) => art switch
    {
        Satzungsregelart.Ladungsfrist or Satzungsregelart.Antragsfrist => (Regeleinheit.Tage, 180),
        Satzungsregelart.Beschlussfaehigkeit => (Regeleinheit.Prozent, 100),
        Satzungsregelart.Vollmachten => (Regeleinheit.Anzahl, 20),
        _ => (Regeleinheit.JaNein, 1),
    };

    public Regelwert this[Satzungsregelart art] => eingetragen.GetValueOrDefault(art) ?? new(Vorgabe(art), null, false);

    public bool Ja(Satzungsregelart art) => this[art].Wert != 0;

    public bool Stimmrecht(Mitgliedsstatus status) => status switch
    {
        Mitgliedsstatus.Aktiv => true,
        Mitgliedsstatus.Passiv => Ja(Satzungsregelart.StimmrechtPassiv),
        Mitgliedsstatus.Foerdernd => Ja(Satzungsregelart.StimmrechtFoerdernd),
        Mitgliedsstatus.Ehrenmitglied => Ja(Satzungsregelart.StimmrechtEhrenmitglied),
        _ => Ja(Satzungsregelart.StimmrechtRuhend),
    };

    /// <summary>Letzter Tag, an dem eine Einladung noch rechtzeitig ist: Absende- und Versammlungstag zählen nicht mit (§§ 187, 188 BGB).</summary>
    public DateOnly LetzterEinladungstag(DateOnly versammlung) => versammlung.AddDays(-this[Satzungsregelart.Ladungsfrist].Wert - 1);

    public DateOnly LetzterAntragstag(DateOnly versammlung) => versammlung.AddDays(-this[Satzungsregelart.Antragsfrist].Wert);

    /// <summary>Prozent der Stimmberechtigten, mindestens eine Stimme.</summary>
    public int NoetigeStimmen(int stimmberechtigte) => Math.Max(1, (stimmberechtigte * this[Satzungsregelart.Beschlussfaehigkeit].Wert + 99) / 100);
}
