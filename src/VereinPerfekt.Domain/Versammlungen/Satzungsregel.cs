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
    [Description("Amtszeit im Vorstand")]
    AmtszeitVorstand,
    [Description("Amtszeit der Kassenprüfung")]
    AmtszeitKassenpruefung,
    [Description("Amtszeit der weiteren gewählten Ämter")]
    AmtszeitWeitereAemter,
    [Description("Listenwahl erlaubt (Sitze nach Höchstzahlen, Sainte-Laguë)")]
    Listenwahl,
    [Description("Mindestanteil Frauen bei Wahlen ab zwei Sitzen")]
    MindestanteilFrauen,
    [Description("Mindestanteil Männer bei Wahlen ab zwei Sitzen")]
    MindestanteilMaenner,
}

public enum Regeleinheit
{
    JaNein,
    [Description("Tage vorher")]
    Tage,
    [Description("Prozent der Stimmberechtigten")]
    Prozent,
    Anzahl,
    [Description("Jahre, 0 = nicht eingetragen")]
    Jahre,
    [Description("Prozent der Sitze, 0 = keine Vorgabe")]
    Sitzanteil,
}

/// <summary>
/// Vom Verein eingetragener Wert einer Regel aus der Satzung, mit Fundstelle (FA-1302), versioniert. Fehlt eine Zeile, gilt die Vorgabe
/// (<see cref="Satzungsregeln.Vorgabe"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(Art))]
public class Satzungsregel : BitemporaleVersion
{
    /// <summary>Der Verein (gilt auch für Abteilungsversammlungen) oder ein Gremium mit eigenen Regeln, z. B. der Vorstand.</summary>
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
public sealed class Satzungsregeln(IReadOnlyDictionary<Satzungsregelart, Regelwert> eingetragen, bool gremium = false)
{
    /// <summary>Gremien tagen mit kürzerer Frist und ohne Frist für Anträge.</summary>
    public static int Vorgabe(Satzungsregelart art, bool gremium) => art switch
    {
        Satzungsregelart.Ladungsfrist when gremium => 7,
        Satzungsregelart.Antragsfrist when gremium => 0,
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
        Satzungsregelart.MindestanteilFrauen or Satzungsregelart.MindestanteilMaenner => (Regeleinheit.Sitzanteil, 100),
        Satzungsregelart.AmtszeitVorstand or Satzungsregelart.AmtszeitKassenpruefung or Satzungsregelart.AmtszeitWeitereAemter => (Regeleinheit.Jahre, 10),
        _ => (Regeleinheit.JaNein, 1),
    };

    /// <summary>In einem Gremium stimmen alle ab, die dort ein Amt haben; die Regeln zu Stimmrecht und Amtszeit legt der Verein fest.</summary>
    public static bool GiltFuer(Satzungsregelart art, bool gremium) => !gremium || art is not (Satzungsregelart.StimmrechtPassiv or Satzungsregelart.StimmrechtFoerdernd
        or Satzungsregelart.StimmrechtEhrenmitglied or Satzungsregelart.StimmrechtRuhend
        or Satzungsregelart.AmtszeitVorstand or Satzungsregelart.AmtszeitKassenpruefung or Satzungsregelart.AmtszeitWeitereAemter);

    public Regelwert this[Satzungsregelart art] => eingetragen.GetValueOrDefault(art) ?? new(Vorgabe(art, gremium), null, false);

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
