using VereinPerfekt.Domain.Gemeinsam;
using VereinPerfekt.Domain.Verein;

namespace VereinPerfekt.Domain.Veranstaltungen;

/// <summary>Vorlage für eine Checkliste, z. B. „Pfingstturnier“ (FA-1411). Der Inhalt steht in den Fassungen. Beendet = nicht mehr angeboten.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Checklistenvorlage : BeendbarerArbeitsdatensatz
{
    public string Name { get; set; } = string.Empty;
}

/// <summary>Unveränderliche Fassung einer Vorlage (FA-1406); die neueste gilt.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Checklistenfassung : Ereignissatz
{
    public Guid ChecklistenvorlageId { get; set; }

    public int Nummer { get; set; }
}

/// <summary>Punkt einer Fassung: Kopiervorlage für eine <see cref="Aufgabe"/>, nie mit einer Person.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Checklistenpunkt
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid ChecklistenfassungId { get; set; }

    public int Reihenfolge { get; set; }

    public Veranstaltungsebene Ebene { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Tage nach der Veranstaltung, negativ = davor.</summary>
    public int? Fristtage { get; set; }

    /// <summary>Statt der Tage: Frist nach der Regel des Vereins für diese Meldung.</summary>
    public Repertoire.Meldeart? Meldeart { get; set; }

    public Rolle? Rolle { get; set; }
}

/// <summary>Aus welcher Fassung die Checkliste einer Veranstaltung entstand (FA-1406).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Vorlagenanwendung : Ereignissatz
{
    public Guid VeranstaltungId { get; set; }

    public Guid ChecklistenfassungId { get; set; }
}

public sealed record Vorlagenpunkt(Veranstaltungsebene Ebene, string Text, int? Fristtage = null, Rolle? Rolle = null, Repertoire.Meldeart? Meldeart = null);

