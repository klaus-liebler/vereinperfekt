# VereinPerfekt – Stand der coreperfect-Anforderungen

Stand je Nummer aus [anwendungen.md](https://github.com/klaus-liebler/coreperfect/blob/main/docs/anforderungen/anwendungen.md) und dem
[Konzept Mehrsprachigkeit](https://github.com/klaus-liebler/coreperfect/blob/main/docs/mehrsprachigkeit/konzept.md). WK-101 bis WK-608 stehen in
[sicherheit-und-betrieb.md](sicherheit-und-betrieb.md).

Abgleich vom 22.12.2026 durch Lesen des Codes; Änderungen im selben Commit nachziehen. ✅ umgesetzt · ⚠️ teilweise · ❌ noch nicht · entfällt
(nur nach Bestätigung durch Klaus). Der Test `Zu_jeder_coreperfect_Anforderung_steht_ein_Stand` meldet fehlende Nummern.

## 7. Mehrsprachigkeit

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-701 | ❌ | keine Übersetzungsdateien, Oberfläche fest deutsch |
| WK-702 | ❌ | kein Sprachwähler, keine Wahl am Konto |
| WK-703 | ❌ | kein Abdeckungstest |
| WK-704 | ❌ | `<html lang="de">` fest, feste Seitenangaben im CSS |
| WK-705 | ✅ | deutsche Formate aus coreperfect |
| WK-706 | ❌ | keine Ansprachefassungen |
| WK-707 | ❌ | keine PO-Dateien |
| WK-708 | ❌ | Befehle nur deutsch |
| WK-709 | ✅ | Protokolle und Dokumente deutsch |

## 8. Daten und Zeitlichkeit

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-801 | ✅ | `BitemporaleVersion`, Ausschlussbedingungen in PostgreSQL |
| WK-802 | ⚠️ | Name, Geburtsdatum und Geschlecht ja; Anschrift und Kontakt kennen keine „Korrektur“ |
| WK-803 | ✅ | Stichtag in Listen, Akte und Beitragsordnung |
| WK-804 | ⚠️ | nur in der Personenakte, dort auf der Hauptseite; keine Abfrage nach Wissensstand |
| WK-805 | ✅ | `Zeitlichkeitswaechter`, `DatenmodellTests` |
| WK-806 | ✅ | `Vorgang`, Test |
| WK-807 | ✅ | Test gegen JSON- und Listenspalten |
| WK-808 | ✅ | im Fahrplan verankert |
| WK-809 | ⚠️ | Sortierung und Formate ja; Titel und Namensvorsatz sind keine eigenen Felder |
| WK-810 | ✅ | beenden statt löschen |
| WK-811 | ⚠️ | PDF eingefroren, aber ohne Prüfsumme und ohne Neuausstellung mit Begründung |
| WK-812 | ⚠️ | Storno, fortlaufende Nummern, Festschreibung und Kassenprüfung ja; Protokolle nicht verkettet |
| WK-813 | ✅ | `BeendetDurchId` |
| WK-814 | ⚠️ | Modell kann mehrere, die Oberfläche pflegt eine Mailadresse und eine Mobilnummer; keine eigenen Merkmale |
| WK-815 | ⚠️ | Laufzeiten mit großen Vereinen noch nicht gemessen, Spalten nur teilweise dokumentiert |
| WK-816 | ⚠️ | `CorePerfect.Mandanten`: je Verein eigene Datenbank, Konfiguration, Schlüssel und Ordner; Zeitzone fest Europe/Berlin |
| WK-817 | ✅ | `DublettenDienst`, `/mitglieder/doppelte`; Vergleich, Rollen- und Beziehungstabelle aus `CorePerfect.Personen` |
| WK-818 | ✅ | `Anwendung.Vorgaben` (Positivliste), `StatischerZustandTests`, `MandantenTests` |

## 9. Bedienung

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-901 | ✅ | `ansichten.md` |
| WK-902 | ✅ | Dialog und Aktionsmenü |
| WK-903 | ✅ | `Dialogfenster` |
| WK-904 | ✅ | `Freigabe`, `BegruendeterButton`, gesperrte Menüpunkte mit Grund |
| WK-905 | ✅ | `NaechsteSchritte` |
| WK-906 | ✅ | `data-coreperfect-rueckfrage` |
| WK-907 | ⚠️ | nur bei Abstimmungsergebnissen |
| WK-908 | ✅ | `Rueckweg` |
| WK-909 | ✅ | coreperfect |
| WK-910 | ✅ | `Auswahlfeld` |
| WK-911 | ✅ | „Heute“ mit Zu-/Absage und Zu tun; „Heute automatisch erledigt“ für Vorstand und Geschäftsführung (`AutomatischErledigt`) |
| WK-912 | ✅ | `Hauptmenue`, Test |
| WK-913 | ✅ | `BefehleTests` |
| WK-914 | ⚠️ | „Auswertungen“ und „Eigene Auswertungen“ sind zwei Menüpunkte |
| WK-915 | ✅ | Vorlagen, Duplizieren, Assistent |
| WK-916 | ⚠️ | Leertexte vorhanden, der erste Schritt wird nicht überall angeboten |
| WK-917 | entfällt | keine Eingabe durch Verschieben mit der Maus (bestätigt von Klaus am 22.12.2026) |
| WK-918 | ✅ | Bausteine aus coreperfect |
| WK-919 | ✅ | nach dem Muster von VhsPerfekt |
| WK-920 | entfällt | keine Notfälle mit automatischen Folgen (bestätigt von Klaus am 22.12.2026) |
| WK-921 | ❌ | keine wählbare Ansprache |
| WK-922 | ⚠️ | `Texteditor` in Rundschreiben und Textvorlagen; Protokolle, Ordnungen und Nachrichten noch mit einfachen Textfeldern |

## 10. Listen, Suche, Filter, Export und Import

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-1001 | ✅ | `Datentabelle` auf 81 Seiten und Bausteinen, Ausnahmen festgelegt |
| WK-1002 | ✅ | coreperfect |
| WK-1003 | ⚠️ | nur der Postausgang filtert in der Datenbank, alle anderen laden alles |
| WK-1004 | ✅ | coreperfect |
| WK-1005 | ✅ | `Sammelergebnis` |
| WK-1006 | ✅ | `Allessuche` |
| WK-1007 | ✅ | liest über die Listen der Dienste, Tests |
| WK-1008 | ✅ | `CorePerfect.Suche` |
| WK-1009 | ✅ | `Tabellenprotokoll` |
| WK-1010 | ✅ | `ImportDienst` (Mitglieder), `NotenlistenDienst` (Repertoire), beide zurücknehmbar |
| WK-1011 | ✅ | Kalender und Abo |
| WK-1012 | ✅ | `Kurzliste` in Organigramm und Räumen |

## 11. Abläufe, Automatik und Nachrichten

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-1101 | ⚠️ | Automatik schreibt Vorgänge, Übersicht des Tages auf der Startseite, alles im Änderungsprotokoll; am betroffenen Gegenstand nicht überall sichtbar |
| WK-1102 | ⚠️ | Beitragslauf mit Freigabe; Automatiken nicht einzeln einstellbar |
| WK-1103 | ⚠️ | Vorschau bei Beitrag, Einzug und Import; kein Trockenlauf |
| WK-1104 | ⚠️ | Mail und Push über den Postausgang (`CorePerfect.Post`), Nachrichtentext nachlesbar; Architekturtest fehlt |
| WK-1105 | ✅ | `ScheinbareZustellung` und `Mail:Umleitung` |
| WK-1106 | ⚠️ | Korb, Frist, Übernehmen, Vertretung bei Abwesenheit und Weitergabe bei Verzug ja; Aufgaben entstehen kaum aus Regeln |
| WK-1107 | ⚠️ | Textvorlagen mit Platzhaltern und Vorschau nur für Rundschreiben |
| WK-1108 | ⚠️ | Versand holt in Schritten nach; nach dem letzten Fehlversuch keine aktive Meldung gefunden |
| WK-1109 | ✅ | Abweichungen am Feld, tatsächlicher Spielablauf |
| WK-1110 | ✅ | `Betreuungen` |
| WK-1111 | ✅ | Räume, Etiketten, Mängel |
| WK-1112 | ⚠️ | direkt zuweisbar; Rücktritt gewählter Ämter offen |
| WK-1113 | ✅ | geheime Abstimmung, Trennung nach WK-1121 |
| WK-1114 | ❌ | fehlt |
| WK-1115 | ✅ | `RundschreibenDienst`, `/rundschreiben` |
| WK-1116 | ✅ | `AuslagenDienst`, `/auslagen`, `/auslagen/freigabe`, Erstattung mit den Auszahlungen oder bar; Verzicht als Spende (⚑ prüfen) |
| WK-1117 | ✅ | `PlanungsDienst`, `/finanzen/cockpit`, `/finanzen/plan`, `/finanzen/bewegungen`; Budget je Veranstaltung folgt |
| WK-1118 | ✅ | `AbwesenheitDienst`, `/abwesenheit`; Suche in `Vertretungssuche` |
| WK-1119 | ✅ | `AblageDienst`, `/ablage`, Links nach außen `/freigabe/…` |
| WK-1120 | ✅ | `UmfrageDienst`, `/umfragen`; Leitung trägt für Mitglieder ohne Zugang ein; anonym über `Stimmurne` wie bei geheimen Abstimmungen |
| WK-1121 | ✅ | `Wahlurne`, `StimmabgabeDienst`, `Stimmschnittstelle` (`/stimme/{urne}` ohne Anmeldung und Zugriffsprotokoll); Prüfcodes, Nachzählung, Datei für `werkzeuge/stimmen-nachzaehlen.mjs`; Frist „Stimmzettel“ im Vereinsprofil; Grenzen in der Architektur |
| WK-1122 | ✅ | `AntwortDienst`, `/antwort/{code}`, Schaltflächen in der Mitteilung (FA-713 bis FA-716, FA-724) |
| WK-1123 | ✅ | `Zustellwunsch`, `/mitteilungen`, Ersatz durch Mail in `ZusagenDienst.LaufAsync` (FA-722, FA-723) |
| WK-1124 | ✅ | `ZusagenDienst`, `/regeltermin/zusagen` (FA-717 bis FA-719) |
| WK-1125 | ✅ | `Terminstand`, `Terminstandanzeige`, `ZusagenDienst.VeranstalterZusagenAsync`, `KalenderaboDienst` (FA-725, FA-726) |
| WK-1126 | ✅ | `Unterschriftfeld` im `Protokollbereich`, `ProtokollDienst.UnterschreibenAsync` (FA-1205) |

## 12. Datenschutz in der Fachanwendung

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-1201 | ⚠️ | Test erfasst Verweise auf Personen, nicht freie Spalten mit Personenbezug |
| WK-1202 | ✅ | Test ohne Geheimnisse |
| WK-1203 | ✅ | Ankündigung, Zurückstellen, Einschränken |
| WK-1204 | ✅ | `AusgabeprotokollTests` |
| WK-1205 | ✅ | `Pseudonym` aus coreperfect im Protokoll des Mailversands |
| WK-1206 | ✅ | Freigabe auch für Vertretungen, Zugriffsprotokoll |
| WK-1207 | ✅ | `Aufbewahrungsfristen` |
| WK-1208 | ⚠️ | Foto-Einwilligung wird nur im Antrag erfasst, kein Widerruf gefunden |
| WK-1209 | ✅ | Rechenaufgabe, Namensfreigabe |
| WK-1210 | ✅ | `Fotos.Bereinigen` |
| WK-1211 | ✅ | keine solchen Daten im Modell gefunden |
| WK-1212 | ✅ | mit bestätigter Ausnahme für die Meldedatei |

## 13. Hilfe, Touren und Schulung

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-1301 | ❌ | keine Touren; von Klaus zurückgestellt (22.12.2026) |
| WK-1302 | ⚠️ | Beschriftungen vorhanden, Eindeutigkeit nicht geprüft |
| WK-1303 | ❌ | von Klaus zurückgestellt (22.12.2026) |
| WK-1304 | ⚠️ | `/hilfe` zeigt nur Tastenkürzel |
| WK-1305 | ❌ | fehlt |
| WK-1306 | ⚠️ | Lerninstanz mit Klick-Anmeldung und Webserver-Passwort; sichtbares Band fehlt |
| WK-1307 | ✅ | `Vorfuehruhr`, `Vereinswoche` |
| WK-1308 | ⚠️ | „Zu tun“ auf der Startseite, ohne Reihenfolge mit Grund |

## 14. Barrierefreiheit, Handy und Gestaltung

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-1401 | ⚠️ | angelegt, aber Prüfung mit Vorleseprogramm für fast alle Seiten offen |
| WK-1402 | ⚠️ | 44 px und Handyansicht angelegt; geprüft bei 390 statt 360 px |
| WK-1403 | ⚠️ | App, Mitteilungen, Feld und Einlass ohne Netz; Anwesenheit nur mit Netz |
| WK-1404 | ✅ | coreperfect |
| WK-1405 | ❌ | kein Text läuft über `Texte` |
| WK-1406 | ✅ | Variablen `--vp-…`, keine Inline-Stile gefunden |
| WK-1407 | ✅ | `TeilhabeDienst`, Ermäßigungsgrund nur für die Kasse |
| WK-1408 | ✅ | `LiveVerteiler` |
| WK-1409 | ⚠️ | Symbole im Menü teils doppelt vergeben, keine festen Modulzeichen |

## 15. Recht, Anbindungen und KI

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-1501 | ✅ | `Satzungsregeln`, Vereinsprofil, „⚑ prüfen“ |
| WK-1502 | ⚠️ | Schnittstellen und Mocks ja; der Name Challonge steht im Fachmodell |
| WK-1503 | ✅ | iCalendar, SEPA, CAMT, `CorePerfect.Kalender`; Noten und Texte aus dem Katalog der DNB mit `CorePerfect.Kataloge` |
| WK-1504 | ✅ | Regeln rechnet Code |
| WK-1505 | ⚠️ | Mitgliedsantrag ja; Shop, Karten und Läufe nicht |
| WK-1506 | ❌ | kein Impressum, Datenschutzhinweis nur als Link im Antrag |
| WK-1507 | ⚠️ | wie WK-317: bestätigte Ausnahme für Feld- und Pult-Links, Kalender-Abo läuft nicht ab |
| WK-1508 | ⚠️ | Auswertung rechnet im System; KI-Entwurf nicht angebunden |
| WK-1509 | ❌ | keine Signatur an Dokumenten |
| WK-1510 | ❌ | kein Test gegen offizielle Schemata (SEPA, Bestandsmeldung) |
| WK-1511 | entfällt | kein Anwendungsfall (bestätigt von Klaus am 22.12.2026) |

## 16. Entwicklung

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-1601 | ✅ | durchgehend deutsch |
| WK-1602 | ✅ | `docs/spezifikation` |
| WK-1603 | ✅ | erfundene Vereine, Ziel nur lokal |
| WK-1604 | ✅ | coreperfect wird durchgehend genutzt |
| WK-1605 | ✅ | Aufbau wie gefordert |
| WK-1606 | ✅ | Tests gegen PostgreSQL; ohne Datenbank werden sie mit Hinweis übersprungen |
| WK-1607 | ✅ | Liste im Fahrplan |
| WK-1608 | ❌ | Migrationen, nachgeholte Tests und „⚑“-Stellen offen |
| WK-1609 | ✅ | Offenes steht im Fahrplan |
| WK-1610 | ✅ | keine absoluten Verweise gefunden |
| WK-1611 | ✅ | `medien/musikliste.json` |
| WK-1612 | ✅ | Phase ohne Migrationen, automatischer Neuaufbau auf dem Server verboten |
| WK-1613 | ✅ | Demodaten am Starttag |
| WK-1614 | ✅ | `README.md` |
| WK-1615 | ⚠️ | Präsentation zeigt noch alte Klapp-Formulare |
| WK-1616 | ✅ | Paketliste in `Directory.Packages.props` |
