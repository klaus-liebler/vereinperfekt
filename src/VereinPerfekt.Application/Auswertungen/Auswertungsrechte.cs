using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Finanzen;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Application.Mitglieder;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Auswertungen;

/// <summary>
/// Wer welche Kennzahl auswerten darf: Zahlen über Mitglieder, wer den Verein verwaltet; Geld, wer die Finanzen des Vereins liest; Veranstaltungen beide.
/// </summary>
internal sealed record Auswertungsrechte(Freigabe Mitglieder, Freigabe Geld)
{
    public static async Task<Auswertungsrechte> LadenAsync(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, MitgliederDienst mitglieder, CancellationToken abbruch) =>
        new(await mitglieder.DarfVerwaltenAsync(abbruch), await Kassenrechte.LesenAsync(db, ausfuehrung, Vereinszeit.Heute(zeit), abbruch));

    /// <summary>Irgendeine Kennzahl.</summary>
    public Freigabe Ueberhaupt => Geld.Erlaubt ? Geld : Mitglieder;

    public Freigabe Fuer(string kennzahl) => kennzahl switch
    {
        Vereinsauswertung.Einnahmen or Vereinsauswertung.Ausgaben => Geld,
        Vereinsauswertung.Veranstaltungen or Vereinsauswertung.Besucher or Vereinsauswertung.Karten => Ueberhaupt,
        _ => Mitglieder,
    };
}
