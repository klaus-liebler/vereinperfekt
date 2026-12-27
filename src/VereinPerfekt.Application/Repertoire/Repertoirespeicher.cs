using VereinPerfekt.Application.Daten;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Repertoire;

/// <summary>Eine schreibende Aktion am Repertoire: Transaktion, Sperre, ein Vorgang (erst, wenn etwas zu schreiben ist).</summary>
internal static class Repertoirespeicher
{
    private const string Sperre = "Repertoire";

    public static async Task<T> SpeichernAsync<T>(Datenbank db, IAusfuehrung ausfuehrung, TimeProvider zeit, string art, Func<Lazy<Vorgang>, Task<T>> aktion, CancellationToken abbruch, string? grund = null)
    {
        await using var transaktion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(abbruch) : null;
        db.NeuBeginnen();
        await db.SperrenAsync(Sperre, abbruch);
        try
        {
            var ergebnis = await aktion(new Lazy<Vorgang>(() => db.NeuerVorgang(art, ausfuehrung, zeit, grund)));
            await db.SaveChangesAsync(abbruch);
            if (transaktion is not null)
            {
                await transaktion.CommitAsync(abbruch);
            }

            return ergebnis;
        }
        catch
        {
            db.NeuBeginnen();   // sonst schriebe die nächste Aktion derselben Sitzung das Abgelehnte mit
            throw;
        }
    }

    public static T Anlegen<T>(Datenbank db, T satz, Vorgang vorgang) where T : Arbeitsdatensatz
    {
        satz.AngelegtVon(vorgang);
        db.Add(satz);
        return satz;
    }

    public static Guid Angemeldet(IAusfuehrung ausfuehrung) => ausfuehrung.PersonId ?? throw new FachlicherFehler("NICHT_ANGEMELDET", "Bitte zuerst anmelden.");

    public static FachlicherFehler Unbekannt() => new("EINTRAG_UNBEKANNT", "Diesen Eintrag gibt es nicht mehr. Bitte die Seite neu laden.");
}
