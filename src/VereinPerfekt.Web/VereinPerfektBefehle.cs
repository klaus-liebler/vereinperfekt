using CorePerfect.Oberflaeche.Befehle;

namespace VereinPerfekt.Web;

/// <summary>
/// Befehlsregister (coreperfect): jede Ansicht mit fester Nummer für Alt+Nummer. Vergebene Nummern nie ändern.
/// Blöcke: 1–10 häufigste Ansichten, 20er Mitglieder, 30er Finanzen, 40er regelmäßige Termine und Räume, 50er Turniere, 60er Versammlungen,
/// 70er Veranstaltungen und Kasse, 80er Inventar und Fundbüro, 90er Verwaltung.
/// Monitor und Live-Ansicht der Turniere sind öffentlich; alles andere braucht eine Anmeldung, die Rechte prüfen die Dienste.
/// </summary>
public static class VereinPerfektBefehle
{
    public static void Registrieren(BefehlsBauer b) => b
        .Bereich("Übersicht", g => g
            .Ansicht("Heute", "", "start startseite", oeffentlich: true, nummer: 1)
            .Ansicht("Kalender-Abo", "kalender", "termine ical webcal kalender app abonnieren handy outlook google", nummer: 4)
            .Ansicht("Mitteilungen aufs Handy", "mitteilungen", "push benachrichtigung handy gerät nachricht einschalten abmelden", nummer: 5)
            .Ansicht("Nachrichten", "nachrichten", "nachricht gruppe mannschaft eltern schreiben gelesen lesebestätigung", nummer: 6)
            .Ansicht("Tastenkürzel und Hilfe", "hilfe", "hilfe kürzel tastatur", oeffentlich: true, nummer: 3))
        .Bereich("Mitglieder", g => g
            .Ansicht("Mitglieder", "mitglieder", "mitgliederliste personen suche stichtag abteilung", nummer: 20)
            .Formular("Mitglied aufnehmen", "mitglieder/aufnehmen", "neues mitglied eintritt antrag aufnahme", nummer: 21)
            .Ansicht("Mitgliedsanträge", "mitglieder/antraege", "online antrag beitrittserklärung annehmen ablehnen", nummer: 22)
            .Ansicht("Ehrungen", "jahrestage?teil=ehrungen", "ehrung verliehen urkunde ehrennadel jahrestage", pruefung: Ehrt, nummer: 25)
            .Ansicht("Jubiläen", "jahrestage?teil=jubilaeen", "jubiläum jahrestag 25 40 50 jahre mitglied ehrung ehren ehrungsordnung", pruefung: Ehrt, nummer: 121)
            .Ansicht("Verbände und Bestandsmeldung", "mitglieder/verbaende", "landessportbund musikverband bestandserhebung statistik melden fachverband", nummer: 26)
            .Ansicht("Auswertungen", "mitglieder/statistik", "statistik mitgliederentwicklung altersstruktur eintritte austritte anwesenheit", nummer: 27)
            .Ansicht("Eigene Auswertungen", "mitglieder/auswertungen", "auswertung baukasten generator diagramm grafik kennzahl balken linie kachel bericht ki", nummer: 67)
            .Ansicht("Organigramm", "mitglieder/gruppen", "gliederung hierarchie abteilungen gruppen abteilung gruppe mannschaft ensemble register orchester anlegen umbenennen auflösen leitung trainer", nummer: 29)
            .Formular("Mitglieder importieren", "mitglieder/import", "mitgliederliste csv excel übernehmen umzug webling spg-verein commusic hochladen", nummer: 16)
            .Ansicht("Doppelte Einträge", "mitglieder/doppelte", "dubletten doppelt zusammenführen gleiche person zweimal vereinen mergen", nummer: 68)
            .Ansicht("Datenschutz", "verwaltung/datenschutz", "dsgvo anonymisieren löschen ehemalige auskunft art 15 17", nummer: 17)
            .Ansicht("Meine Daten", "meine-daten", "dsgvo auskunft gespeicherte daten pdf art 15 kinder", nummer: 18)
            .Ansicht("Änderungsprotokoll", "verwaltung/protokoll", "protokoll verlauf historie wer hat geändert zurücknehmen rückgängig versehen tippfehler", nummer: 19)
            .Ansicht("Rundschreiben", "rundschreiben", "mail serienmail newsletter mitglieder eltern alle gruppen archiv anschreiben", nummer: 105)
            .Ansicht("Textvorlagen", "verwaltung/textvorlagen", "vorlage rundschreiben mail text baustein serienmail", nummer: 65)
            .Ansicht("Vereine und Firmen", "verwaltung/organisationen", "fremde vereine gastvereine gegner verband firma organisation umbenennen", nummer: 66)
            .Ansicht("Geburtstage", "jahrestage?teil=geburtstage", "geburtstag gratulieren gruß freigeben", nummer: 28)
            .Formular("Mitglied werden", "antrag", "mitgliedsantrag beitritt online formular", oeffentlich: true, nummer: 23)
            .Ansicht("Teilhabe", "teilhabe", "inklusion teilhabeprofil unterstützung was hilft notfall hinweise freigabe", nummer: 24))
        .Bereich("Finanzen", g => g
            .Ansicht("Finanzen", "finanzen", "beiträge kasse forderungen beitragsläufe geld", nummer: 30)
            .Ansicht("Beitragsordnung", "finanzen/beitragsordnung", "beitrag satz altersstufe ermäßigung aufnahmegebühr familienbeitrag", nummer: 31)
            .Formular("Beitragslauf vorbereiten", "finanzen/beitragslauf", "beitrag einziehen trockenlauf abrechnung freigabe", nummer: 32)
            .Formular("Vereinskonto", "finanzen/konto", "iban bank gläubiger-id lastschrift vorankündigung", nummer: 33)
            .Ansicht("Offene Forderungen", "finanzen/offen", "offene posten überweisung barzahlung erstattung bezahlt", nummer: 34)
            .Formular("Lastschrifteinzug", "finanzen/einzug", "sepa lastschrift einziehen bank datei rücklastschrift", nummer: 35)
            .Ansicht("Meine Beiträge", "beitraege", "rechnung bezahlen girocode überweisen paypal", nummer: 36)
            .Ansicht("Kontoauszug", "finanzen/auszug", "camt bank umsätze zahlungseingang zuordnen abgleich kontostand", nummer: 37)
            .Ansicht("Buchungen", "finanzen/buchungen", "buchhaltung beleg rechnung storno ausgabe einnahme", nummer: 38)
            .Ansicht("Einnahmen und Ausgaben", "finanzen/jahr", "eür überschuss jahr sphäre zweckbetrieb auswertung", nummer: 39)
            .Ansicht("Finanzcockpit", "finanzen/cockpit", "budget plan ist rest voraussicht abteilung haushalt", nummer: 102)
            .Ansicht("Jahresplan", "finanzen/plan", "haushaltsplan budget etat posten nachtrag beschluss entwurf", nummer: 103)
            .Ansicht("Vormerkungen", "finanzen/bewegungen?art=vorgemerkt", "bestellt zugesagt zuschuss erwartet verpflichtung", nummer: 104)
            .Formular("Barkassen", "finanzen/kasse", "kassenbuch kassensturz bargeld zählen abendkasse", nummer: 45)
            .Ansicht("Buchungskategorien", "finanzen/kategorien", "kontenplan sphäre kategorie", nummer: 46)
            .Ansicht("Spenden", "finanzen/spenden", "spende zuwendungsbestätigung spendenquittung dankesbrief", nummer: 47)
            .Ansicht("Sachspenden", "finanzen/spenden/sach", "gegenstand gespendet wertermittlung sachzuwendung gutachten", nummer: 114)
            .Formular("Gemeinnützigkeit, Dankesbrief, Unterschrift", "finanzen/spenden/angaben", "freistellungsbescheid finanzamt steuernummer anschrift vorlage", nummer: 48)
            .Ansicht("Pflichtstunden", "finanzen/pflichtstunden", "arbeitsstunden helferstunden stundenkonto soll befreiung ersatzbetrag", nummer: 54)
            .Ansicht("Beitrag je Termin", "finanzen/terminbeitraege", "dirigentenabgabe hallengeld probe training anwesenheit nutzungsabhängig umlage", nummer: 109)
            .Ansicht("Kassenprüfung", "finanzen/pruefung", "jahresabschluss prüfen stichprobe entlastung prüfbericht kassenprüfer", nummer: 49))
        .Bereich("Konto", g => g
            .Ansicht("Anmeldung und Sicherheit", "konto/sicherheit", "passwort passkey zweiter faktor authenticator", nummer: 90)
            .Ansicht("Zugänge verwalten", "verwaltung/zugaenge", "zugangslink sperren konten", nummer: 91))
        .Bereich("Verwaltung", g => g
            .Ansicht("Vereinsprofil", "verwaltung/vereinsprofil", "grundart begriffe bezeichnung training probe stimmrecht altersgrenzen satzung", nummer: 92)
            .Ansicht("Postausgang", "postausgang", "mail versand nachrichten zustellung", nummer: 93)
            .Ansicht("Einbettung in die Website", "verwaltung/einbettung", "website typo3 wordpress iframe formular einbinden homepage", nummer: 94)
            .Ansicht("Aushang Mitglied werden", "verwaltung/einbettung/aushang", "qr code plakat drucken a4 schwarzes brett mitgliedsantrag", nummer: 95))
        .Bereich("Sponsoren und Förderung", g => g
            .Ansicht("Sponsoren", "sponsoren", "sponsor firma förderer ansprechpartner werbung vertrag bande", nummer: 10)
            .Ansicht("Sponsoringpakete", "sponsoren/pakete", "paket bande trikot leistung preis kontingent", nummer: 11)
            .Ansicht("Sponsoren auf der Website", "unsere-sponsoren", "sponsor logo website einbetten danke", oeffentlich: true, nummer: 117)
            .Ansicht("Spendenaktionen", "spendenaktionen", "kampagne fundraising spendenziel sammeln crowdfunding", nummer: 12)
            .Ansicht("Fördermittel", "foerderung", "zuschuss förderantrag stiftung bewilligung verwendungsnachweis", nummer: 13)
            .Ansicht("Einnahmen nach Quelle", "foerderung/auswertung", "sponsoring spenden beiträge verlängerungsquote", nummer: 14)
            .Ansicht("Zahlen für Förderanträge", "foerderung/zahlen", "mitgliederzahlen altersgruppen trainerstunden antrag", nummer: 15))
        .Bereich("Termine und Ressourcen", g => g
            .Ansicht("Regelmäßige Termine", "regeltermin", "training trainings probe proben sitzung sitzungen treffen termine regeltermin ausfall absagen verlegen wöchentlich", nummer: 40)
            .Formular("Termin anlegen", "regeltermin/neu", "regeltermin zusatztermin training probe neu hallenzeit", nummer: 41)
            .Ansicht("Repertoire", "repertoire", "werke noten musikstück theaterstück stück stimmen rollen notenarchiv notenwart komponist textbuch choreografie spielbar", nummer: 110)
            .Formular("Notenliste übernehmen", "repertoire/import", "repertoire import excel csv noten archiv liste hochladen", nummer: 111)
            .Ansicht("Belegungsplan", "regeltermin/belegung", "halle platz raum belegt frei doppelt belegung", nummer: 42)
            .Ansicht("Räume und Plätze", "raeume", "halle hallenteil platz proberaum bühne sperren gesperrt barrierefrei", nummer: 43)
            .Formular("Raum reservieren", "raeume/reservieren", "freien raum finden buchen belegen reservierung anfrage freigeben sitzung feier", nummer: 75)
            .Ansicht("Ausstattung der Räume", "raeume/ausstattung", "merkmal beamer boden fläche kapazität personen", nummer: 76)
            .Ansicht("Etiketten für Räume", "raeume/etiketten", "qr code tür aufkleber mangel melden", nummer: 77)
            .Ansicht("Ferien", "regeltermin/ferien", "ferien importieren trainingsfrei schulferien kalenderdatei ical ics hochladen bundesland", nummer: 44))
        .Bereich("Versammlungen", g => g
            .Ansicht("Versammlungen", "veranstaltungen?t.enthaelt=Versammlung", "mitgliederversammlung jahreshauptversammlung vorstandssitzung tagesordnung einladung antrag abstimmung", nummer: 60)
            .Formular("Versammlung vorbereiten", "veranstaltungen/neu?vorlage=versammlung", "einberufen einladen hauptversammlung sitzung anlegen", nummer: 61)
            .Ansicht("Regeln aus der Satzung", "verwaltung/satzungsregeln", "ladungsfrist quorum beschlussfähigkeit stimmrecht vollmacht mehrheit", nummer: 64)
            .Ansicht("Meldefristen", "verwaltung/meldefristen", "gema musikfolge anmelden einreichen aufführungsrecht verlag frist arbeitstage", nummer: 112))
        .Bereich("Veranstaltungen", g => g
            .Ansicht("Veranstaltungen", "veranstaltungen", "fest konzert sommerfest programm checkliste helfer arbeitseinsatz", nummer: 70)
            .Formular("Veranstaltung anlegen", "veranstaltungen/neu", "neues fest planen konzert vorstellung", nummer: 71)
            .Ansicht("Aufgaben", "aufgaben", "todo zu tun erledigen aufgabenkorb zuständig", nummer: 72)
            .Ansicht("Checklisten-Vorlagen", "veranstaltungen/vorlagen", "vorlage checkliste pfingstturnier konzert jahreshauptversammlung wiederverwenden", nummer: 73)
            .Ansicht("Saalpläne", "veranstaltungen/saalplaene", "saalplan plätze reihen sitzplatz rollstuhlplatz bühne karten tickets", nummer: 74)
            .Ansicht("Turniere", "turniere", "turnier ergebnis eintragen spielplan tabelle gruppenphase auslosung endrunde", nummer: 50)
            .Ansicht("Turnier-Monitor", "monitor", "beamer bildschirm live anzeige werbung", oeffentlich: true, nummer: 51)
            .Ansicht("Name bei Turnieren öffentlich?", "turniere/namen", "einwilligung widerruf startnummer einzelturnier kind veröffentlichen live", nummer: 118)
            .Ansicht("Wertungszahlen", "ergebnisse/wertungszahlen", "dwz elo ttr leistungsklasse schach tischtennis tennis verband rating", nummer: 119)
            .Formular("Turnier anlegen", "turniere/neu", "neues turnier ausschreibung gruppen felder", nummer: 52)
            .Ansicht("Auswärtsturniere", "auswaerts", "einladung anderer verein zusage absage eltern mitfahrgelegenheit fahrgemeinschaft kader export", nummer: 53)
            .Ansicht("Liga und Ergebnisse", "ergebnisse", "liga tabelle spielplan ergebnis verband pokal fremdes turnier challonge rangliste platzierung", nummer: 55))
        .Bereich("Vereinsleben", g => g
            .Ansicht("Beschlüsse", "beschluesse", "beschlusssammlung umlaufbeschluss umlauf vorstand wortlaut aufgehoben ersetzt", nummer: 62)
            .Ansicht("Satzung und Ordnungen", "ordnungen", "satzung beitragsordnung jugendordnung hallenordnung was gilt paragraph schutzkonzept", nummer: 63)
            .Ansicht("Ablage", "ablage", "dateien dokumente ordner unterlagen formulare noten papierkorb hochladen herunterladen", nummer: 107)
            .Ansicht("Umfragen", "umfragen", "umfrage terminfindung termin finden abstimmen meinung doodle befragung", nummer: 108)
            .Ansicht("Formulare", "formulare", "formular ausfüllen abfrage angaben trikotgröße anmeldung einsammeln einbetten website", nummer: 120))
        .Bereich("Vereinsshop", g => g
            .Ansicht("Vereinsshop", "shop", "fanartikel schal trikot vereinskleidung kaufen bestellen", oeffentlich: true, nummer: 82)
            .Ansicht("Meine Bestellungen", "shop/bestellungen", "shop bestellt abholen", nummer: 83)
            .Ansicht("Ausgabe und Verkauf", "shop/ausgabe", "shop abholung ausgeben stand kassieren umtausch rückgabe", nummer: 84)
            .Ansicht("Sortiment und Bestand", "shop/verwaltung", "shop artikel größen lager inventur sammelbestellung lieferant preis", nummer: 85)
            .Formular("Artikel anlegen", "shop/verwaltung/neu", "shop neuer artikel", nummer: 86)
            .Ansicht("Gutscheine", "shop/gutscheine", "gutschein code verschenken tombola einlösen restwert sperren verlängern", nummer: 115)
            .Ansicht("Teambestellungen", "shop/team", "shop mannschaft gruppe trikot vorschlagen zuschuss größe bestätigen", nummer: 116))
        .Bereich("Vergütung", g => g
            .Ansicht("Meine Abrechnung", "abrechnung", "trainer übungsleiter stunden monat geld konto fahrtkosten", nummer: 96)
            .Ansicht("Abrechnungen freigeben", "abrechnung/freigabe", "trainer stunden vier augen", nummer: 97)
            .Ansicht("Meine Auslagen", "auslagen", "beleg quittung foto erstattung geld zurück konto", nummer: 100)
            .Ansicht("Auslagen freigeben", "auslagen/freigabe", "beleg erstattung vier augen", nummer: 101)
            .Ansicht("Vergütung", "finanzen/verguetung", "trainer satz vereinbarung lizenz freibetrag übungsleiterpauschale minijob", nummer: 98)
            .Ansicht("Auszahlungen", "finanzen/verguetung/auszahlung", "trainer überweisung sepa lohnbüro", nummer: 99))
        .Bereich("Inventar", g => g
            .Ansicht("Inventar", "inventar", "geräte instrumente noten trikots schlüssel ausleihe verliehen mangel wartung prüfung", nummer: 87)
            .Formular("Gegenstand aufnehmen", "inventar/neu", "inventar gerät instrument neu", nummer: 88)
            .Ansicht("Etiketten drucken", "inventar/etiketten", "inventar qr code aufkleber", nummer: 89))
        .Bereich("Fundbüro", g => g
            .Ansicht("Fundbüro", "fundbuero", "fundsachen lost found verloren gefunden liegen gelassen trinkflasche", nummer: 80)
            .Formular("Verlust melden", "fundbuero/verlust", "verloren vermisst verlustmeldung", oeffentlich: true, nummer: 81))
        .Bereich("Für mich", g => g
            .Ansicht("Abwesenheit", "abwesenheit", "urlaub krank abmelden absagen fehlen vertretung nicht da verhindert", nummer: 106)
            .Ansicht("Familie", "familie", "kinder eltern kind antwortet selbst zusagen absagen überlassen", nummer: 113))
        .Suchfeld("#allessuche", "Strg+K", "/")
        .Aktion("Tastenkürzel anzeigen", "coreperfect:kuerzel", "hilfe tastatur", oeffentlich: true)
        .Ausnehmen("/anmelden", "Anmeldung (Baustein aus coreperfect)")
        .Ausnehmen("/anmelden/zweiter-faktor", "Anmeldung (Baustein aus coreperfect)")
        .Ausnehmen("/zugang", "Zugangslink (Baustein aus coreperfect)")
        .Ausnehmen("/einrichtung", "Ersteinrichtung einer leeren Datenbank, nur mit Code aus dem Serverprotokoll")
        .Ausnehmen("/m", "Monitor öffnen: am Fernseher Turnier und Feld wählen, ohne Anmeldung (UC-901)")
        .Ausnehmen("/teilhabe/alle", "Nur für Inklusionsbeauftragte, erreichbar über „Teilhabe“")
        .Ausnehmen("/nicht-gefunden", "Fehlerseite")
        .Ausnehmen("/fehler", "Fehlerseite");

    /// <summary>Ehrungen und Jubiläen nennt die Suche nur, wer sie auch sehen darf; für alle anderen gibt es dort nur Geburtstage.</summary>
    private static ValueTask<bool> Ehrt(BefehlsKontext kontext) => ValueTask.FromResult(Components.Layout.Hauptmenue.Leitet(kontext.Benutzer));
}
