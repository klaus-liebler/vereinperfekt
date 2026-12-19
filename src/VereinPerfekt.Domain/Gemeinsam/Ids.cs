namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>Ids als UUIDv7 (zeitlich sortierbar, Q-12).</summary>
public static class Ids
{
    public static Guid Neu() => Guid.CreateVersion7();

    public static Guid Neu(DateTimeOffset zeitpunkt) => Guid.CreateVersion7(zeitpunkt);
}
