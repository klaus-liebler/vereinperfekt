using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Kern;

/// <summary>
/// Nimmt Vorgänge einer Art zurück, die mehr als bitemporale Versionen berühren, z. B. das Zusammenführen doppelter Organisationen (FA-232). Das
/// <see cref="Aenderungsprotokoll"/> bietet das Zurücknehmen dann wie gewohnt an und lässt diesen Dienst die Arbeit tun.
/// </summary>
public interface IFachlicheRuecknahme
{
    /// <summary>Vorgangsart, z. B. „Organisationen zusammengeführt“.</summary>
    string Art { get; }

    /// <summary>Stellt den Stand vor <paramref name="vorgang"/> wieder her, alles mit <paramref name="ruecknahme"/>; speichert nicht.</summary>
    Task ZuruecknehmenAsync(Vorgang vorgang, Vorgang ruecknahme, CancellationToken abbruch);
}
