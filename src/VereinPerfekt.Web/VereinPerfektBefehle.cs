using Webkern.Oberflaeche.Befehle;

namespace VereinPerfekt.Web;

/// <summary>
/// Befehlsregister (webkern): jede Ansicht mit fester Nummer für Alt+Nummer. Vergebene Nummern nie ändern.
/// Blöcke: 1–10 häufigste Ansichten, 20er Mitglieder, 30er Finanzen, 40er Training, 50er Turniere, 60er Versammlungen,
/// 70er Veranstaltungen und Kasse, 80er Inventar und Fundbüro, 90er Verwaltung.
/// Turnier-Vorführung ist öffentlich; Mitglieder brauchen eine Funktion im Verein (Prüfung im Dienst).
/// </summary>
public static class VereinPerfektBefehle
{
    public static void Registrieren(BefehlsBauer b) => b
        .Bereich("Übersicht", g => g
            .Ansicht("Heute", "", "start startseite", oeffentlich: true, nummer: 1)
            .Ansicht("Tastenkürzel und Hilfe", "hilfe", "hilfe kürzel tastatur", oeffentlich: true, nummer: 3))
        .Bereich("Mitglieder", g => g
            // oeffentlich bis zur Anmeldung (I1); die Rechte prüft MitgliederDienst
            .Ansicht("Mitglieder", "mitglieder", "mitgliederliste personen suche stichtag abteilung", oeffentlich: true, nummer: 20)
            .Formular("Mitglied aufnehmen", "mitglieder/aufnehmen", "neues mitglied eintritt antrag aufnahme", oeffentlich: true, nummer: 21))
        .Bereich("Turniere", g => g
            .Ansicht("Turnier: Live-Erfassung", "turnier", "ergebnis eintragen spielplan tabelle gruppenphase", oeffentlich: true, nummer: 50)
            .Ansicht("Turnier-Monitor", "monitor", "beamer bildschirm live anzeige werbung", oeffentlich: true, nummer: 51))
        .Aktion("Tastenkürzel anzeigen", "webkern:kuerzel", "hilfe tastatur", oeffentlich: true)
        .Ausnehmen("/personen/{PersonId:guid}", "Akte einer Person, erreichbar aus der Mitgliederliste")
        .Ausnehmen("/nicht-gefunden", "Fehlerseite")
        .Ausnehmen("/fehler", "Fehlerseite");
}
