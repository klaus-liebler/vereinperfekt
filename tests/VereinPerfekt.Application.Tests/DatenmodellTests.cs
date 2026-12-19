using System.Reflection;
using VereinPerfekt.Application.Daten;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Tests;

/// <summary>Architekturregeln des Datenmodells (Muster SchulPerfekt).</summary>
public class DatenmodellTests
{
    [Fact]
    public void Jede_Id_Spalte_hat_ein_Ziel_oder_ist_bewusst_polymorph()
    {
        var offen = Datenbank.Entitaetstypen
            .SelectMany(t => t.GetProperties().Where(p => p.Name.EndsWith("Id", StringComparison.Ordinal) && p.Name != "Id"
                                                          && p.Name is not nameof(BitemporaleVersion.ErfasstDurchId) and not nameof(BitemporaleVersion.ErsetztDurchId)
                                                          && (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?)))
                .Where(p => Fremdschluessel.Ziel(t, p.Name) is null && !Fremdschluessel.Polymorph.Contains(p.Name))
                .Select(p => $"{t.Name}.{p.Name}"))
            .ToList();
        offen.ShouldBeEmpty();
    }

    [Fact]
    public void Bitemporale_Tabellen_nennen_ihren_Schluessel()
    {
        var ohne = Datenbank.Entitaetstypen.Where(t => typeof(BitemporaleVersion).IsAssignableFrom(t))
            .Where(t => t.GetCustomAttribute<ZeitlichkeitAttribute>()!.Art != Zeitlichkeitsart.Bitemporal
                        || t.GetCustomAttribute<ZeitlichkeitAttribute>()!.Schluessel.Count == 0)
            .Select(t => t.Name).ToList();
        ohne.ShouldBeEmpty();
    }

    [Fact]
    public void Keine_JSON_oder_Listen_Spalten()
    {
        var listen = Datenbank.Entitaetstypen.SelectMany(t => t.GetProperties()
                .Where(p => p.PropertyType != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(p.PropertyType))
                .Select(p => $"{t.Name}.{p.Name}"))
            .ToList();
        listen.ShouldBeEmpty();
    }
}
