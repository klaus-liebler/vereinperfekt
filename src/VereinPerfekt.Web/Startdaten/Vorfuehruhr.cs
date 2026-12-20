namespace VereinPerfekt.Web.Startdaten;

/// <summary>
/// Stellbare Uhr für Vorführungen (nur Entwicklung, Einstellung <c>Entwicklung:Zeitpunkt</c>): Ab dem gestellten Zeitpunkt läuft sie normal
/// weiter. Wartezeiten und Zeitgeber bleiben Realzeit.
/// </summary>
public sealed class Vorfuehruhr(DateTimeOffset start) : TimeProvider
{
    private long abstand = (start - System.GetUtcNow()).Ticks;

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow().AddTicks(Interlocked.Read(ref abstand));

    public void Stellen(DateTimeOffset zeitpunkt) => Interlocked.Exchange(ref abstand, (zeitpunkt - System.GetUtcNow()).Ticks);
}
