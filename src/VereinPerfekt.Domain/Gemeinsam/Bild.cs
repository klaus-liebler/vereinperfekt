namespace VereinPerfekt.Domain.Gemeinsam;

/// <summary>
/// Foto für alles, was eines hat (Artikel im Shop, Gegenstand im Inventar); die Zeile mit dem Bild verweist hierher. Ein neues Foto ist eine neue Zeile,
/// damit niemand das alte aus dem Zwischenspeicher sieht. Der Alternativtext ist Pflicht (Q-21).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Bild : Arbeitsdatensatz
{
    public const int HoechstensBytes = 3 * 1024 * 1024;

    public string Alternativtext { get; set; } = string.Empty;

    public Dateiformat Format { get; set; }

    public byte[] Inhalt { get; set; } = [];
}
