# Modul 3 – Beiträge und Finanzen

Modul 3 der [Anforderungen](../README.md). Anwendungsfälle (UC-3nn) und funktionale Anforderungen (FA-3nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-301 | Kassenwart startet Beitragslauf als Trockenlauf, prüft Abweichungen und gibt im Vier-Augen-Prinzip frei | Kassenwart | SEPA-Datei erzeugen und Vorabinformation versenden | 1 |
| UC-302 | Kontoauszug (CAMT) einlesen; Zahlungen werden Forderungen vorgeschlagen, Mensch bestätigt | Kassenwart | Rücklastschriften bearbeiten | 1 |
| UC-303 | Rücklastschrift: Gebühr belasten, Mitglied informieren, Mahnstufe | System | Zahlungserinnerung prüfen | 1 |
| UC-304 | Beleg fotografieren (Handy) und Auslage einreichen, Abteilungsleitung gibt frei | Mitglied | Erstattung anweisen | 1 |
| UC-305 | Spenden und Zuwendungsbestätigungen – ausgebaut in [Modul 21](21-spenden-zuwendungsbestaetigungen-und-dank.md) | Kassenwart | Dankesbrief | 1 |
| UC-306 | Kassenprüfung des Geschäftsjahres – ausgebaut in [Modul 22](22-kassenpruefung.md) | Kassenprüfung | Prüfbericht für die Versammlung | 1 |
| UC-307 | Vergütung der Trainer – ausgebaut in [Modul 19](19-verguetung-und-abrechnung-fuer-trainer.md) | Kassenwart | Auszahlung anweisen | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-301 | Beitragsmodell: Gruppen, Staffeln nach Alter/Status, Abteilungszusatzbeiträge, Aufnahmegebühr, anteilige Beiträge, Familienrabatt, Ermäßigung auf Antrag (z. B. Bildung und Teilhabe ⚑) | Muss | 1 |
| FA-302 | SEPA-Lastschrift (pain.008) mit Mandatsverwaltung, Pre-Notification-Frist, Erst-/Folgelastschrift; Überweisung mit GiroCode | Muss | 1 |
| FA-303 | Buchhaltung als Einnahmen-Überschuss-Rechnung mit den vier Sphären (ideeller Bereich, Vermögensverwaltung, Zweckbetrieb, wirtschaftlicher Geschäftsbetrieb), Kostenstellen je Abteilung, GoBD-konform (unveränderlich, Storno statt Löschen) | Muss | 1 |
| FA-304 | Freibetragsüberwachung Übungsleiter- und Ehrenamtspauschale je Person und Jahr (Beträge als Regel ⚑) | Muss | 2 |
| FA-305 | Budget je Abteilung mit Ist-Vergleich; Abteilungsleitung sieht nur ihre Kostenstelle | Soll | 2 |
| FA-306 | DATEV-Export und Jahresabschluss-Bericht für die Versammlung | Soll | 2 |
| FA-307 | Wirtschaftlicher Geschäftsbetrieb: Umsatzgrenze überwachen, Hinweis an Vorstand (Grenzen als Regel ⚑) | Soll | 2 |
