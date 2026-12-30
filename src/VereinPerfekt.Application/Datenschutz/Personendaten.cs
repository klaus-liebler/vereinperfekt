namespace VereinPerfekt.Application.Datenschutz;

/// <summary>Was mit den Zeilen einer Person geschieht, wenn sie anonymisiert wird (FA-221).</summary>
public enum Umgang
{
    /// <summary>Die Zeilen verschwinden ganz; sie dienen nur der Person selbst oder dem laufenden Betrieb.</summary>
    Loeschen,

    /// <summary>Die Zeilen bleiben und zeigen auf die anonyme Person: Finanzen, Protokolle, Statistik.</summary>
    Behalten,

    /// <summary>Die Zeilen bleiben, die genannten Spalten werden geleert (Namen, Bankverbindung, Adressen).</summary>
    Schwaerzen,
}

/// <summary>Wer eine Angabe in der Datenauskunft sieht (FA-220).</summary>
public enum Auskunftsweg
{
    /// <summary>Die Person selbst, ihre Eltern und die Verwaltung.</summary>
    Alle,

    /// <summary>Nur die Verwaltung, die vor dem Versand prüft, ob Rechte anderer entgegenstehen (Art. 15 Abs. 4 DSGVO, ⚑ prüfen).</summary>
    NurVerwaltung,
}

/// <summary>
/// Eine Spalte, die auf eine Person zeigt, mit Überschrift für die Auskunft und dem Umgang beim Anonymisieren.
/// </summary>
/// <param name="Tabelle">Name der Fachklasse.</param>
/// <param name="Spalte">Id-Spalte, die auf die Person zeigt.</param>
/// <param name="Ueberschrift">Abschnitt in der Auskunft.</param>
/// <param name="Mit">Zeilen anderer Tabellen, die beim Löschen mitgehen (Tabelle.Spalte, die auf diese Tabelle zeigt).</param>
/// <param name="Geschwaerzt">Bei <see cref="Umgang.Schwaerzen"/>: diese Spalten werden geleert.</param>
public sealed record Personenbereich(string Tabelle, string Spalte, string Ueberschrift, Umgang Umgang, Auskunftsweg Weg = Auskunftsweg.Alle,
    IReadOnlyList<string>? Mit = null, IReadOnlyList<string>? Geschwaerzt = null);

/// <summary>
/// Die eine Liste aller Stellen, an denen Daten einer Person liegen. Ein Architekturtest prüft, dass jede Id-Spalte, die auf eine Person
/// zeigt, hier steht: Eine neue Tabelle fehlt sonst unbemerkt in der Auskunft und beim Anonymisieren.
/// </summary>
public static class Personendaten
{
    /// <summary>Name, Geburtsdatum, Anschrift: werden beim Anonymisieren ersetzt, nicht nach der Liste behandelt.</summary>
    public static readonly IReadOnlySet<string> Kern = new HashSet<string> { "Personenname", "Personenkern", "Haushaltsmitgliedschaft" };

