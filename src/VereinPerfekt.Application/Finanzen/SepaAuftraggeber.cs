using VereinPerfekt.Domain.Finanzen;
using CorePerfect.Zahlungen;

namespace VereinPerfekt.Application.Finanzen;

/// <summary>SEPA-Dateien aus coreperfect mit dem Vereinskonto als Auftraggeber.</summary>
public static class SepaAuftraggeber
{
    public static Auftraggeber Auftraggeber(this Vereinskonto konto)
    {
        ArgumentNullException.ThrowIfNull(konto);
        return new(konto.Kontoinhaber, konto.Iban, konto.Bic, konto.GlaeubigerId);
    }
}
