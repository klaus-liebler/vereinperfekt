# Ansichtsarten

Festlegung von Klaus (21.12.2026): Verwaltungsseiten kommen mit wenigen Ansichtsarten aus, und Hinzufügen, Ändern und Ansehen sehen überall gleich aus (Q-33, Q-34).
Diese Datei ordnet jede Seite einer Art zu. Neue Seiten hier eintragen.

## Die Arten

| Art | Wann | Baustein |
|---|---|---|
| **Tabelle** | viele gleichartige Einträge | `Datentabelle` (coreperfect): Suche, Mehrfachfilter, Sortieren, Nachladen, Häkchen, Aktionen, Export |
| **Baumtabelle** | Einträge mit Über- und Unterordnung | `Datentabelle` mit `Ueber`; je Zeile höchstens zwei Textzeilen, mehrere Angaben als `Kurzliste` (WK-1012) |
| **Panels** | wenige Einträge mit viel Inhalt, über die man einzeln entscheidet | Panel-Liste |
| **Kalender** | Einträge mit Beginn und Ende | Kalender-Baustein, mit denselben Filtern; bei Terminen Umschalter Tabelle/Kalender |
| **Formular** | Einstellungen, die es einmal gibt, und Abläufe in Schritten | `form.formular` |

**Detailansicht:** Der Name in der Tabelle führt auf eine eigene Seite: Kopf mit Zurück, Kennzahlen, Angaben, darunter Abschnitte (jeder wieder eine der fünf Arten).
Hat ein Eintrag nichts, was über die Zeile hinausgeht, gibt es keine Detailansicht.
**Hinzufügen:** oben rechts im Seitenkopf bzw. in der Abschnittsüberschrift, „+ …“, öffnet einen Dialog; mehrschrittige Abläufe öffnen eine Formularseite.
**Ändern:** im `Aktionsmenue` der Zeile oder oben auf der Detailseite, öffnet denselben Dialog wie das Hinzufügen, nur ausgefüllt.

## Zuordnung

| Art | Seiten |
|---|---|
| Tabelle | Mitglieder, Wertungszahlen, Repertoire, Einstudieren, Programmfolge, Meldefristen, Doppelte Einträge, Auslagen freigeben, Ehemalige (Datenschutz), Änderungsprotokoll, Rundschreiben, Textvorlagen, Ablage (Ordner als Kacheln darüber), Umfragen, Formulare (samt Antworten), Vereine und Firmen, Räume und Plätze, Ausstattung, Reservierungen, Inventar, Turniere, Auswärtsturniere, Fremdergebnisse, Veranstaltungen, Läufe (Anmeldungen, Ergebnisse), Aufgaben, Beschlüsse, Ordnungen, Sponsoren, Pakete, Förderanträge, Spendenaktionen, Buchungen, Barkasse, Offene Forderungen, Spenden, Sachspenden, Kategorien, Jahresplan, Geld in Bewegung (Vormerkungen), Pflichtstunden, Beitrag je Termin, Vergütung, Auszahlungen, Beitragslauf und Einzug (Positionen), Kassenprüfungen, Ehrungen und Jahrestage (Reiter Ehrungen, Jubiläen, Geburtstage), Verbände, Nachrichten, Postausgang, Shop (Artikel, Bestellungen, Absatz), Gutscheine, Teambestellungen, Fundsachen, Saalpläne, Vorlagen, Ferien, Kader und Anwesenheit, Regeln aus der Satzung, Postausgang (Filter und Ausschnitt in der Datenbank) |
| Baumtabelle | Organigramm; Kategorien der Buchhaltung, sobald sie Ebenen bekommen |
| Panels | Online-Anträge, Freigabe von Abrechnungen, Kontoauszug zuordnen, Verlustmeldungen, Umlaufbeschlüsse, Anträge zur Versammlung, Meine Shopbestellungen, Schichtplan (Helfer tragen sich am Handy ein), Angebote und Gesuche der Mitfahrbörse |
| Kalender | Belegungsplan, regelmäßige Termine („Training“, „Proben“ … je Gruppe, FA-235; Spalte „Art“), Veranstaltungen samt Auswärtsturnieren (Umschalter) |
| Formular | Vereinsprofil, Einbettung, Vereinskonto, Mitglied aufnehmen, Turnier und Training anlegen, Mitgliederimport, Notenliste übernehmen, Beitragslauf und Einzug vorbereiten, Ferien aus einer Kalenderdatei (Vorschau mit vorgewählten Häkchen), Eigene Auswertungen (Ergebnis darunter), Regeltermin und Termin ändern |
| Detailseite | Person, Werk (Stimmen oder Rollen, Material, Aufführungen), Umfrage, Einträge vergleichen, Raum, Gegenstand, Veranstaltung, Versammlung, Turnier (Einstellungen), Auswärtsturnier, Lauf, Sponsor, Vertrag, Förderantrag, Ordnung, Artikel, Teambestellung, Gruppe, Kartenverkauf |
| Geplant (Modul 27) | Tabelle: Aufführungsrechte |
| Haushalt in der Akte | Abschnitt „Haushalt“ der Person: Tabelle je Haushalt zum Stand der Akte. Dialoge: Partner/in oder Kind aufnehmen, Einzugstag berichtigen, Umzug oder Auszug (FA-236) |
| Programm mehrtägiger Veranstaltungen | `/veranstaltungen/{id}`: je Tag eine Überschrift und eine Tabelle; bei einem Tag wie bisher eine Tabelle (FA-1420). `/veranstaltungen/neu`: Formular mit einem Abschnitt je Tag und „+ Teil“ |
| Einladen und Zusagen | `/regeltermin/zusagen/{gruppe}`: Tabelle der Termine mit Mehrfachauswahl, bei Spielen mit Spalte Kader, darunter Besetzung je Termin (Zeilen Posten, Spalten Termine); `/regeltermin/zusagen/{gruppe}/{termin}`: Tabellen Besetzung und Antworten. Dialoge: Einladen, Aushilfe, Bedarf, Kaderzahl. Auswärtsturnier und Veranstaltung haben den Abschnitt „Zusage an den Veranstalter“ (Baustein `Terminstandanzeige`) mit den Dialogen Zusagen, Nicht teilnehmen, Frist und Text für den Veranstalter. `/antwort/{code}` ist eine Seite für Gäste |

