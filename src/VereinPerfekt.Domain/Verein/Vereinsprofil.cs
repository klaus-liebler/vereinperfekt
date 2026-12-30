using VereinPerfekt.Domain.Fundbuero;
using VereinPerfekt.Domain.Gemeinsam;
using CorePerfect.Kalender;

namespace VereinPerfekt.Domain.Verein;

/// <summary>Grundart eines Vereins; bestimmt die Vorschläge des Vereinsprofils (Spezifikation 04, „Vereinsprofile“).</summary>
public enum Vereinsart
{
    Sport,
    Musik,
    Theater,
    Partei,
}

/// <summary>
/// Einstellungen des Vereins, versioniert (Änderung ab Datum): Grundart und Regeln, die die Satzung festlegt. Alles, was hier nicht
/// steht, kommt aus der <see cref="Profilvorlage"/> der Grundart (Q-15: Rechtliches als Regel, nicht im Code verstreut).
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId))]
public class Vereinseinstellung : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public Vereinsart Art { get; set; }

    /// <summary>Stimmrecht in der Mitgliederversammlung ab diesem Alter (Satzung ⚑ prüfen); <c>null</c> = Vorschlag der Vorlage.</summary>
    public int? StimmrechtAb { get; set; }

    /// <summary>Ab diesem Alter dürfen Mitglieder ihre Daten in der App selbst pflegen (FA-502); <c>null</c> = Vorschlag der Vorlage.</summary>
    public int? SelbstbedienungAb { get; set; }

    /// <summary>Ab diesem Alter wird eine Begrüßungsmail an die Person selbst geschickt, sonst an die Sorgeberechtigten.</summary>
    public int? EigeneMailAb { get; set; }

    /// <summary>Ab diesem Alter können Eltern ihrem Kind das Zu- und Absagen überlassen (FA-506 ⚑ prüfen); <c>null</c> = Vorschlag der Vorlage.</summary>
    public int? SelbstantwortAb { get; set; }

    /// <summary>Ab diesem Besuch erinnert der Termin daran, einen Gast nach der Mitgliedschaft zu fragen (UC-206); <c>null</c> = Vorschlag der Vorlage.</summary>
    public int? NachfragenAbBesuch { get; set; }

    /// <summary>Gutscheine gelten bis zum Ende dieses Kalenderjahrs nach dem Verkauf (FA-2512 ⚑ Verjährung prüfen); <c>null</c> = Vorschlag der Vorlage.</summary>
    public int? GutscheinJahre { get; set; }

    /// <summary>Fundsachen über diesem Wert gehen nur an das städtische Fundbüro (FA-2004 ⚑ § 965 BGB prüfen); <c>null</c> = Vorschlag der Vorlage.</summary>
    public int? FundwertgrenzeCent { get; set; }

    /// <summary>Erstattung je gefahrenem Kilometer im Privat-Pkw (UC-1005 ⚑ steuerlich prüfen); <c>null</c> = der Verein erstattet keine Fahrten.</summary>
    public int? KilometersatzCent { get; set; }

    /// <summary>So viele Megabyte fasst die Ablage samt früheren Fassungen und Papierkorb; <c>null</c> = Vorgabe.</summary>
    public int? AblageGrenzeMb { get; set; }

    /// <summary>Was mit nicht abgeholten Fundsachen in der Regel geschieht; <c>null</c> = spenden.</summary>
    public Fundverbleib? Fundverbleib { get; set; }

    /// <summary>Bundesland für die gesetzlichen Feiertage; <c>null</c> = nicht angegeben, dann nennt das System keine Feiertage.</summary>
    public Bundesland? Bundesland { get; set; }

    /// <summary>Turniere und Live-Monitor anbieten (Sport immer, Musik für Wertungsspiele).</summary>
    public bool? Turniere { get; set; }
}

/// <summary>Daten mit eigener Aufbewahrungsfrist (FA-404, FA-603, FA-809, FA-2004); neue Arten kommen hier dazu, nicht als neue Spalten.</summary>
public enum Aufbewahrungsart
{
    /// <summary>Kader von Gastvereinen: Löschung so viele Tage nach dem Turnier.</summary>
    Kaderdaten,

    /// <summary>Danach darf der Verein Fundsachen spenden oder entsorgen.</summary>
    Fundsachen,

    /// <summary>Danach gehen Wertsachen und Hilfsmittel an das städtische Fundbüro.</summary>
    Wertsachen,

