using CorePerfect.Oberflaeche.Components;
using Personenwahl = VereinPerfekt.Application.Veranstaltungen.Personenwahl;
using Stimmberechtigt = VereinPerfekt.Application.Versammlungen.Personenwahl;

namespace VereinPerfekt.Web.Components.Bausteine;

/// <summary>Personenlisten der Fachdienste für das <see cref="Auswahlfeld"/>.</summary>
public static class Auswahleintraege
{
    public static IReadOnlyList<Auswahleintrag> ZurAuswahl(this IEnumerable<(Guid Id, string Name)> liste) => [.. liste.Select(p => new Auswahleintrag(p.Id, p.Name))];

    public static IReadOnlyList<Auswahleintrag> ZurAuswahl(this IEnumerable<Personenwahl> liste) => [.. liste.Select(p => new Auswahleintrag(p.Id, p.Name))];

    public static IReadOnlyList<Auswahleintrag> ZurAuswahl(this IEnumerable<Stimmberechtigt> liste) => [.. liste.Select(p => new Auswahleintrag(p.PersonId, p.Name))];

    public static IReadOnlyList<Auswahleintrag> ZurAuswahl(this IEnumerable<VereinPerfekt.Application.Inventar.Auswahl> liste) => [.. liste.Select(p => new Auswahleintrag(p.Id, p.Name))];
}
