using System.Globalization;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Verein;

/// <summary>
/// Wappen oder Logo, Farbe und Schlachtruf eines Vereins oder einer Firma (UC-811, FA-815): genau eine Zeile je fremder <see cref="Organisation"/> bzw. eigener
/// <see cref="Einheit"/>. Wappen sind geschützt; hochladen darf nur, wer die Rechte bestätigt (steht im <see cref="Vorgang"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Vereinszeichen : Arbeitsdatensatz
{
    public Guid? OrganisationId { get; set; }

    /// <summary>Der eigene Verein.</summary>
    public Guid? EinheitId { get; set; }

    public Guid? BildId { get; set; }

    /// <summary>Hauptfarbe als „#1d5c3a“; leer = nach dem Namen gewählt.</summary>
    public string? Farbe { get; set; }

    public string? Schlachtruf { get; set; }
}

/// <summary>Zeichen, wie es Monitor und Live-Seite zeigen; ohne Bild ein Kreis mit Initialen.</summary>
public sealed record Zeichenansicht(Guid? BildId, string Kuerzel, string Farbe, string? Schlachtruf)
{
    /// <summary>Schrift auf der Vereinsfarbe: hell oder dunkel, was besser lesbar ist.</summary>
    public string Schrift => Zeichenregeln.HelleSchrift(Farbe) ? "#ffffff" : "#111111";
}

public static class Zeichenregeln
{
    public const int SchlachtrufHoechstens = 60;

    private static readonly string[] Vorgaben = ["#1d5c3a", "#1f4e8c", "#a3262a", "#6a3d8f", "#8a4b00", "#0f6b74", "#38424d", "#9c2f6b"];

    /// <summary>„SV Auental“ → „SVA“, „SC26 Greven II“ → „SCG“: Kürzel bleiben, Zahlen und Nummern der Mannschaft fallen weg.</summary>
    public static string Kuerzel(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var worte = name.Split([' ', '-', '/', '.'], StringSplitOptions.RemoveEmptyEntries).Select(w => new string(w.Where(char.IsLetter).ToArray())).Where(w => w.Length > 0 && w is not ("I" or "II" or "III" or "IV"));
        var k = string.Concat(worte.Select(w => w.Length <= 3 && w.All(char.IsUpper) ? w : w[..1].ToUpper(CultureInfo.GetCultureInfo("de-DE"))));
        return k.Length == 0 ? "?" : k[..Math.Min(3, k.Length)];
    }

    public static bool Gueltig(string farbe) => farbe is { Length: 7 } && farbe[0] == '#' && farbe.Skip(1).All(char.IsAsciiHexDigit);

    /// <summary>Immer dieselbe Farbe für denselben Namen.</summary>
    public static string Vorgabe(string name) => Vorgaben[(name ?? throw new ArgumentNullException(nameof(name))).Aggregate(0, (s, c) => (s * 31 + c) % 9973) % Vorgaben.Length];

    /// <summary>Weiß auf der Farbe hat mehr Kontrast als Schwarz (relative Helligkeit nach WCAG).</summary>
    public static bool HelleSchrift(string farbe)
    {
        ArgumentNullException.ThrowIfNull(farbe);
        double Anteil(int ab)
        {
            var c = int.Parse(farbe.AsSpan(ab, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Anteil(1)) + (0.7152 * Anteil(3)) + (0.0722 * Anteil(5)) < 0.18;
    }

    public static Zeichenansicht Ansicht(string verein, Vereinszeichen? z) => new(z?.BildId, Kuerzel(verein), z?.Farbe ?? Vorgabe(verein), z?.Schlachtruf);
}
