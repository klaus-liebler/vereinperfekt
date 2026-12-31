using System.ComponentModel;
using VereinPerfekt.Domain.Verein;
using VereinPerfekt.Domain.Versammlungen;

namespace VereinPerfekt.Domain.Veranstaltungen;

/// <summary>Punkt einer Tagesordnung, bevor es die Versammlung gibt.</summary>
public sealed record Punktvorlage(Punktart Art, string Titel);

/// <summary>An welchen Tagen einer mehrtägigen Veranstaltung eine Schicht gebraucht wird.</summary>
public enum Schichttage
{
    ErsterTag,
    JederTag,
    LetzterTag,
}

/// <summary>Schicht im Abstand zum Beginn der Veranstaltung, gerechnet am jeweiligen Tag.</summary>
public sealed record Schichtvorlage(string Titel, int MinutenNachBeginn, int DauerMinuten, int Bedarf, Schichttage Tage = Schichttage.ErsterTag);

/// <summary>Was in einer Veranstaltung stattfinden kann. Turnier, Versammlung und Lauf haben eigene Regeln und Tabellen, der Rest ist ein <see cref="Programmpunkt"/>.</summary>
public enum Teilart
{
    Konzert,
    Vorstellung,
    [Description("Spiel oder Turnier")]
    Turnier,
    Versammlung,
    Lauf,
    [Description("Führung oder Workshop")]
    Fuehrung,
    [Description("Vortrag oder Tagungsrunde")]
    Vortrag,
    Ehrungen,
    Geselliges,
    Sonstiges,
}

/// <param name="Tag">Tage nach dem ersten Tag.</param>
/// <param name="Plaetze">Mit Anmeldung, höchstens so viele; leer = ohne Anmeldung.</param>
public sealed record Teilvorlage(Teilart Art, string Titel, int Tag, TimeOnly Beginn, TimeOnly? Ende = null, int? Plaetze = null);

/// <summary>Programmpunkt im Abstand zum Beginn.</summary>
public sealed record Programmvorlage(Programmart Art, string Titel, int MinutenNachBeginn);

/// <summary>
/// Mitgelieferte Vorlage für eine ganze Veranstaltung (FA-1418). Sie besteht nur aus Vorschlägen, der Verein ändert sie beim Anlegen. Eigene Vorlagen
/// braucht es dafür nicht: Die Aufgaben stehen in der <see cref="Checklistenvorlage"/> des Vereins, der Rest kommt aus einer früheren Veranstaltung.
/// </summary>
public sealed record Veranstaltungsvorlage(string Schluessel, string Name, string Beschreibung, IReadOnlyList<Einheitsart> Einheiten, TimeOnly Beginn, int VorlaufTage)
{
    /// <summary>Für diese Arten von Vereinen zuerst angeboten; leer = für alle.</summary>
    public IReadOnlyList<Vereinsart> Arten { get; init; } = [];

    /// <summary>Vorgeschlagener Name ohne Jahr; leer = <see cref="Name"/>.</summary>
    public string? Namensvorschlag { get; init; }

    /// <summary>Tagesordnung, wenn die Vorlage eine Versammlung enthält.</summary>
    public IReadOnlyList<Punktvorlage>? Tagesordnung { get; init; }

    /// <summary>Statt des Punkts „Wahlen“ stehen die fälligen Wahlen auf der Tagesordnung.</summary>
    public bool MitWahlen { get; init; }

    public IReadOnlyList<Programmvorlage> Programm { get; init; } = [];

    public IReadOnlyList<Schichtvorlage> Schichten { get; init; } = [];

    /// <summary>Name in <see cref="Checklistenvorschlaege"/>.</summary>
    public string? Checkliste { get; init; }

    public bool Turnier { get; init; }

    /// <summary>Vorgeschlagene Dauer; mehr als ein Tag lässt sich bei jeder Vorlage ohne Tagesordnung wählen.</summary>
    public int Tage { get; init; } = 1;

    /// <summary>Vorschlag für die Teile einer mehrtägigen Veranstaltung (FA-1420).</summary>
    public IReadOnlyList<Teilvorlage> Teile { get; init; } = [];
}

public static class Tagesordnungen
{
    /// <summary>Generalversammlung, Jahreshauptversammlung.</summary>
    public static IReadOnlyList<Punktvorlage> Mitgliederversammlung { get; } =
    [
        new(Punktart.Formalie, "Begrüßung"),
        new(Punktart.Formalie, "Feststellung der ordnungsgemäßen Einladung und der Beschlussfähigkeit"),
        new(Punktart.Formalie, "Genehmigung der Tagesordnung"),
        new(Punktart.Formalie, "Genehmigung des Protokolls der letzten Versammlung"),
        new(Punktart.Bericht, "Bericht des Vorstands"),
        new(Punktart.Bericht, "Bericht der Kasse"),
        new(Punktart.Bericht, "Bericht der Kassenprüfung"),
        new(Punktart.Entlastung, "Entlastung des Vorstands"),
        new(Punktart.Wahl, "Wahlen"),
        new(Punktart.Antrag, "Anträge"),
        new(Punktart.Verschiedenes, "Verschiedenes"),
    ];

    public static IReadOnlyList<Punktvorlage> Sitzung { get; } =
    [
        new(Punktart.Formalie, "Begrüßung und Beschlussfähigkeit"), new(Punktart.Formalie, "Protokoll der letzten Sitzung"), new(Punktart.Bericht, "Berichte"), new(Punktart.Verschiedenes, "Verschiedenes"),
    ];

