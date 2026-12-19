# Modul 7 – Training, Proben, Räume und Plätze

Modul 7 der [Anforderungen](../README.md). Anwendungsfälle (UC-7nn) und funktionale Anforderungen (FA-7nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-701 | Abteilungsleitung plant die Saison: Gruppen, Übungsleitung, Regeltermine, Hallenzeiten/Plätze/Proberäume | Abteilungsleitung | Gruppen informieren, Kalender veröffentlichen | 1 |
| UC-702 | Ausfall (Halle gesperrt, Übungsleitung krank) melden; Betroffene werden informiert, Ersatz vorgeschlagen | Übungsleitung | Vertretung anfragen | 1 |
| UC-703 | Anwesenheit im Training per Handy abhaken (Vorbelegung aus Zusagen; Beobachtung vor Ort geht vor) | Übungsleitung | Stunden für Übungsleiterabrechnung bestätigen | 1 |
| UC-704 | Regisseur/Dirigent plant Probenplan nach Szenen/Stücken; nur benötigte Personen werden eingeladen | Regie / Dirigat | Probenplan veröffentlichen | 1 |
| UC-705 | Rollen und Zweitbesetzungen (Theater), Stimmen und Register (Musik), Kader (Sport) pflegen | Regie / Dirigat / Trainer | Konflikte mit Abwesenheiten anzeigen | 2 |
| UC-706 | Halle/Platz/Raum stundenweise buchen, Konflikte erkennen, Belegungsplan am Monitor im Vereinsheim zeigen | Abteilungsleitung | Buchung bestätigen | 1 |
| UC-707 | Externe Belegung (kommunale Halle) importieren und mit eigenen Plätzen zusammenführen | Geschäftsführung | Konflikte prüfen | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-701 | Ressourcen (Halle, Hallenteil, Platz, Feld, Bahn, Proberaum, Bühne) hierarchisch; Teilbelegung (z. B. Drittelhalle) | Muss | 1 |
| FA-702 | Regeltermine mit Serien, Ferienkalender (Land aus Vereinsprofil ⚑), Ausnahmen; Änderungen nur für die Zukunft | Muss | 1 |
| FA-703 | Anwesenheit für Teilnehmende und Übungsleitung getrennt; Übungsleiterstunden als Grundlage für Abrechnung (FA-304) | Muss | 1 |
| FA-704 | Szenen-/Stückplanung: Probe lädt nur Personen ein, deren Rollen/Stimmen in den geprobten Szenen/Stücken vorkommen | Soll | 2 |
| FA-705 | Zweitbesetzung/Vertretung: bei Absage der Erstbesetzung automatisch Hinweis an Zweitbesetzung | Soll | 2 |
| FA-706 | Belegungsplan als öffentliche/halböffentliche Ansicht und als Monitoransicht (Baustein von Modul 9) | Soll | 2 |
| FA-707 | Anwesenheitsquoten je Person nur für die Leitung; nie öffentlich ranglistenartig | Muss | 1 |
