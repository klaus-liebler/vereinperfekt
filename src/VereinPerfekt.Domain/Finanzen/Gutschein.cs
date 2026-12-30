using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Finanzen;

/// <summary>
/// Wertgutschein für Karten und Shop (FA-1506, FA-2512), im Shop gekauft oder verschenkt. Was noch darauf ist, steht nirgends: Es ist der Nennwert ohne
/// die <see cref="Zahlung"/>en mit diesem Gutschein. Ohne Namen, denn wer den Code hat, darf ihn einlösen. Beendet = gesperrt oder zurückgenommen.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Gutschein : BeendbarerArbeitsdatensatz
{
    /// <summary>Zufällig, wie bei einer Eintrittskarte.</summary>
    [Schutzstufe(Schutzstufe.Sensibel)]
    public string Code { get; set; } = string.Empty;

    /// <summary>Aufgedruckter Wert; auch bei verschenkten, zu denen es keinen Preis gibt.</summary>
    public int NennwertCent { get; set; }

    /// <summary>Letzter Tag, nach der Regel des Vereinsprofils am Tag der Ausgabe (⚑ Verjährung prüfen).</summary>
    public DateOnly GueltigBis { get; set; }

    /// <summary>Verkauf im Shop; leer = verschenkt.</summary>
    public Guid? ArtikelpostenId { get; set; }

    /// <summary>Bis zum Ende des soundsovielten Kalenderjahrs nach der Ausgabe, wie die regelmäßige Verjährung zählt (⚑ prüfen: §§ 195, 199 BGB).</summary>
    public static DateOnly Frist(DateOnly ausgegeben, int jahre) => new(ausgegeben.Year + jahre, 12, 31);
}
