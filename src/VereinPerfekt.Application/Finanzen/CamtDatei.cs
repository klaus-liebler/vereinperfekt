using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Finanzen;
using CorePerfect.Zahlungen;

namespace VereinPerfekt.Application.Finanzen;

public sealed record CamtAuszug(string Iban, string Kennung, DateOnly Bis, long AnfangssaldoCent, long EndsaldoCent, IReadOnlyList<Kontoumsatz> Umsaetze);

/// <summary>Kontoauszüge camt.053, gelesen von coreperfect, als Umsätze des Vereins. Eine unlesbare Datei wird ein Hinweis mit Grundcode.</summary>
public static class CamtDatei
{
    public const int HoechstensBytes = Kontoauszugsdatei.HoechstensBytes;

    public static IReadOnlyList<CamtAuszug> Lesen(byte[] inhalt)
    {
        try
        {
            return Kontoauszugsdatei.Lesen(inhalt)
                .Select(a => new CamtAuszug(a.Iban, a.Kennung, a.Bis, a.AnfangssaldoCent, a.EndsaldoCent, a.Umsaetze.Select(Umsatz).ToList())).ToList();
        }
        catch (KontoauszugException e)
        {
            throw new FachlicherFehler("AUSZUG_UNLESBAR", e.Message);
        }
    }

    private static Kontoumsatz Umsatz(Auszugsumsatz u) => new()
    {
        Buchungstag = u.Buchungstag, BetragCent = u.BetragCent, Rueckgabecode = u.Rueckgabecode, Gegenname = u.Gegenname, GegenIban = u.GegenIban,
        Verwendungszweck = u.Verwendungszweck, EndToEndReferenz = u.EndToEndId, Bankreferenz = u.Bankreferenz,
    };
}
