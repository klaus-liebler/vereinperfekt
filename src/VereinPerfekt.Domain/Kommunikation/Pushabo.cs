using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Kommunikation;

/// <summary>
/// Ein Gerät (genauer: ein Browser), auf dem eine Person Mitteilungen erlaubt hat (FA-402). Mit dem Ende des Abos werden Endpunkt und
/// Schlüssel geleert; die Zeile bleibt als Nachweis, wohin der Postausgang geschickt hat.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Pushabo : BeendbarerArbeitsdatensatz
{
    public Guid PersonId { get; set; }

    /// <summary>Adresse beim Push-Dienst des Browserherstellers; wer sie und die Schlüssel kennt, kann das Gerät ansprechen.</summary>
    public string Endpunkt { get; set; } = string.Empty;

    /// <summary>Öffentlicher Schlüssel des Geräts (P-256, base64url).</summary>
    public string P256dh { get; set; } = string.Empty;

    /// <summary>Gemeinsames Geheimnis mit dem Gerät (base64url).</summary>
    public string Auth { get; set; } = string.Empty;

    /// <summary>Anzeige, z. B. „Chrome auf Android“.</summary>
    public string Geraet { get; set; } = string.Empty;

    /// <summary>Abmelden: Endpunkt und Schlüssel löschen, die Zeile bleibt als Nachweis.</summary>
    public void Beenden(Vorgang vorgang)
    {
        BeendetVon(vorgang);
        (Endpunkt, P256dh, Auth) = (string.Empty, string.Empty, string.Empty);
    }
}
