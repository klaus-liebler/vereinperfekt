using System.Security.Claims;
using VereinPerfekt.Application.Kern;
using VereinPerfekt.Domain.Verein;
using CorePerfect.Oberflaeche.Components;

namespace VereinPerfekt.Web.Components.Layout;

/// <param name="Rollen">Wer den Punkt im Seitenmenü sieht; leer = jede Person mit einer Funktion. Rechte prüfen weiter die Dienste.</param>
public sealed record Menuepunkt(string Gruppe, string Titel, string Ziel, string Symbol, params Rolle[] Rollen);

/// <summary>
/// Hauptmenü in zwei Gestalten: Wer eine Funktion im Verein hat, bekommt das gruppierte Seitenmenü wie in den anderen xPerfekt-Systemen, nur mit den
/// Punkten der eigenen Rollen. Mitglieder und Eltern bekommen die kurze Leiste fürs Handy.
/// </summary>
public static class Hauptmenue
{
    private static readonly Rolle[] Leitung = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Systemverwaltung];
    private static readonly Rolle[] Kasse = [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Kassenwart];
    private static readonly Rolle[] Trainer = [Rolle.Abteilungsleitung, Rolle.Jugendleitung, Rolle.Uebungsleitung];

    /// <summary>Platzhalter: heißt, wie der Verein seine regelmäßigen Termine nennt (FA-235).</summary>
    private const string Regeltermine = "{Regeltermine}";

    private static readonly Menuepunkt[] verwaltung =
    [
        new("Übersicht", "Heute", "", "haus"), new("Übersicht", "Aufgaben", "aufgaben", "haken"), new("Übersicht", "Nachrichten", "nachrichten", "brief"),
        new("Mitglieder", "Mitglieder", "mitglieder", "personen"), new("Mitglieder", "Anträge", "mitglieder/antraege", "blatt", Leitung),
        new("Mitglieder", "Organigramm", "mitglieder/gruppen", "personen", [.. Leitung, Rolle.Abteilungsleitung]),
        new("Mitglieder", "Rundschreiben", "rundschreiben", "brief", [.. Leitung, Rolle.Abteilungsleitung]),
        new("Mitglieder", "Ehrungen und Jahrestage", "jahrestage", "stern", Leitung), new("Mitglieder", "Geburtstage", "jahrestage", "stern", Trainer),   // eine Seite, jeder Rolle ihr Name
        new("Mitglieder", "Verbände", "mitglieder/verbaende", "hammer", Leitung), new("Mitglieder", "Auswertungen", "mitglieder/statistik", "balken", Leitung),
        new("Mitglieder", "Eigene Auswertungen", "mitglieder/auswertungen", "balken", [.. Leitung, Rolle.Kassenwart]),
        new("Termine und Ressourcen", Regeltermine, "regeltermin", "uhr"),
        new("Termine und Ressourcen", "Räume und Plätze", "raeume", "haus"), new("Termine und Ressourcen", "Belegung", "regeltermin/belegung", "kalender"),
        new("Termine und Ressourcen", "Repertoire", "repertoire", "blatt"),
        new("Veranstaltungen", "Veranstaltungen", "veranstaltungen", "kalender"), new("Veranstaltungen", "Turniere", "turniere", "pokal"),
        new("Veranstaltungen", "Auswärts", "auswaerts", "bus"), new("Veranstaltungen", "Ergebnisse", "ergebnisse", "balken"),
        new("Vereinsleben", "Beschlüsse", "beschluesse", "blatt"), new("Vereinsleben", "Ordnungen", "ordnungen", "blatt"), new("Vereinsleben", "Ablage", "ablage", "kiste"), new("Vereinsleben", "Umfragen", "umfragen", "haken"), new("Vereinsleben", "Formulare", "formulare", "blatt"),
        new("Geld", "Finanzen", "finanzen", "muenze", Kasse), new("Geld", "Offene Forderungen", "finanzen/offen", "uhr", Kasse), new("Geld", "Buchungen", "finanzen/buchungen", "blatt", Kasse), new("Geld", "Barkassen", "finanzen/kasse", "muenze", [.. Kasse, Rolle.Kassenfuehrung]),
        new("Geld", "Finanzcockpit", "finanzen/cockpit", "balken", [.. Kasse, Rolle.Abteilungsleitung]), new("Geld", "Jahresplan", "finanzen/plan", "blatt", [.. Kasse, Rolle.Abteilungsleitung]),
        new("Geld", "Kassenprüfung", "finanzen/pruefung", "haken", [.. Kasse, Rolle.Kassenpruefung]), new("Geld", "Abrechnungen", "abrechnung/freigabe", "haken", [.. Kasse, Rolle.Abteilungsleitung]),
        new("Geld", "Auslagen freigeben", "auslagen/freigabe", "haken", [Rolle.Vorstand, Rolle.Geschaeftsfuehrung, Rolle.Abteilungsleitung]),
        new("Geld", "Sponsoren", "sponsoren", "hand", [.. Kasse, Rolle.Sponsoring]), new("Geld", "Spendenaktionen", "spendenaktionen", "hand", [.. Kasse, Rolle.Sponsoring]),
        new("Geld", "Fördermittel", "foerderung", "balken", [.. Kasse, Rolle.Sponsoring]),
        new("Material", "Inventar", "inventar", "kiste"), new("Material", "Shop", "shop", "tasche"), new("Material", "Shop-Ausgabe", "shop/ausgabe", "tasche", [.. Leitung, Rolle.Shop]), new("Material", "Teambestellungen", "shop/team", "tasche", [.. Leitung, .. Trainer, Rolle.Shop]),
        new("Material", "Fundbüro", "fundbuero", "lupe"),
        new("Verwaltung", "Postausgang", "postausgang", "brief", Leitung), new("Verwaltung", "Vereinsprofil", "verwaltung/vereinsprofil", "rad", Leitung),
        new("Verwaltung", "Ferien", "verwaltung/ferien", "kalender", [.. Leitung, .. Trainer]),   // jede Leitung für ihre Gruppen
        new("Verwaltung", "Website und Aushang", "verwaltung/einbettung", "monitor", Leitung), new("Verwaltung", "Zugänge", "verwaltung/zugaenge", "personen", Leitung),
        new("Verwaltung", "Datenschutz", "verwaltung/datenschutz", "blatt", Leitung),
        new("Verwaltung", "Änderungsprotokoll", "verwaltung/protokoll", "blatt", [.. Leitung, Rolle.Abteilungsleitung]),
        new("Verwaltung", "Textvorlagen", "verwaltung/textvorlagen", "blatt", Leitung),
        new("Verwaltung", "Vereine und Firmen", "verwaltung/organisationen", "personen", Leitung),
        new("Für mich", "Abwesenheit", "abwesenheit", "kalender"), new("Für mich", "Familie", "familie", "personen"), new("Für mich", "Meine Beiträge", "beitraege", "muenze"), new("Für mich", "Meine Auslagen", "auslagen", "muenze"), new("Für mich", "Meine Abrechnung", "abrechnung", "uhr", Trainer), new("Für mich", "Teilhabe", "teilhabe", "hand"),
        new("Für mich", "Kalender-Abo", "kalender", "kalender"), new("Für mich", "Meine Daten", "meine-daten", "blatt"),
    ];

    private static readonly Menuepunkt[] mitglied =
    [
        new("", "Heute", "", "haus"), new("", Regeltermine, "regeltermin", "uhr"), new("", "Nachrichten", "nachrichten", "brief"), new("", "Beiträge", "beitraege", "muenze"),
        new("Mehr", "Abwesenheit", "abwesenheit", "kalender"), new("Mehr", "Familie", "familie", "personen"), new("Mehr", "Aufgaben", "aufgaben", "haken"),
        new("Mehr", "Veranstaltungen", "veranstaltungen", "kalender"), new("Mehr", "Turniere", "turniere", "pokal"), new("Mehr", "Auswärts", "auswaerts", "bus"), new("Mehr", "Ergebnisse", "ergebnisse", "balken"),
        new("Mehr", "Auslagen", "auslagen", "muenze"), new("Mehr", "Beschlüsse", "beschluesse", "blatt"),
        new("Mehr", "Ordnungen", "ordnungen", "blatt"), new("Mehr", "Ablage", "ablage", "kiste"), new("Mehr", "Umfragen", "umfragen", "haken"), new("Mehr", "Formulare", "formulare", "blatt"), new("Mehr", "Inventar", "inventar", "kiste"), new("Mehr", "Shop", "shop", "tasche"), new("Mehr", "Fundbüro", "fundbuero", "lupe"),
        new("Mehr", "Repertoire", "repertoire", "blatt"), new("Mehr", "Raum reservieren", "raeume/reservieren", "haus"), new("Mehr", "Geburtstage", "jahrestage", "stern"), new("Mehr", "Teilhabe", "teilhabe", "hand"), new("Mehr", "Mitteilungen", "mitteilungen", "brief"),
        new("Mehr", "Kalender-Abo", "kalender", "kalender"), new("Mehr", "Meine Daten", "meine-daten", "blatt"),
    ];

    /// <summary>Hat die Person eine Funktion im Verein, also Verwaltungsarbeit?</summary>
    public static bool Verwaltet(ClaimsPrincipal person) => Enum.GetValues<Rolle>().Any(r => person.IsInRole(r.ToString()));

    public static IReadOnlyList<Menuepunkt> Fuer(ClaimsPrincipal person, Terminbegriff termin) =>
        [.. (Verwaltet(person) ? verwaltung.Where(p => Sieht(person, p)).DistinctBy(p => p.Ziel) : mitglied).Select(p => p.Titel == Regeltermine ? p with { Titel = termin.Ueberschrift } : p)];

    /// <summary>Vorstand, Geschäftsführung oder Systemverwaltung.</summary>
    public static bool Leitet(ClaimsPrincipal person) => Leitung.Any(r => person.IsInRole(r.ToString()));

    private static bool Sieht(ClaimsPrincipal person, Menuepunkt p) => p.Rollen.Length == 0 || p.Rollen.Any(r => person.IsInRole(r.ToString()));

    /// <summary>Bereiche, die es gibt, die diese Funktion aber nicht öffnet, mit den zuständigen Rollen (WK-904).</summary>
    public static IReadOnlyList<GesperrtesZiel> Gesperrt(ClaimsPrincipal person) =>
        [.. verwaltung.Where(p => !verwaltung.Any(q => q.Ziel == p.Ziel && Sieht(person, q))).DistinctBy(p => p.Ziel).Select(p => new GesperrtesZiel(p.Titel, $"nur für {string.Join(", ", p.Rollen.Distinct().Select(r => Anzeige.Text(r)))}"))];

    /// <summary>Der Menüpunkt zur geöffneten Seite: das längste passende Ziel, damit nie zwei Punkte zugleich hervorgehoben sind.</summary>
    public static Menuepunkt? Aktiv(IEnumerable<Menuepunkt> menue, string pfad)
    {
        ArgumentNullException.ThrowIfNull(pfad);
        var seite = pfad.Split('?', '#')[0].Trim('/');
        if (seite.StartsWith("personen/", StringComparison.Ordinal))
        {
            seite = "mitglieder";
        }

        return menue.Where(p => p.Ziel == seite || (p.Ziel.Length > 0 && seite.StartsWith(p.Ziel + "/", StringComparison.Ordinal))).MaxBy(p => p.Ziel.Length);
    }
}
