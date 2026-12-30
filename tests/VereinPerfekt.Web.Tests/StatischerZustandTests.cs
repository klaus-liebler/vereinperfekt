using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace VereinPerfekt.Web.Tests;

/// <summary>
/// Mehrere Vereine laufen in einem Prozess (NFA-02, WK-818). Was in einem <c>static</c>-Feld steht, sähen alle; erlaubt sind deshalb nur Werte, die sich
/// nach dem Start nicht ändern.
/// </summary>
public sealed class StatischerZustandTests
{
    /// <summary>Feld → warum es für alle Vereine gleich sein darf.</summary>
    private static readonly IReadOnlyDictionary<string, string> Ausnahmen = new Dictionary<string, string>
    {
        ["CorePerfect.Sprache.Texte.Aktuell"] = "Übersetzungen aus den Assemblies, für alle inhaltsgleich; Sprachen darf keine Mandantendatei setzen",
        ["CorePerfect.Sicherheit.Sicherheitsheader.Hashes"] = "Hash der Import-Map, aus deren Inhalt berechnet",
    };

    [Fact]
    public void Kein_veraenderlicher_statischer_Zustand()
    {
        var befunde = Directory.EnumerateFiles(AppContext.BaseDirectory, "*Perfe*t.*.dll").Where(d => !Path.GetFileName(d).Contains(".Tests.", StringComparison.Ordinal))
            .Select(d => Assembly.Load(AssemblyName.GetAssemblyName(d))).SelectMany(a => a.GetTypes())
            .Where(t => !t.IsDefined(typeof(CompilerGeneratedAttribute)) && !t.FullName!.Contains('<', StringComparison.Ordinal))
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(f => !f.IsLiteral && Name(f) is { } && (!f.IsInitOnly || Veraenderlich(f.FieldType)))
            .Select(f => $"{f.DeclaringType!.FullName}.{Name(f)}").Order(StringComparer.Ordinal).ToList();
        befunde.Except(Ausnahmen.Keys).ShouldBeEmpty("Zustand je Verein gehört in einen Singleton des Dienstcontainers");
        Ausnahmen.Keys.Except(befunde).ShouldBeEmpty("Ausnahme ohne Feld, bitte streichen");
    }

    /// <summary>Name der Eigenschaft hinter einem erzeugten Feld; <c>null</c> für Zwischenspeicher des Compilers (Lambdas, reguläre Ausdrücke).</summary>
    private static string? Name(FieldInfo f) => !f.Name.StartsWith('<') ? f.Name
        : f.Name.EndsWith(">k__BackingField", StringComparison.Ordinal) ? f.Name[1..f.Name.IndexOf('>', StringComparison.Ordinal)] : null;

    /// <summary>Typen, die nur zum Verändern da sind. Wörterbücher und Listen dürfen Konstanten sein, wenn sie privat oder nur lesbar angeboten werden.</summary>
    private static bool Veraenderlich(Type t) =>
        t.Namespace is "System.Collections.Concurrent" or "System.Threading.Channels" || t.Name.StartsWith("ConditionalWeakTable", StringComparison.Ordinal)
        || typeof(SemaphoreSlim).IsAssignableFrom(t) || typeof(HttpClient).IsAssignableFrom(t) || typeof(Timer).IsAssignableFrom(t) || t == typeof(System.Text.StringBuilder)
        || t.GetInterfaces().Any(i => i.FullName == "Microsoft.Extensions.Caching.Memory.IMemoryCache") || (typeof(IEnumerable).IsAssignableFrom(t) && t.Name.StartsWith("Queue", StringComparison.Ordinal));
}
