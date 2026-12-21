using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Gemeinsam;
using Webkern.Oberflaeche.Components;

namespace VereinPerfekt.Web.Components.Pages.Veranstaltungen;

/// <summary>Für Bausteine mit eigener Tabelle, deren Aktionen die Seite ausführt (<c>Aktionsseite.AusfuehrenAsync</c>).</summary>
internal static class Sammelweg
{
    /// <summary>Dieselbe Aktion für jede angehakte Zeile; danach bleibt nur angehakt, wo es nicht ging.</summary>
    public static Task SammelnAsync<TZeile>(this Func<Func<Task<NaechsteSchritte>>, Task<bool>> seite, Sammellauf lauf, Tabellenauswahl<TZeile> auswahl, Func<Guid, Task<NaechsteSchritte>> aktion, Func<int, string> meldung) =>
        seite(async () =>
        {
            var ergebnis = await lauf.JeZeileAsync(auswahl.Schluessel, auswahl.Name, aktion, meldung);
            auswahl.Behalten(ergebnis.Nicht.Select(n => n.Id));
            return ergebnis.Schritte;
        });

    /// <summary>Ohne den Folgeschritt, der auf die Seite führt, auf der man schon ist.</summary>
    public static NaechsteSchritte Ohne(this NaechsteSchritte schritte, string adresse) =>
        schritte is null ? null! : schritte with { Schritte = [.. schritte.Schritte.Where(s => s.Adresse.TrimStart('/') != adresse)] };
}
