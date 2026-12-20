using VereinPerfekt.Domain.Turniere;

namespace VereinPerfekt.Domain.Regie;

/// <summary>Meldung zu einem Spiel in der Reihenfolge des Eingangs.</summary>
/// <param name="Nachgetragen">Ohne Netz erfasst oder mit Grund korrigiert: zählt für den Stand, löst aber nichts aus.</param>
public readonly record struct Spielmeldung(Guid Id, Meldungsart Art, int ToreHeim, int ToreGast, DateTimeOffset Zeitpunkt, bool Nachgetragen);

/// <param name="Id">Id der auslösenden Meldung: Monitor und Pult spielen dasselbe Ereignis nur einmal.</param>
/// <param name="Heim">Wer getroffen hat; nur beim Tor.</param>
public sealed record Spielereignis(Guid Id, Spielereignisart Art, bool? Heim, int ToreHeim, int ToreGast, DateTimeOffset Zeitpunkt);

/// <summary>
/// Tor, Anpfiff und Spielende aus den Ergebnismeldungen (FA-2603): berechnet, nicht gespeichert. Ein Tor ist genau ein Treffer mehr auf einer Seite;
/// Korrekturen nach unten und Nachträge über mehrere Tore lösen nichts aus.
/// </summary>
public static class Spielereignisse
{
    public static IReadOnlyList<Spielereignis> Ableiten(IEnumerable<Spielmeldung> meldungen)
    {
        ArgumentNullException.ThrowIfNull(meldungen);
        var liste = new List<Spielereignis>();
        var (heim, gast, erste, beendet) = (0, 0, true, false);
        foreach (var m in meldungen.Where(m => m.Art != Meldungsart.Abweichung))
        {
            Spielereignisart? art = null;
            bool? fuerHeim = null;
            if (m.Art == Meldungsart.Endstand)
            {
                art = beendet ? null : Spielereignisart.Spielende;
                beendet = true;
            }
            else if (!beendet && (m.ToreHeim - heim, m.ToreGast - gast) is (1, 0) or (0, 1))
            {
                (art, fuerHeim) = (Spielereignisart.Tor, m.ToreHeim > heim);
            }
            else if (erste && !beendet && m is { ToreHeim: 0, ToreGast: 0 })
            {
                art = Spielereignisart.Anpfiff;
            }

            (heim, gast, erste) = (m.ToreHeim, m.ToreGast, false);
            if (art is { } a && !m.Nachgetragen)
            {
                liste.Add(new(m.Id, a, fuerHeim, heim, gast, m.Zeitpunkt));
            }
        }

        return liste;
    }
}

public static class Regieregeln
{
    /// <summary>Bei freien Lizenzen und Pixabay muss der Weg zum Original erhalten bleiben (Namensnennung, Nachweis).</summary>
    public static bool BrauchtLink(Musiklizenz lizenz) => lizenz is Musiklizenz.Cc0 or Musiklizenz.CcBy or Musiklizenz.CcBySa or Musiklizenz.Pixabay;

    /// <summary>Was an der Quelle fehlt; null = in Ordnung.</summary>
    public static string? Quellenmangel(Musiklizenz lizenz, string? quelle) =>
        lizenz == Musiklizenz.EigeneAufnahme ? null
        : lizenz == Musiklizenz.Ungeklaert ? "Bitte die Lizenz angeben."
        : !BrauchtLink(lizenz) ? (quelle is null ? "Bitte die Quelle angeben, z. B. „CD der Band, 2019“." : null)
        : Uri.TryCreate(quelle, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? null
        : "Bitte den Link zur Seite angeben, von der das Stück stammt (https://…).";

    /// <summary>Ältere Ereignisse lösen weder Jingle noch Animation aus, z. B. nach einem Verbindungsabbruch.</summary>
    public static readonly TimeSpan Frisch = TimeSpan.FromSeconds(15);

    /// <summary>So lange steht eine Durchsage auf dem Monitor: genug Zeit, um sie in Ruhe zu lesen.</summary>
    public static TimeSpan Lesezeit(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TimeSpan.FromSeconds(Math.Clamp(6 + (text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length * 0.8), 10, 45));
    }

    public static bool Ruhig(TimeOnly? von, TimeOnly? bis, TimeOnly jetzt) => von is { } v && bis is { } b && jetzt >= v && jetzt < b;

    public static Klangmuster Vorgabe(Spielereignisart ereignis) => ereignis switch
    {
        Spielereignisart.Tor => Klangmuster.Fanfare,
        Spielereignisart.Anpfiff => Klangmuster.Pfiff,
        Spielereignisart.Spielende => Klangmuster.Hupe,
        _ => Klangmuster.Applaus,
    };

    /// <summary>Erkennt das Format am Inhalt, nicht am Dateinamen.</summary>
    public static Klangformat? Format(ReadOnlySpan<byte> inhalt) =>
        inhalt.Length < 12 ? null
        : inhalt.StartsWith("ID3"u8) || (inhalt[0] == 0xFF && (inhalt[1] & 0xE0) == 0xE0) ? Klangformat.Mp3
        : inhalt.StartsWith("OggS"u8) ? Klangformat.Ogg
        : inhalt.StartsWith("RIFF"u8) && inhalt.Slice(8, 4).SequenceEqual("WAVE"u8) ? Klangformat.Wav
        : inhalt.Slice(4, 4).SequenceEqual("ftyp"u8) ? Klangformat.M4a
        : null;
}