## Bereiche des Seitenmenüs

Übersicht, Mitglieder, Termine und Ressourcen (regelmäßige Termine, Räume und Plätze, Belegung, Repertoire), Veranstaltungen (Veranstaltungen, Turniere, Auswärts, Ergebnisse),
Vereinsleben (Beschlüsse, Ordnungen, Ablage, Umfragen, Formulare), Geld, Material, Verwaltung (darin die Ferien, auch für Leitungen von Gruppen), Für mich. Die Befehlssuche benutzt dieselbe Einteilung.

## Ausnahmen

Von selbst ausgenommen: Regiepult und Hallenregie, Monitore, Live-Seiten, Feld-Eingabe, Einlass-Scanner, Toranimation, Urkunden und Druckseiten (Aushänge, Etiketten, Leihvertrag, Berichte).

Von Klaus am 21.12.2026 bestätigt; weitere nur nach Rückfrage bei ihm:

| Seite | Warum anders |
|---|---|
| Startseite „Heute“ | Übersicht aus Kacheln, keine Liste |
| Turnierleitung am Spieltag, Startbereich beim Lauf | Bedienung unter Zeitdruck, Eingabe direkt am Spiel |
| Sitzung durchführen | geführter Ablauf entlang der Tagesordnung |
| Abendkasse, Shop-Ausgabe | große Schaltflächen am Tresen |
| Saalplan und Sitzplatzwahl | Zeichnung |
| Seiten für Gäste (Antrag, Shop, Karten, Vorverkaufsstelle, Lauf- und Turniermeldung, Gruppenmeldung, Ausgabe der Startunterlagen, Sponsoren, Spenden, Service, Mangel und Verlust melden) | keine Verwaltung |
| Eigene Seiten der Mitglieder (Meine Beiträge, Meine Abrechnung, Meine Auslagen, Abwesenheit, Familie, Name bei Turnieren, Kalender-Abo, Mitteilungen, Teilhabeprofil, Meine Daten) | wenige eigene Angaben, meist auf dem Handy |
| Auswertungen (Statistik, Jahresabschluss, Finanzcockpit, Vergleich mit dem letzten Mal, Förderzahlen, Beitragsordnung) | feste Zahlentafeln mit Summen: Tabelle mit Export, aber ohne Filter und Häkchen |
| Tabellenstand und Spielplan im Turnier | Reihenfolge ist das Ergebnis und bleibt fest |
