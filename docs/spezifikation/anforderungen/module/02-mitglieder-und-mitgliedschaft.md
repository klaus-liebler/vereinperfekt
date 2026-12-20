# Modul 2 – Mitglieder und Mitgliedschaft

Modul 2 der [Anforderungen](../README.md). Anwendungsfälle (UC-2nn) und funktionale Anforderungen (FA-2nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-201 | Interessent stellt Online-Mitgliedsantrag mit SEPA-Mandat (bei Minderjährigen mit Zustimmung der Erziehungsberechtigten) | Interessent | Antrag prüfen und aufnehmen | 0 |
| UC-202 | Geschäftsführung nimmt Antrag an; Mitgliedsnummer, Beitragsgruppe, Abteilungen und Konto entstehen | Geschäftsführung | Begrüßungsmail mit Zugangslink senden | 0 |
| UC-203 | Mitglied ändert Anschrift oder Bankverbindung selbst „ab Datum“. Die Geschäftsführung ändert sie in der Akte (umgesetzt 20.12.2026: Umzug allein oder mit dem ganzen Haushalt, Mail und Telefon, Wechsel der Abteilung); durch das Mitglied selbst offen | Mitglied | Neues SEPA-Mandat bestätigen | 0 |
| UC-204 | Austritt zum Satzungstermin (Kündigungsfrist aus Satzung) mit Bestätigung | Mitglied / Geschäftsführung | Inventar-Rückgabe und offene Arbeitsstunden prüfen | 0 |
| UC-205 | Wechsel der Beitragsgruppe zum Stichtag (Kind → Jugend → Erwachsen, Familie, ermäßigt) | System | betroffene Mitglieder informieren | 1 |
| UC-206 | Probetraining/Schnupperprobe für Nichtmitglieder mit Rückfrage nach X Terminen (umgesetzt am Termin, X = 3, siehe Regeln in [Modul 7](07-training-proben-raeume-und-plaetze.md)) | Übungsleitung | Mitgliedsantrag senden | 1 |
| UC-207 | Dubletten zusammenführen (gleiche Person in zwei Abteilungen erfasst) | Geschäftsführung | Datenhistorie prüfen | 1 |
| UC-208 | Webmaster bindet den Mitgliedsantrag in die bestehende Vereinswebsite ein (WordPress, TYPO3, Joomla, Baukasten wie Jimdo oder Wix, selbst gebaute Seite): Code-Schnipsel bzw. Plugin aus der Verwaltung kopieren, Abteilung vorauswählen, Farben anpassen | Webmaster | Testantrag absenden und in der Verwaltung sehen | 0 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-201 | Stammdaten bitemporal (Änderung ab Datum vs. Korrektur mit Grund), jede neue Personenangabe als versioniertes Merkmal (Regel aus VhsPerfekt) | Muss | 0 |
| FA-202 | Mitgliedschaft im Verein und je Abteilung/Ensemble mit Status (aktiv, passiv, Ehrenmitglied, fördernd, ruhend) und Zeitraum | Muss | 0 |
| FA-203 | Mitgliedsnummern nach Vereinsschema, nie wiederverwendet | Muss | 0 |
| FA-204 | Online-Antrag als öffentliches Formular, einbettbar in die Vereinswebsite, mit Datenschutzhinweis, Einwilligungen (Fotos, Veröffentlichung) und Satzungsbestätigung; Einbindung nach FA-211. Stand 19.12.2026: umgesetzt mit freiwilligem Feld „Damit alle gut mitmachen können“ (Begleitperson, Hilfsmittel; nie Ablehnungsgrund, Q-21), Zustimmung der Erziehungsberechtigten unter 18, Dublettenhinweis bei der Annahme; seit 20.12.2026 Eingangsbestätigung per Mail über den Postausgang an die antragstellende Person und bei Minderjährigen auch an die erziehungsberechtigte Person (Klaus, 20.12.2026; bei gleicher Adresse nur eine Mail; ohne frei eingegebene Texte, weil die Adresse ungeprüft ist; höchstens sechs je Adresse in 24 Stunden; weitere werden nicht verschickt und nicht nachgeholt, stehen aber als „unterdrückt“ mit Grund „Mailgrenze“ im Postausgang und als Hinweis am Antrag); noch offen: SEPA-Mandat (Modul 3), Text der Bestätigung mit dem Verein abstimmen ⚑ | Muss | 0 |
| FA-205 | Fehlertolerante Suche (ä = ae, ß = ss, Tippfehler) in Personenauswahl und Alles-Suche (aus FraktionPerfekt); Alles-Suche ✅ (Q-05), Personenauswahl und Mitgliederliste noch ohne Tippfehler | Muss | 0 |
| FA-206 | Familienverbund für Familienbeitrag und gemeinsame Pflichtstunden | Muss | 1 |
| FA-207 | Import aus CSV/Excel und aus gängigen Vereinsprogrammen mit Trockenlauf und Fehlerliste | Muss | 0 |
| FA-208 | Parteiverein: Abgleich mit der zentralen Mitgliederverwaltung der Partei statt Doppelpflege ⚑ Schnittstelle prüfen | Kann | 3 |
| FA-209 | **Eine Person, viele Rollen:** Jede Person existiert genau einmal; Mitgliedschaften, Funktionen (Trainer/in, Kassenwart, Abteilungsleitung …), Familienbeziehungen (Elternteil von, Begleitperson von) und Ämter hängen parallel und je mit eigener Gültigkeit an ihr. Wer mehrere Rollen hat, sieht alles in einer Startseite und wechselt nur für Rechte-sensible Ansichten die aktive Rolle (Muster FraktionPerfekt); Rechte ergeben sich aus der Summe der Rollen im jeweiligen Bereich | Muss | 1 |
| FA-210 | **Familienmodell aus SchulPerfekt (FK-02) übernommen** (Klaus, 19.12.2026): Beziehungsarten mit Standardbefugnissen (Sorgerecht, Vollmacht, Abholung, Notfallkontakt), bitemporal mit Änderung ab Datum und Korrektur, Sorgerechtsänderung, Notfallregel (immer alle Kontakte zeigen, NFA-21 SchulPerfekt); ergänzt um vereinstypische Arten Begleitperson/Assistenz (FA-604) und Familienverbund für Beitrag und Pflichtstunden (FA-206) | Muss | 1 |
| FA-211 | **Mitgliedsantrag einbettbar in übliche Websysteme wie der Webshop von VhsPerfekt** (Klaus, 19.12.2026): Web-Komponente `<verein-mitgliedsantrag>` mit einem Script-Tag, iframe-Variante mit automatischer Höhe für Baukästen (Jimdo, Wix, IONOS u. a.), WordPress-Plugin (Block und Shortcode) und TYPO3-Extension; Vorbelegung per Attribut (Abteilung, Beitragsgruppe, Probetraining), Farben über CSS-Variablen, eigene Seite unter der VereinPerfekt-Adresse plus QR-Code für Aushang. Die Website speichert keine Personendaten; der Antrag geht direkt an VereinPerfekt. Siehe [Einbettung](../../architektur.md#einbettung-in-vereinswebsites) Stand 20.12.2026: Web-Komponente, iframe, Direktlink, TYPO3-Extension WordPress-Plugin (Block und Shortcode) sowie QR-Code mit druckbarem Aushang A4 je Verein oder Abteilung (`/verwaltung/einbettung/aushang`) umgesetzt; Joomla, Vorbelegung Beitragsgruppe folgen | Muss | 0 |
| FA-212 | Antragsformular aus dem Vereinsprofil konfigurierbar: Pflichtfelder, Abteilungen mit Beitragsübersicht (FA-310), Familienantrag (mehrere Personen, ein Mandat), Zustimmung Erziehungsberechtigter bei Minderjährigen, optional „Brauchst du Unterstützung?“ (Q-23), Leichte Sprache als Zusatztext | Muss | 1 |
| FA-213 | **Listenansichten wie in Webling** (Abgleich 19.12.2026): Spalten wählbar und sortierbar, Filter auf Gruppen, Status, Alter, Merkmale; als „gespeicherte Suche“ persönlich oder für eine Rolle ablegen; aus jeder Liste direkt Exportieren (CSV/Excel), Drucken (FA-217) und Versenden (Rundschreiben, FA-407). Was eine Person nicht lesen darf, erscheint auch nicht als Spalte | Muss | 1 |
| FA-214 | **Eigene Merkmale** statt frei definierbarer Datenfelder: Der Verein legt Merkmale mit Typ an (Ja/Nein, Text, Zahl, Datum, Auswahlliste; z. B. Schlüssel Halle, T-Shirt-Größe, Trainerlizenz bis), mit Schutzstufe und Sichtbarkeit je Rolle. Werte bitemporal als eigene Zeilen je Person und Merkmal (Q-12: keine JSON-Spalten); nutzbar in Listen, Filtern, Empfängerauswahl und Import | Muss | 1 |
| FA-215 | **Organigramm** aus Einheiten und Funktionen zum Stichtag (Vorstand, Abteilungen, Mannschaften mit Übungsleitung); auf Wunsch als öffentliche Ansprechpartnerseite mit Funktionsadresse statt Privatkontakt | Soll | 1 |
| FA-216 | **Letzte Änderungen**: Liste der jüngsten Vorgänge (wer, was, wann, Grund) nach Leserecht, gefiltert nach Person, Gruppe oder Art; Sprung in die Datenhistorie der Person | Muss | 1 |
| FA-217 | **Drucken aus Listen**: Liste als PDF, Adressetiketten (gängige Bogenformate), Serienbrief mit Platzhaltern; Haushalte zusammenfassen („Familie Brinkmann“), Eltern statt Kind bei Minderjährigen | Soll | 1 |
