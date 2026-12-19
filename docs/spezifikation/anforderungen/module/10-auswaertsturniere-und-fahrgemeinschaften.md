# Modul 10 – Auswärtsturniere und Fahrgemeinschaften

Modul 10 der [Anforderungen](../README.md). Anwendungsfälle (UC-10nn) und funktionale Anforderungen (FA-10nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1001 | Trainer stellt ein Auswärtsturnier ein (Ausschreibung, Meldeschluss, Kosten), Spieler/Eltern melden sich an | Übungsleitung | Meldung an Veranstalter vorbereiten | 2 |
| UC-1002 | Mannschaftsmeldung an Veranstalter (Mail/Formular/Export), Startgeld über Kasse abrechnen | Übungsleitung | Fahrgemeinschaften bilden | 2 |
| UC-1003 | Fahrgemeinschaften: Fahrer bieten Plätze an (Sitze, Kindersitze, Rollstuhl), Mitfahrer werden zugeordnet; Treffpunkt und Zeit | Eltern / Mitglieder | Erinnerung am Vortag | 2 |
| UC-1004 | Einwilligungen für Fahrt im Privat-Pkw und Übernachtung prüfen | System | fehlende Einwilligungen anfragen | 2 |
| UC-1005 | Kilometer für Fahrer erfassen (Fahrtkostenerstattung oder Spendenquittung für Verzicht ⚑) | Fahrer | Erstattung einreichen | 3 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1001 | Auswärtsturnier als Termin mit Kader, Meldeschluss, Kosten, Ausschreibungsdokument | Muss | 2 |
| FA-1002 | Mitfahrbörse mit automatischer Zuordnung (Vorschlag), Mensch bestätigt; Sitzplätze nie überbucht | Muss | 2 |
| FA-1003 | Ergebnisse des Auswärtsturniers aus Modul 11 übernehmen oder von Hand eintragen | Soll | 2 |
