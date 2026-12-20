using Microsoft.AspNetCore.Components;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Web.Components.Pages.Turniere;

/// <summary>
/// Gemeinsame Grundlage der Turnierseiten: lädt die Ansicht und lädt neu, sobald jemand das Turnier ändert (FA-807). Ladevorgänge laufen
/// nacheinander, weil sich die Seite den Datenbankkontext der Verbindung teilt.
/// </summary>
public abstract class TurnierAnsichtBasis : ComponentBase, IDisposable
{
    private readonly SemaphoreSlim ladesperre = new(1, 1);
    private bool entsorgt;

    [Parameter] public Guid Id { get; set; }

    [Inject] protected TurnierDienst Dienst { get; set; } = default!;

    [Inject] private TimeProvider Uhr { get; set; } = default!;

    [Inject] private Turnierereignisse Ereignisse { get; set; } = default!;

    protected Turnieransicht? Ansicht { get; private set; }

    protected string? Ladefehler { get; private set; }

    /// <summary>Zeitpunkt des letzten Stands (bei Verbindungsverlust sichtbar, FA-904).</summary>
    protected DateTimeOffset? Stand { get; private set; }

    protected override async Task OnInitializedAsync()
    {
        if (!await VorbereitenAsync())
        {
            return;
        }

        Ereignisse.Geaendert += Geaendert;
        await LadenAsync();
    }

    protected Task LadenAsync() => ExklusivAsync(LadenOhneSperreAsync);

    /// <summary>Führt etwas aus, das den Datenbankkontext benutzt, ohne dass gleichzeitig neu geladen wird; lädt danach neu.</summary>
    protected Task AendernUndLadenAsync(Func<Task> aktion) => ExklusivAsync(async () =>
    {
        await aktion();
        await LadenOhneSperreAsync();
    });

    private async Task ExklusivAsync(Func<Task> arbeit)
    {
        await ladesperre.WaitAsync();
        try
        {
            await arbeit();
        }
        finally
        {
            ladesperre.Release();
        }
    }

    private async Task LadenOhneSperreAsync()
    {
        try
        {
            Ansicht = await AnsichtLadenAsync();
            Stand = Uhr.GetUtcNow();
            Ladefehler = null;
            await NachDemLadenAsync();
        }
        catch (FachlicherFehler f)
        {
            Ladefehler = f.Message;
        }
    }

    /// <summary>Vorgabe: die öffentliche Ansicht (FA-912).</summary>
    protected virtual Task<Turnieransicht> AnsichtLadenAsync() => Dienst.AnsichtAsync(Id);

    /// <summary>Vor dem ersten Laden, z. B. um aus einem Code das Turnier zu bestimmen; false = nicht laden.</summary>
    protected virtual Task<bool> VorbereitenAsync() => Task.FromResult(true);

    /// <summary>Zeigt statt des Turniers eine Meldung (z. B. widerrufener Link).</summary>
    protected void Sperren(string text)
    {
        Ansicht = null;
        Ladefehler = text;
    }

    /// <summary>Für Seiten, die nach jedem Laden mehr brauchen (z. B. Freigaben).</summary>
    protected virtual Task NachDemLadenAsync() => Task.CompletedTask;

    private void Geaendert(Guid turnierId)
    {
        if (turnierId != Id || entsorgt)
        {
            return;
        }

        _ = InvokeAsync(async () =>
        {
            await LadenAsync();
            StateHasChanged();
        });
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool entsorgen)
    {
        if (entsorgen && !entsorgt)
        {
            entsorgt = true;
            Ereignisse.Geaendert -= Geaendert;
            ladesperre.Dispose();
        }
    }
}
