# Modul 23 – Großveranstaltungen mit offener Anmeldung (z. B. Laufevents)

Modul 23 der [Anforderungen](../README.md). Anwendungsfälle (UC-23nn) und funktionale Anforderungen (FA-23nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2301 | Veranstaltungsleitung legt ein Laufevent an: Wettbewerbe (z. B. 5 km, 10 km, Bambini, Walking, Staffel, Firmenlauf), Startzeiten, Teilnehmerlimit, Preise mit Frühbucher-/Nachmeldestufen, Altersklassen | Veranstaltungsleitung | Anmeldeseite veröffentlichen (Web-Komponente) | 2 |
| UC-2302 | Nichtmitglied meldet sich ohne Konto an (Name, Geburtsjahr, Geschlecht/Wertungsklasse, Verein/Team, Kontakt), akzeptiert Ausschreibung und Haftungshinweis, Minderjährige mit Zustimmung der Erziehungsberechtigten | Gast | Bezahlung mit PayPal/Überweisung (GiroCode) | 2 |
| UC-2303 | Sammelanmeldung für Gruppen (Schulklasse, Firma, Laufgruppe) per Tabelle mit Prüfung und Gesamtrechnung | Teamverantwortliche | Rechnung senden | 2 |
| UC-2304 | Startnummern werden nach Zahlungseingang automatisch vergeben (Nummernkreise je Wettbewerb, Startblöcke nach Zielzeit), Bestätigung mit QR-Code | System | Startunterlagen-Ausgabe vorbereiten | 2 |
| UC-2305 | Ummeldung, Abmeldung mit Erstattungsregel, Übertragung des Startplatzes | Gast | – | 2 |
| UC-2306 | Startunterlagenausgabe am Veranstaltungstag per QR-Scan, Nachmeldung vor Ort an der Kasse (Modul 15) | Helfer | – | 2 |
| UC-2307 | Teilnehmerliste an die Zeitnahme exportieren und Ergebnisse zurück importieren; Ergebnislisten und Urkunden je Altersklasse | Veranstaltungsleitung | Ergebnisse veröffentlichen, Urkunden zum Download | 2 |
| UC-2308 | Inklusive Wertungen: Rollstuhl/Handbike, Läufer mit Sehbehinderung und Guide (Guide startet kostenfrei mit verbundener Startnummer), Lauf ohne Zeitwertung | Gast | – | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2301 | Teilnehmende ohne Mitgliedschaft als schlanke Gastperson (nur nötige Daten, Löschung nach Frist), kein Konto nötig; Wiederkehrer können sich per Mail-Link wiedererkennen lassen | Muss | 2 |
| FA-2302 | Preisstufen nach Datum und Kontingent, Rabattcodes, Ermäßigungen (Q-26), Spendenaufschlag (Modul 21); Zahlung über `IZahlungsdienst`, Buchung in Finanzen (Sphäre nach Vereinsprofil ⚑) | Muss | 2 |
| FA-2303 | Startnummernkreise je Wettbewerb, Reservierungen (Ehrengäste), keine Doppelvergabe, Zuordnung zu Chip-Nummern | Muss | 2 |
| FA-2304 | Altersklassen als Regel (z. B. nach DLV/DLO ⚑ prüfen) aus Geburtsjahr, Stichtag 31.12. | Muss | 2 |
| FA-2305 | Export an Zeitnahme: RACE RESULT (Simple API bzw. CSV/Excel-Import), allgemeiner CSV-Export; Ergebnisimport aus denselben Systemen (FA-1101) | Muss | 2 |
| FA-2306 | Leichtathletik-Wettkämpfe mit Verbandsbezug: Meldungen und Ergebnisse im LADV-Format bzw. über die LADV-API ⚑ Zugang prüfen | Soll | 3 |
| FA-2307 | Lastspitze bei Anmeldestart ohne Überbuchung (Datenbanksperre wie FA-1502), Warteliste mit automatischem Nachrücken | Muss | 2 |
