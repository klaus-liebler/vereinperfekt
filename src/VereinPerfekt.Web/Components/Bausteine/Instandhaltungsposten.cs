using VereinPerfekt.Application.Instandhaltung;
using CorePerfect.Oberflaeche.Ressourcen;

namespace VereinPerfekt.Web.Components.Bausteine;

/// <summary>Zeilen des Dienstes in die Form der Bausteine aus coreperfect bringen.</summary>
internal static class Instandhaltungsposten
{
    public static Mangelposten Posten(this Mangelzeile m) =>
        new(m.Id, m.Text, m.Dringlichkeit, m.Status, m.Seit, m.Bemerkung, m.NichtBenutzen && m.Ziel.RaumId is null, m.Wo, m.Ziel.Seite, m.Bilder.Select(b => $"maengel/bild/{b}").ToList(), m.Kontakt);

    public static Pruefposten Posten(this Pruefzeile p) => new(p.Id, p.Name, p.Intervall, p.Faellig, p.Zustand, p.Letzte, p.Befund);
}
