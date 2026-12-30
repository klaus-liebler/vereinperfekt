using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Ablage;

/// <summary>
/// Ordner in der Ablage (UC-1803). Der oberste Ordner einer Abteilung, Gruppe oder eines Gremiums ist die Einheit selbst und hat keine Zeile; deshalb hängt ein Ordner entweder an
/// der Einheit oder am Ordner darüber. Die Ablage gehört der Einheit, nicht der Person im Amt (FA-1804).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Ordner : BeendbarerArbeitsdatensatz
{
    public Guid? EinheitId { get; set; }

    public Guid? UebergeordneterOrdnerId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Sieht nur, wer hier ablegen darf; gilt auch für alles darunter.</summary>
    public bool NurLeitung { get; set; }
}

/// <summary>Datei in genau einem Ordner oder direkt bei der Einheit. Beendet = im Papierkorb; nach der Frist gelöscht. Der Inhalt steht in <see cref="Dateiversion"/>.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Datei : BeendbarerArbeitsdatensatz
{
    public Guid? EinheitId { get; set; }

    public Guid? OrdnerId { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>Eine Fassung der Datei, unveränderlich; wer und wann steht im Vorgang.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Dateiversion : Ereignissatz
{
    public Guid DateiId { get; set; }

    public int Nummer { get; set; }

    public string Medientyp { get; set; } = string.Empty;

    public byte[] Inhalt { get; set; } = [];

    /// <summary>Lesbarer Text für die Suche, beim Ablegen entnommen; leer bei Bildern, Scans und Ton.</summary>
    public string? Text { get; set; }
}

/// <summary>Link nach außen auf genau eine Datei (FA-1806), widerrufen = beendet. Gespeichert ist nur der Hash des Codes; gezeigt wird immer die neueste Fassung.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Dateifreigabe : BeendbarerArbeitsdatensatz
{
    public Guid DateiId { get; set; }

    public string CodeHash { get; set; } = string.Empty;

    /// <summary>Letzter Tag.</summary>
    public DateOnly GueltigBis { get; set; }
}

/// <summary>Jemand hat die Datei über den Link geöffnet; wann, steht im Vorgang, wer, weiß niemand.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Freigabeabruf : Ereignissatz
{
    public Guid DateifreigabeId { get; set; }
}
