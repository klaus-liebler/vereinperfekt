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
| FA-1101 | ✅ Adapter je Quelle hinter einem Port (`IErgebnisquelle`), Mock zuerst; offizielle Schnittstellen vor Scraping | Muss | 2 |
| FA-1102 | ◐ Quellen (je ⚑ Schnittstelle und Nutzungsbedingungen prüfen): nuLiga/click-TT (Tischtennis, Tennis, Handball, Volleyball), fussball.de, DeWIS (Schach), Challonge-API, Tournify, Ergebnisseiten als HTML Stand 20.12.2026: Challonge über die offizielle API v2.1 mit eigenem Schlüssel (`Ergebnisse:Challonge:Schluessel`), noch nicht mit einem echten Konto geprüft ⚑. mytischtennis und Tournify untersagen das Auslesen, fussball.de bietet nur Einbettungen, die DSB-Schnittstelle braucht eine Erlaubnis: dafür Text einfügen (FA-1106) | Muss | 2 |
| FA-1106 | ✅ **Einfügen statt Auslesen**: Spielplan, Ergebnisse oder Tabelle von der Ergebnisseite oder aus einer Tabellendatei kopieren und einfügen; vor dem Übernehmen zeigt die Vorschau, was gelesen und was nicht verstanden wurde. Vorhandene Spiele werden erkannt (auch verlegte), Bekanntes wird nicht gelöscht | Muss | 2 |
| FA-1107 | ✅ **Einzelwettbewerbe**: Die Leitung ordnet den Zeilen einer Rangliste die eigenen Mitglieder zu; gespeichert werden nur diese Plätze, keine fremden Namen. Sichtbar nur für die Leitung und die Person selbst mit ihrer Familie | Muss | 2 |
| FA-1108 | ✅ Eigene Ligaspiele stehen in „Heute“ und im Kalender-Abo der Mannschaft; Abruf der Schnittstelle einmal täglich und auf Knopfdruck, höchstens fünf in 24 Stunden (Challonge erlaubt 500 Anfragen im Monat) | Soll | 2 |
| FA-1103 | ✅ Scraping nur mit Einwilligung der Quelle bzw. nach Prüfung der Nutzungsbedingungen, robots.txt beachten, Abfragehäufigkeit begrenzt, Zwischenspeicher | Muss | 2 |
| FA-1104 | ✅ Zuordnung fremder Namen zu Mitgliedern als Vorschlag (fehlertolerant), Mensch bestätigt | Muss | 2 |
| FA-1105 | ✅ Fehler einer Quelle stoppen nichts; Stand mit Zeitpunkt und Quelle anzeigen | Muss | 2 |
| FA-1109 | ✅ **Von Hand**: Spiel, Ergebnis und Platz am Ende eintragen (`SpielEintragenAsync`, `EndplatzSetzenAsync`); ein schon bekanntes Spiel bekommt das Ergebnis. Der eingetragene Platz geht der Tabelle vor | Muss | 2 |
| FA-1110 | ✅ **Bericht für die Website** (UC-1102, `Ergebnisbericht`): Entwurf aus festen Sätzen mit Bilanz, Platz und nächstem Spiel, ohne Personennamen; die Leitung ergänzt und kopiert ihn, gespeichert wird er nicht | Soll | 2 |
| FA-1111 | ✅ **Wertungszahlen** (UC-1103, `WertungszahlDienst`, `/ergebnisse/wertungszahlen`): DWZ, Elo, TTR und Leistungsklasse mit Stand und Verlauf, nur von Hand; keine Quelle angebunden. Sichtbar für die Person selbst, ihre Familie und die Leitung ihrer Gruppe; keine Rangliste | Soll | 3 |
