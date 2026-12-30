using System.ComponentModel;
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

    /// <summary>So nennt der Verein seine regelmäßigen Termine, Einzahl (FA-235); <c>null</c> = Vorschlag der Vorlage, dann auch Mehrzahl und Artikel.</summary>
    public string? Terminname { get; set; }

    public string? Terminmehrzahl { get; set; }

    public Wortartikel? Terminartikel { get; set; }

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

    /// <summary>Anwesenheit und Rückmeldungen bei regelmäßigen Terminen: Löschung so viele Tage nach dem Termin.</summary>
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

    /// <summary>Beendete oder verfallene SEPA-Mandate: Kontoinhaber und IBAN so viele Tage nach dem Ende bzw. dem letzten Einzug.</summary>
    [Description("Bankdaten beendeter SEPA-Mandate")]
    SepaMandate,

    /// <summary>Wer gespendet hat und die Doppel der Zuwendungsbestätigungen, so viele Tage nach Ende des Jahres; der Betrag bleibt (FA-2107).</summary>
    [Description("Spenderdaten und Doppel der Zuwendungsbestätigungen")]
    Spenderdaten,

    /// <summary>Namen aus Einzelturnieren ohne Einwilligung, so viele Tage nach dem Turnier; es bleibt die Startnummer.</summary>
    [Description("Namen in Einzelturnieren ohne Einwilligung")]
    Einzelturniere,

    /// <summary>Rollen und Besetzung, so viele Tage nach dem Beenden oder dem Austritt (FA-1803).</summary>
    [Description("Frühere Besetzung")]
    Besetzungen,

    /// <summary>Zugesagte Schichten, Gutschriften, Befreiungen und abgelaufene Nachweise, so viele Tage nach Ende des Jahres.</summary>
    [Description("Arbeitseinsätze, Gutschriften, Befreiungen und abgelaufene Nachweise")]
    Arbeitseinsaetze,

    /// <summary>Wer welche Auswertung gerechnet hat, so viele Tage danach; die Prüfung auf Rückschlüsse braucht die letzten 90 Tage.</summary>
    [Description("Protokoll der Auswertungen")]
    Auswertungen,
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

    /// <summary>Bankdaten beendeter SEPA-Mandate: 14 Monate, länger als die 13 Monate für die Rückgabe einer nicht erlaubten Lastschrift ⚑ prüfen.</summary>
    public int SepaMandate { get; init; } = 425;

    /// <summary>Spenderdaten: zehn Jahre ab Jahresende ⚑ prüfen.</summary>
    public int Spenderdaten { get; init; } = 3653;

    public int Einzelturniere { get; init; } = 365;

    public int Besetzungen { get; init; } = 365;

    /// <summary>Arbeitseinsätze und Pflichtstunden: drei Jahre ab Jahresende, solange lassen sich Ersatzbeträge fordern ⚑ prüfen.</summary>
    public int Arbeitseinsaetze { get; init; } = 1096;

    public int Auswertungen { get; init; } = 365;

    /// <summary>Datenarten, die erst nach Ankündigung gelöscht werden und sich zurückstellen lassen.</summary>
    public static IReadOnlyList<Aufbewahrungsart> MitAnkuendigung { get; } =
        [Aufbewahrungsart.SepaMandate, Aufbewahrungsart.Spenderdaten, Aufbewahrungsart.Einzelturniere, Aufbewahrungsart.Besetzungen, Aufbewahrungsart.Arbeitseinsaetze, Aufbewahrungsart.Auswertungen];

    /// <summary>Kürzeste und längste Frist, die sich einstellen lässt.</summary>
    public static (int Von, int Bis) Spanne(Aufbewahrungsart art) => art switch
    {
        Aufbewahrungsart.SepaMandate => (396, 3653),
        Aufbewahrungsart.Spenderdaten => (3653, 7305),
        Aufbewahrungsart.Arbeitseinsaetze => (366, 3653),
        Aufbewahrungsart.Besetzungen or Aufbewahrungsart.Einzelturniere => (1, 3653),
        Aufbewahrungsart.Auswertungen => (90, Hoechstens),
        _ => (1, Hoechstens),
    };

    /// <summary>Setzt eine der Fristen <see cref="MitAnkuendigung"/>.</summary>
    public Aufbewahrungsfristen Mit(Aufbewahrungsart art, int tage) => art switch
    {
        Aufbewahrungsart.SepaMandate => this with { SepaMandate = tage },
        Aufbewahrungsart.Spenderdaten => this with { Spenderdaten = tage },
        Aufbewahrungsart.Einzelturniere => this with { Einzelturniere = tage },
        Aufbewahrungsart.Besetzungen => this with { Besetzungen = tage },
        Aufbewahrungsart.Arbeitseinsaetze => this with { Arbeitseinsaetze = tage },
        Aufbewahrungsart.Auswertungen => this with { Auswertungen = tage },
        _ => throw new ArgumentOutOfRangeException(nameof(art)),
    };

    public static Aufbewahrungsfristen Vorgabe { get; } = new(90, 90, 14, 365, 365, 365, 90, 90, 365, 90, 365);

    public static Aufbewahrungsfristen Aus(IEnumerable<Aufbewahrungsfrist> festgelegt)
    {
        ArgumentNullException.ThrowIfNull(festgelegt);
        var tage = festgelegt.ToDictionary(f => f.Art, f => f.Tage);
        var fristen = new Aufbewahrungsfristen(tage.GetValueOrDefault(Aufbewahrungsart.Kaderdaten, Vorgabe.Kaderdaten), tage.GetValueOrDefault(Aufbewahrungsart.Fundsachen, Vorgabe.Fundsachen),
            tage.GetValueOrDefault(Aufbewahrungsart.Wertsachen, Vorgabe.Wertsachen), tage.GetValueOrDefault(Aufbewahrungsart.Nachrichten, Vorgabe.Nachrichten),
            tage.GetValueOrDefault(Aufbewahrungsart.Teilhabezugriffe, Vorgabe.Teilhabezugriffe),
            tage.GetValueOrDefault(Aufbewahrungsart.Anwesenheit, Vorgabe.Anwesenheit), tage.GetValueOrDefault(Aufbewahrungsart.Gaeste, Vorgabe.Gaeste),
            tage.GetValueOrDefault(Aufbewahrungsart.Bestellungen, Vorgabe.Bestellungen),
            tage.GetValueOrDefault(Aufbewahrungsart.Ausleihen, Vorgabe.Ausleihen), tage.GetValueOrDefault(Aufbewahrungsart.Antraege, Vorgabe.Antraege),
            tage.GetValueOrDefault(Aufbewahrungsart.Ehemalige, Vorgabe.Ehemalige),
            tage.GetValueOrDefault(Aufbewahrungsart.Rundschreiben, Vorgabe.Rundschreiben), tage.GetValueOrDefault(Aufbewahrungsart.Stimmzettel, Vorgabe.Stimmzettel));
        return MitAnkuendigung.Where(tage.ContainsKey).Aggregate(fristen, (f, art) => f.Mit(art, tage[art]));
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
        Aufbewahrungsart.SepaMandate => SepaMandate,
        Aufbewahrungsart.Spenderdaten => Spenderdaten,
        Aufbewahrungsart.Einzelturniere => Einzelturniere,
        Aufbewahrungsart.Besetzungen => Besetzungen,
        Aufbewahrungsart.Arbeitseinsaetze => Arbeitseinsaetze,
        Aufbewahrungsart.Auswertungen => Auswertungen,
        _ => throw new ArgumentOutOfRangeException(nameof(art)),
    };
}

