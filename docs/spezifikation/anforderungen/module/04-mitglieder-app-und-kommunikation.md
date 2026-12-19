# Modul 4 – Mitglieder-App und Kommunikation

Modul 4 der [Anforderungen](../README.md). Anwendungsfälle (UC-4nn) und funktionale Anforderungen (FA-4nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-401 | Mitglied installiert die App vom Startbildschirm-Hinweis (PWA) und meldet sich mit Passkey an | Mitglied | Benachrichtigungen erlauben | 0 |
| UC-402 | Startseite „Heute“ zeigt nächste Termine mit Ein-Tipp-Zu-/Absage, offene Abstimmungen, eigene Schichten | Mitglied | – | 0 |
| UC-403 | Übungsleitung schreibt eine Nachricht an die Gruppe inkl. Eltern | Übungsleitung | Lesebestätigung verfolgen | 0 |
| UC-404 | Mitglied abonniert seinen Vereinskalender in der Kalender-App (webcal) | Mitglied | – | 0 |
| UC-405 | Vorstand verschickt Rundbrief an Abteilung oder ganzen Verein mit Abmeldelink | Vorstand | Zustellstatistik ansehen | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-401 | PWA mit Manifest, Service Worker, Offline-Seite, App-Shortcuts (aus FraktionPerfekt); Handy-Seiten statisch gerendert, ab 360 px | Muss | 0 |
| FA-402 | Web Push (VAPID) und Mail über den Postausgang; Inhalte auf dem Sperrbildschirm ohne vertrauliche Angaben | Muss | 0 |
| FA-403 | Persönliches Kalender-Abo mit widerrufbarem Token (nur als Hash gespeichert) | Muss | 0 |
| FA-404 | Nachrichten an Gruppen mit Rollenfilter; keine privaten 1:1-Chats zwischen Erwachsenen und Kindern ohne Eltern (Kinderschutz, FA-505) | Muss | 1 |
| FA-405 | Mehrsprachige Oberfläche nach webkern (de, en, es, ar, uk) und Leichte Sprache als eigene Sprachvariante (FA-607) | Soll | 1 |
| FA-406 | Optionale Hülle für App Stores (Capacitor) erst nach Bedarf | Kann | 3 |
