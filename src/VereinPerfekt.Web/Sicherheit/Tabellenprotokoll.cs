using CorePerfect.Oberflaeche.Components;

namespace VereinPerfekt.Web.Sicherheit;

/// <summary>Leitet jede Ausgabe einer Datentabelle an das <see cref="Application.Datenschutz.Ausgabeprotokoll"/> weiter (FA-225).</summary>
public sealed class Tabellenprotokoll(Application.Datenschutz.Ausgabeprotokoll protokoll) : IAusgabeprotokoll
{
    public Task FesthaltenAsync(Ausgabeangaben angaben, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(angaben);
        return protokoll.FesthaltenAsync($"Liste „{angaben.Liste}“",
            $"{angaben.Zeilen} Zeilen als {angaben.Format}; Spalten: {string.Join(", ", angaben.Spalten)}{(angaben.Auswahl is null ? "" : $"; Auswahl: {angaben.Auswahl}")}", abbruch);
    }
}
