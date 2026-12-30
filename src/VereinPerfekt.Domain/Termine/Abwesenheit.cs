using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Termine;

/// <summary>
/// Jemand ist nicht da (UC-709): einmal gemeldet statt jeder Termin einzeln, Tage einschließlich. Ein Grund wird nie gefragt. Absagen und
/// Vertretungsanfragen, die daraus entstehen, verweisen hierher; beendet heißt „doch da“.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Abwesenheit : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    /// <summary>Nur die Termine dieser Gruppe, von ihrer Leitung eingetragen. Leer = selbst oder von den Eltern gemeldet: ganz weg, auch für Vertretungen und Aufgaben.</summary>
    public Guid? EinheitId { get; set; }

    public DateOnly Von { get; set; }

    public DateOnly Bis { get; set; }

    /// <summary>Gilt auch für Termine, die erst nach der Meldung dazukommen: Die Automatik sagt sie ab.</summary>
    public bool TermineAbsagen { get; set; }

    /// <summary>Wer so lange die Aufgaben sieht; bei Kindern leer.</summary>
    public Guid? VertretendePersonId { get; set; }
}

/// <summary>Wen das System nacheinander um Vertretung bittet; einmal je Abwesenheit, nicht je Termin.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Abwesenheitsreihe
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid AbwesenheitId { get; set; }

    public int Position { get; set; }

    public Guid PersonId { get; set; }
}
