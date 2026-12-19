using System.ComponentModel;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Domain.Turniere;

/// <summary>Regelwerk für Tabellen (FA-802); Zuordnung zu <see cref="Tabellenregeln"/> über <see cref="Regelwerke.Regeln"/>.</summary>
public enum Regelwerk
{
    [Description("Fußball")]
    Fussball,
    Handball,
    [Description("Sätze (Volleyball, Tennis, Tischtennis)")]
    Saetze,
    Schach,
}

public static class Regelwerke
{
    public static Tabellenregeln Regeln(Regelwerk regelwerk) => regelwerk switch
    {
        Regelwerk.Fussball => Tabellenregeln.Fussball,
        Regelwerk.Handball => Tabellenregeln.Handball,
        Regelwerk.Saetze => Tabellenregeln.Saetze,
        Regelwerk.Schach => Tabellenregeln.Schach,
        _ => throw new ArgumentOutOfRangeException(nameof(regelwerk)),
    };
}

/// <summary>
/// Turnier (UC-801) mit Format Gruppenphase → K.o. (FA-801). Der Stand (Planung, Gruppenphase, Endrunde, beendet) wird nicht gespeichert,
/// sondern aus Auslosung, Spielen und Ergebnissen abgeleitet (<see cref="Turnierphase"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Turnier
{
    public Guid Id { get; set; } = Ids.Neu();

    /// <summary>Ausrichtende Einheit (Abteilung oder Mannschaft); ihre Leitung und Übungsleitung dürfen das Turnier leiten.</summary>
    public Guid EinheitId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Ort { get; set; } = string.Empty;

    public DateOnly Datum { get; set; }

    public TimeOnly Beginn { get; set; }

    public Regelwerk Regelwerk { get; set; }

    public int Felder { get; set; } = 2;

    public int SpieldauerMinuten { get; set; } = 12;

    public int WechselzeitMinuten { get; set; } = 3;

    public int Gruppen { get; set; } = 2;

    /// <summary>Wie viele je Gruppe in die Endrunde kommen (heute 2: Über-Kreuz-Zuordnung, FA-803).</summary>
    public int WeiterJeGruppe { get; set; } = 2;

    public bool SpielUmPlatzDrei { get; set; } = true;

    public DateTimeOffset AngelegtAm { get; set; }

    // Ausschreibung für die Online-Meldung (UC-802, UC-810, FA-809)

    /// <summary>Bis wann Gastvereine Mannschaften melden (zusagen) können; leer = bis zur Auslosung. Der Kader hat eine eigene Frist.</summary>
    public DateTimeOffset? Meldeschluss { get; set; }

    /// <summary>Was zum Kader anzugeben ist (Klaus 19.12.2026): bei Kinderturnieren oft gar nichts.</summary>
    public Kaderangabe Kaderangabe { get; set; } = Kaderangabe.Namen;

    /// <summary>Kader muss so viele Minuten vor dem ersten Spiel der Mannschaft feststehen; leer = bis zum ersten Spiel.</summary>
    public int? KaderVorlaufMinuten { get; set; }

    public bool RueckennummerPflicht { get; set; }

    public bool PositionPflicht { get; set; }

    /// <summary>Ältester zugelassener Jahrgang (z. B. 2016 für eine E-Jugend), leer = ohne Grenze.</summary>
    public int? JahrgangAb { get; set; }

    /// <summary>Jüngster zugelassener Jahrgang, leer = ohne Grenze.</summary>
    public int? JahrgangBis { get; set; }

    /// <summary>Höchstzahl Spieler/innen je Mannschaft, leer = ohne Grenze.</summary>
    public int? KaderHoechstzahl { get; set; }

    /// <summary>Verlangt die Turnierordnung eine Pass- oder Lizenznummer? (Angabe; prüfen kann sie nur der Verband ⚑)</summary>
    public bool PassnummerPflicht { get; set; }
}

