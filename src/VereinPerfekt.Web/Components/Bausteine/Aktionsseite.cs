using Microsoft.AspNetCore.Components;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Oberflaeche.Components;

namespace VereinPerfekt.Web.Components.Bausteine;

/// <summary>Seite, die lädt, Aktionen ausführt und danach neu lädt (Baustein aus coreperfect), dazu Sammelaktionen und Geldbeträge.</summary>
public abstract class Aktionsseite : CorePerfect.Oberflaeche.Components.Aktionen.Handlungsseite
{
    [Inject] private Sammellauf Lauf { get; set; } = default!;

    /// <summary>Aktion für die angehakten Zeilen einer Tabelle (Q-33); danach bleibt nur angehakt, wo es nicht ging.</summary>
    protected Task SammelnAsync<TZeile>(Tabellenauswahl<TZeile> auswahl, Func<Task<Sammelergebnis>> aktion) => AusfuehrenAsync(async () =>
    {
        var ergebnis = await aktion();
        auswahl.Behalten(ergebnis.Nicht.Select(n => n.Id));
        return ergebnis.Schritte;
    });

    /// <summary>Dieselbe Aktion des Fachdienstes für jede angehakte Zeile.</summary>
    /// <param name="meldung">Erfolgsmeldung zur Zahl der erledigten Zeilen.</param>
    protected Task SammelnAsync<TZeile>(Tabellenauswahl<TZeile> auswahl, Func<Guid, Task<NaechsteSchritte>> aktion, Func<int, string> meldung) =>
        SammelnAsync(auswahl, () => Lauf.JeZeileAsync(auswahl.Schluessel, auswahl.Name, aktion, meldung));

    protected static long Cent(decimal? euro) => (long)Math.Round((euro ?? 0) * 100, MidpointRounding.AwayFromZero);
}
