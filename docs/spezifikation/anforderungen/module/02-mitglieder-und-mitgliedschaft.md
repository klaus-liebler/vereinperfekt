# Modul 2 – Mitglieder und Mitgliedschaft

Modul 2 der [Anforderungen](../README.md). Anwendungsfälle (UC-2nn) und funktionale Anforderungen (FA-2nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-201 | Interessent stellt Online-Mitgliedsantrag mit SEPA-Mandat (bei Minderjährigen mit Zustimmung der Erziehungsberechtigten) | Interessent | Antrag prüfen und aufnehmen | 0 |
| UC-202 | Geschäftsführung nimmt Antrag an; Mitgliedsnummer, Beitragsgruppe, Abteilungen und Konto entstehen | Geschäftsführung | Begrüßungsmail mit Zugangslink senden | 0 |
| UC-203 | Mitglied ändert Anschrift oder Bankverbindung selbst „ab Datum“ | Mitglied | Neues SEPA-Mandat bestätigen | 0 |
| UC-204 | Austritt zum Satzungstermin (Kündigungsfrist aus Satzung) mit Bestätigung | Mitglied / Geschäftsführung | Inventar-Rückgabe und offene Arbeitsstunden prüfen | 0 |
| UC-205 | Wechsel der Beitragsgruppe zum Stichtag (Kind → Jugend → Erwachsen, Familie, ermäßigt) | System | betroffene Mitglieder informieren | 1 |
| UC-206 | Probetraining/Schnupperprobe für Nichtmitglieder mit Rückfrage nach X Terminen | Übungsleitung | Mitgliedsantrag senden | 1 |
| UC-207 | Dubletten zusammenführen (gleiche Person in zwei Abteilungen erfasst) | Geschäftsführung | Datenhistorie prüfen | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-201 | Stammdaten bitemporal (Änderung ab Datum vs. Korrektur mit Grund), jede neue Personenangabe als versioniertes Merkmal (Regel aus VhsPerfekt) | Muss | 0 |
| FA-202 | Mitgliedschaft im Verein und je Abteilung/Ensemble mit Status (aktiv, passiv, Ehrenmitglied, fördernd, ruhend) und Zeitraum | Muss | 0 |
| FA-203 | Mitgliedsnummern nach Vereinsschema, nie wiederverwendet | Muss | 0 |
| FA-204 | Online-Antrag als öffentliches Formular, einbettbar in die Vereinswebsite, mit Datenschutzhinweis, Einwilligungen (Fotos, Veröffentlichung) und Satzungsbestätigung | Muss | 0 |
| FA-205 | Fehlertolerante Suche (ä = ae, ß = ss, Tippfehler) in Personenauswahl und Alles-Suche (aus FraktionPerfekt) | Muss | 0 |
| FA-206 | Familienverbund für Familienbeitrag und gemeinsame Pflichtstunden | Muss | 1 |
| FA-207 | Import aus CSV/Excel und aus gängigen Vereinsprogrammen mit Trockenlauf und Fehlerliste | Muss | 0 |
| FA-208 | Parteiverein: Abgleich mit der zentralen Mitgliederverwaltung der Partei statt Doppelpflege ⚑ Schnittstelle prüfen | Kann | 3 |
