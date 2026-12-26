# Modul 26 – Hallenregie: Musik, Jingles und Durchsagen ★

Modul 26 der [Anforderungen](../README.md). Anwendungsfälle (UC-26nn) und funktionale Anforderungen (FA-26nn). Wunsch von Klaus
(19.12.2026): „Synchronisation von Hintergrund-Musikwiedergabe, Jingles bei einem Tor und Absenkung bei VoiceOver – eine Art
Multimedia-Mischpult“. Läuft im Browser eines Laptops oder Tablets am Mischpult der Halle bzw. Lautsprecheranlage, gekoppelt mit der
Live-Erfassung (Modul 8) und dem Monitor (Modul 9). Vorbilder: Soundboards für Hallensprecher (z. B. das quelloffene
[morbo12/Soundboard](https://github.com/morbo12/Soundboard) für Unihockey) ⚑ prüfen; neu ist die Kopplung an die Spielereignisse.

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2601 | Regie lädt vor dem Turnier Musik und Jingles (Torjingle je Mannschaft, Anpfiff, Pause, Siegerehrung, Sponsorenspots) und legt Playlisten für Einlass, Pausen und Siegerehrung an | Regie | Probelauf mit Pegelprüfung | 2 |
| UC-2602 | Hintergrundmusik läuft; Ergebnis „Tor“ in der Live-Erfassung löst den Torjingle der Mannschaft aus, die Musik blendet dafür ab und danach wieder auf; Monitor zeigt zeitgleich die Toranimation | System | – | 2 |
| UC-2603 | Hallensprecher drückt „Durchsage“ (oder spricht, Erkennung am Mikrofon): Musik wird abgesenkt (Ducking), nach der Durchsage wieder angehoben | Hallensprecher | – | 2 |
| UC-2604 | Regie spielt Jingles per Tastendruck oder Touch-Pad (Soundboard mit großen Feldern und Tastenkürzeln) | Regie | – | 2 |
| UC-2605 | Durchsagen aus Vorlagen: „Nächstes Spiel auf Feld 2: …“, Fundsache (Modul 20), Essensstand-Hinweis (Modul 9) – vorgelesen von der Regie oder als Sprachausgabe ⚑ | Regie | Hinweis zeitgleich auf dem Monitor | 2 |
| UC-2606 | Mehrere Felder/Hallen: je Feld eigene Regie oder eine gemeinsame mit Zuordnung der Ereignisse | Turnierleitung | – | 3 |
| UC-2607 | Konzert und Theater (Modul 14): Einspieler und Pausengong nach Ablaufplan, Cue-Liste mit „nächster Einsatz“ | Technik | – | 3 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2601 | ✅ Audio-Engine im Browser (Web Audio API): Kanäle Musik, Jingles, Durchsage mit eigener Lautstärke, Hauptregler, Limiter gegen Übersteuerung; Dateien werden vorab geladen und lokal zwischengespeichert, damit die Regie auch bei schlechtem Netz läuft | Muss | 2 |
| FA-2602 | Teil 1 ✅: Taste und Sprachausgabe; Mikrofonpegel als Auslöser offen. **Ducking:** Musik wird bei Jingle oder Durchsage um einstellbare dB mit Ein-/Ausblendzeit abgesenkt; Auslöser Taste (Push-to-talk) oder Pegel am Mikrofon (Sprecherkennung mit Schwelle und Haltezeit) | Muss | 2 |
| FA-2603 | Teil 1 ✅: Tor, Anpfiff (aus dem tatsächlichen Ablauf, FA-816), Spielende, Turniersieg; Halbzeit kennt die Live-Erfassung noch nicht. **Ereigniskopplung:** Ereignisse der Live-Erfassung (Tor, Spielbeginn, Halbzeit, Spielende, Turniersieg) über dieselbe Push-Verbindung wie der Monitor; Zuordnung Ereignis → Jingle je Mannschaft bzw. Standard; Gastmannschaften bekommen einen neutralen Jingle; Regie kann automatisch ausgelöste Jingles sperren oder nur vorschlagen | Muss | 2 |
| FA-2604 | Teil 1 ✅: Monitor und Pult hören auf dieselbe Meldung; Ausgleich je Gerät offen. Synchron mit dem Monitor (Modul 9): Toranimation und Jingle starten zeitgleich (gemeinsamer Zeitstempel, Ausgleich der Verzögerung je Gerät einstellbar) | Soll | 2 |
| FA-2605 | ✅ Soundboard mit großen Schaltflächen (mind. 44 px, Q-24), Tastenkürzel, Farben je Kategorie, Restzeit-Anzeige; bedienbar per Touch und Tastatur | Muss | 2 |
| FA-2606 | Teil 1 ✅: Überblendung und Reihenfolge; Kopplung an den Spielplan offen. Playlisten mit Überblendung, Pausenmusik nach Spielplan (startet automatisch in der Pause, stoppt bei Anpfiff) | Soll | 2 |
| FA-2607 | ✅ **Rechte an Musik:** jede Datei mit Lizenz (eigene Aufnahme, gekauft, CC0, CC BY, CC BY-SA, Pixabay Content License, andere), Quelle (bei freien Lizenzen und Pixabay als Link) und der Angabe, ob sie zur GEMA-Meldung gehört; bei Pixabay der Hinweis: im Verein abspielen ja, Datei weitergeben nein, im Live-Stream kann Content ID anschlagen ⚑; Nutzungsprotokoll je Veranstaltung als Liste für die GEMA-Meldung; Hinweis auf Pauschalverträge der Landessportbünde ⚑ prüfen; Sponsorenspots aus Modul 24 | Muss | 2 |
| FA-2608 | ✅ **Inklusion und Rücksicht:** Höchstlautstärke je Veranstaltung, „ruhige Zeiten“ ohne Musik und Jingles (z. B. für Inklusionsspiele, Bambini, reizempfindliche Teilnehmende), jede Durchsage zusätzlich als Text auf dem Monitor (Hörbehinderung, Q-21), keine Jingles, die Gegner verspotten | Muss | 2 |
| FA-2609 | ✅ Einmal-Link für das Regie-Gerät wie Feld-Links (FA-104), ohne Zugriff auf Personendaten | Muss | 2 |
| FA-2610 | Ausgabe über die Audioausgabe des Geräts an das Mischpult der Halle; optional MIDI-Controller für Fader und Tasten (Web MIDI) ⚑ Browserunterstützung prüfen | Kann | 3 |
| FA-2611 | ✅ **Demo-Musik nachladen** (Klaus, 20.12.2026): Im Repository steht nur eine Musikliste mit Adresse, Urheber, Lizenz, Größe und SHA-256. Der Server lädt fehlende Dateien im Hintergrund in seinen Medienordner, prüft die Prüfsumme, verwirft Abweichungen und überspringt Vorhandenes; ohne Netz spielt das Pult seine eingebauten Stücke und sagt es. Ausschnitte (Tor-Jingle) schneidet der Server nach Angabe der Liste. Abschaltbar. Nachweise in [musik.md](../../../musik.md) | Soll | 2 |
| FA-2612 | ✅ **Eigene Dateien auf dem Server:** Was im Ordner `eigene` liegt, übernimmt das Pult beim Start, mit Titel, Urheber und Lizenz aus einer Begleitdatei oder nachträglich auf der Seite „Hallenregie“; ohne Angabe „Lizenz unbekannt, vor öffentlicher Nutzung prüfen“. Weg für Stücke, die der Verein spielen, aber nicht weitergeben darf (z. B. Pixabay) | Soll | 2 |

## Umsetzung (20.12.2026)

- **Einrichten** (`/turniere/{id}/regie`, `RegieDienst`) darf die Turnierleitung: eigene Dateien (MP3, OGG, WAV, M4A bis 12 MB) mit Urheber, Rechten und
  Lizenz, Klang je Ereignis und je Mannschaft, Absenkung, Blende, Höchstlautstärke, ruhige Zeit, Toranimation. Die Dateien gehören dem Verein und stehen bei
  jedem Turnier zur Wahl. Lange Stücke aus dem Medienordner des Servers spielt das Pult beim Laden ab, statt sie ganz vorzuhalten: Fällt das Netz
  aus, reicht der Ton so weit, wie der Browser schon geladen hat.
- **Medienpult** (`/regie/{code}`, Quelle `web/src/regie`) arbeitet ohne Konto mit einem Link, den ein neuer ablöst. Musik und Klänge laufen weiter, wenn das
  Netz ausfällt; gespielte Stücke trägt das Pult danach nach. Sechs Klänge und zwei Musikstücke erzeugt der Browser selbst, ohne Datei und Lizenzfrage.
- **Ereignisse** berechnet `Spielereignisse` aus den Ergebnismeldungen, gespeichert wird nichts doppelt. Korrekturen, Sprünge über mehrere Tore, ohne Netz
  erfasste Meldungen und alles, was älter als 15 Sekunden ist, bleiben still.
- **Durchsagen** stehen als Text auf allen Monitoren, je nach Länge 10 bis 45 Sekunden. Die Sprachausgabe nutzt die Stimme des Geräts; manche Browser
  schicken den Text dafür an ihren Hersteller ⚑ prüfen, deshalb keine Personennamen vorlesen lassen, die nicht öffentlich sind.
- **GEMA:** Die Liste „Gespielt bei diesem Turnier“ entsteht von selbst, auch für später entfernte Dateien. Eine freie Lizenz (etwa Creative Commons) sagt
  nichts darüber, ob der Urheber Mitglied der GEMA ist ⚑ prüfen. Die Datei für das GEMA-Portal kommt mit Modul 27 (FA-2709).
