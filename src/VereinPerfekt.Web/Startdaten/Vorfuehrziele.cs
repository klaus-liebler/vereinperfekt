using System.Collections.Concurrent;

namespace VereinPerfekt.Web.Startdaten;

/// <summary>Adressen der Vorführung, die erst beim Ablauf entstehen (Feldlink, Versammlung, Schichtplan …), je Anwendung (WK-818).</summary>
public sealed class Vorfuehrziele
{
    internal ConcurrentDictionary<string, string> Stand { get; } = new(StringComparer.Ordinal);

    public string? Finden(string name) => Stand.GetValueOrDefault(name);
}
