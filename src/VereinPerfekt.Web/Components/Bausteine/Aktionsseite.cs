using Microsoft.AspNetCore.Components;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;
using Webkern.Oberflaeche.Components;

namespace VereinPerfekt.Web.Components.Bausteine;

/// <summary>Seite, die lädt, Aktionen ausführt und danach neu lädt; Fehler und Folgeschritte zeigt sie oben an.</summary>
public abstract class Aktionsseite : ComponentBase
{
    protected FachlicherFehler? Fehler { get; private set; }

    protected NaechsteSchritte? Schritte { get; private set; }

    protected abstract Task LadenAsync();

    protected override Task OnParametersSetAsync() => AusfuehrenAsync(null);

    /// <summary>Führt die Aktion aus und lädt neu; <c>false</c> bei einem fachlichen Fehler.</summary>
    protected async Task<bool> AusfuehrenAsync(Func<Task<NaechsteSchritte>>? aktion)
    {
        (Fehler, Schritte) = (null, null);
        StateHasChanged();   // auch dieselbe Meldung noch einmal ist im Dialog neu
        try
        {
            Schritte = aktion is null ? null : await aktion();
            await LadenAsync();
        }
        catch (FachlicherFehler f)
        {
            Fehler = f;
        }

        StateHasChanged();   // Unterbausteine rufen das als Parameter auf
        return Fehler is null;
    }

    /// <summary>Aktion für die angehakten Zeilen einer Tabelle (Q-33); danach bleibt nur angehakt, wo es nicht ging.</summary>
    protected Task SammelnAsync<TZeile>(Tabellenauswahl<TZeile> auswahl, Func<Task<Sammelergebnis>> aktion) => AusfuehrenAsync(async () =>
    {
        var ergebnis = await aktion();
        auswahl.Behalten(ergebnis.Nicht.Select(n => n.Id));
        return ergebnis.Schritte;
    });

    protected static long Cent(decimal? euro) => (long)Math.Round((euro ?? 0) * 100, MidpointRounding.AwayFromZero);
}