/// <summary>Gemeldete Mannschaft (oder Einzelspieler/in) eines Turniers mit Setzplatz für Lostöpfe (UC-803).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Turniermannschaft
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid TurnierId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Verein der Mannschaft; Vereinskollegen werden bei der Auslosung möglichst getrennt.</summary>
    public string Verein { get; set; } = string.Empty;

    /// <summary>1 = stärkste Mannschaft; bestimmt den Lostopf.</summary>
    public int Setzplatz { get; set; }

    /// <summary>Einladung des Gastvereins, über die die Mannschaft gemeldet wurde; leer bei Meldung durch die Turnierleitung.</summary>
    public Guid? GeraetezugangId { get; set; }

    /// <summary>Hinweis für Barrierefreiheit und Begleitung (Modul 6), sichtbar nur für die Turnierleitung.</summary>
    [Schutzstufe(Schutzstufe.Intern)]
    public string? Bemerkung { get; set; }
}

/// <summary>Protokoll des Losvorgangs (FA-806): Startwert und Verfahren machen das Los wiederholbar. Je Turnier höchstens einmal.</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Losprotokoll
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid TurnierId { get; set; }

    public DateTimeOffset Zeitpunkt { get; set; }

    public int Startwert { get; set; }

    public string Verfahren { get; set; } = string.Empty;

    public Guid? HandelndePersonId { get; set; }
}

/// <summary>Ergebnis der Auslosung: Mannschaft in Gruppe (festgehalten, weil spätere Rückzüge die Setzliste ändern können).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Gruppeneinteilung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid LosprotokollId { get; set; }

    public Guid TurniermannschaftId { get; set; }

    public string Gruppe { get; set; } = string.Empty;
}

public enum Spielstufe
{
    Gruppenphase,
    Endrunde,
}

/// <summary>
/// Angesetztes Spiel (UC-804). In der Endrunde stehen die Mannschaften entweder fest (aus der bestätigten Gruppenphase) oder ergeben sich
/// aus einem Vorspiel (Sieger bzw. Verlierer). So wird nichts Abgeleitetes gespeichert: korrigiert jemand ein Halbfinale, ändert sich das
/// Finale von selbst (UC-807).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Stammsatz)]
public class Spiel
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid TurnierId { get; set; }

    public int Nummer { get; set; }

    public Spielstufe Stufe { get; set; }

    /// <summary>Gruppe in der Gruppenphase, sonst leer.</summary>
    public string? Gruppe { get; set; }

    /// <summary>Runde innerhalb der Stufe (Gruppenphase: Spieltag; Endrunde: 1 = erste K.o.-Runde).</summary>
    public int Runde { get; set; }

    /// <summary>Anzeige in der Endrunde, z. B. „Halbfinale 1“, „Finale“, „Spiel um Platz 3“.</summary>
    public string? Bezeichnung { get; set; }

    public int Feld { get; set; }

    public DateTimeOffset Beginn { get; set; }

    public Guid? HeimMannschaftId { get; set; }

    public Guid? GastMannschaftId { get; set; }

    public Guid? HeimVorspielId { get; set; }

    /// <summary>true: Sieger des Vorspiels, false: Verlierer (Spiel um Platz 3).</summary>
    public bool HeimVorspielSieger { get; set; } = true;

    public Guid? GastVorspielId { get; set; }

    public bool GastVorspielSieger { get; set; } = true;
}

/// <summary>
/// Gemeldetes Ergebnis eines Spiels (UC-805). Unveränderlich. Zwischenstände (<see cref="Endstand"/> = false) laufen während des Spiels
/// am Feld mit und zählen nicht für die Tabelle; es gilt der jüngste Endstand. Eine Korrektur ist ein neuer Endstand mit Grund (UC-807).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Ergebnismeldung
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid SpielId { get; set; }

    public int ToreHeim { get; set; }

    public int ToreGast { get; set; }

    public DateTimeOffset Zeitpunkt { get; set; }

    /// <summary>Angemeldete Person; leer bei Erfassung per Feld-Link (FA-804).</summary>
    public Guid? HandelndePersonId { get; set; }

    /// <summary>Woher die Meldung kam, z. B. „Turnierleitung“ oder „Feld 2“.</summary>
    public string Quelle { get; set; } = string.Empty;

    /// <summary>Pflicht bei Korrektur.</summary>
    public string? Grund { get; set; }

    /// <summary>false: laufender Zwischenstand (Live-Erfassung am Feld).</summary>
    public bool Endstand { get; set; } = true;
}

/// <summary>Abgeleiteter Stand eines Turniers.</summary>
public enum Turnierphase
{
    [Description("in Planung")]
    Planung,
    Gruppenphase,
    Endrunde,
    [Description("beendet")]
    Beendet,
}
