using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;

namespace VereinPerfekt.Application.Datenschutz;

/// <summary>
/// Hält fest, dass Personendaten das System verlassen haben (FA-225, Klaus 21.12.2026): wer, wann, welche Liste oder Datei, wie viele Zeilen,
/// welche Spalten, mit welcher Auswahl. Die Datei selbst wird nicht aufbewahrt. Tabellen melden sich über <c>IAusgabeprotokoll</c> aus coreperfect,
/// Dateien über <c>TeilhabeDateien.AntwortenAsync</c>; beide kommen hier an, sodass kein Export es vergessen kann.
/// </summary>
public sealed class Ausgabeprotokoll(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit)
{
    /// <summary>Art des Vorgangs im Protokoll.</summary>
    public const string Art = "Daten ausgegeben";

    public async Task FesthaltenAsync(string was, string angaben, CancellationToken abbruch = default)
    {
        db.NeuerVorgang(Art, ausfuehrung, zeit, $"{was}: {angaben}");
        await db.SaveChangesAsync(abbruch);
    }
}
