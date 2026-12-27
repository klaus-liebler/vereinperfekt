using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Repertoire;

/// <summary>Bezeichnungen je Werkart (FA-2718), passend zu „Stimmen/Stücke“ und „Rollen/Szenen“ der <see cref="Profilvorlage"/>. Die Art steht am Werk; der Verein gibt nur die Vorgabe.</summary>
/// <param name="Gruppe">Wie Teile zusammengefasst werden: Register, Akt.</param>
public sealed record Werkbegriffe(string Werk, string Werke, string Teil, string Teile, string Gruppe, string Material, string Auffuehrung, string Auffuehrungen)
{
    public static Werkbegriffe Fuer(Werkart art) => art switch
    {
        Werkart.Musik => new("Musikstück", "Musikstücke", "Stimme", "Stimmen", "Register", "Noten", "Konzert", "Konzerte"),
        Werkart.Theater => new("Theaterstück", "Theaterstücke", "Rolle", "Rollen", "Akt", "Textbücher, Kostüme und Requisiten", "Vorstellung", "Vorstellungen"),
        Werkart.Tanz => new("Choreografie", "Choreografien", "Position", "Positionen", "Gruppe", "Musik und Kostüme", "Auftritt", "Auftritte"),
        Werkart.Vortrag => new("Vortrag", "Vorträge", "Rolle", "Rollen", "Gruppe", "Texte", "Auftritt", "Auftritte"),
        _ => throw new ArgumentOutOfRangeException(nameof(art)),
    };

    /// <summary>Womit ein Verein beim Anlegen anfängt.</summary>
    public static Werkart Vorgabe(Vereinsart verein) => verein switch
    {
        Vereinsart.Theater => Werkart.Theater,
        Vereinsart.Sport => Werkart.Tanz,
        Vereinsart.Partei => Werkart.Vortrag,
        _ => Werkart.Musik,
    };
}
