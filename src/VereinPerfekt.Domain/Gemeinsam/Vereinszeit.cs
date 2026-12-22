namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>Zeitzone des Vereins: Speicherung in UTC, Anzeige in Europe/Berlin (Q-12).</summary>
public static class Vereinszeit
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    public static DateTime Lokal(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, Zone).DateTime;

    public static DateOnly Heute(TimeProvider zeit) => DateOnly.FromDateTime(Lokal(zeit.GetUtcNow()));
}
