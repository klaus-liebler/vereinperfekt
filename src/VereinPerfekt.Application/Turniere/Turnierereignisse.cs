namespace VereinPerfekt.Application.Turniere;

/// <summary>
/// Benachrichtigt offene Ansichten (Erfassung, Monitor, öffentliche Seite), wenn sich ein Turnier geändert hat (FA-807). Als Singleton
/// registriert; Blazor Server zeichnet daraufhin neu. Bei mehreren Serverinstanzen bräuchte es einen Bus (heute nicht vorgesehen).
/// </summary>
public sealed class Turnierereignisse
{
    public event Action<Guid>? Geaendert;

    public void Melden(Guid turnierId) => Geaendert?.Invoke(turnierId);
}
