# Modul 4 – Mitglieder-App und Kommunikation

Modul 4 der [Anforderungen](../README.md). Anwendungsfälle (UC-4nn) und funktionale Anforderungen (FA-4nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-401 | Mitglied installiert die App vom Startbildschirm-Hinweis (PWA) und meldet sich mit Passkey an | Mitglied | Benachrichtigungen erlauben | 0 |
| UC-402 | Startseite „Heute“ zeigt nächste Termine mit Ein-Tipp-Zu-/Absage, offene Abstimmungen, eigene Schichten. Stand 20.12.2026: Auswärtsturniere mit Zu-/Absage je Kind, eigene Turniere, Aufgaben der Verwaltung (Anträge, Fundsachen); Training, Abstimmungen und Schichten folgen mit ihren Modulen | Mitglied | – | 0 |
| UC-403 | Übungsleitung schreibt eine Nachricht an die Gruppe inkl. Eltern. Stand 20.12.2026: umgesetzt unter `/nachrichten` (App, Mail, Mitteilung aufs Handy); die Leitung sieht je Mitglied, wer gelesen hat und für wen niemand erfasst ist | Übungsleitung | Lesebestätigung verfolgen | 0 |
| UC-404 | Mitglied abonniert seinen Vereinskalender in der Kalender-App (webcal) | Mitglied | – | 0 |
| UC-405 | Vorstand verschickt Rundbrief an Abteilung oder ganzen Verein mit Abmeldelink | Vorstand | Zustellstatistik ansehen | 1 |
| UC-406 | Rundschreiben an mehrere Teams/Gruppen zugleich (z. B. alle Jugendmannschaften, D- und E-Jugend, Orchester + Jugendorchester), wahlweise nur Spieler, nur Eltern, nur Trainer oder alle; jede Person bekommt es nur einmal | Vorstand / Abteilungs- oder Jugendleitung | Lesestand je Team ansehen, Nichtleser erinnern | 1 |
## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-401 | PWA mit Manifest, Service Worker, Offline-Seite, App-Shortcuts (aus FraktionPerfekt); Handy-Seiten statisch gerendert, ab 360 px. Stand 20.12.2026: installierbar mit Offline-Seite; Seiten kommen nie aus dem Cache (geteilte Geräte, Rechte). Eingaben ohne Netz werden noch nicht gepuffert | Muss | 0 |
| FA-402 | Web Push (VAPID) und Mail über den Postausgang; Inhalte auf dem Sperrbildschirm ohne vertrauliche Angaben. Stand 20.12.2026: Web Push umgesetzt unter `/mitteilungen` (höchstens 10 Geräte je Person, jederzeit abmeldbar, Testmitteilung); Anlässe: neue Einladung zum Auswärtsturnier (zusätzlich zur Mail), Mitfahrt bestätigt oder ausgefallen (nur Push); nie mit Namen von Personen. Gesperrte Zugänge bekommen nichts. Mail weiterhin nur scheinbar (Mock) | Muss | 0 |
| FA-403 | Persönliches Kalender-Abo mit widerrufbarem Token (nur als Hash gespeichert). Stand 20.12.2026: umgesetzt unter `/kalender`; je Person gilt ein Link, ein neuer ersetzt den alten; endet mit Widerruf oder gesperrtem Zugang; enthält Vornamen und Rückmeldung, aber keine Bemerkungen, abgesagte Termine fehlen | Muss | 0 |
| FA-404 | Nachrichten an Gruppen mit Rollenfilter; keine privaten 1:1-Chats zwischen Erwachsenen und Kindern ohne Eltern (Kinderschutz, FA-505). Stand 20.12.2026: Filter alle / nur Eltern und Betreuende / nur Leitung; ein Kind bekommt die Nachricht nur mit eigenem Zugang und nur, wenn auch eine vertretende Person sie bekommt; bei rechtlicher Betreuung liest die betreuende Person mit; keine Antwortfunktion. Gelesen gilt erst mit dem Knopf „Gelesen“, nicht schon beim Öffnen. Ein Jahr nach dem Versand löscht die tägliche Automatik Nachricht, Empfänger, Lesebestätigungen und die Kopien im Postausgang mit Protokoll; je Verein im Vereinsprofil änderbar (⚑ prüfen: Frist rechtlich ungeprüft) | Muss | 1 |
| FA-405 | Mehrsprachige Oberfläche nach webkern (de, en, es, ar, uk) und Leichte Sprache als eigene Sprachvariante (FA-607) | Soll | 1 |
| FA-406 | Optionale Hülle für App Stores (Capacitor) erst nach Bedarf | Kann | 3 |
| FA-407 | Empfängerauswahl aus beliebig vielen Gruppen, Abteilungen, Rollen und Merkmalen mit Vorschau „erreicht N Personen in M Familien“, Dubletten entfernt, Eltern statt Kind bei Minderjährigen; gespeicherte Verteiler; Vorlagen mit Platzhaltern (Name, Team, Termin); Anhänge; zeitversetzter Versand; Kanäle App/Push, Mail, Brief für Mitglieder ohne digitale Erreichbarkeit; Leichte Sprache und Übersetzungslink optional (Q-21 ff.); Versand nur über den Postausgang mit Protokoll | Muss | 1 |
| FA-408 | **Formulare und Umfragen** (Abgleich Webling, 19.12.2026): einfache Formulare aus Bausteinen (Ja/Nein, Auswahl, Text, Datum) für Rückmeldungen, Helferabfragen und Umfragen; an Gruppen versenden (FA-407) oder öffentlich einbetten (FA-211); Antworten je Person auswertbar, Eltern antworten für Kinder; anonyme Umfragen ohne Personenbezug | Soll | 2 |
