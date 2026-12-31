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
/// Turnier (UC-801) mit Format Gruppenphase → K.o. (FA-801) als Programmpunkt einer <see cref="Veranstaltungen.Veranstaltung"/>: Name, Ort, Tag und
/// verantwortliche Einheit stehen dort, hier nur, was das Turnier ausmacht. Der Stand (Planung, Gruppenphase, Endrunde, beendet) wird nicht
/// gespeichert, sondern aus Auslosung, Spielen und Ergebnissen abgeleitet (<see cref="Turnierphase"/>).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Turnier : Arbeitsdatensatz, Veranstaltungen.ITagespunkt
{
    public Guid VeranstaltungId { get; set; }

    /// <summary>Tag der Veranstaltung: 0 = erster Tag (<see cref="Veranstaltungen.ITagespunkt"/>).</summary>
    public int Tagversatz { get; set; }

    /// <summary>Leer = Ort der Veranstaltung.</summary>
    public string? Ort { get; set; }

    /// <summary>Zusatz, wenn eine Veranstaltung mehrere Turniere hat (z. B. „E-Jugend“); sonst leer.</summary>
    public string? Bezeichnung { get; set; }

    /// <summary>Anpfiff des ersten Spiels.</summary>
    public TimeOnly Beginn { get; set; }

    public Regelwerk Regelwerk { get; set; }

    /// <summary>
    /// Gemeldet werden einzelne Personen statt Mannschaften (Schach, Tischtennis). Öffentlich steht dann nur die Startnummer, solange keine
    /// <see cref="Namensfreigabe"/> vorliegt (FA-912).
    /// </summary>
    public bool Einzelturnier { get; set; }

    public int Felder { get; set; } = 2;

    public int SpieldauerMinuten { get; set; } = 12;

    public int WechselzeitMinuten { get; set; } = 3;

    public int Gruppen { get; set; } = 2;

    /// <summary>Wie viele je Gruppe in die Endrunde kommen (heute 2: Über-Kreuz-Zuordnung, FA-803).</summary>
    public int WeiterJeGruppe { get; set; } = 2;

    public bool SpielUmPlatzDrei { get; set; } = true;

    /// <summary>Ob Tabellen öffentlich zu sehen sind (FA-912); bei Kindern Vorgabe nein (<see cref="Liveregeln.RanglisteVorgabe"/>).</summary>
    public bool RanglisteOeffentlich { get; set; } = true;

    /// <summary>Kurzer Code der Monitoradressen <c>/m/{Code}</c> und <c>/m/{Code}/{Feld}</c> (FA-901); leer, sobald sie nach dem Turnier aufgeräumt sind.</summary>
    public string? Monitorcode { get; set; }

    /// <summary>Wie die Monitore ein Tor feiern (UC-2602).</summary>
    public Toranimation Toranimation { get; set; }

    /// <summary>Bild mit dem Lageplan des Geländes für die Hinweisfolien (FA-903).</summary>
    public Guid? LageplanId { get; set; }

    /// <summary>Live-Seite: höchstens alle so viele Sekunden ein neues Datenpaket (FA-908).</summary>
    public int LiveTaktSekunden { get; set; } = Liveregeln.TaktVorgabe;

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

    /// <summary>Startgeld je gemeldeter Mannschaft oder Person eines Gastvereins (FA-819); leer = kein Startgeld. Gilt für neue Meldungen, der Beleg behält seinen Betrag.</summary>
    public int? StartgeldCent { get; set; }
}

public enum Toranimation
{
    [Description("mit Bewegung")]
    Bewegt,

    /// <summary>Nur Text ohne Bewegung; gilt von selbst, wenn das Gerät reduzierte Bewegung verlangt.</summary>
    [Description("ruhig, ohne Bewegung")]
    Ruhig,

    [Description("gar nicht")]
    Aus,
}

/// <summary>Regeln der Live-Seite (FA-908, FA-912).</summary>
public static class Liveregeln
{
    /// <summary>Vorgabe für Turniere in Sekunden (Klaus, 20.12.2026).</summary>
    public const int TaktVorgabe = 15;

    public const int TaktMindestens = 5;

    public const int TaktHoechstens = 300;

    /// <summary>Bis zu diesem Alter sind Tabellen in der Vorgabe nicht öffentlich (bis E-Jugend; Klaus, 20.12.2026).</summary>
    public const int OhneRanglisteBisAlter = 11;

    /// <summary>Vorgabe beim Anlegen: öffentlich, außer bei Turnieren für Kinder bis 11 Jahre (ältester zugelassener Jahrgang).</summary>
    public static bool RanglisteVorgabe(int? jahrgangAb, int jahr) => jahrgangAb is null || jahr - jahrgangAb > OhneRanglisteBisAlter;
}

/// <summary>
/// Gemeldete Mannschaft (oder Einzelspieler/in) eines Turniers mit Setzplatz für Lostöpfe (UC-803). Der Verein ist entweder eine fremde
/// <see cref="Verein.Organisation"/> oder eine eigene <see cref="Verein.Einheit"/>, höchstens eines (Prüfbedingung); bei Einzelspielern ohne
/// Verein beides leer. Vereinskollegen werden bei der Auslosung möglichst getrennt. Zurückgezogen = beendet: Der Beleg über das Startgeld verweist
/// weiter hierher, und die Startnummer wird nicht noch einmal vergeben.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Turniermannschaft : BeendbarerArbeitsdatensatz
{
    public Guid TurnierId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Fremder Verein; gemeldet über dessen Einladung oder durch die Turnierleitung.</summary>
    public Guid? OrganisationId { get; set; }

    /// <summary>Eigene Einheit (Mannschaft des ausrichtenden Vereins).</summary>
    public Guid? EinheitId { get; set; }

    /// <summary>Im Einzelturnier das gemeldete Mitglied: Es oder seine Eltern entscheiden in der App über den Namen (FA-912); leer bei Gästen.</summary>
    public Guid? PersonId { get; set; }

    /// <summary>1 = stärkste Mannschaft; bestimmt den Lostopf. Im Turnier eindeutig und zugleich die Startnummer im Einzelturnier.</summary>
    public int Setzplatz { get; set; }

    /// <summary>Hinweis für Barrierefreiheit und Begleitung (Modul 6), sichtbar nur für die Turnierleitung.</summary>
    [Schutzstufe(Schutzstufe.Intern)]
    public string? Bemerkung { get; set; }

    /// <summary>Name, nach dem Anonymisieren der Person nur noch die Startnummer.</summary>
    public string Anzeigename => Name.Length > 0 ? Name : Namensregeln.Startnummer(Setzplatz);
}

