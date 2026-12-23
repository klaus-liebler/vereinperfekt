using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Kern;

/// <summary>Wer gerade handelt und über welchen Kanal (Rechte werden im Dienst geprüft, nicht in der Oberfläche).</summary>
public interface IAusfuehrung
{
    /// <summary>Angemeldete Person; <c>null</c> = niemand angemeldet.</summary>
    Guid? PersonId { get; }

    Kanal Kanal { get; }
}

/// <summary>
/// Antwort, die die Automatik aus einer Meldung ableitet, z. B. eine Absage zu einem später angelegten Termin (UC-709). Geprüft wird das Recht der Person,
/// die gemeldet hat; im Vorgang steht statt ihrer die Regel.
/// </summary>
/// <param name="PersonId">Wer gemeldet hat.</param>
/// <param name="Regel">Steht im Protokoll.</param>
public sealed record Automatikauftrag(Guid PersonId, string Regel)
{
    /// <summary>Für wen gehandelt wird. Ist jemand angemeldet, gilt immer diese Person, nie der Auftrag.</summary>
    internal static Guid Handelnd(IAusfuehrung ausfuehrung, Automatikauftrag? auftrag) =>
        ausfuehrung.PersonId ?? auftrag?.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    internal static Vorgang Vorgang(Daten.Datenbank db, string art, IAusfuehrung ausfuehrung, Automatikauftrag? auftrag, TimeProvider zeit) =>
        ausfuehrung.PersonId is null && auftrag is not null ? db.AutomatikVorgang(art, auftrag.Regel, zeit) : db.NeuerVorgang(art, ausfuehrung, zeit);
}

/// <summary>Feste Ausführung für Startdaten, Automatik und Tests.</summary>
public sealed record FesteAusfuehrung(Guid? PersonId, Kanal Kanal = Kanal.Verwaltung) : IAusfuehrung;
