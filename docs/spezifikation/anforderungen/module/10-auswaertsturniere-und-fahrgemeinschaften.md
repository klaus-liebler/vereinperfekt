# Modul 10 – Auswärtsturniere und Fahrgemeinschaften

Modul 10 der [Anforderungen](../README.md). Anwendungsfälle (UC-10nn) und funktionale Anforderungen (FA-10nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1001 | Trainer stellt die Einladung eines anderen Vereins ein (Termin, Ort, Treffpunkt, Hinweise, schon zugesagt oder erst Vorabanfrage) und lädt die Mannschaft ein; Eltern sagen je Kind zu oder ab (Klaus, 19.12.2026) | Übungsleitung | Meldung an Veranstalter vorbereiten | 1 |
| UC-1002 | Trainer passt den Kader an (aus den Zusagen vorbelegt; aufnehmen, herausnehmen, Rolle, bei Bedarf Rückennummer und Position) und exportiert ihn passend für den einladenden Verein in die Zwischenablage; Startgeld über Kasse abrechnen (Phase 2) | Übungsleitung | Fahrgemeinschaften bilden | 1 |
| UC-1003 | Fahrgemeinschaften: Eltern bieten Plätze an (Sitze, Kindersitze, Rollstuhl, Richtung) oder suchen welche für ihr Kind (mit Begleitperson); Mitfahrer werden zugeordnet; Treffpunkt und Zeit | Eltern / Mitglieder | ✅ Erinnerung am Vortag mit Treffpunkt und eigener Mitfahrt, nach dem Verlegen neu; nicht bei Vorabanfrage oder Absage (30.12.2026) | 1 |
| UC-1004 | Einwilligungen für Fahrt im Privat-Pkw und Übernachtung prüfen | System | fehlende Einwilligungen anfragen | 2 |
| UC-1005 | Kilometer für Fahrer erfassen (Fahrtkostenerstattung oder Spendenquittung für Verzicht ⚑) | Fahrer | Erstattung einreichen | 3 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1001 | Auswärtsturnier als Termin mit Kader, Meldeschluss, Kosten, Ausschreibungsdokument | Muss | 2 |
| FA-1002 | Mitfahrbörse mit automatischer Zuordnung (Vorschlag), Mensch bestätigt; Sitzplätze nie überbucht | Muss | 2 |
| FA-1003 | Ergebnisse des Auswärtsturniers aus Modul 11 übernehmen oder von Hand eintragen | Soll | 2 |
| FA-1004 | Einladung an Eltern, volljährige Spieler und Kinder, die selbst antworten (FA-506), auf dem Weg jedes anderen Termins (FA-712, FA-727; bis 27.12.2026 eine eigene Mail); nicht erreichbare Kinder werden genannt, die Übungsleitung trägt deren Antwort selbst ein | Muss | 1 |
| FA-1005 | Zu- und Absagen je Kind durch Eltern mit Befugnis „An- und Abmeldung“, Begleitpersonen (FA-604), volljährige Spieler und Kinder, die selbst antworten (FA-506), bis zum Beginn; die letzte Antwort gilt; Absage löst Mitfahrgesuche | Muss | 1 |
| FA-1006 | Kaderexport ohne Kontaktdaten und Bemerkungen: Tabelle (Tab-getrennt für Excel und Online-Formulare), CSV, Text für E-Mail, Format des VereinPerfekt-Meldeportals (FA-814); Jahrgang oder Geburtsdatum wählbar; Kopieren in die Zwischenablage | Muss | 1 |

**Seit 27.12.2026:** Einladung mit einem Klick (FA-727), Vorabanfrage vor der Zusage an den Veranstalter (FA-725, FA-726) und Kaderprüfung (FA-728), beschrieben in [Modul 7](07-training-proben-raeume-und-plaetze.md#vorabanfrage-und-fester-termin-uc-715).
Einen Meldestand gibt es bisher nicht: `Meldeweg` ist nur ein Freitext, wie der Veranstalter die Meldung erwartet. Er steht auch beim Text für den Veranstalter.

## Umsetzung (I2 Teil 8, 19.12.2026)

- `AuswaertsDienst`, Seiten `/auswaerts` (Befehl 53) und `/auswaerts/{id}`; Rechte wie Turnierleitung (Übungs-, Jugend-, Abteilungsleitung der Mannschaft, Vorstand, Geschäftsführung).
- Mitfahrbörse: Vorschlag deterministisch (schwierige Gesuche zuerst, kleinstes passendes Auto), bestätigt wird von Fahrer/in oder Übungsleitung; Überbuchung, fehlender Kindersitz/Rollstuhlplatz und falsche Richtung sind gesperrt.
- Seit 30.12.2026:
  - **Einwilligungen** (UC-1004, `FahrteinwilligungsDienst` ⚑ Wortlaut prüfen): in Mitfahrten im Privat-Pkw anderer bis auf Widerruf (auch unter „Familie“), in eine Übernachtung je Turnier.
    Ohne die erste lässt sich keine Mitfahrt bestätigen, außer ein Elternteil fährt selbst; ein Widerruf löst bestätigte Mitfahrten, die Fahrenden erfahren es. Die Leitung sieht, was fehlt,
    und fragt die Eltern mit einem Klick, höchstens einmal am Tag. Ein Elternteil genügt ⚑.
  - **Kilometer** (UC-1005, `FahrtkostenDienst`): Wer Plätze angeboten hat oder als Betreuung im Kader steht, reicht ab dem Turniertag drei Monate lang seine Kilometer ein, einmal je Turnier.
    Daraus wird eine Auslage ohne Beleg mit Freigabe, Erstattung oder Verzicht als Spende. Den Satz legt das Vereinsprofil fest; ohne Satz gibt es keine Erstattung ⚑.
  - **Ausschreibung** (FA-1001, `AusschreibungsDienst`): bis zu drei PDF oder Fotos je 5 MB, lesbar für die Mannschaft und ihre Familien.
  - **Ergebnisse** (FA-1003): über [Modul 11](11-fremdergebnisse-schnittstellen-und-scraping.md), eingefügt oder von Hand.
  - **Unter „Veranstaltungen“** (Klaus): Auswärtsturniere stehen auch dort in Liste und Kalender, mit der Marke „auswärts“, dem Ausrichter und dem Stand (Vorabanfrage, fester Termin, beendet).
    Die Seite nimmt die Liste von `AuswaertsDienst`; jede Person sieht dort genau dieselben Turniere wie unter „Auswärts“. Der Name führt auf `/auswaerts/{id}`.
