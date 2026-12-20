using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Kommunikation;

/// <summary>Weg einer Nachricht.</summary>
public enum Zustellweg
{
    Mail,
    Push,
}

/// <summary>Warum eine Nachricht bewusst nicht verschickt wird.</summary>
public enum Unterdrueckungsgrund
{
    /// <summary>Für diese Adresse gab es in den letzten 24 Stunden schon genug Nachrichten zu diesem Anlass.</summary>
    Mailgrenze,
}

/// <summary>
/// Nachricht im Postausgang (Q-13: alles nach außen läuft hier durch). Unveränderlich; Versandversuche sind eigene Ereignisse, der Stand
/// ergibt sich daraus. Empfänger ist genau eines von beiden: eine Person oder – solange es noch keine gibt – wer einen Mitgliedsantrag gestellt
/// hat. Die Adresse wird beim Einstellen festgehalten (Nachweis, wohin geschickt wurde).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Postausgangseintrag
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid VorgangId { get; set; }

    /// <summary>Empfangende Person; leer, wenn die Nachricht an <see cref="MitgliedsantragId"/> geht.</summary>
    public Guid? EmpfaengerPersonId { get; set; }

    /// <summary>Antrag, dessen Absender/in oder erziehungsberechtigte Person die Nachricht bekommt (noch keine Person, UC-201); sonst leer.</summary>
    public Guid? MitgliedsantragId { get; set; }

    public Zustellweg Weg { get; set; }

    /// <summary>Gerät bei <see cref="Zustellweg.Push"/> (ein Eintrag je Gerät, damit ein Fehlschlag nicht an alle wiederholt); sonst leer.</summary>
    public Guid? PushaboId { get; set; }

    /// <summary>Mailadresse bzw. Bezeichnung des Geräts.</summary>
    public string Adresse { get; set; } = string.Empty;

    public string Betreff { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    /// <summary>Seite, die eine Mitteilung beim Antippen öffnet (Pfad ohne führenden Schrägstrich).</summary>
    public string? Link { get; set; }

    /// <summary>Fachlicher Anlass, z. B. „Begrüßung“ (für Auswertung und Wiederholungsschutz).</summary>
    public string Anlass { get; set; } = string.Empty;

    /// <summary>Gesetzt, wenn die Nachricht nur dokumentiert, aber nie verschickt und auch nicht nachgeholt wird; sonst leer.</summary>
    public Unterdrueckungsgrund? Unterdrueckt { get; set; }
}

/// <summary>Ein Versandversuch mit Ergebnis.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Zustellversuch
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid PostausgangseintragId { get; set; }

    public DateTimeOffset Zeitpunkt { get; set; }

    public bool Erfolgreich { get; set; }

    /// <summary>Den Empfänger gibt es nicht mehr (z. B. Gerät abgemeldet): kein weiterer Versuch.</summary>
    public bool Endgueltig { get; set; }

    /// <summary>Adapter, der zugestellt hat (z. B. „Mock“, „SMTP“).</summary>
    public string Kanal { get; set; } = string.Empty;

    public string? Bemerkung { get; set; }
}

public enum Zustellstand
{
    Wartet,
    Zugestellt,
    Fehlgeschlagen,
    Unterdrueckt,
}

public static class Zustellregel
{
    public const int HoechstVersuche = 5;

    /// <summary>Stand aus den Versuchen: zugestellt, sobald einer gelang; fehlgeschlagen nach <see cref="HoechstVersuche"/> Fehlschlägen oder einem endgültigen.</summary>
    public static Zustellstand Stand(IReadOnlyCollection<Zustellversuch> versuche)
    {
        ArgumentNullException.ThrowIfNull(versuche);
        return versuche.Any(v => v.Erfolgreich) ? Zustellstand.Zugestellt
            : versuche.Count >= HoechstVersuche || versuche.Any(v => v.Endgueltig) ? Zustellstand.Fehlgeschlagen
            : Zustellstand.Wartet;
    }
}