    /// <summary>Gruppennachrichten samt Empfängern, Lesebestätigungen und verschickten Kopien: Löschung so viele Tage nach dem Versand.</summary>
    Nachrichten,
    Teilhabezugriffe,

    /// <summary>Anwesenheit und Rückmeldungen bei Training und Proben: Löschung so viele Tage nach dem Termin.</summary>
    Anwesenheit,

    /// <summary>Gäste und Probetraining: Löschung so viele Tage nach dem Besuch, der Name mit dem letzten Besuch.</summary>
    Gaeste,

    /// <summary>Anmeldungen zu Läufen und Kartenkäufe: Name und Kontakt so viele Tage nach der Veranstaltung; Namen mit Einwilligung bleiben in der Ergebnisliste.</summary>
    Bestellungen,

    /// <summary>Ausleihen, Raumreservierungen und Fotos von Mängeln: Löschung so viele Tage nach Rückgabe, Ende oder Erledigung.</summary>
    Ausleihen,

    /// <summary>Entschiedene Mitgliedsanträge: abgelehnte so viele Tage nach der Entscheidung löschen, bei angenommenen Anschrift, Kontakt und Angaben zur Unterstützung schwärzen (die stehen nun an der Person); Name, Abteilungen und Einwilligungen bleiben als Nachweis.</summary>
    Antraege,

    /// <summary>Ehemalige Mitglieder: so viele Tage nach dem Austritt anonymisiert die Automatik (bzw. schränkt ein), nach Ankündigung (FA-224).</summary>
    Ehemalige,

    /// <summary>Rundschreiben samt Bildern und verschickten Kopien: Löschung so viele Tage nach dem Versand.</summary>
    Rundschreiben,

    /// <summary>Stimmzettel geheimer Abstimmungen am Handy samt Nummern und Vermerken: Löschung so viele Tage nach dem Ende, bis dahin lässt sich nachzählen (FA-1202).</summary>
    Stimmzettel,
}

/// <summary>
/// Vom Verein festgelegte Aufbewahrungsfrist einer Datenart in Tagen, versioniert (Änderung ab Datum). Fehlt eine Zeile, gilt die Vorgabe
/// (<see cref="Aufbewahrungsfristen.Vorgabe"/>), damit eine geklärte Vorgabe überall ankommt.
/// </summary>
[Zeitlichkeit(Zeitlichkeitsart.Bitemporal, nameof(EinheitId), nameof(Art))]
public class Aufbewahrungsfrist : BitemporaleVersion
{
    /// <summary>Die Einheit der Art „Verein“.</summary>
    public Guid EinheitId { get; set; }

    public Aufbewahrungsart Art { get; set; }

    public int Tage { get; set; }
}

/// <summary>
/// Aufbewahrungsfristen in Tagen (FA-404, FA-603, FA-809, FA-2004), je Verein im Vereinsprofil änderbar. Die Vorgabe hat Klaus am 20.12.2026 bestätigt;
/// rechtlich ist sie ungeprüft (⚑ prüfen: DSGVO und Turnierordnungen, § 965 ff. BGB).
/// </summary>
/// <param name="Kaderdaten">Kader von Gastvereinen: Löschung so viele Tage nach dem Turnier.</param>
/// <param name="Fundsachen">Danach darf der Verein Fundsachen spenden oder entsorgen.</param>
/// <param name="Wertsachen">Danach gehen Wertsachen und Hilfsmittel an das städtische Fundbüro.</param>
/// <param name="Nachrichten">Gruppennachrichten und Lesebestätigungen: Löschung so viele Tage nach dem Versand.</param>
/// <param name="Teilhabezugriffe">Protokoll, wer ein Teilhabeprofil geöffnet hat: Löschung so viele Tage nach dem Zugriff.</param>
/// <param name="Anwesenheit">Anwesenheit und Rückmeldungen: Löschung so viele Tage nach dem Termin; Abrechnungen behalten eigene Belege.</param>
/// <param name="Gaeste">Gäste und Probetraining: Löschung so viele Tage nach dem Besuch (Klaus, 20.12.2026).</param>
/// <param name="Bestellungen">Anmeldungen zu Läufen und Kartenkäufe: Löschung so viele Tage nach der Veranstaltung, Vorgabe wie bei Gästen.</param>
/// <param name="Ausleihen">Ausleihen, Raumreservierungen und Fotos von Mängeln: Löschung so viele Tage nach Rückgabe, Ende oder Erledigung.</param>
/// <param name="Rundschreiben">Rundschreiben samt Bildern: Löschung so viele Tage nach dem Versand; zwei Jahre, damit das jährliche als Vorlage taugt (Vorschlag vom 23.12.2026).</param>
/// <param name="Stimmzettel">Stimmzettel geheimer Abstimmungen: Nachzählen geht so viele Tage nach dem Ende (Klaus, 23.12.2026) ⚑ prüfen: Anfechtungsfrist nach Satzung.</param>
public sealed record Aufbewahrungsfristen(int Kaderdaten, int Fundsachen, int Wertsachen, int Nachrichten, int Teilhabezugriffe, int Anwesenheit, int Gaeste, int Bestellungen, int Ausleihen, int Antraege = 90, int Ehemalige = 365, int Rundschreiben = 730, int Stimmzettel = 365)
{
    public const int Hoechstens = 730;

