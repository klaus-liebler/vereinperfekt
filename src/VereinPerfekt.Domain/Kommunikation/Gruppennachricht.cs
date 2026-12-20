using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Kommunikation;

/// <summary>Wer in der Gruppe die Nachricht bekommt (Rollenfilter, FA-404).</summary>
public enum Empfaengerkreis
{
    [Description("alle: Mitglieder, Eltern und Leitung")]
    Alle,
    [Description("nur Eltern und Betreuende")]
    Eltern,
    [Description("nur die Leitung")]
    Leitung,
}

/// <summary>
/// Nachricht der Leitung an ihre Gruppe (UC-403). Unveränderlich; wer sie wann geschrieben hat, steht im Vorgang, an dem auch die Einträge im
/// Postausgang hängen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Gruppennachricht : Ereignissatz
{
    public Guid EinheitId { get; set; }

    public Empfaengerkreis Kreis { get; set; }

    public string Betreff { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}

/// <summary>
/// Wer die Nachricht für welches Gruppenmitglied bekommen hat; teilt den Vorgang der Nachricht. Wer für sich selbst liest, steht in beiden
/// Spalten; zwei Kinder in der Gruppe ergeben zwei Zeilen. Festgehalten als Nachweis, weil sich Gruppe und Familie später ändern.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Nachrichtenempfaenger
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid GruppennachrichtId { get; set; }

    public Guid PersonId { get; set; }

    public Guid FuerPersonId { get; set; }
}

/// <summary>Eine Person hat bestätigt, die Nachricht gelesen zu haben (einmal je Person, auch bei mehreren Kindern).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Lesebestaetigung : Ereignissatz
{
    public Guid GruppennachrichtId { get; set; }

    public Guid PersonId { get; set; }
}

/// <summary>Was über ein aktives Gruppenmitglied für die Empfängerauswahl bekannt ist.</summary>
/// <param name="PersonId">Das Mitglied.</param>
/// <param name="Volljaehrig">Erwachsen am Tag des Versands; ohne Geburtsdatum gilt es als minderjährig.</param>
/// <param name="HatZugang">Hat einen nicht gesperrten Zugang zur App.</param>
/// <param name="Vertretende">Eltern und Betreuende mit der Befugnis Zustellung.</param>
public sealed record Gruppenmitglied(Guid PersonId, bool Volljaehrig, bool HatZugang, IReadOnlyCollection<Guid> Vertretende);

public static class Nachrichtenregeln
{
    public const int HoechstlaengeBetreff = 120;

    public const int HoechstlaengeText = 4000;

    /// <summary>
    /// Empfänger je Mitglied. Kinderschutz (FA-404, FA-505): Ein minderjähriges Mitglied bekommt die Nachricht nur, wenn auch mindestens eine
    /// vertretende Person sie bekommt, und nur mit eigenem Zugang.
    /// </summary>
    public static IReadOnlySet<(Guid Person, Guid Fuer)> Empfaenger(Empfaengerkreis kreis, IEnumerable<Gruppenmitglied> mitglieder, IEnumerable<Guid> leitung)
    {
        ArgumentNullException.ThrowIfNull(mitglieder);
        ArgumentNullException.ThrowIfNull(leitung);
        var ergebnis = new HashSet<(Guid, Guid)>();
        if (kreis != Empfaengerkreis.Eltern)
        {
            ergebnis.UnionWith(leitung.Select(p => (p, p)));
        }

        if (kreis == Empfaengerkreis.Leitung)
        {
            return ergebnis;
        }

        foreach (var m in mitglieder)
        {
            ergebnis.UnionWith(m.Vertretende.Select(v => (v, m.PersonId)));
            if (kreis == Empfaengerkreis.Alle && (m.Volljaehrig || (m.HatZugang && m.Vertretende.Count > 0)))
            {
                ergebnis.Add((m.PersonId, m.PersonId));
            }
        }

        return ergebnis;
    }
}
