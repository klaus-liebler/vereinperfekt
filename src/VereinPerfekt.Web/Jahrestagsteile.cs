using System.ComponentModel;

namespace VereinPerfekt.Web;

/// <summary>Teile der Seite „Ehrungen und Jahrestage“, in der Reihenfolge der Reiter.</summary>
public enum Jahrestagsteil
{
    Ehrungen,

    [Description("Jubiläen")]
    Jubilaeen,

    Geburtstage,
}

/// <summary>Welcher Teil offen ist. Wer nicht ehren darf, landet immer bei den Geburtstagen und erfährt nicht, dass es mehr gibt.</summary>
public static class Jahrestagsteile
{
    public static string Adresse(Jahrestagsteil teil) => $"jahrestage?teil={teil.ToString().ToLowerInvariant()}";

    public static Jahrestagsteil Offen(string? teil, bool darfEhren) =>
        !darfEhren ? Jahrestagsteil.Geburtstage : Enum.GetValues<Jahrestagsteil>().FirstOrDefault(t => string.Equals(t.ToString(), teil, StringComparison.OrdinalIgnoreCase));
}