/// <summary>Wer in die Veröffentlichung des Namens einwilligt.</summary>
public enum Einwilligende
{
    [Description("Teilnehmer/in selbst, volljährig")]
    Selbst,

    [Description("Erziehungsberechtigte oder rechtliche Betreuung")]
    Vertretung,
}

/// <summary>
/// Einwilligung, den Namen im Einzelturnier oder bei einem Lauf öffentlich zu zeigen, oder ihr Widerruf (FA-912, Q-25; Klaus, 20.12.2026). Unveränderlich, es gilt der
/// jüngste Eintrag; ohne Eintrag bleibt der Name verborgen. Wer es wann eingetragen hat, steht im <see cref="Vorgang"/>.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Namensfreigabe : Ereignissatz
{
    public Guid? TurniermannschaftId { get; set; }

    public Guid? LaufstartId { get; set; }

    /// <summary>Wer eingewilligt hat; leer = widerrufen.</summary>
    public Einwilligende? Einwilligung { get; set; }

    /// <summary>Fassung des Textes, dem zugestimmt wurde; leer beim Widerruf.</summary>
    public string? Fassung { get; set; }
}

/// <summary>Regeln für Namen im Einzelturnier (FA-912).</summary>
public static class Namensregeln
{
    /// <summary>Fassung des Einwilligungstextes; ändert sich der Text, steigt die Fassung (⚑ Text prüfen).</summary>
    public const string Fassung = "2026-12";

    public const string Text = "Name öffentlich in Live-Ansicht, Monitor und Ergebnissen zeigen";

    public static string Startnummer(int setzplatz) => $"Startnr. {setzplatz}";

    /// <summary>Sind nach der Ausschreibung alle minderjährig, können nur die Erziehungsberechtigten einwilligen.</summary>
    public static bool NurVertretung(int? jahrgangAb, int jahr) => jahrgangAb is { } j && jahr - j < 18;
}

/// <summary>Wozu gelost wurde.</summary>
public enum Loszweck
{
    /// <summary>Einteilung in Gruppen (FA-806); je Turnier höchstens einmal.</summary>
    Gruppeneinteilung,

    /// <summary>Losentscheid bei Gleichstand nach allen Tabellenkriterien in einer Gruppe (FA-802).</summary>
    Gleichstand,
}

/// <summary>
/// Protokoll einer Losziehung (FA-806, FA-802): Startwert und Verfahren machen das Los wiederholbar. Das Ergebnis steht bei der Gruppeneinteilung
/// in <see cref="Gruppeneinteilung"/>, beim Gleichstand in <see cref="Losentscheidplatz"/>. Unveränderlich; passt ein Gleichstand nach einer
/// Korrektur nicht mehr, wird neu gelost.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Losprotokoll : Ereignissatz
{
    public Guid TurnierId { get; set; }

    public Loszweck Zweck { get; set; }

    /// <summary>Gruppe beim Gleichstand; bei der Gruppeneinteilung leer.</summary>
    public string? Gruppe { get; set; }

    public int Startwert { get; set; }

    public string Verfahren { get; set; } = string.Empty;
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

/// <summary>Gezogener Rang einer Mannschaft in einem Losentscheid bei Gleichstand (1 = vorne).</summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Losentscheidplatz
{
    public Guid Id { get; set; } = Ids.Neu();

    public Guid LosprotokollId { get; set; }

    public Guid TurniermannschaftId { get; set; }

    public int Rang { get; set; }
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
[Zeitlichkeit(Zeitlichkeitsart.Arbeitsdaten)]
public class Spiel : Arbeitsdatensatz
{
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

public enum Meldungsart
{
    /// <summary>Laufender Stand vom Feld; nur sichtbar, zählt nicht für die Tabelle.</summary>
    Zwischenstand,

    /// <summary>Zählt; es gilt der jüngste. Eine Korrektur ist ein neuer Endstand mit Grund (UC-807).</summary>
    Endstand,

    /// <summary>
    /// Endstand vom Feld, der dem geltenden widerspricht (Doppelerfassung, FA-804). Zählt nicht und wartet auf die Turnierleitung; erledigt,
    /// sobald ein jüngerer Endstand vorliegt.
    /// </summary>
    Abweichung,
}

/// <summary>
/// Gemeldetes Ergebnis eines Spiels (UC-805). Unveränderlich. Wer, wann, über welches Feld und mit welchem Grund: im <see cref="Vorgang"/>.
/// Meldungen vom Feld bringen ihre Id mit: Kommt dieselbe nach einem Funkloch noch einmal, ist sie schon da und zählt nicht doppelt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Ereignis)]
public class Ergebnismeldung : Ereignissatz
{
    public Guid SpielId { get; set; }

    public int ToreHeim { get; set; }

    public int ToreGast { get; set; }

    public Meldungsart Art { get; set; } = Meldungsart.Endstand;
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
