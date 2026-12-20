using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Personen;

namespace VereinPerfekt.Domain.Antraege;

/// <summary>
/// Online-Mitgliedsantrag (UC-201, FA-204), eingegangen über die eigene Seite, eine eingebettete Web-Komponente, ein iframe oder ein Plugin
/// (FA-211). Noch keine Person: Erst die Annahme durch die Geschäftsführung legt das Mitglied an (UC-202). Die Website speichert nichts.
/// Unveränderlicher Beleg des Eingangs (Eingang = Zeitpunkt des Vorgangs); deshalb stehen die Angaben hier flach und nicht in den
/// Personentabellen (begründete Ausnahme von „keine Kopien“: die Person entsteht erst mit der Annahme).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
[Schutzstufe(Schutzstufe.Sensibel)]
public class Mitgliedsantrag : Ereignissatz
{
    public string Vorname { get; set; } = string.Empty;

    public string Nachname { get; set; } = string.Empty;

    public DateOnly Geburtsdatum { get; set; }

    public Geschlecht Geschlecht { get; set; }

    public string Mail { get; set; } = string.Empty;

    public string? Telefon { get; set; }

    public string Strasse { get; set; } = string.Empty;

    public string Postleitzahl { get; set; } = string.Empty;

    public string Ort { get; set; } = string.Empty;

    /// <summary>Bei Minderjährigen Pflicht (UC-201): wer zustimmt.</summary>
    public string? ErziehungsberechtigtName { get; set; }

    public string? ErziehungsberechtigtMail { get; set; }

    /// <summary>„Brauchst du Unterstützung?“ (FA-212, Q-23): freiwillig, sieht nur die Geschäftsführung.</summary>
    public string? Unterstuetzung { get; set; }

    /// <summary>Erst einmal Probetraining statt sofortiger Mitgliedschaft (UC-206).</summary>
    public bool Probetraining { get; set; }

    /// <summary>Weg des Antrags: „direkt“, „iframe“, „web-komponente“, „typo3“, „wordpress“ …</summary>
    public string Quelle { get; set; } = "direkt";

    /// <summary>Website, auf der das Formular eingebettet war (Origin), falls bekannt.</summary>
    public string? Herkunft { get; set; }
}

/// <summary>Gewünschte Abteilung bzw. Mannschaft eines Antrags (eine Zeile je Einheit); Teil des unveränderlichen Antrags.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Antragsabteilung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid MitgliedsantragId { get; set; }

    public Guid EinheitId { get; set; }
}

public enum Einwilligungsart
{
    [Description("Datenschutzhinweis gelesen")]
    Datenschutz,
    [Description("Satzung anerkannt")]
    Satzung,
    [Description("Fotos dürfen veröffentlicht werden")]
    Fotos,
    [Description("Name darf in Ergebnislisten und Vereinsnachrichten stehen")]
    Veroeffentlichung,
    [Description("Zustimmung der Erziehungsberechtigten")]
    Erziehungsberechtigte,
}

/// <summary>
/// Einwilligung mit Fassung (Regel aus der Architektur: Einwilligungen mit Version und Zeitpunkt); Teil des Antrags, der Zeitpunkt ist der
/// Eingang des Antrags.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Antragseinwilligung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid MitgliedsantragId { get; set; }

    public Einwilligungsart Art { get; set; }

    public bool Erteilt { get; set; }

    /// <summary>Fassung des Textes, dem zugestimmt wurde, z. B. „2026-12“.</summary>
    public string Fassung { get; set; } = string.Empty;
}

/// <summary>
/// Entscheidung über einen Antrag (UC-202): angenommen mit der neuen Person oder abgelehnt; der Grund einer Ablehnung steht im Vorgang. Eine je
/// Antrag.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Antragsentscheidung : Ereignissatz
{
    public Guid MitgliedsantragId { get; set; }

    public bool Angenommen { get; set; }

    public Guid? PersonId { get; set; }
}

/// <summary>Website, auf der Formulare von VereinPerfekt eingebettet werden dürfen (CORS, FA-211). Höchstens eine gültige Zeile je Origin;
/// Entfernen beendet sie.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Einbettungsseite : BeendbarerArbeitsdatensatz
{
    /// <summary>Origin ohne Pfad, z. B. <c>https://www.verein.example.org</c>.</summary>
    public string Adresse { get; set; } = string.Empty;

    public string? Bezeichnung { get; set; }
}

/// <summary>Regeln für Anträge und Einbettung.</summary>
public static class Antragsregeln
{
    /// <summary>Fassung der Einwilligungstexte; ändert sich der Text, steigt die Fassung (⚑ Texte mit dem Verein abstimmen).</summary>
    public const string Fassung = "2026-12";

    /// <summary>
    /// Höchstens so viele Eingangsbestätigungen je Mailadresse in 24 Stunden: genug für eine Familie mit mehreren Kindern, zu wenig, um über
    /// das öffentliche Formular ein fremdes Postfach zu füllen. Der Antrag selbst geht immer ein.
    /// </summary>
    public const int BestaetigungenJeTag = 6;

    /// <summary>Normalisiert eine Website-Adresse auf ihren Origin (Schema, Host, ggf. Port); <c>null</c>, wenn keine gültige http(s)-Adresse.</summary>
    public static string? Origin(string? adresse)
    {
        if (string.IsNullOrWhiteSpace(adresse))
        {
            return null;
        }

        var text = adresse.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && !string.IsNullOrEmpty(uri.Host)
            ? uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant()
            : null;
    }
}

/// <summary>
/// Bot-Schutz ohne Drittanbieter (Architektur „Einbettung“): Der Browser sucht eine Zahl, sodass SHA-256(Aufgabe + ":" + Zahl) mit
/// <see cref="Nullbits"/> Null-Bits beginnt – für Menschen unmerklich (unter einer Sekunde), für Massenversand teuer.
/// </summary>
public static class Rechenaufgabe
{
    public const int Nullbits = 16;

    public static bool Geloest(string aufgabe, string loesung, int nullbits = Nullbits)
    {
        ArgumentNullException.ThrowIfNull(aufgabe);
        ArgumentNullException.ThrowIfNull(loesung);
        if (loesung.Length is 0 or > 20)
        {
            return false;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(aufgabe + ":" + loesung));
        for (var i = 0; i < nullbits; i++)
        {
            if ((hash[i / 8] & (0x80 >> (i % 8))) != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Löst die Aufgabe (für Tests und Werkzeuge; im Browser rechnet die Web-Komponente).</summary>
    public static string Loesen(string aufgabe, int nullbits = Nullbits)
    {
        for (long n = 0; ; n++)
        {
            var s = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (Geloest(aufgabe, s, nullbits))
            {
                return s;
            }
        }
    }
}
