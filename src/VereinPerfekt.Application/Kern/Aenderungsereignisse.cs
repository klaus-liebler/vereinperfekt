namespace VereinPerfekt.Application.Kern;

/// <summary>
/// Benachrichtigt offene Ansichten, wenn sich ein Gegenstand geändert hat. Je Bereich ein Singleton; Blazor Server zeichnet daraufhin neu.
/// Bei mehreren Serverinstanzen bräuchte es einen Bus (heute nicht vorgesehen).
/// </summary>
public abstract class Aenderungsereignisse
{
    public event Action<Guid>? Geaendert;

    public void Melden(Guid id) => Geaendert?.Invoke(id);
}
