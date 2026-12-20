using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Veranstaltungen;

/// <summary>
/// Einladung der Mitglieder einer Einheit zu einer Veranstaltung (UC-1410). Wer eingeladen ist, ergibt sich aus den Mitgliedschaften: Wer später
/// eintritt, ist dabei. Geantwortet wird mit <see cref="Termine.Rueckmeldung"/>.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Veranstaltungseinladung : Ereignissatz
{
    public Guid VeranstaltungId { get; set; }

    /// <summary>Wessen Mitglieder eingeladen sind.</summary>
    public Guid EinheitId { get; set; }

    /// <summary>Bis zu diesem Tag (einschließlich) bittet der Verein um Antwort.</summary>
    public DateOnly AntwortBis { get; set; }

    public string Text { get; set; } = string.Empty;
}

public static class Einladungsregeln
{
    /// <summary>So viele Menschen ohne eigene Einladung kann eine Person höchstens mitbringen.</summary>
    public const int HoechstensMitgebracht = 5;
}