    public static Aufbewahrungsfristen Vorgabe { get; } = new(90, 90, 14, 365, 365, 365, 90, 90, 365, 90, 365);

    public static Aufbewahrungsfristen Aus(IEnumerable<Aufbewahrungsfrist> festgelegt)
    {
        ArgumentNullException.ThrowIfNull(festgelegt);
        var tage = festgelegt.ToDictionary(f => f.Art, f => f.Tage);
        return new(tage.GetValueOrDefault(Aufbewahrungsart.Kaderdaten, Vorgabe.Kaderdaten), tage.GetValueOrDefault(Aufbewahrungsart.Fundsachen, Vorgabe.Fundsachen),
            tage.GetValueOrDefault(Aufbewahrungsart.Wertsachen, Vorgabe.Wertsachen), tage.GetValueOrDefault(Aufbewahrungsart.Nachrichten, Vorgabe.Nachrichten),
            tage.GetValueOrDefault(Aufbewahrungsart.Teilhabezugriffe, Vorgabe.Teilhabezugriffe),
            tage.GetValueOrDefault(Aufbewahrungsart.Anwesenheit, Vorgabe.Anwesenheit), tage.GetValueOrDefault(Aufbewahrungsart.Gaeste, Vorgabe.Gaeste),
            tage.GetValueOrDefault(Aufbewahrungsart.Bestellungen, Vorgabe.Bestellungen),
            tage.GetValueOrDefault(Aufbewahrungsart.Ausleihen, Vorgabe.Ausleihen), tage.GetValueOrDefault(Aufbewahrungsart.Antraege, Vorgabe.Antraege),
            tage.GetValueOrDefault(Aufbewahrungsart.Ehemalige, Vorgabe.Ehemalige),
            tage.GetValueOrDefault(Aufbewahrungsart.Rundschreiben, Vorgabe.Rundschreiben), tage.GetValueOrDefault(Aufbewahrungsart.Stimmzettel, Vorgabe.Stimmzettel));
    }

    public int Tage(Aufbewahrungsart art) => art switch
    {
        Aufbewahrungsart.Kaderdaten => Kaderdaten,
        Aufbewahrungsart.Fundsachen => Fundsachen,
        Aufbewahrungsart.Wertsachen => Wertsachen,
        Aufbewahrungsart.Nachrichten => Nachrichten,
        Aufbewahrungsart.Teilhabezugriffe => Teilhabezugriffe,
        Aufbewahrungsart.Anwesenheit => Anwesenheit,
        Aufbewahrungsart.Gaeste => Gaeste,
        Aufbewahrungsart.Bestellungen => Bestellungen,
        Aufbewahrungsart.Ausleihen => Ausleihen,
        Aufbewahrungsart.Antraege => Antraege,
        Aufbewahrungsart.Ehemalige => Ehemalige,
        Aufbewahrungsart.Rundschreiben => Rundschreiben,
        Aufbewahrungsart.Stimmzettel => Stimmzettel,
        _ => throw new ArgumentOutOfRangeException(nameof(art)),
    };
}

