# Modul 8 – Turniere: Planung und Live-Erfassung ★

Modul 8 der [Anforderungen](../README.md). Anwendungsfälle (UC-8nn) und funktionale Anforderungen (FA-8nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-801 | Turnierleitung legt Turnier an: Sportart, Format (Gruppenphase + K.o., Liga, K.o., Schweizer System, Doppel-K.o.), Felder, Spielzeiten, Pausen | Turnierleitung | Online-Anmeldung öffnen | 1 |
| UC-802 | Mannschaften/Spieler melden sich online an (auch Gäste ohne Konto), zahlen Startgeld, akzeptieren Ausschreibung | Gast / Mitglied | Bestätigung mit Zahlungsinfo | 1 |
| UC-803 | Auslosung mit Setzliste (Lostöpfe, gleiche Vereine nicht in eine Gruppe), protokolliert und nachvollziehbar (Startwert) | Turnierleitung | Spielplan erzeugen | 1 |
| UC-804 | Spielplan mit Feldern und Zeiten erzeugen, Schiedsrichter (oft spielfreie Teams) zuteilen, ausdrucken und veröffentlichen | System | Monitor starten | 1 |
| UC-805 | Ergebnis live am Feld eintragen (Handy, Einmal-Link je Feld), Zwischenstand laufend; Endstand bestätigen | Schiedsrichter | nächstes Spiel am Feld aufrufen | 1 |
| UC-806 | Tabelle rechnet sich nach Turnierregeln (Punkte, Tordifferenz, direkter Vergleich, Buchholz …), Gruppenplätze rücken automatisch in den K.o.-Baum | System | Turnierleitung bestätigt Übergang in die Endrunde | 1 |
| UC-807 | Nachträgliche Korrektur eines Ergebnisses nur durch die Turnierleitung und nur mit Grund (Klaus, 19.12.2026); Folgespiele werden neu berechnet und Betroffene gewarnt; Feld-Links können einen gemeldeten Endstand nicht ändern | Turnierleitung | Monitor aktualisiert sich | 1 |
| UC-808 | Verzögerung: Spielplan schiebt sich automatisch nach hinten, Aufrufzeiten werden neu gemeldet | System | Push an Teams | 2 |
| UC-809 | Urkunden und Ergebnislisten erzeugen, Ergebnisse an Verband melden (Export) | Turnierleitung | Bericht für Vereinswebsite | 2 |
| UC-810 | Gastverein meldet sich mit Kader an: Einladungslink je Verein, Mannschaften, Spieler/innen mit Geburtsjahr, Pass-/Lizenznummer (falls Turnierordnung es verlangt), Betreuer/innen und Begleitpersonen; Nachmeldung und Änderungen bis zur Frist | Gastverein | Startgeld zahlen, Kader bestätigen | 1 |
| UC-811 | Wappen, Farbe und Schlachtruf der Vereine hinterlegen: Gastverein über den Meldelink oder Turnierleitung, eigener Verein im Vereinsprofil (Klaus, 21.12.2026) | Gastverein / Turnierleitung | Monitor und Live-Seite zeigen sie sofort | 1 |
| UC-812 | Spiel tatsächlich anpfeifen, unterbrechen, fortsetzen und nach Rückfrage endgültig beenden (Klaus, 21.12.2026) | Turnierleitung / Schiedsrichter | nächstes Spiel am Feld | 1 |
## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-801 | Formate als Kette von Stufen (Gruppenphase → K.o. → Platzierungsspiele), jede Stufe mit eigenen Regeln; Rundenturnier nach Berger-Tabelle, Hin- und Rückspiel optional | Muss | 1 |
| FA-802 | Tabellenregeln konfigurierbar je Sportart: Punkte für Sieg/Unentschieden/Niederlage, Reihenfolge der Kriterien (Punkte, Differenz, erzielte Tore/Sätze/Bälle, direkter Vergleich, Losentscheid); Vorlagen Fußball, Handball, Volleyball, Tennis, Tischtennis, Schach (Buchholz, Sonneborn-Berger); Reihenfolge je Turnier wählbar, wenn die Ausschreibung abweicht (z. B. direkter Vergleich vor Tordifferenz); Fußball-Vorgabe: Punkte, Tordifferenz, erzielte Tore, direkter Vergleich, dann Losentscheid mit Protokoll (Klaus, 19.12.2026) | Muss | 1 |
| FA-803 | K.o.-Baum mit Setzung (1 gegen letzten), Freilosen bei Nicht-Zweierpotenz, Spiel um Platz 3, Überkreuz-Zuordnung von Gruppenplätzen | Muss | 1 |
| FA-804 | ✅ Live-Erfassung ohne Konto per Einmal-Link je Feld (FA-104), offline-fähig mit Nachsenden; Doppelerfassung wird erkannt. Eingaben bleiben auf dem Gerät, bis der Server sie hat, und zählen auch bei mehrfachem Senden nur einmal. Ein abweichender zweiter Endstand zählt nicht, sondern liegt der Turnierleitung zur Entscheidung vor (bestätigen oder übernehmen). Voraussetzung: Das Gerät hat den Link einmal mit Netz geöffnet | Muss | 1 |
| FA-805 | Leistungsgruppen und Unified-Teams (FA-608) | Soll | 2 |
| FA-806 | Deterministischer, protokollierter Losvorgang (Startwert und Algorithmus im Protokoll, wiederholbar) | Muss | 1 |
| FA-807 | Ergebnisse in Echtzeit an Monitor, öffentliche Seite und App (SignalR/Blazor) | Muss | 1 |
| FA-808 | Satz-/Spielstände (Volleyball, Tennis, Tischtennis) und Spielzeit-Uhr am Feld (Uhr ✅ mit FA-816; Halbzeiten und Sätze offen) | Soll | 2 |
| FA-809 | Meldeportal für Gastvereine ohne Mitgliedschaft: ein Vereinszugang je Gastverein (Einmal-Link, kein Personenkonto), Kaderpflege mit Prüfungen aus der Turnierordnung (Jahrgang, Höchstzahl, Spielberechtigung als Angabe ⚑ Prüfung durch Verbandssysteme nicht automatisierbar), Import per CSV/Excel-Vorlage, Datensparsamkeit und Löschung nach Frist (seit 20.12.2026 automatisch nach der Frist im Vereinsprofil, Vorgabe 90 Tage nach dem Turniertag (Klaus, 20.12.2026; ⚑ prüfen, rechtlich ungeprüft); Mannschaften und Ergebnisse bleiben) | Muss | 1 |
| FA-811 | Live-Ansicht und Monitor wahlweise für ein Feld, mehrere Felder oder das ganze Turnier; die Auswahl steht im Link (Monitor `/m/{Code}/1,3`, Live-Ansicht `?felder=1,3`) und lässt sich teilen; je gewähltem Feld „jetzt läuft“ mit Zwischenstand (Klaus, 19.12.2026) | Muss | 1 |
| FA-812 | Ergebnisse live oder im Nachgang: am Feld laufende Zwischenstände (zählen nicht für die Tabelle, nur sichtbar), Endstand bestätigt; die Turnierleitung kann Endstände auch nachträglich eintragen (Klaus, 19.12.2026) | Muss | 1 |
| FA-810 | Austauschformate: Schach FIDE TRF (Import der Meldeliste, Export der Ergebnisse), allgemeines CSV/Excel; verbandsspezifische Formate (nuLiga/click-TT, DFBnet) nur, wo eine offizielle Schnittstelle besteht ⚑ prüfen | Soll | 2 |
| FA-813 | Kaderangaben je Turnier beim Anlegen festlegen (Klaus, 19.12.2026): kein Kader (z. B. Kinderturniere, nur die Mannschaft wird gemeldet) oder Kader mit Namen, wahlweise mit Rückennummer, Position, Pass-/Lizenznummer, Jahrgängen und Höchstzahl. Die Zusage (Meldung der Mannschaft) braucht noch keinen Kader; er muss erst eine wählbare Vorlaufzeit vor dem ersten Spiel der Mannschaft feststehen (Vorgabe: bis zum ersten Spiel). Doppelte oder fehlende Pflicht-Rückennummern sperren die Bestätigung | Muss | 1 |
| FA-814 | Kader im Meldeportal aus der Zwischenablage einfügen (eine Person je Zeile: Name; Rolle; Jahrgang; Rückennummer; Position; Pass-Nr., auch Tab-getrennt aus Excel); passt zum Kaderexport aus Modul 10 | Soll | 1 |
| FA-815 | ✅ **Vereinszeichen** (Klaus, 21.12.2026): Wappen (PNG oder JPG), Vereinsfarbe und Schlachtruf je Verein. Hochladen nur mit bestätigtem Nutzungsrecht, die Bestätigung steht im Vorgang. Ohne Wappen erscheint ein Kreis mit Initialen in der Vereinsfarbe, die Schrift hell oder dunkel nach Kontrast. Zu sehen auf Monitor, Toranimation, Live-Seite, in Tabellen; den Schlachtruf sieht nach einem Tor auch das Medienpult. Einen Klang dazu gibt es als Tor-Jingle je Mannschaft (FA-2603). Ein Wappen ist erst öffentlich, wenn der Verein an einem Turnier teilnimmt; im Einzelturnier nur bei öffentlichem Namen (FA-912) | Soll | 1 |
| FA-816 | ✅ **Tatsächlicher Ablauf** (Klaus, 21.12.2026): Turnierzeiten sind reine Plandaten. Anpfiff, Unterbrechung, Fortsetzung und Abpfiff halten Turnierleitung oder Feld-Link mit ihrem tatsächlichen Zeitpunkt fest, auch ohne Netz. Daraus rechnet das System Spieluhr und voraussichtlichen Beginn der folgenden Spiele auf dem Feld (ab 3 Minuten Verzug, auf 5 Minuten aufgerundet, bei mehr als 3 Stunden keine Vorhersage); der Plan bleibt unverändert. Endgültig beendet wird nur nach einer Rückfrage mit dem Spielstand, danach nur noch Korrektur nach UC-807. Je Feld läuft höchstens ein Spiel; einen versehentlichen Anpfiff nimmt die Turnierleitung bei 0:0 zurück. Endstände ohne Anpfiff bleiben als Nachtrag möglich (FA-812) | Muss | 1 |
| FA-817 | ✅ **Live-Kontrolle und Einstellungen getrennt** (Klaus, 21.12.2026): Die Live-Kontrolle eines Turniers zeigt am Turniertag Adressen, Spielsteuerung, Ergebnisse und Korrekturen. Wappen, Schlachtrufe, Hinweisfolien, Folienplan, öffentliche Tabellen und Namen stehen auf der eigenen Seite „Einstellungen“ | Muss | 1 |