/// <summary>Begriffe und Vorschläge je Grundart (Tabelle „Vereinsprofile“ der Spezifikation). Die Satzung geht vor.</summary>
public sealed record Profilvorlage(
    Vereinsart Art,
    string Abteilung,
    string Abteilungen,
    string Gruppe,
    Terminbegriff Termin,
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
        Vereinsart.Sport => new(art, "Abteilung", "Abteilungen", "Mannschaft/Trainingsgruppe", new("Training", "Trainings", Wortartikel.Das), "Übungsleitung", "Positionen", "Übungen", true, 16, 16, 16),
        Vereinsart.Musik => new(art, "Register", "Register", "Ensemble", new("Probe", "Proben", Wortartikel.Die), "Dirigat/Registerführung", "Stimmen", "Stücke", false, 16, 16, 16),
        Vereinsart.Theater => new(art, "Produktion", "Produktionen", "Ensemble/Gewerk", new("Probe", "Proben", Wortartikel.Die), "Regie/Gewerkeleitung", "Rollen", "Szenen", false, 16, 16, 16),
        Vereinsart.Partei => new(art, "Ortsverband", "Ortsverbände", "Arbeitskreis", new("Sitzung", "Sitzungen", Wortartikel.Die), "Vorsitz", "Zuständigkeiten", "Themen", false, 16, 16, 16),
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
            EigenerTermin = e is { Terminname: { } einzahl, Terminmehrzahl: { } mehrzahl, Terminartikel: { } artikel } ? new(einzahl, mehrzahl, artikel) : null,
        };
    }

    /// <summary>Vom Verein gewählte Bezeichnung der regelmäßigen Termine; <c>null</c> = Vorschlag der Vorlage.</summary>
    public Terminbegriff? EigenerTermin { get; init; }

    /// <summary>So heißen die regelmäßigen Termine (FA-235).</summary>
    public Terminbegriff Termin => EigenerTermin ?? Vorlage.Termin;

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
