# Modul 11 – Fremdergebnisse: Schnittstellen und Scraping

Modul 11 der [Anforderungen](../README.md). Anwendungsfälle (UC-11nn) und funktionale Anforderungen (FA-11nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1101 | Mannschaft mit Verbandsliga verknüpfen; Spielplan, Ergebnisse und Tabelle erscheinen automatisch | Abteilungsleitung | Spiele in den Kalender übernehmen | 2 |
| UC-1102 | Ergebnis eines fremden Turniers (Link zu Tournify/Challonge/Ergebnisseite) importieren | Übungsleitung | Bericht für Website | 2 |
| UC-1103 | Einzelergebnisse und Wertungszahlen (Schach DWZ, Tischtennis TTR) je Mitglied anzeigen | System | – | 3 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1101 | Adapter je Quelle hinter einem Port (`IErgebnisquelle`), Mock zuerst; offizielle Schnittstellen vor Scraping | Muss | 2 |
| FA-1102 | Quellen (je ⚑ Schnittstelle und Nutzungsbedingungen prüfen): nuLiga/click-TT (Tischtennis, Tennis, Handball, Volleyball), fussball.de, DeWIS (Schach), Challonge-API, Tournify, Ergebnisseiten als HTML | Muss | 2 |
| FA-1103 | Scraping nur mit Einwilligung der Quelle bzw. nach Prüfung der Nutzungsbedingungen, robots.txt beachten, Abfragehäufigkeit begrenzt, Zwischenspeicher | Muss | 2 |
| FA-1104 | Zuordnung fremder Namen zu Mitgliedern als Vorschlag (fehlertolerant), Mensch bestätigt | Muss | 2 |
| FA-1105 | Fehler einer Quelle stoppen nichts; Stand mit Zeitpunkt und Quelle anzeigen | Muss | 2 |