    public static readonly IReadOnlyList<Personenbereich> Bereiche =
    [
        // Person und Familie
        new("Personenname", "PersonId", "Name", Umgang.Behalten),
        new("Personenkern", "PersonId", "Geburtsdatum und Geschlecht", Umgang.Behalten),
        new("Datenschutzschritt", "PersonId", "Einschränkung und Anonymisierung", Umgang.Behalten),
        new("Dublettenentscheidung", "PersonId", "Doppelter Eintrag", Umgang.Behalten),
        new("Dublettenentscheidung", "AnderePersonId", "Doppelter Eintrag (anderer)", Umgang.Behalten),
        new("Kontaktweg", "PersonId", "Telefon und E-Mail", Umgang.Loeschen),
        new("Haushaltsmitgliedschaft", "PersonId", "Haushalt", Umgang.Loeschen),
        new("Bezugsperson", "KindId", "Bezugspersonen", Umgang.Loeschen),
        new("Bezugsperson", "PersonId", "Bezugsperson für", Umgang.Loeschen),
        new("Sorgebeziehung", "KindId", "Sorgeberechtigte", Umgang.Loeschen, Mit: ["Sorgebeziehungsversion.SorgebeziehungId", "Befugnisabweichung.SorgebeziehungId"]),
        new("Sorgebeziehung", "PersonId", "Sorgeberechtigt für", Umgang.Loeschen, Mit: ["Sorgebeziehungsversion.SorgebeziehungId", "Befugnisabweichung.SorgebeziehungId"]),
        new("Sperre", "KindId", "Sperren zum Schutz", Umgang.Loeschen),
        new("Selbstantwort", "KindId", "Sagt selbst zu und ab", Umgang.Loeschen),
        new("Sperre", "GesperrtePersonId", "Gesperrt gegenüber", Umgang.Loeschen, Auskunftsweg.NurVerwaltung),

        // Verein
        new("Mitgliedschaft", "PersonId", "Mitgliedschaften", Umgang.Behalten),
        new("Mitgliedsnummer", "PersonId", "Mitgliedsnummer", Umgang.Behalten),
        new("Funktion", "PersonId", "Funktionen und Ämter", Umgang.Behalten),
        new("Ehrung", "PersonId", "Ehrungen", Umgang.Loeschen),
        new("Geburtstagsfreigabe", "PersonId", "Freigabe des Geburtstags", Umgang.Loeschen),
        new("Qualifikationsnachweis", "PersonId", "Lizenzen und Nachweise", Umgang.Loeschen),
        new("Antragsentscheidung", "PersonId", "Aufnahmeantrag", Umgang.Loeschen),   // samt Antrag, Einwilligungen und Antragspost (AntragDienst.AntraegeLoeschenAsync)
        new("Organisation", "BetreuendePersonId", "Betreut Organisationen", Umgang.Behalten),
        new("Ansprechpartner", "PersonId", "Ansprechpartner für Organisationen", Umgang.Loeschen),
        new("Betreuung", "PersonId", "Betreut Räume und Geräte", Umgang.Loeschen),

        // Zugang und Post
        new("Zugang", "PersonId", "Anmeldung", Umgang.Loeschen, Mit: ["Sicherheitsereignis.ZugangId", "Zugangssperre.ZugangId"]),
        new("Zugangslink", "PersonId", "Links ohne Anmeldung", Umgang.Behalten),
        new("Zugangslink", "FuerPersonId", "Links für andere, mit einer Antwort zu dieser Person", Umgang.Behalten, Auskunftsweg.NurVerwaltung),
        new("Zustellwunsch", "PersonId", "Wie Einladungen kommen", Umgang.Loeschen),
        new("Pushabo", "PersonId", "Mitteilungen aufs Handy", Umgang.Schwaerzen, Geschwaerzt: ["Endpunkt", "P256dh", "Auth", "Geraet"]),
        new("Postausgangseintrag", "EmpfaengerPersonId", "Verschickte Post", Umgang.Schwaerzen, Geschwaerzt: ["Adresse", "Text", "Link"]),
        new("Nachrichtenempfaenger", "PersonId", "Empfangene Gruppennachrichten", Umgang.Loeschen),
        new("Nachrichtenempfaenger", "FuerPersonId", "Gruppennachrichten für Angehörige", Umgang.Loeschen),
        new("Fristerinnerung", "PersonId", "Erinnerungen an Fristen", Umgang.Loeschen),
        new("Lesebestaetigung", "PersonId", "Gelesene Nachrichten", Umgang.Loeschen),

        // Teilhabe
        new("Teilhabeangabe", "PersonId", "Teilhabeprofil", Umgang.Loeschen),
        new("Teilhabefreigabe", "PersonId", "Freigaben des Teilhabeprofils", Umgang.Loeschen),
        new("Teilhabezugriff", "PersonId", "Zugriffe auf das Teilhabeprofil", Umgang.Loeschen),
        new("Notfallplan", "PersonId", "Notfallpläne", Umgang.Loeschen),

        // Training, Proben, Räume
        new("Anwesenheit", "PersonId", "Anwesenheit", Umgang.Loeschen),
        new("Rueckmeldung", "PersonId", "Zu- und Absagen", Umgang.Loeschen),
        new("Einladung", "PersonId", "Als Aushilfe eingeladen", Umgang.Behalten),
        new("Vertretungsanfrage", "PersonId", "Vertretungen", Umgang.Loeschen),
        new("Umfrageantwort", "PersonId", "Antworten in Umfragen", Umgang.Loeschen),
        new("Formularantwort", "PersonId", "Ausgefüllte Formulare", Umgang.Loeschen, Mit: ["Formularwert.FormularantwortId"]),
        new("Abwesenheit", "PersonId", "Abwesenheiten", Umgang.Loeschen, Mit: ["Abwesenheitsreihe.AbwesenheitId", "Rueckmeldung.AbwesenheitId", "Vertretungsanfrage.AbwesenheitId"]),
        new("Abwesenheit", "VertretendePersonId", "Vertretung bei Aufgaben", Umgang.Behalten),
        new("Abwesenheitsreihe", "PersonId", "Vertretungen: Reihenfolge der Anfragen", Umgang.Loeschen, Auskunftsweg.NurVerwaltung),
        new("Besetzung", "PersonId", "Rollen und Besetzung", Umgang.Loeschen),
        new("Raumreservierung", "PersonId", "Raumreservierungen", Umgang.Loeschen),
        new("Ausleihe", "PersonId", "Ausleihen", Umgang.Loeschen),

        // Turniere und Veranstaltungen
        new("Kadereintrag", "PersonId", "Kader", Umgang.Loeschen),
        new("Turniermannschaft", "PersonId", "Meldungen zu Einzelturnieren", Umgang.Schwaerzen, Geschwaerzt: ["Name", "Bemerkung"]),
        new("Einzelplatzierung", "PersonId", "Ergebnisse anderer Turniere", Umgang.Behalten),
        new("Wertungszahl", "PersonId", "Wertungszahlen (DWZ, TTR und andere)", Umgang.Loeschen),
        new("Fahrangebot", "FahrendePersonId", "Mitfahrbörse: Angebote", Umgang.Loeschen, Mit: ["Mitfahrt.FahrangebotId"]),
        new("Fahrteinwilligung", "KindId", "Einwilligungen zu Mitfahrt und Übernachtung", Umgang.Loeschen),
        new("Mitfahrgesuch", "MitfahrendePersonId", "Mitfahrbörse: Gesuche", Umgang.Loeschen, Mit: ["Mitfahrt.MitfahrgesuchId"]),
        new("Aufgabe", "PersonId", "Aufgaben", Umgang.Behalten),
        new("Schichtzusage", "PersonId", "Arbeitseinsätze", Umgang.Behalten),
        new("Veranstaltungsleitung", "PersonId", "Leitung von Veranstaltungen", Umgang.Behalten),

        // Versammlungen: Protokolle bleiben vollständig
        new("Versammlungsfunktion", "PersonId", "Leitung und Protokoll von Versammlungen", Umgang.Behalten),
        new("Protokollunterschrift", "PersonId", "Unterschrift unter einem Protokoll", Umgang.Behalten),
        new("Stimmausschluss", "PersonId", "Nicht mitgestimmt, weil selbst betroffen", Umgang.Behalten),
        new("Versammlungsteilnahme", "PersonId", "Teilnahme an Versammlungen", Umgang.Behalten),
        new("Versammlungsteilnahme", "BevollmaechtigtePersonId", "Vollmachten", Umgang.Behalten),
        new("Einladungsempfaenger", "PersonId", "Einladungen zu Versammlungen", Umgang.Behalten),
        new("Einladungsempfaenger", "FuerPersonId", "Einladungen für Angehörige", Umgang.Behalten),
        new("Abstimmungsoption", "PersonId", "Kandidaturen", Umgang.Behalten),
        new("Stimmvermerk", "PersonId", "Stimmzettel für geheime Abstimmungen und anonyme Umfragen (nur dass, nicht wie)", Umgang.Behalten),
        new("Umlaufstimme", "PersonId", "Stimmen im Umlaufverfahren", Umgang.Behalten),
        new("Vertraulichkeit", "PersonId", "Darf vertrauliche Beschlüsse lesen", Umgang.Behalten),

        // Finanzen: steuerliche Aufbewahrung, Bankdaten werden geschwärzt
        new("Beitragszahler", "PersonId", "Wer den Beitrag zahlt", Umgang.Behalten),
        new("Beitragszahler", "ZahlerPersonId", "Zahlt den Beitrag für", Umgang.Behalten),
        new("Ermaessigung", "PersonId", "Ermäßigungen", Umgang.Behalten),
        new("SepaMandat", "PersonId", "SEPA-Lastschriftmandate", Umgang.Schwaerzen, Geschwaerzt: ["Kontoinhaber", "Iban", "Bic"]),
        new("Auszahlungskonto", "PersonId", "Konto für Auszahlungen", Umgang.Schwaerzen, Geschwaerzt: ["Kontoinhaber", "Iban", "Bic"]),
        new("Forderung", "ZahlerPersonId", "Forderungen", Umgang.Behalten),
        new("Forderungsposition", "PersonId", "Beiträge und Gebühren", Umgang.Behalten),
        new("Bestellung", "PersonId", "Bestellungen", Umgang.Schwaerzen, Geschwaerzt: ["Name", "Mail", "Telefon", "Strasse", "Postleitzahl", "Ort"]),
        new("Artikelposten", "FuerPersonId", "Bestellte Artikel", Umgang.Schwaerzen, Geschwaerzt: ["Aufdruck"]),
        new("Teamangabe", "PersonId", "Zuschuss und Verzicht bei Teambestellungen", Umgang.Loeschen),
        new("Spende", "SpenderPersonId", "Spenden", Umgang.Behalten),
        new("Sachspende", "SpenderPersonId", "Sachspenden", Umgang.Behalten),
        new("Unterschriftsbild", "PersonId", "Unterschrift für Briefe", Umgang.Loeschen),
        new("Freibetragserklaerung", "PersonId", "Erklärungen zum Freibetrag", Umgang.Behalten),
        new("Verguetungsvereinbarung", "PersonId", "Vergütungsvereinbarungen", Umgang.Behalten),
        new("Verguetungsabrechnung", "PersonId", "Abrechnungen", Umgang.Behalten),
        new("Auslage", "PersonId", "Auslagen", Umgang.Behalten),
        new("Kassenuebergabe", "AnPersonId", "Übernommene Barkassen", Umgang.Behalten),
        new("Stundengutschrift", "PersonId", "Gutschriften für Pflichtstunden", Umgang.Behalten),
        new("Befreiung", "PersonId", "Befreiungen von Pflichtstunden und vom Beitrag je Termin", Umgang.Behalten),

        // Protokoll: was die Person selbst getan hat, in der Auskunft nur gezählt
        new("Vorgang", "HandelndePersonId", "Eigene Vorgänge", Umgang.Behalten),
    ];

    /// <summary>Spalten, die nie in eine Auskunft gehören: Schlüssel, Prüfwerte, Einlasscodes. Verschlüsselte Texte erscheinen entschlüsselt.</summary>
    public static readonly IReadOnlySet<string> Verborgen = new HashSet<string>
    {
        "CodeHash", "CodeGeschuetzt", "P256dh", "Auth", "Endpunkt", "Geheimtext", "Geheiminhalt", "Einlasscode", "Onlinezugang", "Bindung", "Reihenfolge", "Erfassungsart",
    };
}