/// <summary>Mitgelieferte Listen. Sie stehen im Programm, bis ein Verein sie als eigene Vorlage übernimmt.</summary>
public static class Checklistenvorschlaege
{
    public static IReadOnlyList<(string Name, IReadOnlyList<Vorlagenpunkt> Punkte)> Alle { get; } =
    [
        ("Pfingstturnier",
        [
            new(Veranstaltungsebene.Organisation, "Plätze und Umkleiden reservieren", -180),
            new(Veranstaltungsebene.Organisation, "Turnier beim Verband anmelden (Vorgaben prüfen)", -120),
            new(Veranstaltungsebene.Organisation, "Barrierefreien Zugang und Toilette prüfen", -30, Rolle.Inklusionsbeauftragte),
            new(Veranstaltungsebene.Organisation, "Erste Hilfe und Rettungswege klären", -30),
            new(Veranstaltungsebene.Programm, "Einladungen an die Gastvereine verschicken", -100),
            new(Veranstaltungsebene.Programm, "Schiedsrichterinnen und Schiedsrichter ansprechen", -60),
            new(Veranstaltungsebene.Programm, "Spielplan auslosen und verschicken", -7),
            new(Veranstaltungsebene.Helfer, "Schichtplan anlegen und Helfer anfragen", -42),
            new(Veranstaltungsebene.Catering, "Speisen und Getränke bestellen", -14),
            new(Veranstaltungsebene.Catering, "Ausschank anzeigen (Vorgaben der Gemeinde prüfen)", -42),
            new(Veranstaltungsebene.Finanzen, "Wechselgeld und Kassen vorbereiten", -2, Rolle.Kassenwart),
            new(Veranstaltungsebene.Finanzen, "Abrechnung abschließen", 14, Rolle.Kassenwart),
            new(Veranstaltungsebene.Organisation, "Nachbesprechung und Vorlage ergänzen", 14),
        ]),
        ("Konzert",
        [
            new(Veranstaltungsebene.Organisation, "Saal reservieren", -240),
            new(Veranstaltungsebene.Organisation, "Veranstaltung bei der GEMA anmelden", Meldeart: Repertoire.Meldeart.Veranstaltung),
            new(Veranstaltungsebene.Organisation, "Gespieltes bestätigen und Musikfolge bei der GEMA einreichen", Meldeart: Repertoire.Meldeart.Musikfolge),
            new(Veranstaltungsebene.Organisation, "Plakate und Programmheft drucken", -35),
            new(Veranstaltungsebene.Organisation, "Rollstuhlplätze und Höranlage prüfen", -30, Rolle.Inklusionsbeauftragte),
            new(Veranstaltungsebene.Programm, "Programm festlegen", -120),
            new(Veranstaltungsebene.Programm, "Noten ausgeben", -90, Rolle.Geraetewart),
            new(Veranstaltungsebene.Programm, "Generalprobe und Aufbau absprechen", -14),
            new(Veranstaltungsebene.Helfer, "Einlass, Garderobe und Bewirtung besetzen", -35),
            new(Veranstaltungsebene.Catering, "Getränke bestellen", -14),
            new(Veranstaltungsebene.Finanzen, "Eintrittspreise festlegen", -90, Rolle.Kassenwart),
            new(Veranstaltungsebene.Finanzen, "Abrechnung abschließen", 14, Rolle.Kassenwart),
        ]),
        ("Jahreshauptversammlung",
        [
            new(Veranstaltungsebene.Organisation, "Raum reservieren, barrierefrei", -90),
            new(Veranstaltungsebene.Organisation, "Tagesordnung im Vorstand beschließen", -42, Rolle.Vorstand),
            new(Veranstaltungsebene.Organisation, "Einladung nach Satzung verschicken", -28, Rolle.Geschaeftsfuehrung),
            new(Veranstaltungsebene.Finanzen, "Jahresabschluss fertigstellen", -35, Rolle.Kassenwart),
            new(Veranstaltungsebene.Finanzen, "Kasse prüfen", -21, Rolle.Kassenpruefung),
            new(Veranstaltungsebene.Programm, "Kandidatinnen und Kandidaten für die Wahlen ansprechen", -42, Rolle.Vorstand),
            new(Veranstaltungsebene.Programm, "Ehrungen vorbereiten", -21),
            new(Veranstaltungsebene.Organisation, "Protokollführung klären", -7),
            new(Veranstaltungsebene.Catering, "Getränke bestellen", -7),
            new(Veranstaltungsebene.Organisation, "Protokoll fertigstellen", 21),
            new(Veranstaltungsebene.Organisation, "Änderungen im Vorstand beim Registergericht anmelden (Vorgaben prüfen)", 28, Rolle.Vorstand),
        ]),
        ("Sommerfest",
        [
            new(Veranstaltungsebene.Organisation, "Platz reservieren, Ausweichort bei Regen klären", -90),
            new(Veranstaltungsebene.Organisation, "Fest bei der Gemeinde anzeigen (Vorgaben prüfen)", -60),
            new(Veranstaltungsebene.Organisation, "Barrierefreie Wege, Toilette und einen ruhigen Ort vorsehen", -30, Rolle.Inklusionsbeauftragte),
            new(Veranstaltungsebene.Organisation, "Einladung an Mitglieder, Eltern und Nachbarschaft verschicken", -35),
            new(Veranstaltungsebene.Programm, "Musik und Spiele absprechen", -42),
            new(Veranstaltungsebene.Helfer, "Schichtplan prüfen und Helfer anfragen", -35),
            new(Veranstaltungsebene.Catering, "Kuchenspenden, Grillgut und Getränke planen, auch vegetarisch und ohne Alkohol", -14),
            new(Veranstaltungsebene.Finanzen, "Wechselgeld und Kasse vorbereiten", -2, Rolle.Kassenwart),
            new(Veranstaltungsebene.Finanzen, "Abrechnung abschließen", 14, Rolle.Kassenwart),
        ]),
        ("Hallenturnier",
        [
            new(Veranstaltungsebene.Organisation, "Halle und Umkleiden reservieren", -120),
            new(Veranstaltungsebene.Organisation, "Turnier beim Verband anmelden (Vorgaben prüfen)", -90),
            new(Veranstaltungsebene.Organisation, "Barrierefreien Zugang und Toilette prüfen", -30, Rolle.Inklusionsbeauftragte),
            new(Veranstaltungsebene.Organisation, "Erste Hilfe und Rettungswege klären", -21),
            new(Veranstaltungsebene.Programm, "Einladungen an die Gastvereine verschicken", -80),
            new(Veranstaltungsebene.Programm, "Schiedsrichterinnen und Schiedsrichter ansprechen", -42),
            new(Veranstaltungsebene.Programm, "Spielplan auslosen und verschicken", -7),
            new(Veranstaltungsebene.Helfer, "Schichtplan prüfen und Helfer anfragen", -35),
            new(Veranstaltungsebene.Catering, "Speisen und Getränke bestellen", -10),
            new(Veranstaltungsebene.Finanzen, "Startgelder, Wechselgeld und Kasse vorbereiten", -2, Rolle.Kassenwart),
            new(Veranstaltungsebene.Finanzen, "Abrechnung abschließen", 14, Rolle.Kassenwart),
        ]),
    ];
}
