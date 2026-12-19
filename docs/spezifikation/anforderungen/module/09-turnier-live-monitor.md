# Modul 9 – Turnier-Live-Monitor ★

Modul 9 der [Anforderungen](../README.md). Anwendungsfälle (UC-9nn) und funktionale Anforderungen (FA-9nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-901 | Turnierleitung startet einen Monitor (Fernseher, Beamer) per Link mit Code, ohne Anmeldung am Gerät | Turnierleitung | Folienplan wählen | 1 |
| UC-902 | Monitor wechselt zwischen laufenden Spielen, Tabellen, K.o.-Baum, „Als Nächstes am Feld 3“ | System | – | 1 |
| UC-903 | Hinweisfolien einblenden: Essensstände (Grill am Eingang, Kuchenbuffet in der Halle), Sponsoren, Fundsachen, Siegerehrung | Veranstaltungsleitung | Zeitplan der Hinweise festlegen | 1 |
| UC-904 | Durchsage-Folie sofort einblenden („Team Blau bitte zu Feld 2“) | Turnierleitung | – | 2 |
| UC-905 | Zuschauer sehen dieselben Inhalte auf dem Handy per QR-Code | Gast | Turnier abonnieren (Push) | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-901 | Monitoransicht als eigene, schlanke Seite ohne Anmeldung (Kopplungscode, widerrufbar), große Schrift, hoher Kontrast, lesbar aus 10 m (Muster: Beamer-Endpunkte aus FraktionPerfekt) | Muss | 1 |
| FA-902 | Folienplan: Reihenfolge, Dauer, Bedingungen („nur während der Gruppenphase“), mehrere Monitore mit eigenem Plan | Muss | 1 |
| FA-903 | Hinweise und Werbung als eigene Inhalte mit Bild, Gültigkeit und Ort (Essensverkaufsstellen mit Lageplan) | Muss | 1 |
| FA-904 | Aktualisierung ohne Neuladen; bei Verbindungsverlust letzter Stand mit Zeitstempel | Muss | 1 |
| FA-905 | Auch für Belegungsplan (FA-706) und Vereinsheim-Infobildschirm nutzbar | Kann | 2 |