/// <summary>Begriffe und Vorschläge je Grundart (Tabelle „Vereinsprofile“ der Spezifikation). Die Satzung geht vor.</summary>
public sealed record Profilvorlage(
    Vereinsart Art,
    string Abteilung,
    string Abteilungen,
    string Gruppe,
    string Regeltermin,
    string Leitung,
    string Postenliste,
    string Abschnitte,
    bool Turniere,
    int StimmrechtAb,
    int SelbstbedienungAb,
    int EigeneMailAb,
    int SelbstantwortAb = 12,
    int NachfragenAbBesuch = 3,
    int GutscheinJahre = 3,
    int FundwertgrenzeCent = 1000)
{
    public static Profilvorlage Fuer(Vereinsart art) => art switch
    {
        Vereinsart.Sport => new(art, "Abteilung", "Abteilungen", "Mannschaft/Trainingsgruppe", "Training", "Übungsleitung", "Positionen", "Übungen", true, 16, 16, 16),
        Vereinsart.Musik => new(art, "Register", "Register", "Ensemble", "Probe", "Dirigat/Registerführung", "Stimmen", "Stücke", false, 16, 16, 16),
        Vereinsart.Theater => new(art, "Produktion", "Produktionen", "Ensemble/Gewerk", "Probe", "Regie/Gewerkeleitung", "Rollen", "Szenen", false, 16, 16, 16),
        Vereinsart.Partei => new(art, "Ortsverband", "Ortsverbände", "Arbeitskreis", "Sitzung", "Vorsitz", "Zuständigkeiten", "Themen", false, 16, 16, 16),
        _ => throw new ArgumentOutOfRangeException(nameof(art)),
    };
}

/// <summary>Wirksames Vereinsprofil: Vorlage der Grundart, überschrieben durch die Einstellungen des Vereins.</summary>
public sealed record Vereinsprofil(string Vereinsname, Profilvorlage Vorlage, int StimmrechtAb, int SelbstbedienungAb, int EigeneMailAb, bool Turniere,
    Aufbewahrungsfristen Fristen, int SelbstantwortAb, int NachfragenAbBesuch, Bundesland? Land = null, int GutscheinJahre = 3)
{
    public static Vereinsprofil Aus(string vereinsname, Vereinseinstellung? e, IEnumerable<Aufbewahrungsfrist>? fristen = null)
    {
        var v = Profilvorlage.Fuer(e?.Art ?? Vereinsart.Sport);
        return new(vereinsname, v, e?.StimmrechtAb ?? v.StimmrechtAb, e?.SelbstbedienungAb ?? v.SelbstbedienungAb,
            e?.EigeneMailAb ?? v.EigeneMailAb, e?.Turniere ?? v.Turniere, Aufbewahrungsfristen.Aus(fristen ?? []), e?.SelbstantwortAb ?? v.SelbstantwortAb, e?.NachfragenAbBesuch ?? v.NachfragenAbBesuch, e?.Bundesland, e?.GutscheinJahre ?? v.GutscheinJahre)
        {
            FundwertgrenzeCent = e?.FundwertgrenzeCent ?? v.FundwertgrenzeCent, Fundverbleib = e?.Fundverbleib ?? Domain.Fundbuero.Fundverbleib.Gespendet, KilometersatzCent = e?.KilometersatzCent, AblageGrenzeMb = e?.AblageGrenzeMb ?? AblageVorgabeMb,
        };
    }

    public int FundwertgrenzeCent { get; init; } = 1000;

    public int? KilometersatzCent { get; init; }

    /// <summary>5 GB: genug für viele tausend Dokumente, ohne dass Fotosammlungen die Sicherung sprengen.</summary>
    public const int AblageVorgabeMb = 5120;

    public int AblageGrenzeMb { get; init; } = AblageVorgabeMb;

    public Fundverbleib Fundverbleib { get; init; }

    /// <summary>Überschrift für Abteilungen und Gruppen, z. B. „Abteilungen und Gruppen“ oder „Register und Gruppen“.</summary>
    public string Gliederung => $"{Vorlage.Abteilungen} und Gruppen";

    /// <summary>Gesetzlicher Feiertag an diesem Tag, z. B. „Ostermontag“; <c>null</c> = keiner oder Bundesland nicht angegeben.</summary>
    public string? Feiertag(DateOnly tag) => Land is { } l && Feiertage.Am(tag, l) is { } f ? f.Landesweit ? f.Name : $"{f.Name} (nur {f.NurIn})" : null;
}

/// <summary>Anzeige der Grundart.</summary>
public static class VereinsartText
{
    public static string Text(Vereinsart art) => art switch
    {
        Vereinsart.Sport => "Sportverein",
        Vereinsart.Musik => "Musikverein",
        Vereinsart.Theater => "Theaterverein",
        Vereinsart.Partei => "Partei/Ortsverband",
        _ => art.ToString(),
    };
}