    public static IReadOnlyList<Punktvorlage> Abteilungsversammlung { get; } =
    [
        new(Punktart.Formalie, "Begrüßung"), new(Punktart.Formalie, "Feststellung der ordnungsgemäßen Einladung und der Beschlussfähigkeit"), new(Punktart.Formalie, "Genehmigung der Tagesordnung"),
        new(Punktart.Bericht, "Bericht der Abteilungsleitung"), new(Punktart.Wahl, "Wahlen"), new(Punktart.Antrag, "Anträge"), new(Punktart.Verschiedenes, "Verschiedenes"),
    ];
}

/// <summary>Ab Werk mitgelieferte Vorlagen.</summary>
public static class Veranstaltungsvorlagen
{
    private static readonly Einheitsart[] Alle = [Einheitsart.Verein, Einheitsart.Abteilung, Einheitsart.Gruppe, Einheitsart.Ensemble];

    public static IReadOnlyList<Veranstaltungsvorlage> Mitgeliefert { get; } =
    [
        new("hauptversammlung", "General-/Hauptversammlung", "Übliche Tagesordnung, fällige Wahlen und Checkliste", [Einheitsart.Verein], new(19, 0), 42)
            { Namensvorschlag = "Jahreshauptversammlung", Tagesordnung = Tagesordnungen.Mitgliederversammlung, MitWahlen = true, Checkliste = "Jahreshauptversammlung" },
        new("sitzung", "Vorstandssitzung", "Sitzung des Vorstands oder eines anderen Gremiums mit kurzer Tagesordnung", [Einheitsart.Gremium], new(19, 0), 14) { Tagesordnung = Tagesordnungen.Sitzung },
        new("abteilungsversammlung", "Abteilungs- oder Jugendversammlung", "Versammlung einer Abteilung mit fälligen Wahlen", [Einheitsart.Abteilung], new(19, 0), 28)
            { Namensvorschlag = "Abteilungsversammlung", Tagesordnung = Tagesordnungen.Abteilungsversammlung, MitWahlen = true },
        new("sommerfest", "Sommerfest", "Fest mit Helferschichten und Checkliste", Alle, new(14, 0), 90)
        {
            Programm = [new(Programmart.Geselliges, "Kaffee und Kuchen", 0), new(Programmart.Ehrungen, "Begrüßung und Ehrungen", 60), new(Programmart.Geselliges, "Grillen und Ausklang", 180)],
            Schichten = [new("Aufbau", -240, 180, 6), new("Kuchen und Kaffee", -30, 210, 4), new("Grill und Getränke", 180, 180, 4), new("Kinderbetreuung und Spiele", 0, 180, 3), new("Abbau", 360, 120, 6)],
            Checkliste = "Sommerfest",
        },
        new("hallenturnier", "Hallenturnier", "Rahmen, Helferschichten und Checkliste; das Turnier richten Sie danach ein", Alle, new(10, 0), 90)
        {
            Arten = [Vereinsart.Sport], Turnier = true, Checkliste = "Hallenturnier",
            Schichten = [new("Aufbau", -120, 90, 6), new("Kampfgericht", 0, 360, 2), new("Verkauf vormittags", -30, 210, 3), new("Verkauf nachmittags", 180, 240, 3), new("Abbau", 420, 90, 6)],
        },
        new("konzert", "Konzert", "Konzert mit Einlass, Bewirtung und Checkliste; Karten richten Sie danach ein", Alle, new(19, 0), 120)
        {
            Arten = [Vereinsart.Musik], Checkliste = "Konzert", Programm = [new(Programmart.Konzert, "Konzert", 0)],
            Schichten = [new("Aufbau", -240, 150, 6), new("Einlass und Garderobe", -60, 75, 4), new("Bewirtung", -45, 225, 4), new("Abbau", 180, 90, 6)],
        },
        new("vorstellung", "Theatervorstellung", "Vorstellung mit Einlass, Bewirtung und Technik; Karten richten Sie danach ein", Alle, new(20, 0), 90)
        {
            Arten = [Vereinsart.Theater], Programm = [new(Programmart.Vorstellung, "Vorstellung", 0)],
            Schichten = [new("Technik und Bühne", -180, 360, 3), new("Einlass und Platzanweisung", -60, 75, 4), new("Bewirtung in der Pause", -30, 180, 4), new("Aufräumen", 150, 60, 4)],
        },
        new("mehrtaegig", "Tagung oder Festtage", "Mehrere Tage mit Konzert, Spiel, Versammlung, Führung und mehr: alle Teile in einem Schritt", Alle, new(10, 0), 120)
        {
            Tage = 3,
            Teile =
            [
                new(Teilart.Vortrag, "Eröffnung", 0, new(17, 0), new(18, 0)), new(Teilart.Konzert, "Konzert", 0, new(19, 30), new(21, 30)),
                new(Teilart.Turnier, "Spiel", 1, new(11, 0)), new(Teilart.Fuehrung, "Führung", 1, new(15, 0), new(16, 30), 25), new(Teilart.Geselliges, "Gemeinsamer Abend", 1, new(19, 0), new(23, 0)),
                new(Teilart.Versammlung, "Versammlung", 2, new(11, 0)),
            ],
            Schichten = [new("Aufbau", -180, 150, 6), new("Anmeldung und Auskunft", -30, 240, 2, Schichttage.JederTag), new("Bewirtung", 60, 300, 4, Schichttage.JederTag), new("Abbau", 360, 120, 6, Schichttage.LetzterTag)],
        },
    ];
}
