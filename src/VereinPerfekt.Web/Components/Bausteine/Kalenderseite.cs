using Microsoft.AspNetCore.Components;
using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Oberflaeche.Components;

namespace VereinPerfekt.Web.Components.Bausteine;

/// <summary>Verwaltungsseite mit Kalender (Q-34). Tag und Ansicht stehen in der Adresse; Blättern ändert die Adresse, und die Seite lädt den neuen Zeitraum.</summary>
public abstract class Kalenderseite : Aktionsseite, IDisposable
{
    private readonly SemaphoreSlim nacheinander = new(1, 1);

    [Inject] protected NavigationManager Navigation { get; set; } = default!;

    [Inject] private TimeProvider Uhr { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "ab")] private string? Ab { get; set; }

    [SupplyParameterFromQuery(Name = "ansicht")] private string? Wahl { get; set; }

    protected virtual Kalenderansicht Vorgabe => Kalenderansicht.Woche;

    protected DateOnly Heute => Vereinszeit.Heute(Uhr);

    protected DateOnly Tag => DateOnly.TryParseExact(Ab, "yyyy-MM-dd", out var d) && d.Year is > 2000 and < 2200 ? d : Heute;

    protected Kalenderansicht Ansicht => Enum.TryParse<Kalenderansicht>(Wahl, true, out var a) && Enum.IsDefined(a) ? a : Vorgabe;

    protected (DateOnly Von, DateOnly Bis) Zeitraum => Kalendersicht.Zeitraum(Ansicht, Tag);

    /// <summary>Lädt die Einträge aus <see cref="Zeitraum"/>.</summary>
    protected abstract Task ZeitraumLadenAsync();

    /// <summary>Schnelles Blättern lädt nacheinander, denn alles teilt sich eine Datenbankverbindung.</summary>
    protected sealed override async Task LadenAsync()
    {
        await nacheinander.WaitAsync();
        try
        {
            await ZeitraumLadenAsync();
        }
        finally
        {
            nacheinander.Release();
        }
    }

    protected void Waehlen(Kalenderwahl wahl)
    {
        ArgumentNullException.ThrowIfNull(wahl);
        Navigation.NavigateTo(Navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            ["ab"] = wahl.Tag == Heute ? null : wahl.Tag.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["ansicht"] = wahl.Ansicht == Vorgabe ? null : wahl.Ansicht.ToString().ToLowerInvariant(),
        }), replace: true);
    }

    protected virtual void Dispose(bool raeumtAuf)
    {
        if (raeumtAuf)
        {
            nacheinander.Dispose();
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
