using CorePerfect.Kalender;

namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>Zeitzone des Vereins: Speicherung in UTC, Anzeige in Europe/Berlin (Q-12). Die Umrechnung steht in coreperfect.</summary>
public static class Vereinszeit
{
    private static readonly Ortszeit Ort = Ortszeit.Finden("Europe/Berlin");

    public static TimeZoneInfo Zone => Ort.Zone;

    public static DateTime Lokal(DateTimeOffset utc) => Ort.Lokal(utc);

    public static DateOnly Heute(TimeProvider zeit) => Ort.Heute(zeit);

    /// <summary>Ortszeit als Zeitpunkt mit dem an diesem Tag gültigen Versatz.</summary>
    public static DateTimeOffset Zeitpunkt(DateTime lokal) => Ort.Zeitpunkt(lokal);
}
