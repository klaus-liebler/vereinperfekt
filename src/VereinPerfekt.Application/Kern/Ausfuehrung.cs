using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Kern;

/// <summary>Wer gerade handelt und über welchen Kanal (Rechte werden im Dienst geprüft, nicht in der Oberfläche).</summary>
public interface IAusfuehrung
{
    /// <summary>Angemeldete Person; <c>null</c> = niemand angemeldet.</summary>
    Guid? PersonId { get; }

    Kanal Kanal { get; }
}

/// <summary>Feste Ausführung für Startdaten, Automatik und Tests.</summary>
public sealed record FesteAusfuehrung(Guid? PersonId, Kanal Kanal = Kanal.Verwaltung) : IAusfuehrung;
